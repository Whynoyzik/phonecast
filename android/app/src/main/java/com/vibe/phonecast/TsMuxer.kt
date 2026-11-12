package com.vibe.phonecast

import java.nio.ByteBuffer

/**
 * Минимальный упаковщик MPEG-TS для одной видеодорожки (H.264 или HEVC).
 *
 * Готовые TS-пакеты (по 188 байт) складываются в датаграммы по 7 штук (1316 байт —
 * помещается в один Wi-Fi кадр без фрагментации) и отдаются в [sink].
 *
 * Не потокобезопасен: вызывать из одного потока.
 */
class TsMuxer(
    isHevc: Boolean,
    private val sink: (buf: ByteArray, len: Int) -> Unit,
) {
    private val streamType = if (isHevc) 0x24 else 0x1B

    private val out = ByteArray(TS_SIZE * PACKETS_PER_DATAGRAM)
    private var outLen = 0

    private var ccPat = 0
    private var ccPmt = 0
    private var ccVideo = 0

    /** Буфер под PES (заголовок + кадр). Растёт по необходимости и переиспользуется. */
    private var pes = ByteArray(256 * 1024)

    private val pat: ByteArray = buildPat()
    private val pmt: ByteArray = buildPmt()

    /**
     * Записывает один кадр.
     * @param config параметры кодека (VPS/SPS/PPS), добавляются перед ключевым кадром; иначе null
     * @param data кадр в формате Annex-B (position..limit)
     * @param ptsUs время показа в микросекундах
     */
    fun writeFrame(config: ByteArray?, data: ByteBuffer, ptsUs: Long, keyFrame: Boolean) {
        if (keyFrame) {
            // Таблицы перед каждым ключевым кадром: приёмник может подключиться в любой момент.
            writePsi(PID_PAT, pat)
            writePsi(PID_PMT, pmt)
        }

        val cfgLen = if (keyFrame && config != null) config.size else 0
        val esLen = cfgLen + data.remaining()
        val total = PES_HEADER + esLen
        if (pes.size < total) pes = ByteArray(total + total / 2)

        // Сдвиг на 1 с, чтобы метки не начинались с нуля; PCR чуть раньше PTS.
        val pts = (ptsUs * 9 / 100 + 90_000L) and 0x1_FFFF_FFFFL
        val pcr = (pts - 900L) and 0x1_FFFF_FFFFL

        val p = pes
        p[0] = 0; p[1] = 0; p[2] = 1
        p[3] = 0xE0.toByte()          // stream_id: видео
        p[4] = 0; p[5] = 0            // длина 0 = не ограничена (разрешено для видео)
        p[6] = 0x80.toByte()
        p[7] = 0x80.toByte()          // только PTS
        p[8] = 5
        p[9] = (0x21 or ((pts shr 29).toInt() and 0x0E)).toByte()
        p[10] = (pts shr 22).toByte()
        p[11] = (((pts shr 14).toInt() and 0xFE) or 1).toByte()
        p[12] = (pts shr 7).toByte()
        p[13] = (((pts shl 1).toInt() and 0xFE) or 1).toByte()
        if (cfgLen > 0) System.arraycopy(config!!, 0, p, PES_HEADER, cfgLen)
        data.get(p, PES_HEADER + cfgLen, data.remaining())

        var off = 0
        var first = true
        while (off < total) {
            off += writeVideoPacket(p, off, total - off, first, if (first) pcr else -1L, keyFrame)
            first = false
        }
        flush() // кадр уходит сразу, не ждём заполнения датаграммы — так меньше задержка
    }

    fun flush() {
        if (outLen > 0) {
            sink(out, outLen)
            outLen = 0
        }
    }

    /** Пишет один TS-пакет видео, возвращает число использованных байт полезной нагрузки. */
    private fun writeVideoPacket(
        src: ByteArray, off: Int, remaining: Int,
        start: Boolean, pcr: Long, keyFrame: Boolean,
    ): Int {
        val o = out
        var i = outLen
        val hasPcr = pcr >= 0

        var afTotal = if (hasPcr) 8 else 0   // вместе с байтом длины
        var stuffing = 0
        var payload = 184 - afTotal
        if (remaining < payload) {
            val pad = payload - remaining
            if (afTotal == 0) {
                afTotal = pad                 // байт длины + (pad-1) байт тела
                stuffing = if (pad >= 2) pad - 2 else 0
            } else {
                afTotal += pad
                stuffing = pad
            }
            payload = remaining
        }

        o[i++] = 0x47
        o[i++] = ((if (start) 0x40 else 0) or (PID_VIDEO shr 8)).toByte()
        o[i++] = (PID_VIDEO and 0xFF).toByte()
        o[i++] = ((if (afTotal > 0) 0x30 else 0x10) or ccVideo).toByte()
        ccVideo = (ccVideo + 1) and 0x0F

        if (afTotal > 0) {
            o[i++] = (afTotal - 1).toByte()
            if (afTotal > 1) {
                var flags = 0
                if (hasPcr) flags = flags or 0x10
                if (hasPcr && keyFrame) flags = flags or 0x40 // random access
                o[i++] = flags.toByte()
                if (hasPcr) {
                    o[i++] = (pcr shr 25).toByte()
                    o[i++] = (pcr shr 17).toByte()
                    o[i++] = (pcr shr 9).toByte()
                    o[i++] = (pcr shr 1).toByte()
                    o[i++] = ((((pcr and 1L) shl 7).toInt()) or 0x7E).toByte()
                    o[i++] = 0
                }
                repeat(stuffing) { o[i++] = 0xFF.toByte() }
            }
        }

        System.arraycopy(src, off, o, i, payload)
        i += payload
        outLen = i
        if (outLen >= o.size) flush()
        return payload
    }

    private fun writePsi(pid: Int, section: ByteArray) {
        val o = out
        var i = outLen
        val cc = if (pid == PID_PAT) ccPat.also { ccPat = (ccPat + 1) and 0x0F }
        else ccPmt.also { ccPmt = (ccPmt + 1) and 0x0F }

        o[i++] = 0x47
        o[i++] = (0x40 or (pid shr 8)).toByte()
        o[i++] = (pid and 0xFF).toByte()
        o[i++] = (0x10 or cc).toByte()
        o[i++] = 0 // pointer_field
        System.arraycopy(section, 0, o, i, section.size)
        i += section.size
        val end = outLen + TS_SIZE
        while (i < end) o[i++] = 0xFF.toByte()
        outLen = end
        if (outLen >= o.size) flush()
    }

    private fun buildPat(): ByteArray {
        val s = ByteArray(16)
        s[0] = 0x00                                  // table_id
        s[1] = 0xB0.toByte(); s[2] = 13              // section_length
        s[3] = 0x00; s[4] = 0x01                     // transport_stream_id
        s[5] = 0xC1.toByte(); s[6] = 0; s[7] = 0     // version, section numbers
        s[8] = 0x00; s[9] = 0x01                     // program_number = 1
        s[10] = (0xE0 or (PID_PMT shr 8)).toByte()
        s[11] = (PID_PMT and 0xFF).toByte()
        putCrc(s, 12)
        return s
    }

    private fun buildPmt(): ByteArray {
        val s = ByteArray(21)
        s[0] = 0x02                                  // table_id
        s[1] = 0xB0.toByte(); s[2] = 18              // section_length
        s[3] = 0x00; s[4] = 0x01                     // program_number
        s[5] = 0xC1.toByte(); s[6] = 0; s[7] = 0
        s[8] = (0xE0 or (PID_VIDEO shr 8)).toByte()  // PCR PID
        s[9] = (PID_VIDEO and 0xFF).toByte()
        s[10] = 0xF0.toByte(); s[11] = 0             // program_info_length = 0
        s[12] = streamType.toByte()
        s[13] = (0xE0 or (PID_VIDEO shr 8)).toByte()
        s[14] = (PID_VIDEO and 0xFF).toByte()
        s[15] = 0xF0.toByte(); s[16] = 0             // ES_info_length = 0
        putCrc(s, 17)
        return s
    }

    /** CRC-32/MPEG-2 по байтам [0, at), результат пишется в [at, at+4). */
    private fun putCrc(s: ByteArray, at: Int) {
        var crc = -1
        for (n in 0 until at) {
            crc = crc xor (s[n].toInt() shl 24)
            repeat(8) {
                crc = if (crc < 0) (crc shl 1) xor 0x04C11DB7 else crc shl 1
            }
        }
        s[at] = (crc ushr 24).toByte()
        s[at + 1] = (crc ushr 16).toByte()
        s[at + 2] = (crc ushr 8).toByte()
        s[at + 3] = crc.toByte()
    }

    companion object {
        const val TS_SIZE = 188
        const val PACKETS_PER_DATAGRAM = 7
        private const val PES_HEADER = 14
        private const val PID_PAT = 0x0000
        private const val PID_PMT = 0x1000
        private const val PID_VIDEO = 0x0100
    }
}
