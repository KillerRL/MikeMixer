$ErrorActionPreference = 'Stop'
$installer = Join-Path $PSScriptRoot 'obj\USBip.exe'
$sha = '38cad6d4432b52d5bb9409d9ad03b72fdffc4ada4cd3a48fbeca1a2752a8518a'
if (!(Test-Path -LiteralPath $installer)) {
    Invoke-WebRequest -UseBasicParsing -Uri 'https://github.com/vadimgrn/usbip-win2/releases/download/v.0.9.8.1/USBip-0.9.8.1-x64.exe' -OutFile $installer
}
if ((Get-FileHash -LiteralPath $installer).Hash -ne $sha -or
    (Get-AuthenticodeSignature -LiteralPath $installer).Status -ne 'Valid') {
    throw 'USBIP-Win2: invalid SHA-256 or Authenticode signature.'
}
