import ReplayKit

/// Расширение захвата экрана. iOS запускает его отдельным процессом на время трансляции
/// и передаёт сюда кадры всего экрана, включая другие приложения и игры.
///
/// Жёсткое ограничение iOS: около 50 МБ памяти на процесс, иначе трансляция обрывается.
class SampleHandler: RPBroadcastSampleHandler {
    private var encoder: VideoEncoder?

    override func broadcastStarted(withSetupInfo setupInfo: [String: NSObject]?) {
        // Свежие настройки берём у приложения; если оно не запущено — последние сохранённые.
        let cfg: CastConfig
        if let fresh = ConfigLink.fetch() {
            cfg = fresh
            fresh.save()
        } else {
            cfg = CastConfig.load()
        }

        guard let sender = UdpSender(host: cfg.host, port: cfg.port) else {
            finishBroadcastWithError(NSError(
                domain: "PhoneCast", code: 1,
                userInfo: [NSLocalizedFailureReasonErrorKey:
                    "Откройте PhoneCast, укажите IP-адрес компьютера и начните трансляцию из приложения."]
            ))
            return
        }
        encoder = VideoEncoder(cfg: cfg, sender: sender)
    }

    override func processSampleBuffer(_ sampleBuffer: CMSampleBuffer,
                                      with sampleBufferType: RPSampleBufferType) {
        // Звук (.audioApp, .audioMic) пока не передаётся.
        if sampleBufferType == .video {
            encoder?.encode(sampleBuffer)
        }
    }

    override func broadcastFinished() {
        encoder?.stop()
        encoder = nil
    }
}
