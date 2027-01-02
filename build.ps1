param([switch]$Test,[switch]$RebuildNative,[switch]$StageOnly)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
foreach($dir in '.build','release') { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
$hashes = @{
    'en-ru-uk.tzf.gz' = '5215D4E6C90B9C119F1267862D83833BA5B6EA9C28C5DF4EBEFE4265E26F2F53'
    'silero_vad.onnx.gz' = '4F4FD094F7D05A852D037C5C190C91FD2C0B87047F4F788DA63AD7322E7FBC13'
}
foreach ($file in $hashes.Keys) {
    if ((Get-FileHash "models\$file").Hash -ne $hashes[$file]) {throw "Invalid model: $file"}
}
if ($RebuildNative -or !(Test-Path .build\tinyasr.dll)) { & .\tools\native.ps1 }
& .\tools\icon.ps1
$fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$refs = @('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll',
    'System.Net.Http.dll','System.Security.dll','System.Web.Extensions.dll','System.Xaml.dll','System.Xml.dll',
    'WPF\PresentationCore.dll','WPF\PresentationFramework.dll','WPF\WindowsBase.dll',
    'WPF\UIAutomationClient.dll','WPF\UIAutomationTypes.dll')
$flags = @('/nologo','/codepage:65001','/platform:x64','/optimize+','/debug-','/win32manifest:src\app.manifest',
    '/win32icon:.build\app.ico','/resource:.build\record.ico,record.ico','/resource:src\Window.xaml,settings.xaml',
    '/resource:models\en-ru-uk.tzf.gz,asr.gz','/resource:models\silero_vad.onnx.gz,vad.gz',
    '/resource:.build\tinyasr.dll,engine','/resource:LICENSE,LICENSE','/resource:licenses\Silero-VAD.txt,Silero-VAD.txt')
foreach($r in $refs) { $flags += "/reference:$fx\$r" }
$flags += '/resource:licenses\Rust-MIT.txt,Rust-MIT.txt'
$flags += '/resource:update.cer,update.cer'
$flags += '/resource:models\layout.txt,layout.txt'
$flags += '/resource:models\layout-short.txt,layout-short.txt'
$flags += '/resource:models\layout.lex.gz,layout.lex.gz','/resource:licenses\FrequencyWords.txt,FrequencyWords.txt'
$flags += '/resource:sounds\start.wav,start.wav','/resource:sounds\stop.wav,stop.wav'
$flags += 'src\*.cs'
$exe = '.build\KorovaiDictation.exe'
& "$fx\csc.exe" /target:winexe "/out:$exe" @flags
if ($LASTEXITCODE) {throw "C# compilation failed"}
if ($Test) {
    $flags += "/reference:$fx\WPF\System.Speech.dll"
    & "$fx\csc.exe" /target:exe /main:Korovai.Tests /out:.build\Tests.exe @flags tests\Tests.cs
    if ($LASTEXITCODE) {throw 'Test compilation failed'}
    & .\.build\Tests.exe
    if ($LASTEXITCODE) {throw 'Tests failed'}
}
if ($StageOnly) { Get-Item $exe | Format-Table Name,Length; return }
Copy-Item -LiteralPath $exe -Destination 'release\KorovaiDictation.exe' -Force
Get-Item 'release\KorovaiDictation.exe' | Format-Table Name,Length
