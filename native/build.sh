#!/usr/bin/env bash
# Builds the native audio shim (miniaudio). Usage: native/build.sh [rid]
#   linux-x64    gcc                         → out/linux-x64/libcurtaaudio.so
#   linux-arm64  aarch64-linux-gnu-gcc       → out/linux-arm64/libcurtaaudio.so   (cross)
#   win-x64      x86_64-w64-mingw32-gcc      → out/win-x64/curtaaudio.dll         (cross; apt: gcc-mingw-w64-x86-64)
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
rid="${1:-linux-x64}"
out="$here/out/$rid"
mkdir -p "$out"
src="$here/curtaaudio/curtaaudio.c"
case "$rid" in
  win-x64)
    cc="${CC:-x86_64-w64-mingw32-gcc}"
    # miniaudio loads WASAPI/DirectSound at run time: no import libraries needed. Static libgcc:
    # no MinGW runtime DLLs to ship.
    "$cc" -O2 -shared -static-libgcc -o "$out/curtaaudio.dll" "$src"
    echo "built $out/curtaaudio.dll" ;;
  linux-arm64)
    cc="${CC:-aarch64-linux-gnu-gcc}"
    "$cc" -O2 -shared -fPIC -fvisibility=hidden -o "$out/libcurtaaudio.so" "$src" -lpthread -lm -ldl
    echo "built $out/libcurtaaudio.so" ;;
  *)
    cc="${CC:-gcc}"
    "$cc" -O2 -shared -fPIC -fvisibility=hidden -o "$out/libcurtaaudio.so" "$src" -lpthread -lm -ldl
    echo "built $out/libcurtaaudio.so" ;;
esac
