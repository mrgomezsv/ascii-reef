# Builds the Windows screen saver and its installer: build\windows\AsciiReef-Setup.exe
#
#   powershell -ExecutionPolicy Bypass -File windows\build.ps1
#
# Needs only what Windows 10 and 11 have: the C# compiler of .NET Framework 4. Two files are downloaded once and
# checked against their hashes: Microsoft's WebView2 libraries, and the engine as the project's site serves it.
# If web/ has been built here (web\build\site\reef.wasm), that engine is used instead.
#
# To sign the screen saver and the installer, one of:
#   -Thumbprint <SHA-1>   a code signing certificate in the user's store, one on a USB token too
#   -SignWith <file.ps1>  a script that signs the file whose path it is given, for a signing service
param(
    [string]$Thumbprint,
    [string]$SignWith,
    [string]$TimestampServer = 'http://timestamp.digicert.com'
)
$ErrorActionPreference = 'Stop'
if ($Thumbprint -and $SignWith) { throw 'give -Thumbprint or -SignWith, not both' }
$certificate = $null
if ($Thumbprint) {
    $wanted = $Thumbprint -replace '[^0-9A-Fa-f]', ''
    $certificate = Get-ChildItem Cert:\CurrentUser\My, Cert:\LocalMachine\My -CodeSigningCert |
        Where-Object { $_.Thumbprint -eq $wanted -and $_.HasPrivateKey } | Select-Object -First 1
    if (-not $certificate) { throw "no code signing certificate with its private key has the thumbprint $wanted" }
    if ($certificate.NotAfter -lt (Get-Date)) { throw "the certificate ended on $($certificate.NotAfter)" }
}
if ($SignWith) { $SignWith = (Resolve-Path $SignWith).ProviderPath }
$ProgressPreference = 'SilentlyContinue'
$here = $PSScriptRoot
$root = Split-Path $here
$deps = Join-Path $root 'build\windows-deps'
$out = Join-Path $root 'build\windows'
$files = Join-Path $out 'files'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'

function Get-Checked($url, $file, $hash) {
    if (-not (Test-Path $file)) {
        Write-Host "downloading $url"
        Invoke-WebRequest -UseBasicParsing $url -OutFile $file
    }
    if ((Get-FileHash $file -Algorithm SHA256).Hash -ne $hash) { throw "$file is not the file expected: delete it and look at what $url serves now" }
}

function Invoke-Csc {
    & $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /warn:4 @args
    if ($LASTEXITCODE -ne 0) { throw 'the compiler failed' }
}

# Signs a file, if signing was asked for, and stops unless Windows then trusts it.
function Set-Signed($file) {
    if ($certificate) {
        Set-AuthenticodeSignature $file -Certificate $certificate -HashAlgorithm SHA256 -IncludeChain NotRoot -TimestampServer $TimestampServer | Out-Null
    } elseif ($SignWith) {
        & $SignWith $file | Out-Host
    } else { return }
    $signature = Get-AuthenticodeSignature $file
    if ($signature.Status -ne 'Valid') { throw "$file is not signed as Windows wants it: $($signature.Status), $($signature.StatusMessage)" }
    if ($signature.SignerCertificate.PublicKey.Oid.Value -ne '1.2.840.113549.1.1.1') { throw "$file is signed with a key that is not RSA: Smart App Control does not take it" }
    if (-not $signature.TimeStamperCertificate) { throw "$file has no timestamp: the signature would end with the certificate" }
    Write-Host "signed $(Split-Path $file -Leaf): $($signature.SignerCertificate.Subject)"
}

New-Item -ItemType Directory -Force $deps | Out-Null
$version = '1.0.4443.33'
Get-Checked "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$version/microsoft.web.webview2.$version.nupkg" `
    "$deps\webview2.zip" 'A570CB0767DB31C525040C4F889AA32CEDBD71FF92D5FC2E0E98B85F9530D44B'
$engine = Join-Path $root 'web\build\site\reef.wasm'
if (-not (Test-Path $engine)) {
    $engine = "$deps\reef.wasm"
    Get-Checked 'https://ascii-reef.github.io/reef.wasm' $engine '9040EE06E3AB16B5BB4605E7278DF31522098C07934CE4C54CBC5BED94FF5BC5'
}
if (-not (Test-Path "$deps\webview2\LICENSE.txt")) { Expand-Archive "$deps\webview2.zip" "$deps\webview2" -Force }
$lib = "$deps\webview2\lib\net462"

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force "$files\page\fonts" | Out-Null
Copy-Item "$here\page\*" "$files\page"
Copy-Item "$root\web\site\reef.js", $engine, "$root\macos\Resources\ambient.m4a" "$files\page"
Copy-Item "$root\web\site\fonts\jetbrains-mono.woff2" "$files\page\fonts"
Copy-Item "$lib\Microsoft.Web.WebView2.Core.dll", "$lib\Microsoft.Web.WebView2.WinForms.dll", "$deps\webview2\runtimes\win-x64\native\WebView2Loader.dll" $files
Copy-Item "$root\LICENSE" "$files\LICENSE.txt"
Copy-Item "$here\LICENSE-JetBrainsMono.txt" $files
Copy-Item "$deps\webview2\LICENSE.txt" "$files\LICENSE-WebView2.txt"

$icon = "$root\web\site\favicon.ico"
Invoke-Csc "/out:$files\AsciiReef.scr" "/win32manifest:$here\saver.manifest" "/win32icon:$icon" `
    "/resource:$root\macos\Resources\thumbnail@2x.png,still.png" `
    "/reference:$lib\Microsoft.Web.WebView2.Core.dll" "/reference:$lib\Microsoft.Web.WebView2.WinForms.dll" "$here\Saver.cs"
# before it is packed: the installed screen saver has to carry its own signature
Set-Signed "$files\AsciiReef.scr"

Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($files, "$out\files.zip")
Invoke-Csc "/out:$out\AsciiReef-Setup.exe" "/win32manifest:$here\setup.manifest" "/win32icon:$icon" `
    "/resource:$out\files.zip,files.zip" /reference:System.IO.Compression.dll "$here\Setup.cs"
Set-Signed "$out\AsciiReef-Setup.exe"
Remove-Item "$out\files.zip"
if (-not $certificate -and -not $SignWith) { Write-Host 'not signed: Windows may block it on other computers (see windows\README.md)' }
Get-Item "$out\AsciiReef-Setup.exe" | Select-Object Name, Length
