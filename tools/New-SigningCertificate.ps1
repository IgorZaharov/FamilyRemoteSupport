# Creates a self-signed code-signing certificate in your Windows user store
# (Cert:\CurrentUser\My) and exports its public part to cert\Dopomoha-signing.cer.
# build.ps1 -Sign finds the certificate through that .cer file.
#
# The private key stays in your user store. It never goes into the repository.
# The certificate can sign code only. It is not a certificate authority, so a PC
# that trusts it cannot get other certificates or websites signed with it.
param(
    [string]$Name = 'Igor Zakharov',
    [int]$Years = 5,
    [switch]$Force
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$cerPath = Join-Path $root 'cert\Dopomoha-signing.cer'

if ((Test-Path $cerPath) -and -not $Force) {
    $existing = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($cerPath)
    $mine = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Thumbprint -eq $existing.Thumbprint -and $_.HasPrivateKey }
    if ($mine) {
        Write-Host "The certificate already exists: $($existing.Subject), thumbprint $($existing.Thumbprint), valid until $($existing.NotAfter.ToString('yyyy-MM-dd'))."
        Write-Host 'Use -Force to make a new one.'
        return
    }
    throw "cert\Dopomoha-signing.cer exists, but its private key is not in your store (Cert:\CurrentUser\My). Import your .pfx backup, or use -Force to make a new certificate."
}

$cert = New-SelfSignedCertificate `
    -Type CodeSigningCert `
    -Subject "CN=$Name" `
    -FriendlyName "Dopomoha code signing ($Name)" `
    -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 `
    -KeyExportPolicy Exportable `
    -KeyUsage DigitalSignature `
    -TextExtension @('2.5.29.19={critical}{text}ca=false') `
    -NotAfter (Get-Date).AddYears($Years) `
    -CertStoreLocation Cert:\CurrentUser\My

New-Item -ItemType Directory -Force (Split-Path $cerPath) | Out-Null
Export-Certificate -Cert $cert -FilePath $cerPath -Type CERT | Out-Null

Write-Host "Created: $($cert.Subject)"
Write-Host "Thumbprint: $($cert.Thumbprint)"
Write-Host "Valid until: $($cert.NotAfter.ToString('yyyy-MM-dd'))"
Write-Host "Public certificate: $cerPath"
Write-Host ''
Write-Host 'Back up the private key to a file that you keep outside the repository:'
Write-Host "  Export-PfxCertificate -Cert Cert:\CurrentUser\My\$($cert.Thumbprint) -FilePath <path>\Dopomoha-signing.pfx -Password (Read-Host -AsSecureString 'Password')"
