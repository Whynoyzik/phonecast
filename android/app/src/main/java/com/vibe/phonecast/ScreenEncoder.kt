package com.vibe.phonecast

import android.hardware.display.DisplayManager
import android.hardware.display.VirtualDisplay
import android.media.MediaCodec
import android.media.MediaCodecInfo
import android.media.MediaCodecList
import android.media.MediaFormat
import android.media.projection.MediaProjection
import android.os.Build
import android.os.Handler
import android.os.HandlerThread
import android.util.Log
import android.view.Surface

/**
 * Захват экрана → аппаратный энкодер → MPEG-TS → UDP.
 *
 * Кадры идут с экрана в энкодер через Surface, минуя память приложения,
 * поэтому расход ОЗУ и нагрузка на процессор минимальны.
 */
class ScreenEncoder(
    private val projection: MediaProjection,
    private val cfg: CastConfig,
    private val screenW: Int,
    private val screenH: Int,
    private val dpi: Int,
    private val onError: (String) -> Unit,
) {
    private val thread = HandlerThread("encoder").apply { start() }
    private val handler = Handler(thread.looper)
    private val sender = UdpSender(cfg.host, cfg.port)

    private var codec: MediaCodec? = null
    private var surface: Surface? = null
    private var display: VirtualDisplay? = null
    private var muxer: TsMuxer? = null
    private var codecConfig: ByteArray? = null
    private var firstPtsUs = -1L

    @Volatile private var frames = 0L
    @Volatile private var released = false

    var width = 0; private set
    var height = 0; private set
    var codecLabel = ""; private set

    val framesEncoded get() = frames
    val bytesSent get() = sender.bytesSent
    val sendErrors get() = sender.errors

    /** Запускает захват. Бросает исключение, если ни один энкодер не подошёл. */
    fun start() {
        computeSize()

        val attempts = buildList {
            if (cfg.codec != "avc") add(Attempt(MediaFormat.MIMETYPE_VIDEO_HEVC, false))
            if (cfg.codec != "hevc") {
                add(Attempt(MediaFormat.MIMETYPE_VIDEO_AVC, true))   // профиль High — лучше качество
                add(Attempt(MediaFormat.MIMETYPE_VIDEO_AVC, false))  // как умеет устройство
            }
        }

        var lastError: Exception? = null
        for (a in attempts) {
            val name = findHardwareEncoder(a.mime) ?: continue
            try {
                val c = MediaCodec.createByCodecName(name)
                try {
                    c.setCallback(callback, handler)
                    c.configure(buildFormat(c, a), null, null, MediaCodec.CONFIGURE_FLAG_ENCODE)
                    surface = c.createInputSurface()
                    c.start()
                } catch (e: Exception) {
                    c.release()
                    throw e
                }
                codec = c
                val hevc = a.mime == MediaFormat.MIMETYPE_VIDEO_HEVC
                codecLabel = if (hevc) "HEVC" else "H.264"
                muxer = TsMuxer(hevc, sender::send)
                break
            } catch (e: Exception) {
                Log.w(TAG, "Энкодер $name (${a.mime}) не запустился", e)
                lastError = e
            }
        }
        if (codec == null) {
            release()
            throw IllegalStateException(
                "Не найден подходящий аппаратный энкодер" +
                    (lastError?.message?.let { ": $it" } ?: "")
            )
        }

        display = projection.createVirtualDisplay(
            "PhoneCast", width, height, dpi,
            DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR,
            surface, null, null
        )
    }

    fun release() {
        if (released) return
        released = true
        runCatching { display?.release() }
        runCatching { codec?.stop() }
        runCatching { codec?.release() }
        runCatching { surface?.release() }
        handler.post { sender.close() }
        thread.quitSafely()
    }

    private class Attempt(val mime: String, val highProfile: Boolean)

    private fun computeSize() {
        val short = minOf(screenW, screenH)
        val scale = if (cfg.shortSide in 1 until short) cfg.shortSide.toDouble() / short else 1.0
        // Чётные размеры обязательны для видеокодеков.
        width = (screenW * scale).toInt() and 1.inv()
        height = (screenH * scale).toInt() and 1.inv()
    }

    private fun buildFormat(c: MediaCodec, a: Attempt): MediaFormat {
        val caps = c.codecInfo.getCapabilitiesForType(a.mime)
        return MediaFormat.createVideoFormat(a.mime, width, height).apply {
            setInteger(
                MediaFormat.KEY_COLOR_FORMAT,
                MediaCodecInfo.CodecCapabilities.COLOR_FormatSurface
            )
            setInteger(MediaFormat.KEY_BIT_RATE, cfg.bitrateMbps * 1_000_000)
            setInteger(MediaFormat.KEY_FRAME_RATE, cfg.fps)
            // Ключевой кадр раз в секунду: после потери пакетов картинка восстановится максимум за 1 с.
            setInteger(MediaFormat.KEY_I_FRAME_INTERVAL, 1)
            // Экран не менялся — всё равно шлём кадр, чтобы OBS не считал поток зависшим.
            setLong(MediaFormat.KEY_REPEAT_PREVIOUS_FRAME_AFTER, 100_000L)
            setInteger(MediaFormat.KEY_PRIORITY, 0) // реальное время

            val cbr = MediaCodecInfo.EncoderCapabilities.BITRATE_MODE_CBR
            if (caps.encoderCapabilities.isBitrateModeSupported(cbr)) {
                setInteger(MediaFormat.KEY_BITRATE_MODE, cbr)
            }
            if (Build.VERSION.SDK_INT >= 29) {
                setInteger(MediaFormat.KEY_MAX_B_FRAMES, 0) // B-кадры добавляют задержку
                // На экранах 90/120 Гц не кодируем больше, чем просили.
                setFloat(MediaFormat.KEY_MAX_FPS_TO_ENCODER, cfg.fps.toFloat())
            }
            if (a.highProfile) {
                setInteger(
                    MediaFormat.KEY_PROFILE,
                    MediaCodecInfo.CodecProfileLevel.AVCProfileHigh
                )
                setInteger(MediaFormat.KEY_LEVEL, MediaCodecInfo.CodecProfileLevel.AVCLevel42)
            }
        }
    }

    private fun findHardwareEncoder(mime: String): String? {
        val list = MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos
        return list.firstOrNull { info ->
            info.isEncoder &&
                info.supportedTypes.any { it.equals(mime, ignoreCase = true) } &&
                isHardware(info) &&
                runCatching {
                    info.getCapabilitiesForType(mime).videoCapabilities
                        .isSizeSupported(width, height)
                }.getOrDefault(false)
        }?.name
    }

    private fun isHardware(info: MediaCodecInfo): Boolean {
        if (Build.VERSION.SDK_INT >= 29) return info.isHardwareAccelerated
        val n = info.name.lowercase()
        return !(n.startsWith("omx.google.") || n.startsWith("c2.android."))
    }

    private val callback = object : MediaCodec.Callback() {
        override fun onInputBufferAvailable(c: MediaCodec, index: Int) {
            // Вход идёт через Surface, входные буферы не используются.
        }

        override fun onOutputBufferAvailable(c: MediaCodec, index: Int, info: MediaCodec.BufferInfo) {
            if (released) return
            try {
                val buf = c.getOutputBuffer(index)
                if (buf != null && info.size > 0) {
                    buf.position(info.offset)
                    buf.limit(info.offset + info.size)
                    if (info.flags and MediaCodec.BUFFER_FLAG_CODEC_CONFIG != 0) {
                        codecConfig = ByteArray(info.size).also { buf.get(it) }
                    } else {
                        if (firstPtsUs < 0) firstPtsUs = info.presentationTimeUs
                        val key = info.flags and MediaCodec.BUFFER_FLAG_KEY_FRAME != 0
                        muxer?.writeFrame(
                            codecConfig, buf, info.presentationTimeUs - firstPtsUs, key
                        )
                        frames++
                    }
                }
                c.releaseOutputBuffer(index, false)
            } catch (e: IllegalStateException) {
                // Кодек уже остановлен — игнорируем.
            }
        }

        override fun onError(c: MediaCodec, e: MediaCodec.CodecException) {
            Log.e(TAG, "Ошибка энкодера", e)
            if (!released) onError("Ошибка энкодера: ${e.diagnosticInfo}")
        }

        override fun onOutputFormatChanged(c: MediaCodec, format: MediaFormat) {}
    }

    private companion object {
        const val TAG = "PhoneCast"
    }
}
