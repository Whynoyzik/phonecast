import Foundation
import Darwin

/// Расширение захвата и приложение — разные процессы без общей памяти и общих файлов.
/// Настройки расширение забирает у приложения через сокет на самом телефоне (127.0.0.1).
/// Так не нужны «группы приложений», которые усложняют установку с бесплатным Apple ID.
enum ConfigLink {
    /// Вызывается из расширения. Возвращает nil, если приложение сейчас не запущено.
    static func fetch() -> CastConfig? {
        let fd = socket(AF_INET, SOCK_STREAM, 0)
        guard fd >= 0 else { return nil }
        defer { close(fd) }

        var tv = timeval(tv_sec: 0, tv_usec: 300_000)
        setsockopt(fd, SOL_SOCKET, SO_RCVTIMEO, &tv, socklen_t(MemoryLayout<timeval>.size))
        setsockopt(fd, SOL_SOCKET, SO_SNDTIMEO, &tv, socklen_t(MemoryLayout<timeval>.size))

        var a = sockaddr_in()
        a.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
        a.sin_family = sa_family_t(AF_INET)
        a.sin_port = CastConfig.localPort.bigEndian
        a.sin_addr.s_addr = inet_addr("127.0.0.1")

        let rc = withUnsafePointer(to: &a) { p in
            p.withMemoryRebound(to: sockaddr.self, capacity: 1) { sa in
                connect(fd, sa, socklen_t(MemoryLayout<sockaddr_in>.size))
            }
        }
        guard rc == 0 else { return nil }

        var buf = [UInt8](repeating: 0, count: 2048)
        var total = 0
        while total < buf.count {
            let n = buf.withUnsafeMutableBytes { raw in
                recv(fd, raw.baseAddress! + total, raw.count - total, 0)
            }
            if n <= 0 { break }
            total += n
        }
        guard total > 0 else { return nil }
        return try? JSONDecoder().decode(CastConfig.self, from: Data(buf[0..<total]))
    }
}
