import Foundation
import CoreMedia
import CoreVideo
import VideoToolbox

/// Аппаратное кодирование кадров экрана (VideoToolbox) и отправка в виде MPEG-TS.
///
/// `encode` вызывается из очереди ReplayKit, результат приходит в поток VideoToolbox.
/// Упаковщик и буфер `annexB` используются только в потоке результата.
final class VideoEncoder {
    private let cfg: CastConfig
    private let sender: UdpSender
    private var session: VTCompressionSession?
    private var muxer: TsMuxer?
    private var isHevc = true
    private var annexB = [UInt8]()
    private var firstPts: Int64 = -1
    private var failed = false

    init(cfg: CastConfig, sender: UdpSender) {
        self.cfg = cfg
        self.sender = sender
        annexB.reserveCapacity(512 * 1024)
    }

    func encode(_ sampleBuffer: CMSampleBuffer) {
        guard !failed, let pixelBuffer = CMSampleBufferGetImageBuffer(sampleBuffer) else { return }
        if session == nil {
            createSession(srcW: CVPixelBufferGetWidth(pixelBuffer),
                          srcH: CVPixelBufferGetHeight(pixelBuffer))
        }
        guard let session = session else { return }

        let pts = CMSampleBufferGetPresentationTimeStamp(sampleBuffer)
        VTCompressionSessionEncodeFrame(
            session, imageBuffer: pixelBuffer, presentationTimeStamp: pts,
            duration: .invalid, frameProperties: nil, infoFlagsOut: nil
        ) { [weak self] status, _, encoded in
            guard status == noErr, let encoded = encoded else { return }
            self?.handle(encoded)
        }
    }

    func stop() {
        if let s = session {
            VTCompressionSessionCompleteFrames(s, untilPresentationTimeStamp: .invalid)
            VTCompressionSessionInvalidate(s)
        }
        session = nil
    }

    // MARK: - Настройка энкодера

    private func createSession(srcW: Int, srcH: Int) {
        // Масштабируем по короткой стороне; энкодер сам уменьшит входные кадры.
        let short = min(srcW, srcH)
        let scale = (cfg.shortSide > 0 && cfg.shortSide < short)
            ? Double(cfg.shortSide) / Double(short) : 1.0
        let w = Int32(Double(srcW) * scale) & ~1
        let h = Int32(Double(srcH) * scale) & ~1

        var codecs: [CMVideoCodecType] = [kCMVideoCodecType_HEVC, kCMVideoCodecType_H264]
        if cfg.codec == "avc" { codecs = [kCMVideoCodecType_H264] }

        for codec in codecs {
            var s: VTCompressionSession?
            let status = VTCompressionSessionCreate(
                allocator: nil, width: w, height: h, codecType: codec,
                encoderSpecification: nil, imageBufferAttributes: nil,
                compressedDataAllocator: nil, outputCallback: nil, refcon: nil,
                compressionSessionOut: &s
            )
            guard status == noErr, let created = s else { continue }
            isHevc = codec == kCMVideoCodecType_HEVC
            configure(created)
            VTCompressionSessionPrepareToEncodeFrames(created)
            session = created
            let sender = self.sender
            muxer = TsMuxer(isHevc: isHevc) { ptr, len in sender.send(ptr, len) }
            return
        }
        failed = true
    }

    private func configure(_ s: VTCompressionSession) {
        let bitrate = cfg.bitrateMbps * 1_000_000
        func set(_ key: CFString, _ value: CFTypeRef) {
            VTSessionSetProperty(s, key: key, value: value)
        }
        set(kVTCompressionPropertyKey_RealTime, kCFBooleanTrue)
        // Без B-кадров: они добавляют задержку.
        set(kVTCompressionPropertyKey_AllowFrameReordering, kCFBooleanFalse)
        set(kVTCompressionPropertyKey_ProfileLevel,
            isHevc ? kVTProfileLevel_HEVC_Main_AutoLevel : kVTProfileLevel_H264_High_AutoLevel)
        set(kVTCompressionPropertyKey_AverageBitRate, NSNumber(value: bitrate))
        // Потолок: не больше 1,5× среднего битрейта за секунду (в байтах).
        set(kVTCompressionPropertyKey_DataRateLimits,
            [NSNumber(value: bitrate / 8 * 3 / 2), NSNumber(value: 1)] as CFArray)
        set(kVTCompressionPropertyKey_ExpectedFrameRate, NSNumber(value: 60))
        // Ключевой кадр раз в секунду: после потери пакетов картинка восстановится максимум за 1 с.
        set(kVTCompressionPropertyKey_MaxKeyFrameIntervalDuration, NSNumber(value: 1))
        set(kVTCompressionPropertyKey_MaxKeyFrameInterval, NSNumber(value: 60))
    }

