package com.vibe.phonecast

import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress

/**
 * Отправка датаграмм на ПК. UDP не держит соединения, поэтому «разрыва» не бывает:
 * если Wi-Fi пропал на секунду, отправка просто продолжится, когда сеть вернётся.
 *
 * Все методы вызываются из потока энкодера (не из главного).
 */
class UdpSender(private val host: String, private val port: Int) {
    private var socket: DatagramSocket? = null
    private var packet: DatagramPacket? = null

    @Volatile var bytesSent = 0L
        private set
    @Volatile var errors = 0L
        private set

    fun send(buf: ByteArray, len: Int) {
        try {
            val s = socket ?: open()
            val p = packet!!
            p.setData(buf, 0, len)
            s.send(p)
            bytesSent += len
        } catch (e: Exception) {
            // Сеть временно недоступна: пропускаем пакет, сокет пересоздадим при следующей попытке.
            errors++
            close()
        }
    }

    private fun open(): DatagramSocket {
        val addr = InetAddress.getByName(host)
        val s = DatagramSocket()
        s.sendBufferSize = 1 shl 20
        // DSCP CS5: роутер и Wi-Fi (WMM) ставят такие пакеты в очередь «видео» с приоритетом.
        runCatching { s.trafficClass = 0xA0 }
        packet = DatagramPacket(ByteArray(0), 0, addr, port)
        socket = s
        return s
    }

    fun close() {
        runCatching { socket?.close() }
        socket = null
        packet = null
    }
}
