# Builds dist\Dopomoha.exe for .NET Framework 4.8 (part of Windows 11).
# Needs only the .NET SDK (for its C# compiler). No NuGet packages, no network.
# Use -Test to also build and run the automated tests.
# Use -Sign to sign dist\Dopomoha.exe with your certificate (see tools\New-SigningCertificate.ps1).
param([switch]$Test, [switch]$Sign)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Get-ChildItem (Join-Path $env:ProgramFiles 'dotnet\sdk\*\Roslyn\bincore\csc.dll') |
    Sort-Object { [version]($_.FullName -replace '.*\\sdk\\([0-9.]+)[^\\]*\\.*', '$1') } -Descending |
    Select-Object -First 1
if (-not $csc) { throw 'The .NET SDK is not installed (csc.dll not found).' }

$obj = Join-Path $root 'obj'
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $obj, $dist | Out-Null
$refs = 'mscorlib', 'System', 'System.Core', 'System.Drawing', 'System.Windows.Forms', 'System.Numerics' |
    ForEach-Object { "-r:$fw\$_.dll" }
$common = @('-nologo', '-noconfig', '-nostdlib', '-langversion:latest', '-optimize+', '-deterministic', '-codepage:65001', '-warnaserror+') + $refs

function Invoke-Csc([string[]]$arguments) {
    & dotnet $csc.FullName @arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Compiler failed with exit code $LASTEXITCODE" }
}

Write-Host 'Building icon...'
Invoke-Csc ($common + @('-target:exe', "-out:$obj\MakeIcon.exe", "$root\tools\MakeIcon.cs"))
& "$obj\MakeIcon.exe" "$obj\app.ico"
if ($LASTEXITCODE -ne 0) { throw 'Icon tool failed' }

Write-Host 'Building Dopomoha.exe...'
$sources = Get-ChildItem "$root\src\*.cs" | ForEach-Object { $_.FullName }
Invoke-Csc ($common + @('-target:winexe', '-unsafe+', '-platform:anycpu', "-win32manifest:$root\src\app.manifest",
    "-win32icon:$obj\app.ico", "-out:$dist\Dopomoha.exe") + $sources)
$size = (Get-Item "$dist\Dopomoha.exe").Length
Write-Host ("Done: {0} ({1:N0} KB)" -f "$dist\Dopomoha.exe", ($size / 1KB))

if ($Test) {
    Write-Host 'Building tests...'
    Copy-Item "$dist\Dopomoha.exe" "$obj\Dopomoha.exe" -Force
    Invoke-Csc ($common + @('-target:exe', '-platform:anycpu', "-r:$obj\Dopomoha.exe", "-out:$obj\Tests.exe", "$root\tests\Tests.cs"))
    & "$obj\Tests.exe"
    if ($LASTEXITCODE -ne 0) { throw "Tests failed ($LASTEXITCODE)" }
}

if ($Sign) {
    # The certificate comes from tools\New-SigningCertificate.ps1. The private key
    # stays in Cert:\CurrentUser\My. Only the public cert\Dopomoha-signing.cer is in
    # the repository, and it tells this script which certificate to use.
    $cerPath = Join-Path $root 'cert\Dopomoha-signing.cer'
    if (-not (Test-Path $cerPath)) { throw 'cert\Dopomoha-signing.cer not found. Run tools\New-SigningCertificate.ps1 first.' }
    $public = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($cerPath)
    $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Thumbprint -eq $public.Thumbprint -and $_.HasPrivateKey } |
        Select-Object -First 1
    if (-not $cert) { throw "The private key for $($public.Subject) ($($public.Thumbprint)) is not in Cert:\CurrentUser\My. Import your .pfx backup." }

    Write-Host "Signing with $($cert.Subject)..."
    $exe = "$dist\Dopomoha.exe"
    # The timestamp keeps the signature valid after the certificate expires. Only the
    # file hash goes to the timestamp server.
    $result = Set-AuthenticodeSignature -FilePath $exe -Certificate $cert -HashAlgorithm SHA256 -TimestampServer 'http://timestamp.digicert.com'
    if (-not $result.TimeStamperCertificate) {
        Write-Warning 'The timestamp server did not answer. The file is signed without a timestamp, so the signature stops being valid when the certificate expires.'
        $result = Set-AuthenticodeSignature -FilePath $exe -Certificate $cert -HashAlgorithm SHA256
    }
    $check = Get-AuthenticodeSignature $exe
    if (-not $check.SignerCertificate -or $check.SignerCertificate.Thumbprint -ne $cert.Thumbprint -or
        $check.Status -in 'HashMismatch', 'NotSigned', 'NotSupportedFileFormat', 'Incompatible') {
        throw "Signing failed: $($check.Status) $($check.StatusMessage)"
    }
    # A self-signed certificate gives UnknownError on a PC that does not trust it yet.
    Write-Host "Signed. Status on this PC: $($check.Status)."
}
