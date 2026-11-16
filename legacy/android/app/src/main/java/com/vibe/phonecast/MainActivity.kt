package com.vibe.phonecast

import android.Manifest
import android.app.Activity
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Color
import android.media.projection.MediaProjectionManager
import android.net.wifi.WifiManager
import android.os.Build
import android.os.Bundle
import android.text.InputType
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.ArrayAdapter
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Spinner
import android.widget.TextView

class MainActivity : Activity() {
    private lateinit var wifiInfo: TextView
    private lateinit var host: EditText
    private lateinit var port: EditText
    private lateinit var bitrate: EditText
    private lateinit var resolution: Spinner
    private lateinit var fps: Spinner
    private lateinit var codec: Spinner
    private lateinit var button: Button
    private lateinit var status: TextView
    private lateinit var hint: TextView

    private val resolutions = listOf(1080 to "1080p", 720 to "720p", 0 to "Родное разрешение экрана")
    private val fpsValues = listOf(60, 30)
    private val codecs = listOf(
        "auto" to "Авто (HEVC, если есть)", "hevc" to "HEVC (H.265)", "avc" to "H.264"
    )

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        buildUi()
        loadConfig()

        if (Build.VERSION.SDK_INT >= 33 &&
            checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) !=
            PackageManager.PERMISSION_GRANTED
        ) {
            requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 0)
        }
    }

    override fun onResume() {
        super.onResume()
        CastService.listener = { text -> status.text = text; refreshButton() }
        status.text = CastService.lastStatus
        refreshButton()
        refreshWifi()
    }

    override fun onPause() {
        CastService.listener = null
        super.onPause()
    }

    private fun onButton() {
        if (CastService.running) {
            startService(Intent(this, CastService::class.java).setAction(CastService.ACTION_STOP))
            return
        }
        val cfg = readConfig() ?: return
        cfg.save(this)
        val mpm = getSystemService(Context.MEDIA_PROJECTION_SERVICE) as MediaProjectionManager
        @Suppress("DEPRECATION")
        startActivityForResult(mpm.createScreenCaptureIntent(), REQ_CAPTURE)
    }

    @Deprecated("Deprecated in Java")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        if (requestCode != REQ_CAPTURE) return
        if (resultCode != RESULT_OK || data == null) {
            status.text = "Доступ к экрану не выдан"
            return
        }
        val cfg = readConfig() ?: return
        val intent = cfg.putInto(Intent(this, CastService::class.java))
            .putExtra(CastService.EXTRA_CODE, resultCode)
            .putExtra(CastService.EXTRA_DATA, data)
        startForegroundService(intent)
    }

    private fun readConfig(): CastConfig? {
        val h = host.text.toString().trim()
        val p = port.text.toString().toIntOrNull()
        val b = bitrate.text.toString().toIntOrNull()
        when {
            h.isEmpty() || h.endsWith(".") -> { status.text = "Укажите IP-адрес компьютера"; return null }
            p == null || p !in 1024..65535 -> { status.text = "Порт: число от 1024 до 65535"; return null }
            b == null || b !in 1..100 -> { status.text = "Битрейт: от 1 до 100 Мбит/с"; return null }
        }
        return CastConfig(
            host = h, port = p!!, bitrateMbps = b!!,
            shortSide = resolutions[resolution.selectedItemPosition].first,
            fps = fpsValues[fps.selectedItemPosition],
            codec = codecs[codec.selectedItemPosition].first,
        )
    }

    private fun loadConfig() {
        val c = CastConfig.load(this)
        host.setText(c.host.ifEmpty { ownIp()?.substringBeforeLast('.')?.plus(".") ?: "" })
        port.setText(c.port.toString())
        bitrate.setText(c.bitrateMbps.toString())
        resolution.setSelection(resolutions.indexOfFirst { it.first == c.shortSide }.coerceAtLeast(0))
        fps.setSelection(fpsValues.indexOf(c.fps).coerceAtLeast(0))
        codec.setSelection(codecs.indexOfFirst { it.first == c.codec }.coerceAtLeast(0))
    }

    private fun refreshButton() {
        val on = CastService.running
        button.text = if (on) "Остановить" else "Начать трансляцию"
        for (v in listOf<View>(host, port, bitrate, resolution, fps, codec)) v.isEnabled = !on
        hint.text = "В OBS: источник «Медиа», снять галочку «Локальный файл»,\n" +
            "Ввод: udp://0.0.0.0:${port.text}\nФормат ввода: mpegts"
    }

    private fun refreshWifi() {
        val wm = applicationContext.getSystemService(Context.WIFI_SERVICE) as WifiManager
        @Suppress("DEPRECATION")
        val info = wm.connectionInfo
        val freq = info?.frequency ?: -1
        if (!wm.isWifiEnabled || freq <= 0) {
            wifiInfo.text = "Wi-Fi не подключён"
            wifiInfo.setTextColor(WARN)
            return
        }
        val band = when {
            freq >= 5925 -> "6 ГГц"
            freq >= 4900 -> "5 ГГц"
            else -> "2,4 ГГц"
        }
        val ip = ownIp() ?: "?"
        if (freq < 4900) {
            wifiInfo.text = "Wi-Fi: $band, ${info.linkSpeed} Мбит/с, IP телефона $ip\n" +
                "⚠ Диапазон 2,4 ГГц: возможны рывки и артефакты. Подключитесь к сети 5 ГГц."
            wifiInfo.setTextColor(WARN)
        } else {
            wifiInfo.text = "Wi-Fi: $band, ${info.linkSpeed} Мбит/с, IP телефона $ip"
            wifiInfo.setTextColor(OK)
        }
    }

    private fun ownIp(): String? {
        val wm = applicationContext.getSystemService(Context.WIFI_SERVICE) as WifiManager
        @Suppress("DEPRECATION")
        val ip = wm.connectionInfo?.ipAddress ?: 0
        if (ip == 0) return null
        return "${ip and 0xFF}.${ip shr 8 and 0xFF}.${ip shr 16 and 0xFF}.${ip shr 24 and 0xFF}"
    }

    // ---------- Интерфейс (собирается кодом, без XML и сторонних библиотек) ----------

    private fun buildUi() {
        val pad = dp(20)
        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(pad, pad, pad, pad)
        }

        root.addView(TextView(this).apply { text = "PhoneCast"; textSize = 26f })
        wifiInfo = TextView(this).apply { textSize = 14f; setPadding(0, dp(8), 0, dp(8)) }
        root.addView(wifiInfo)

        host = field(root, "IP-адрес компьютера", InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_URI)
        port = field(root, "Порт", InputType.TYPE_CLASS_NUMBER)
        bitrate = field(root, "Битрейт, Мбит/с", InputType.TYPE_CLASS_NUMBER)
        resolution = spinner(root, "Разрешение", resolutions.map { it.second })
        fps = spinner(root, "Кадров в секунду", fpsValues.map { it.toString() })
        codec = spinner(root, "Кодек", codecs.map { it.second })

        button = Button(this).apply { setOnClickListener { onButton() } }
        root.addView(button, LinearLayout.LayoutParams(MATCH_PARENT, dp(56)).apply { topMargin = dp(20) })

        status = TextView(this).apply { textSize = 15f; setPadding(0, dp(14), 0, dp(14)) }
        root.addView(status)
        hint = TextView(this).apply { textSize = 13f; alpha = 0.7f; setTextIsSelectable(true) }
        root.addView(hint)

        setContentView(ScrollView(this).apply {
            fitsSystemWindows = true
            addView(root, MATCH_PARENT, WRAP_CONTENT)
        })
    }

    private fun label(root: LinearLayout, text: String) {
        root.addView(TextView(this).apply {
            this.text = text; textSize = 13f; alpha = 0.7f; setPadding(0, dp(12), 0, 0)
        })
    }

    private fun field(root: LinearLayout, title: String, type: Int): EditText {
        label(root, title)
        return EditText(this).apply {
            inputType = type
            setSingleLine()
            root.addView(this, MATCH_PARENT, WRAP_CONTENT)
        }
    }

    private fun spinner(root: LinearLayout, title: String, items: List<String>): Spinner {
        label(root, title)
        return Spinner(this).apply {
            adapter = ArrayAdapter(
                this@MainActivity, android.R.layout.simple_spinner_dropdown_item, items
            )
            root.addView(this, MATCH_PARENT, dp(48))
        }
    }

    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()

    private companion object {
        const val REQ_CAPTURE = 1
        val OK = Color.rgb(0x4C, 0xAF, 0x50)
        val WARN = Color.rgb(0xFF, 0x98, 0x00)
    }
}
