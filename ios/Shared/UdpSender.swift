import Foundation
import Darwin

/// Отправка датаграмм на ПК через обычный BSD-сокет.
/// Сокет неблокирующий: если сеть не успевает, пакет отбрасывается, а не копится в памяти —
/// это важно из-за лимита 50 МБ на расширение захвата.
final class UdpSender {
    private var fd: Int32 = -1
    private var addr = sockaddr_in()
    private(set) var bytesSent = 0
    private(set) var dropped = 0

    /// Возвращает nil, если адрес не является IPv4-адресом.
    init?(host: String, port: Int) {
        guard (1...65535).contains(port) else { return nil }
        var a = sockaddr_in()
        a.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
        a.sin_family = sa_family_t(AF_INET)
        a.sin_port = UInt16(port).bigEndian
        guard inet_pton(AF_INET, host, &a.sin_addr) == 1 else { return nil }

        let s = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP)
        guard s >= 0 else { return nil }
        var size: Int32 = 1 << 20
        setsockopt(s, SOL_SOCKET, SO_SNDBUF, &size, socklen_t(MemoryLayout<Int32>.size))
        // DSCP CS5: Wi-Fi (WMM) ставит такие пакеты в приоритетную очередь «видео».
        var tos: Int32 = 0xA0
        setsockopt(s, IPPROTO_IP, IP_TOS, &tos, socklen_t(MemoryLayout<Int32>.size))
        _ = fcntl(s, F_SETFL, fcntl(s, F_GETFL, 0) | O_NONBLOCK)

        fd = s
        addr = a
    }

    func send(_ data: UnsafeRawPointer, _ len: Int) {
        let n = withUnsafePointer(to: &addr) { p in
            p.withMemoryRebound(to: sockaddr.self, capacity: 1) { sa in
                sendto(fd, data, len, 0, sa, socklen_t(MemoryLayout<sockaddr_in>.size))
            }
        }
        if n < 0 { dropped += 1 } else { bytesSent += n }
    }

    /// Пустой TS-пакет. Нужен приложению, чтобы iOS показала запрос доступа к локальной сети.
    func sendNullPacket() {
        var pkt = [UInt8](repeating: 0xFF, count: 188)
        pkt[0] = 0x47; pkt[1] = 0x1F; pkt[2] = 0xFF; pkt[3] = 0x10
        pkt.withUnsafeBytes { send($0.baseAddress!, $0.count) }
    }

    deinit {
        if fd >= 0 { close(fd) }
    }
}
