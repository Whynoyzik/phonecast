import Foundation

/// Минимальный упаковщик MPEG-TS для одной видеодорожки (H.264 или HEVC).
/// Тот же формат, что и в Android-версии (TsMuxer.kt), поэтому OBS настраивается одинаково.
///
/// TS-пакеты по 188 байт собираются в датаграммы по 7 штук (1316 байт).
/// Не потокобезопасен: вызывать из одного потока.
final class TsMuxer {
    private static let tsSize = 188
    private static let datagramSize = 188 * 7
    private static let pesHeader = 14
    private static let pidPmt = 0x1000
    private static let pidVideo = 0x0100

    private let sink: (UnsafeRawPointer, Int) -> Void
    private let out = UnsafeMutablePointer<UInt8>.allocate(capacity: TsMuxer.datagramSize)
    private var outLen = 0

    private var ccPat: UInt8 = 0
    private var ccPmt: UInt8 = 0
    private var ccVideo: UInt8 = 0

    /// Буфер под PES (заголовок + кадр). Растёт по необходимости и переиспользуется.
    private var pes: UnsafeMutablePointer<UInt8>
    private var pesCap = 256 * 1024

    private let pat: [UInt8]
    private let pmt: [UInt8]

    init(isHevc: Bool, sink: @escaping (UnsafeRawPointer, Int) -> Void) {
        self.sink = sink
        pes = .allocate(capacity: pesCap)
        pat = TsMuxer.buildPat()
        pmt = TsMuxer.buildPmt(streamType: isHevc ? 0x24 : 0x1B)
    }

    deinit {
        out.deallocate()
        pes.deallocate()
    }

    /// Записывает один кадр в формате Annex-B (для ключевого — вместе с параметрами кодека).
    func writeFrame(_ es: UnsafeRawPointer, _ esLen: Int, pts90k: Int64, keyFrame: Bool) {
        if keyFrame {
            // Таблицы перед каждым ключевым кадром: приёмник может подключиться в любой момент.
            writePsi(isPat: true)
            writePsi(isPat: false)
        }

        let total = TsMuxer.pesHeader + esLen
        if pesCap < total {
            pes.deallocate()
            pesCap = total + total / 2
            pes = .allocate(capacity: pesCap)
        }

        // Сдвиг на 1 с, чтобы метки не начинались с нуля; PCR чуть раньше PTS.
        let pts = (pts90k + 90_000) & 0x1_FFFF_FFFF
        let pcr = (pts - 900) & 0x1_FFFF_FFFF

        let p = pes
        p[0] = 0; p[1] = 0; p[2] = 1
        p[3] = 0xE0            // stream_id: видео
        p[4] = 0; p[5] = 0     // длина 0 = не ограничена
        p[6] = 0x80
        p[7] = 0x80            // только PTS
        p[8] = 5
        p[9] = UInt8(0x21 | ((pts >> 29) & 0x0E))
        p[10] = UInt8((pts >> 22) & 0xFF)
        p[11] = UInt8(((pts >> 14) & 0xFE) | 1)
        p[12] = UInt8((pts >> 7) & 0xFF)
        p[13] = UInt8(((pts << 1) & 0xFE) | 1)
        memcpy(p + TsMuxer.pesHeader, es, esLen)

        var off = 0
        var first = true
        while off < total {
            off += writeVideoPacket(off: off, remaining: total - off, start: first,
                                    pcr: first ? pcr : -1, keyFrame: keyFrame)
            first = false
        }
        flush() // кадр уходит сразу — так меньше задержка
    }

    private func flush() {
        if outLen > 0 {
            sink(UnsafeRawPointer(out), outLen)
            outLen = 0
        }
    }

