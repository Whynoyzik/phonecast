import Foundation

/// Настройки трансляции. Общие для приложения и расширения захвата.
struct CastConfig: Codable, Equatable {
    var host = ""
    var port = 9000
    var bitrateMbps = 20
    /// Короткая сторона кадра: 720, 1080 или 0 = родное разрешение экрана.
    var shortSide = 1080
    /// "hevc" или "avc".
    var codec = "hevc"

    /// Порт на самом телефоне (127.0.0.1), по которому расширение забирает настройки у приложения.
    static let localPort: UInt16 = 47811
    private static let key = "config"

    static func load() -> CastConfig {
        guard let data = UserDefaults.standard.data(forKey: key),
              let cfg = try? JSONDecoder().decode(CastConfig.self, from: data)
        else { return CastConfig() }
        return cfg
    }

    func save() {
        if let data = try? JSONEncoder().encode(self) {
            UserDefaults.standard.set(data, forKey: CastConfig.key)
        }
    }
}
