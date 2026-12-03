#!/usr/bin/env bash
# Compatibility entry point for MSYS2. Prefer make-package.ps1 in PowerShell.
set -euo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
VERSION="${1:-}"
VARIANT="${2:-full}"
ARGS=(-Variant "$VARIANT")
if [[ "$VERSION" == *-test ]]; then
  VERSION="${VERSION%-test}"
  ARGS+=(-Test)
fi
if [[ -n "$VERSION" ]]; then ARGS+=(-RequestedVersion "$VERSION"); fi
exec pwsh.exe -NoProfile -File "$(cygpath -aw "$HERE/make-package.ps1")" "${ARGS[@]}"
