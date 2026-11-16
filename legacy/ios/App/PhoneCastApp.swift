import SwiftUI
import ReplayKit
import Network

@main
struct PhoneCastApp: App {
    var body: some Scene {
        WindowGroup { ContentView() }
    }
}

/// Отдаёт настройки расширению захвата через сокет на самом телефоне (см. ConfigLink).
final class ConfigServer {
    static let shared = ConfigServer()
    private var listener: NWListener?
    var config = CastConfig.load()

    func start() {
        guard listener == nil, let port = NWEndpoint.Port(rawValue: CastConfig.localPort) else { return }
        let params = NWParameters.tcp
        params.requiredInterfaceType = .loopback
        params.allowLocalEndpointReuse = true
        guard let l = try? NWListener(using: params, on: port) else { return }

        l.newConnectionHandler = { [weak self] connection in
            connection.start(queue: .main)
            let data = (try? JSONEncoder().encode(self?.config ?? CastConfig())) ?? Data()
            connection.send(content: data, contentContext: .finalMessage, isComplete: true,
                            completion: .contentProcessed { _ in connection.cancel() })
        }
        l.stateUpdateHandler = { [weak self] state in
            switch state {
            case .failed, .cancelled: self?.listener = nil
            default: break
            }
        }
        l.start(queue: .main)
        listener = l
    }
}

struct ContentView: View {
    @State private var cfg = CastConfig.load()
    @State private var checkResult = ""
    @Environment(\.scenePhase) private var phase

    var body: some View {
        NavigationStack {
            Form {
                Section("Компьютер") {
                    TextField("IP-адрес, например 192.168.1.50", text: $cfg.host)
                        .keyboardType(.numbersAndPunctuation)
                        .autocorrectionDisabled()
                        .textInputAutocapitalization(.never)
                    HStack {
                        Text("Порт")
                        TextField("9000", value: $cfg.port, format: .number.grouping(.never))
                            .keyboardType(.numberPad)
                            .multilineTextAlignment(.trailing)
                    }
                    Button("Проверить доступ к сети") { check() }
                    if !checkResult.isEmpty {
                        Text(checkResult).font(.footnote).foregroundStyle(.secondary)
                    }
                }

                Section("Качество") {
                    Stepper("Битрейт: \(cfg.bitrateMbps) Мбит/с",
                            value: $cfg.bitrateMbps, in: 2...60, step: 2)
                    Picker("Разрешение", selection: $cfg.shortSide) {
                        Text("1080p").tag(1080)
                        Text("720p").tag(720)
                        Text("Родное").tag(0)
                    }
                    Picker("Кодек", selection: $cfg.codec) {
                        Text("HEVC (H.265)").tag("hevc")
                        Text("H.264").tag("avc")
                    }
                }

                Section {
                    HStack {
                        Text("Начать или остановить трансляцию")
                        Spacer()
                        BroadcastPicker().frame(width: 52, height: 52)
                    }
                } footer: {
                    Text("Нажмите круглую кнопку, выберите PhoneCast и «Начать трансляцию». " +
                         "Остановить можно так же или через красный индикатор вверху экрана.")
                }

                Section("Настройка OBS") {
                    Text("Источник «Медиа» → снять «Локальный файл»\n" +
                         "Ввод: udp://0.0.0.0:\(String(cfg.port))\n" +
                         "Формат ввода: mpegts")
                        .font(.footnote)
                        .textSelection(.enabled)
                }
            }
            .navigationTitle("PhoneCast")
        }
        .onChange(of: cfg) { newValue in
            newValue.save()
            ConfigServer.shared.config = newValue
        }
        .onChange(of: phase) { newPhase in
            if newPhase == .active { ConfigServer.shared.start() }
        }
        .onAppear { ConfigServer.shared.start() }
    }

    /// Отправляет один пустой пакет на ПК. При первом вызове iOS спросит
    /// разрешение на доступ к локальной сети — без него трансляция не дойдёт.
    private func check() {
        guard let sender = UdpSender(host: cfg.host.trimmingCharacters(in: .whitespaces),
                                     port: cfg.port) else {
            checkResult = "Неверный IP-адрес или порт."
            return
        }
        sender.sendNullPacket()
        checkResult = "Пакет отправлен. Если iOS спросила про доступ к локальной сети — разрешите."
    }
}

/// Системная кнопка запуска трансляции экрана.
struct BroadcastPicker: UIViewRepresentable {
    func makeUIView(context: Context) -> RPSystemBroadcastPickerView {
        let view = RPSystemBroadcastPickerView(frame: CGRect(x: 0, y: 0, width: 52, height: 52))
        // Идентификатор расширения вычисляем: при установке через Sideloadly он меняется.
        view.preferredExtension = (Bundle.main.bundleIdentifier ?? "com.vibe.phonecast") + ".broadcast"
        view.showsMicrophoneButton = false
        return view
    }

    func updateUIView(_ uiView: RPSystemBroadcastPickerView, context: Context) {}
}
