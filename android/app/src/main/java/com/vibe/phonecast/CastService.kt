package com.vibe.phonecast

import android.app.Activity
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.media.projection.MediaProjection
import android.media.projection.MediaProjectionManager
import android.net.wifi.WifiManager
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.os.PowerManager
import android.util.DisplayMetrics
import android.util.Log
import android.hardware.display.DisplayManager
import android.view.Display

/**
 * Сервис переднего плана: держит трансляцию, пока приложение свёрнуто.
 * Пока он работает, Android не усыпляет процесс и Wi-Fi.
 */
class CastService : Service() {
    private val main = Handler(Looper.getMainLooper())
    private var projection: MediaProjection? = null
    private var encoder: ScreenEncoder? = null
    private var wifiLock: WifiManager.WifiLock? = null
    private var wakeLock: PowerManager.WakeLock? = null

    private var lastFrames = 0L
    private var lastBytes = 0L

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent == null || intent.action == ACTION_STOP) {
            stopSelf()
            return START_NOT_STICKY
        }
        if (encoder != null) return START_NOT_STICKY

        // На Android 14+ сервис обязан стать «передним» ДО получения MediaProjection.
        val notification = buildNotification()
        if (Build.VERSION.SDK_INT >= 29) {
            startForeground(
                NOTIF_ID, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION
            )
        } else {
            startForeground(NOTIF_ID, notification)
        }

        try {
            startCast(intent)
        } catch (e: Exception) {
            Log.e(TAG, "Не удалось начать трансляцию", e)
            fail(e.message ?: e.toString())
        }
        return START_NOT_STICKY
    }

    private fun startCast(intent: Intent) {
        val cfg = CastConfig.from(intent)
        val code = intent.getIntExtra(EXTRA_CODE, Activity.RESULT_CANCELED)
        @Suppress("DEPRECATION")
        val data: Intent = intent.getParcelableExtra(EXTRA_DATA)
            ?: throw IllegalStateException("Нет разрешения на захват экрана")

        val mpm = getSystemService(Context.MEDIA_PROJECTION_SERVICE) as MediaProjectionManager
        val proj = mpm.getMediaProjection(code, data)
            ?: throw IllegalStateException("Система не выдала доступ к экрану")
        projection = proj
        // Обязательно до createVirtualDisplay (требование Android 14).
        proj.registerCallback(object : MediaProjection.Callback() {
            override fun onStop() {
                // Пользователь остановил захват через системную шторку.
                main.post { stopSelf() }
            }
        }, main)

        acquireLocks()

        val dm = DisplayMetrics()
        @Suppress("DEPRECATION")
        (getSystemService(Context.DISPLAY_SERVICE) as DisplayManager)
            .getDisplay(Display.DEFAULT_DISPLAY).getRealMetrics(dm)

        val enc = ScreenEncoder(proj, cfg, dm.widthPixels, dm.heightPixels, dm.densityDpi) { msg ->
            main.post { fail(msg) }
        }
        enc.start()
        encoder = enc

        running = true
        post("Трансляция: ${enc.width}×${enc.height}, ${enc.codecLabel}, ${cfg.bitrateMbps} Мбит/с")
        main.postDelayed(statsTick, 1000)
    }

    private val statsTick = object : Runnable {
        override fun run() {
            val enc = encoder ?: return
            val f = enc.framesEncoded
            val b = enc.bytesSent
            val fps = f - lastFrames
            val mbps = (b - lastBytes) * 8 / 1_000_000.0
            lastFrames = f
            lastBytes = b
            val err = enc.sendErrors
            post(
                "${enc.width}×${enc.height} ${enc.codecLabel} · $fps к/с · " +
                    "%.1f Мбит/с".format(mbps) +
                    if (err > 0) " · ошибок отправки: $err" else ""
            )
            main.postDelayed(this, 1000)
        }
    }

    private fun acquireLocks() {
        val wm = applicationContext.getSystemService(Context.WIFI_SERVICE) as WifiManager
        @Suppress("DEPRECATION")
        val mode = if (Build.VERSION.SDK_INT >= 29) WifiManager.WIFI_MODE_FULL_LOW_LATENCY
        else WifiManager.WIFI_MODE_FULL_HIGH_PERF
        wifiLock = wm.createWifiLock(mode, "PhoneCast:wifi").apply {
            setReferenceCounted(false)
            acquire()
        }
        val pm = getSystemService(Context.POWER_SERVICE) as PowerManager
        wakeLock = pm.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "PhoneCast:cpu").apply {
            setReferenceCounted(false)
            acquire()
        }
    }

    private fun fail(msg: String) {
        running = false // чтобы onDestroy не затёр текст ошибки статусом «Остановлено»
        post("Ошибка: $msg")
        stopSelf()
    }

    override fun onDestroy() {
        main.removeCallbacks(statsTick)
        encoder?.release()
        encoder = null
        runCatching { projection?.stop() }
        projection = null
        runCatching { wifiLock?.release() }
        runCatching { wakeLock?.release() }
        if (running) {
            running = false
            post("Остановлено")
        } else {
            listener?.invoke(lastStatus)
        }
        super.onDestroy()
    }

    private fun post(status: String) {
        lastStatus = status
        listener?.invoke(status)
    }

    private fun buildNotification(): Notification {
        val nm = getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager
        nm.createNotificationChannel(
            NotificationChannel(CHANNEL, "Трансляция экрана", NotificationManager.IMPORTANCE_LOW)
        )
        val open = PendingIntent.getActivity(
            this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE
        )
        val stop = PendingIntent.getService(
            this, 1, Intent(this, CastService::class.java).setAction(ACTION_STOP),
            PendingIntent.FLAG_IMMUTABLE
        )
        return Notification.Builder(this, CHANNEL)
            .setSmallIcon(R.drawable.ic_cast)
            .setContentTitle("PhoneCast")
            .setContentText("Экран передаётся на компьютер")
            .setContentIntent(open)
            .setOngoing(true)
            .addAction(Notification.Action.Builder(null, "Остановить", stop).build())
            .build()
    }

    companion object {
        private const val TAG = "PhoneCast"
        private const val CHANNEL = "cast"
        private const val NOTIF_ID = 1
        const val ACTION_STOP = "com.vibe.phonecast.STOP"
        const val EXTRA_CODE = "code"
        const val EXTRA_DATA = "data"

        @Volatile var running = false
            private set
        @Volatile var lastStatus = ""
            private set

        /** Вызывается в главном потоке при каждом изменении статуса. */
        var listener: ((String) -> Unit)? = null
    }
}
