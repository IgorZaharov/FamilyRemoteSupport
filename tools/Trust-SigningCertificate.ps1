# Makes a PC trust the Dopomoha signature. Run it once on each PC (for example your
# parents' PC) in PowerShell as administrator, with Dopomoha-signing.cer next to it
# or with -CertPath.
#
# It adds the public certificate to two stores of the local computer:
# - Trusted Root Certification Authorities, so that Windows accepts the signature;
# - Trusted Publishers, so that UAC shows your name instead of "Unknown publisher".
# The certificate can sign code only and is not a certificate authority.
#
# To undo, remove the certificate with this thumbprint from both stores in certlm.msc.
param([string]$CertPath = (Join-Path $PSScriptRoot 'Dopomoha-signing.cer'))
$ErrorActionPreference = 'Stop'
if (-not (Test-Path $CertPath)) { $CertPath = Join-Path (Split-Path $PSScriptRoot -Parent) 'cert\Dopomoha-signing.cer' }
if (-not (Test-Path $CertPath)) { throw "Certificate file not found: $CertPath" }

$identity = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $identity.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script in PowerShell as administrator.'
}

$cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($CertPath)
$codeSigning = $cert.Extensions | Where-Object { $_ -is [System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension] } |
    ForEach-Object { $_.EnhancedKeyUsages } | Where-Object { $_.Value -eq '1.3.6.1.5.5.7.3.3' }
if (-not $codeSigning) { throw 'This certificate is not a code-signing certificate.' }

Write-Host "Certificate: $($cert.Subject)"
Write-Host "Thumbprint:  $($cert.Thumbprint)"
Write-Host "Valid until: $($cert.NotAfter.ToString('yyyy-MM-dd'))"
Import-Certificate -FilePath $CertPath -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
Import-Certificate -FilePath $CertPath -CertStoreLocation Cert:\LocalMachine\TrustedPublisher | Out-Null
Write-Host 'Done. This PC now trusts programs signed with this certificate.'
