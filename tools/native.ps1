$ErrorActionPreference = 'Stop'
$target = 'x86_64-pc-windows-gnu'
$version = "1.101.0-$target"
$hashes = @{
    'rustc' = 'c6014908d7ac053a3255c2dc84b2e5ca610f025e2e2fde61ee355d207847a790'
    'rust-std' = '5ea6ae34ad54afa4a0c1a754777b1158672b4dba4e6f903f50c8e4d4616b306d'
    'rust-mingw' = 'e7c3d3faa0fe5a80b1b8014e9b27ec1a91af83793c10e0320833164939bd989a'
}
$base = (Resolve-Path .build).Path
$root = "$base\rustc-$version\rustc"
foreach ($pkg in 'rustc','rust-std','rust-mingw') {
    $archive = "$base\$pkg.tar.xz"
    if (!(Test-Path $archive)) {
        curl.exe -fsSL --retry 2 "https://static.rust-lang.org/dist/2026-12-24/$pkg-$version.tar.xz" -o $archive
        if ($LASTEXITCODE) {throw "Download failed: $pkg"}
    }
    if ((Get-FileHash -LiteralPath $archive).Hash -ne $hashes[$pkg]) {throw "Bad archive: $pkg"}
    if (!(Test-Path "$base\$pkg-$version")) {
        tar.exe -xf $archive -C $base
        if ($LASTEXITCODE) {throw "Extraction failed: $pkg"}
    }
    if ($pkg -ne 'rustc') {
        $folder = if ($pkg -eq 'rust-std') {"rust-std-$target"} else {$pkg}
        Copy-Item "$base\$pkg-$version\$folder\lib\*" "$root\lib" -Recurse -Force
    }
}
$env:CARGO_MANIFEST_DIR = (Resolve-Path vendor/tinyasr).Path
& "$root\bin\rustc.exe" --edition 2024 --crate-name tinyasr --crate-type cdylib --cfg 'feature=\"std\"' --cfg 'feature=\"c-api\"' -C opt-level=3 -C panic=abort -C codegen-units=1 -C strip=symbols -C link-self-contained=yes --remap-path-prefix "$($PWD.Path)=." vendor/tinyasr/src/lib.rs -o .build/tinyasr.dll
if ($LASTEXITCODE) {throw 'Rust compilation failed'}
