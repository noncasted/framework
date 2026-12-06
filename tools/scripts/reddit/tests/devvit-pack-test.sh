#!/usr/bin/env bash
# The pack of devvit-pack.sh on a tiny fake build (tests/fixture/Web.loader.js and gzip files made here): the names, the
# blob replace of the loader, the unpacked data and framework, the wasm kept gzip, StreamingAssets; and its refusals: a
# loader without the blob, two builds in one folder, wrong arguments. Exit code: 0 passed, 1 a check failed.
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PACK="$HERE/../devvit-pack.sh"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
failed=0
checks=0

check() {
    checks=$((checks + 1))
    if eval "$2"; then echo "PASS  $1"; else echo "FAIL  $1"; failed=1; fi
}

build() {
    rm -rf "$WORK/build" "$WORK/app"
    mkdir -p "$WORK/build/Build" "$WORK/build/StreamingAssets/Content" "$WORK/app"
    echo '{"name":"test-app"}' > "$WORK/app/devvit.json"
    cp "$HERE/fixture/Web.loader.js" "$WORK/build/Build/Web.loader.js"
    printf 'data bytes' | gzip -c > "$WORK/build/Build/Web.data.unityweb"
    printf 'wasm bytes' | gzip -c > "$WORK/build/Build/Web.wasm.unityweb"
    printf 'framework code' | gzip -c > "$WORK/build/Build/Web.framework.js.unityweb"
    printf 'bundle' > "$WORK/build/StreamingAssets/Content/Game.bundle"
}

build
"$PACK" "$WORK/build" "$WORK/app" > "$WORK/out.log"
OUT="$WORK/app/public"
check "the files get the names of the loader of the kit" \
    '[[ "$(cd "$OUT/Build" && ls | tr "\n" " ")" == "Game.data.txt Game.framework.js Game.loader.js Game.wasm.unityweb " ]]'
check "the loader loads framework.js by its path" \
    'grep -q "s.src=\"Build/Game.framework.js\"" "$OUT/Build/Game.loader.js" && ! grep -q createObjectURL "$OUT/Build/Game.loader.js"'
check "the data and the framework are unpacked" \
    '[[ "$(cat "$OUT/Build/Game.data.txt")" == "data bytes" && "$(cat "$OUT/Build/Game.framework.js")" == "framework code" ]]'
check "the wasm stays gzip" '[[ "$(gzip -dc "$OUT/Build/Game.wasm.unityweb")" == "wasm bytes" ]]'
check "StreamingAssets are copied" '[[ "$(cat "$OUT/StreamingAssets/Content/Game.bundle")" == "bundle" ]]'

build
mkdir -p "$WORK/app/public/Build" && touch "$WORK/app/public/Build/Old.loader.js"
"$PACK" "$WORK/build" "$WORK/app" > /dev/null
check "a pack replaces the files of the pack before" '[[ ! -e "$WORK/app/public/Build/Old.loader.js" ]]'

build
echo 'function load(e){}' > "$WORK/build/Build/Web.loader.js"
code=0; "$PACK" "$WORK/build" "$WORK/app" > /dev/null 2> "$WORK/err.log" || code=$?
check "a loader without the blob URL fails" '(( code == 1 )) && grep -q "expected exactly one" "$WORK/err.log"'

build
cat "$HERE/fixture/Web.loader.js" "$HERE/fixture/Web.loader.js" > "$WORK/build/Build/Web.loader.js"
code=0; "$PACK" "$WORK/build" "$WORK/app" > /dev/null 2> "$WORK/err.log" || code=$?
check "a loader with two blob URLs fails" '(( code == 1 )) && grep -q "found 2" "$WORK/err.log"'

build
cp "$WORK/build/Build/Web.data.unityweb" "$WORK/build/Build/Other.data.unityweb"
code=0; "$PACK" "$WORK/build" "$WORK/app" > /dev/null 2> "$WORK/err.log" || code=$?
check "two builds in one folder fail" '(( code == 1 )) && grep -q "expected one \*.data.unityweb" "$WORK/err.log"'

code=0; "$PACK" "$WORK/build" 2> /dev/null || code=$?
check "wrong arguments print the usage, exit 2" '(( code == 2 ))'

echo "$checks checks, $([[ $failed == 0 ]] && echo "all passed" || echo "some failed")"
exit "$failed"
