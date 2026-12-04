#!/usr/bin/env bash
# Puts a Unity WebGL build into the Devvit app of a game:
#   tools/framework/tools/scripts/reddit/devvit-pack.sh <WebGL build dir> <devvit app dir>
# The build is GZip with the decompression fallback (the CDN of Reddit sends no Content-Encoding for .unityweb). <app>/public/Build
# gets fixed names (Game.*, read by the page loader of the kit, Devvit~/src/client/loader.ts); framework.js goes
# uncompressed, as Reddit's Unity template asks. The CDN of Devvit picks the Content-Type by the magic bytes, then by the
# extension, and gzips text types on the fly: the data goes unpacked as Game.data.txt (text/plain, Content-Encoding: gzip,
# no pako in the loader), the wasm stays gzip (the CDN never compresses application/wasm) and the page unpacks it while
# compiling. <app>/public/StreamingAssets gets the StreamingAssets of the build as they are.
# Exit code: 0 packed, 1 the build is not of the expected shape, 2 wrong arguments.
set -euo pipefail

if (( $# != 2 )); then
    sed -n '2,/^set -euo/p' "${BASH_SOURCE[0]}" | sed '$d' | sed 's/^# \{0,1\}//' >&2
    exit 2
fi

BUILD="$1"
APP="$2"
[[ -d "$BUILD/Build" ]] || { echo "devvit-pack: no $BUILD/Build" >&2; exit 2; }
[[ -f "$APP/devvit.json" ]] || { echo "devvit-pack: no $APP/devvit.json" >&2; exit 2; }
TARGET="$APP/public/Build"
STREAMING="$APP/public/StreamingAssets"

one() {
    local matches=("$BUILD"/Build/*"$1")
    if [[ ${#matches[@]} -ne 1 || ! -f "${matches[0]}" ]]; then
        echo "devvit-pack: expected one *$1 in $BUILD/Build, found ${#matches[@]}" >&2
        exit 1
    fi
    echo "${matches[0]}"
}

LOADER="$(one .loader.js)"
DATA="$(one .data.unityweb)"
WASM="$(one .wasm.unityweb)"
FRAMEWORK="$(one .framework.js.unityweb)"

rm -rf "$TARGET"
mkdir -p "$TARGET"
# The loader of the decompression fallback runs framework.js from a blob: URL, and the CSP of the Devvit webview
# (script-src 'self' webview.devvit.net 'wasm-unsafe-eval') blocks it: the script is loaded by its own path instead, as
# in Reddit's Unity template (framework.js is uncompressed, the CDN sends it with Content-Encoding: gzip).
python3 -I - "$LOADER" "$TARGET/Game.loader.js" <<'PY'
import sys
source, target = sys.argv[1], sys.argv[2]
text = open(source, encoding="utf-8").read()
blob = 'URL.createObjectURL(new Blob([e],{type:"application/javascript"}))'
if text.count(blob) != 1:
    sys.exit(f"devvit-pack: {source}: expected exactly one {blob}, found {text.count(blob)}: the loader changed, update devvit-pack.sh")
open(target, "w", encoding="utf-8").write(text.replace(blob, '"Build/Game.framework.js"'))
PY
gzip -dc "$DATA" > "$TARGET/Game.data.txt"
cp "$WASM" "$TARGET/Game.wasm.unityweb"
gzip -dc "$FRAMEWORK" > "$TARGET/Game.framework.js"

rm -rf "$STREAMING"
if [[ -d "$BUILD/StreamingAssets" ]]; then
    cp -r "$BUILD/StreamingAssets" "$STREAMING"
fi

echo "$TARGET:"
find "$TARGET" -type f -printf "  %-24f %9s\n" | sort
if [[ -d "$STREAMING" ]]; then
    echo "$STREAMING:"
    (cd "$STREAMING" && find . -type f -printf "  %-48P %9s\n" | sort)
fi
