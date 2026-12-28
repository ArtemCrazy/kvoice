#requires -Version 7.2
param([switch]$Initialize, [string]$Notes,
      [string]$KeyFile = "$env:LOCALAPPDATA\KVoicePublisher\signing.dpapi",
      [string]$Directory = 'release')
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath "$PSScriptRoot/.."
$scope = [Security.Cryptography.DataProtectionScope]::CurrentUser
$rsa = [Security.Cryptography.RSA]::Create(3072)
$sha = [Security.Cryptography.HashAlgorithmName]::SHA256
$padding = [Security.Cryptography.RSASignaturePadding]::Pkcs1
$public = 'update.cer'
try {
    if ($Initialize) {
        if ((Test-Path $KeyFile) -or (Test-Path $public)) { throw 'Refusing to replace signing credentials' }
        $request = [Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=KVoice Releases', $rsa, $sha, $padding)
        $now = [DateTimeOffset]::UtcNow
        $cert = $request.CreateSelfSigned($now.AddDays(-1), $now.AddYears(30))
        $blob = [Security.Cryptography.ProtectedData]::Protect($rsa.ExportPkcs8PrivateKey(),$null,$scope)
        [IO.Directory]::CreateDirectory((Split-Path -Parent $KeyFile)) | Out-Null
        [IO.File]::WriteAllBytes($KeyFile,$blob)
        [IO.File]::WriteAllBytes("$PWD/$public",$cert.RawData)
        Write-Output 'Created public update.cer and local DPAPI-protected signing key.'
        return
    }
    if (!$Notes -or $Notes.Length -gt 500) { throw 'Supply -Notes (1-500 characters)' }
    $folder = (Resolve-Path $Directory).Path
    $win = "$folder/KorovaiDictation.exe"
    $mac = "$folder/KorovaiDictation-macOS-universal.zip"
    $version = [Reflection.AssemblyName]::GetAssemblyName($win).Version.ToString(3)
    $archive = [IO.Compression.ZipFile]::OpenRead($mac)
    try {
        $reader = [IO.StreamReader]::new($archive.GetEntry('KorovaiDictation.app/Contents/Info.plist').Open())
        $plist = [xml]$reader.ReadToEnd()
        $reader.Dispose()
        if ($plist.SelectSingleNode("//key[.='CFBundleShortVersionString']/following-sibling::*[1]").InnerText -ne $version) { throw 'Version mismatch' }
    } finally { $archive.Dispose() }
    $manifest = [ordered]@{version=$version; windows=(Get-FileHash $win).Hash; macos=(Get-FileHash $mac).Hash; notes=$Notes}
    $body = [Text.Encoding]::UTF8.GetBytes(($manifest | ConvertTo-Json -Compress))
    $read = 0
    $rsa.ImportPkcs8PrivateKey([Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($KeyFile),$null,$scope),[ref]$read)
    $sig = $rsa.SignData($body,$sha,$padding)
    $cert = [Security.Cryptography.X509Certificates.X509Certificate2]::new("$PWD/$public")
    $pub = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($cert)
    if (!$pub.VerifyData($body,$sig,$sha,$padding)) { throw 'Signing key mismatch' }
    [IO.File]::WriteAllBytes("$folder/kvoice.update",[byte[]]($sig + $body))
    Write-Output "Signed v$version. Upload both packages and kvoice.update together."
} finally { $rsa.Dispose() }
