#!/usr/bin/bash
# Собирает переносимую папку PhoneCast для iPhone (AirPlay): программа + UxPlay + GStreamer.
# Запускать в терминале MSYS2 UCRT64 (или: MSYSTEM=UCRT64 C:\msys64\usr\bin\bash.exe -l make-package.sh).
# Результат: ../dist/PhoneCast/ и ../dist/PhoneCast-iOS-<версия>.zip
set -euo pipefail

VERSION="${1:-1.0}"
HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "$HERE/.." && pwd)"
OUT="$ROOT/dist/PhoneCast"
UCRT=/ucrt64
GST="$UCRT/lib/gstreamer-1.0"

# Плагины GStreamer, которые нужны конвейерам UxPlay (видео H.264/HEVC, звук AAC/ALAC, вывод Direct3D и WASAPI).
PLUGINS="app coreelements typefindfunctions playback videoparsersbad audioparsers pbtypes
 d3d11 d3d12 libav videoconvertscale audioconvert audioresample volume level autodetect
 wasapi2 wasapi directsound"

rm -rf "$OUT"
mkdir -p "$OUT/runtime/bin" "$OUT/runtime/lib/gstreamer-1.0" "$OUT/runtime/libexec/gstreamer-1.0" "$OUT/licenses"

cp "$UCRT/bin/uxplay.exe" "$OUT/runtime/bin/"
cp "$UCRT/libexec/gstreamer-1.0/gst-plugin-scanner.exe" "$OUT/runtime/libexec/gstreamer-1.0/"
for p in $PLUGINS; do
  f="$GST/libgst$p.dll"
  if [ -f "$f" ]; then cp "$f" "$OUT/runtime/lib/gstreamer-1.0/"; else echo "нет плагина: $p" >&2; fi
done

# Все DLL из MSYS2, от которых зависят программа, сканер и плагины (системные DLL Windows не берём).
deps() { ldd "$@" 2>/dev/null | awk '{print $3}' | grep -i '^/ucrt64/' | sort -u || true; }
deps "$OUT/runtime/bin/uxplay.exe" "$OUT/runtime/libexec/gstreamer-1.0/gst-plugin-scanner.exe" \
     "$OUT"/runtime/lib/gstreamer-1.0/*.dll | while read -r dll; do
  cp -n "$dll" "$OUT/runtime/bin/"
done
# Сканер плагинов лежит в другой папке и ищет DLL рядом с собой.
cp "$OUT"/runtime/bin/*.dll "$OUT/runtime/libexec/gstreamer-1.0/" 2>/dev/null || true
# Экономим место: сканеру нужны только библиотеки ядра, но точный список зависит от версии,
# поэтому кладём жёсткие ссылки вместо копий, если файловая система это позволяет.
rm -f "$OUT"/runtime/libexec/gstreamer-1.0/*.dll
SCANNER_DEPS=$(deps "$OUT/runtime/libexec/gstreamer-1.0/gst-plugin-scanner.exe")
for dll in $SCANNER_DEPS; do cp -n "$dll" "$OUT/runtime/libexec/gstreamer-1.0/"; done

cp "$HERE/uxplayrc" "$OUT/"
cp "$HERE/README-package.txt" "$OUT/Инструкция.txt"
cp "$ROOT/third_party/uxplay/LICENSE" "$OUT/licenses/UxPlay-GPL-3.0.txt"
cp "$HERE/uxplay-phonecast.patch" "$OUT/licenses/uxplay-phonecast.patch"
cp "$HERE/LICENSES-package.txt" "$OUT/licenses/ЛИЦЕНЗИИ.txt"

echo "папка: $OUT"
du -sh "$OUT" | cut -f1
ls "$OUT/runtime/bin" | wc -l
