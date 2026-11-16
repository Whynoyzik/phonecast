#!/usr/bin/bash
# Собирает переносимый архив PhoneCast: программа + UxPlay + GStreamer (+ scrcpy для Android).
# Запуск:  MSYSTEM=UCRT64 C:/msys64/usr/bin/bash.exe -lc "cd ./PhoneCast && bash packaging/make-package.sh <версия> [full|ios]"
#   full (по умолчанию) — iPhone и Android;  ios — только iPhone, без раздела Android и без scrcpy.
# Результат: dist/PhoneCast/ и dist/PhoneCast-<версия>[-iOS].zip в корне проекта
set -euo pipefail

VERSION="${1:-0.0.0}"
VARIANT="${2:-full}"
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

# ---------- iPhone: UxPlay и GStreamer ----------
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
for dll in $(deps "$OUT/runtime/libexec/gstreamer-1.0/gst-plugin-scanner.exe"); do
  cp -n "$dll" "$OUT/runtime/libexec/gstreamer-1.0/"
done

cp "$ROOT/uxplay/uxplayrc" "$OUT/"
cp "$HERE/user-guide.txt" "$OUT/Инструкция.txt"
cp "$ROOT/third_party/uxplay/LICENSE" "$OUT/licenses/UxPlay-GPL-3.0.txt"
cp "$ROOT/uxplay/phonecast.patch" "$OUT/licenses/uxplay-phonecast.patch"
cp "$HERE/licenses.txt" "$OUT/licenses/ЛИЦЕНЗИИ.txt"
# Тексты лицензий библиотек из MSYS2, которые едут в runtime/bin (если пакет их поставил).
copy_license() { [ -f "$1" ] && cp "$1" "$OUT/licenses/$2" || echo "нет текста лицензии: $1" >&2; }
copy_license "$UCRT/share/licenses/glib2/COPYING"        "LGPL-2.1.txt"
copy_license "$UCRT/share/licenses/openssl/LICENSE"      "OpenSSL-Apache-2.0.txt"
copy_license "$UCRT/share/licenses/whisper.cpp/LICENSE"  "whisper.cpp-MIT.txt"

# ---------- Android: scrcpy ----------
DEFS=""
SUFFIX=""
# Тестовая сборка (версия с «-test») получает замер задержки; в рабочей его кода нет вовсе.
case "$VERSION" in *-test*) DEFS="TEST_BUILD;" ;; esac
if [ "$VARIANT" = "ios" ]; then
  DEFS="${DEFS}IOS_ONLY;"
  SUFFIX="-iOS"
else
  SCRCPY="$(ls -d "$ROOT"/third_party/scrcpy/scrcpy-win64-v* | sort -V | tail -1)"
  mkdir -p "$OUT/runtime/scrcpy"
  cp "$SCRCPY"/* "$OUT/runtime/scrcpy/"
  rm -f "$OUT/runtime/scrcpy/open_a_terminal_here.bat" "$OUT/runtime/scrcpy/scrcpy-noconsole.vbs" "$OUT/runtime/scrcpy/scrcpy-console.bat"
  basename "$SCRCPY" | sed 's/.*-v//' > "$OUT/runtime/scrcpy/version.txt"
  cp "$SCRCPY/LICENSE.txt" "$OUT/licenses/scrcpy-Apache-2.0.txt"
  copy_license "$UCRT/share/licenses/SDL3/LICENSE.txt" "SDL-zlib.txt"
  echo "scrcpy: $(cat "$OUT/runtime/scrcpy/version.txt")"
fi

# ---------- сама программа ----------
DEFINE=""
[ -n "$DEFS" ] && DEFINE="/define:${DEFS%;}"
FW='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
WIN_OUT="$(cygpath -w "$OUT")"
WIN_SRC="$(cygpath -w "$ROOT/app")"
MSYS2_ARG_CONV_EXCL='*' "$(cygpath -u "$FW")/csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ /platform:x64 $DEFINE \
  "/out:$WIN_OUT\\PhoneCast.exe" \
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll \
  /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll \
  "$WIN_SRC\\*.cs"

# ---------- архив ----------
ZIP="$ROOT/dist/PhoneCast-$VERSION$SUFFIX.zip"
rm -f "$ZIP"
powershell.exe -NoProfile -Command "Add-Type -AssemblyName System.IO.Compression.FileSystem; [IO.Compression.ZipFile]::CreateFromDirectory('$WIN_OUT', '$(cygpath -w "$ZIP")', [IO.Compression.CompressionLevel]::Optimal, \$true)"

echo "папка:  $OUT ($(du -sh "$OUT" | cut -f1))"
echo "архив:  $ZIP ($(du -h "$ZIP" | cut -f1))"
sha256sum "$ZIP" | cut -d' ' -f1