    /// Пишет один TS-пакет видео, возвращает число использованных байт полезной нагрузки.
    private func writeVideoPacket(off: Int, remaining: Int, start: Bool,
                                  pcr: Int64, keyFrame: Bool) -> Int {
        let o = out
        var i = outLen
        let hasPcr = pcr >= 0

        var afTotal = hasPcr ? 8 : 0   // вместе с байтом длины
        var stuffing = 0
        var payload = 184 - afTotal
        if remaining < payload {
            let pad = payload - remaining
            if afTotal == 0 {
                afTotal = pad
                stuffing = pad >= 2 ? pad - 2 : 0
            } else {
                afTotal += pad
                stuffing = pad
            }
            payload = remaining
        }

        o[i] = 0x47; i += 1
        o[i] = UInt8((start ? 0x40 : 0) | (TsMuxer.pidVideo >> 8)); i += 1
        o[i] = UInt8(TsMuxer.pidVideo & 0xFF); i += 1
        o[i] = (afTotal > 0 ? 0x30 : 0x10) | ccVideo; i += 1
        ccVideo = (ccVideo + 1) & 0x0F

        if afTotal > 0 {
            o[i] = UInt8(afTotal - 1); i += 1
            if afTotal > 1 {
                var flags: UInt8 = 0
                if hasPcr { flags |= 0x10 }
                if hasPcr && keyFrame { flags |= 0x40 } // random access
                o[i] = flags; i += 1
                if hasPcr {
                    o[i] = UInt8((pcr >> 25) & 0xFF); i += 1
                    o[i] = UInt8((pcr >> 17) & 0xFF); i += 1
                    o[i] = UInt8((pcr >> 9) & 0xFF); i += 1
                    o[i] = UInt8((pcr >> 1) & 0xFF); i += 1
                    o[i] = UInt8(((pcr & 1) << 7) | 0x7E); i += 1
                    o[i] = 0; i += 1
                }
                if stuffing > 0 {
                    memset(o + i, 0xFF, stuffing)
                    i += stuffing
                }
            }
        }

        memcpy(o + i, pes + off, payload)
        i += payload
        outLen = i
        if outLen >= TsMuxer.datagramSize { flush() }
        return payload
    }

    private func writePsi(isPat: Bool) {
        let section = isPat ? pat : pmt
        let pid = isPat ? 0 : TsMuxer.pidPmt
        let cc: UInt8
        if isPat {
            cc = ccPat
            ccPat = (ccPat + 1) & 0x0F
        } else {
            cc = ccPmt
            ccPmt = (ccPmt + 1) & 0x0F
        }

        let o = out
        var i = outLen
        o[i] = 0x47; i += 1
        o[i] = UInt8(0x40 | (pid >> 8)); i += 1
        o[i] = UInt8(pid & 0xFF); i += 1
        o[i] = 0x10 | cc; i += 1
        o[i] = 0; i += 1 // pointer_field
        for b in section { o[i] = b; i += 1 }
        let end = outLen + TsMuxer.tsSize
        memset(o + i, 0xFF, end - i)
        outLen = end
        if outLen >= TsMuxer.datagramSize { flush() }
    }

    private static func buildPat() -> [UInt8] {
        var s: [UInt8] = [
            0x00,                               // table_id
            0xB0, 13,                           // section_length
            0x00, 0x01,                         // transport_stream_id
            0xC1, 0x00, 0x00,                   // version, section numbers
            0x00, 0x01,                         // program_number = 1
            UInt8(0xE0 | (pidPmt >> 8)), UInt8(pidPmt & 0xFF),
        ]
        appendCrc(&s)
        return s
    }

    private static func buildPmt(streamType: UInt8) -> [UInt8] {
        let hi = UInt8(0xE0 | (pidVideo >> 8))
        let lo = UInt8(pidVideo & 0xFF)
        var s: [UInt8] = [
            0x02,                               // table_id
            0xB0, 18,                           // section_length
            0x00, 0x01,                         // program_number
            0xC1, 0x00, 0x00,
            hi, lo,                             // PCR PID
            0xF0, 0x00,                         // program_info_length = 0
            streamType, hi, lo,
            0xF0, 0x00,                         // ES_info_length = 0
        ]
        appendCrc(&s)
        return s
    }

    /// CRC-32/MPEG-2.
    private static func appendCrc(_ s: inout [UInt8]) {
        var crc: UInt32 = 0xFFFF_FFFF
        for b in s {
            crc ^= UInt32(b) << 24
            for _ in 0..<8 {
                crc = (crc & 0x8000_0000) != 0 ? (crc << 1) ^ 0x04C1_1DB7 : crc << 1
            }
        }
        s.append(UInt8(crc >> 24))
        s.append(UInt8((crc >> 16) & 0xFF))
        s.append(UInt8((crc >> 8) & 0xFF))
        s.append(UInt8(crc & 0xFF))
    }
}
