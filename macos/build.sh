#!/bin/bash
# Native Universal 2 build. Run from a source checkout on a Mac.
set -euo pipefail
cd "$(dirname "$0")/.."
export MACOSX_DEPLOYMENT_TARGET=12.0
export CARGO_MANIFEST_DIR="$PWD/vendor/tinyasr"
mkdir -p .build release
stage="$(mktemp -d "$PWD/.build/macos.XXXXXXXX")"
app="$stage/KorovaiDictation.app"
res="$app/Contents/Resources"
bin="$app/Contents/MacOS"
mkdir -p "$res" "$bin"
cp macos/Info.plist "$app/Contents/"
cp models/layout.txt models/layout-short.txt models/layout.lex.gz licenses/FrequencyWords.txt "$res/"
cp macos/AppIcon.icns update.cer sounds/{start,stop}.wav LICENSE licenses/{Rust-MIT,Silero-VAD}.txt "$res/"
shasum -a 256 -c models/SHA256SUMS
gzip -dc models/en-ru-uk.tzf.gz > "$res/asr.tzf"
gzip -dc models/silero_vad.onnx.gz > "$res/vad.onnx"
for arch in arm64 x86_64; do
    cpu=$arch
    if [ "$arch" = "arm64" ]; then cpu=aarch64; fi
    target="$cpu-apple-darwin"
    rustc --target "$target" --crate-type staticlib --crate-name tinyasr --edition=2024 \
        --cfg 'feature="std"' --cfg 'feature="c-api"' -C opt-level=3 -C panic=abort \
        -C codegen-units=1 --remap-path-prefix "$PWD=." vendor/tinyasr/src/lib.rs -o "$stage/$arch.a"
    xcrun clang -Os -fobjc-arc -fblocks -arch "$arch" -mmacosx-version-min=12.0 \
        -Ivendor/tinyasr/include macos/main.m "$stage/$arch.a" -Wl,-dead_strip \
        -framework Cocoa -framework Carbon -framework Security -framework AudioToolbox -framework CoreAudio \
        -framework AVFoundation -framework ApplicationServices -framework CoreGraphics -lz \
        -o "$stage/$arch"
done
exe="$bin/KorovaiDictation"
xcrun lipo -create "$stage/arm64" "$stage/x86_64" -output "$exe"
xcrun lipo "$exe" -verify_arch arm64 x86_64
codesign --force --sign - "$app"
codesign --verify --deep --strict --verbose=2 "$app"
"$exe" --check-model
ditto -c -k --keepParent "$app" release/KorovaiDictation-macOS-universal.zip
echo "Built $app"
