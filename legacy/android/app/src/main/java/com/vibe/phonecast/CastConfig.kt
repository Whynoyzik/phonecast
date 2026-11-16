package com.vibe.phonecast

import android.content.Context
import android.content.Intent

/** Настройки трансляции. Хранятся в SharedPreferences и передаются в сервис через Intent. */
data class CastConfig(
    val host: String,
    val port: Int,
    val bitrateMbps: Int,
    /** Короткая сторона кадра в пикселях: 720, 1080 или 0 = родное разрешение экрана. */
    val shortSide: Int,
    val fps: Int,
    /** "auto", "hevc" или "avc". */
    val codec: String,
) {
    fun save(ctx: Context) {
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit()
            .putString("host", host)
            .putInt("port", port)
            .putInt("bitrate", bitrateMbps)
            .putInt("shortSide", shortSide)
            .putInt("fps", fps)
            .putString("codec", codec)
            .apply()
    }

    fun putInto(intent: Intent): Intent = intent
        .putExtra("host", host)
        .putExtra("port", port)
        .putExtra("bitrate", bitrateMbps)
        .putExtra("shortSide", shortSide)
        .putExtra("fps", fps)
        .putExtra("codec", codec)

    companion object {
        private const val PREFS = "cast"

        fun load(ctx: Context): CastConfig {
            val p = ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            return CastConfig(
                host = p.getString("host", "") ?: "",
                port = p.getInt("port", 9000),
                bitrateMbps = p.getInt("bitrate", 20),
                shortSide = p.getInt("shortSide", 1080),
                fps = p.getInt("fps", 60),
                codec = p.getString("codec", "auto") ?: "auto",
            )
        }

        fun from(intent: Intent) = CastConfig(
            host = intent.getStringExtra("host") ?: "",
            port = intent.getIntExtra("port", 9000),
            bitrateMbps = intent.getIntExtra("bitrate", 20),
            shortSide = intent.getIntExtra("shortSide", 1080),
            fps = intent.getIntExtra("fps", 60),
            codec = intent.getStringExtra("codec") ?: "auto",
        )
    }
}