    // MARK: - Обработка сжатого кадра

    private func handle(_ sb: CMSampleBuffer) {
        guard CMSampleBufferDataIsReady(sb),
              let block = CMSampleBufferGetDataBuffer(sb) else { return }

        var keyFrame = true
        if let list = CMSampleBufferGetSampleAttachmentsArray(sb, createIfNecessary: false)
            as? [[CFString: Any]], let first = list.first {
            keyFrame = !((first[kCMSampleAttachmentKey_NotSync] as? Bool) ?? false)
        }

        annexB.removeAll(keepingCapacity: true)
        if keyFrame, let format = CMSampleBufferGetFormatDescription(sb) {
            appendParameterSets(format)
        }

        var lengthAtOffset = 0
        var total = 0
        var ptr: UnsafeMutablePointer<CChar>?
        guard CMBlockBufferGetDataPointer(
            block, atOffset: 0, lengthAtOffsetOut: &lengthAtOffset,
            totalLengthOut: &total, dataPointerOut: &ptr
        ) == kCMBlockBufferNoErr, let base = ptr, lengthAtOffset == total else { return }

        // VideoToolbox отдаёт NAL-блоки с 4-байтной длиной; для TS нужны стартовые коды.
        let raw = UnsafeRawPointer(base)
        var off = 0
        while off + 4 <= total {
            let len = Int(raw.loadUnaligned(fromByteOffset: off, as: UInt32.self).bigEndian)
            off += 4
            guard len > 0, off + len <= total else { break }
            annexB.append(contentsOf: VideoEncoder.startCode)
            annexB.append(contentsOf: UnsafeRawBufferPointer(start: raw + off, count: len))
            off += len
        }
        guard !annexB.isEmpty else { return }

        let seconds = CMTimeGetSeconds(CMSampleBufferGetPresentationTimeStamp(sb))
        guard seconds.isFinite else { return }
        let pts = Int64(seconds * 90_000)
        if firstPts < 0 { firstPts = pts }

        annexB.withUnsafeBytes { bytes in
            muxer?.writeFrame(bytes.baseAddress!, bytes.count,
                              pts90k: pts - firstPts, keyFrame: keyFrame)
        }
    }

    /// Добавляет VPS/SPS/PPS (HEVC) или SPS/PPS (H.264) перед ключевым кадром.
    private func appendParameterSets(_ format: CMFormatDescription) {
        var count = 0
        if isHevc {
            CMVideoFormatDescriptionGetHEVCParameterSetAtIndex(
                format, parameterSetIndex: 0, parameterSetPointerOut: nil,
                parameterSetSizeOut: nil, parameterSetCountOut: &count,
                nalUnitHeaderLengthOut: nil)
        } else {
            CMVideoFormatDescriptionGetH264ParameterSetAtIndex(
                format, parameterSetIndex: 0, parameterSetPointerOut: nil,
                parameterSetSizeOut: nil, parameterSetCountOut: &count,
                nalUnitHeaderLengthOut: nil)
        }
        for i in 0..<count {
            var p: UnsafePointer<UInt8>?
            var size = 0
            let status = isHevc
                ? CMVideoFormatDescriptionGetHEVCParameterSetAtIndex(
                    format, parameterSetIndex: i, parameterSetPointerOut: &p,
                    parameterSetSizeOut: &size, parameterSetCountOut: nil,
                    nalUnitHeaderLengthOut: nil)
                : CMVideoFormatDescriptionGetH264ParameterSetAtIndex(
                    format, parameterSetIndex: i, parameterSetPointerOut: &p,
                    parameterSetSizeOut: &size, parameterSetCountOut: nil,
                    nalUnitHeaderLengthOut: nil)
            if status == noErr, let p = p, size > 0 {
                annexB.append(contentsOf: VideoEncoder.startCode)
                annexB.append(contentsOf: UnsafeBufferPointer(start: p, count: size))
            }
        }
    }

    private static let startCode: [UInt8] = [0, 0, 0, 1]
}
