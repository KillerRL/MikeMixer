$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot)
New-Item obj -ItemType Directory -Force | Out-Null
$version='10.0.26100.6584'
$kit='obj/wdk/c'
if (!(Test-Path "$kit/Include/10.0.26100.0/km/portcls.h")) {
    $url="https://api.nuget.org/v3-flatcontainer/microsoft.windows.wdk.x64/$version/microsoft.windows.wdk.x64.$version.nupkg"
    Invoke-WebRequest $url -OutFile obj/wdk.zip
    if ((Get-FileHash obj/wdk.zip).Hash -ne 'C393D03DFB640B5C92F546B32F6770EF68CD3AAF691956E7D66D8E2C28A1B55E') {throw 'WDK hash mismatch'}
    New-Item obj/wdk -ItemType Directory -Force | Out-Null
    tar.exe -xf obj/wdk.zip -C obj/wdk
    if ($LASTEXITCODE) {throw 'WDK extraction failed'}
}
& Driver/compile.cmd
if ($LASTEXITCODE) {throw 'Driver build failed'}
Copy-Item Driver/MikeAudio.inf obj/package/
& "$kit/tools/10.0.26100.0/x64/infverif.exe" /w obj/package/MikeAudio.inf
if ($LASTEXITCODE) {throw 'INF verification failed'}
& "$kit/bin/10.0.26100.0/x86/Inf2Cat.exe" /driver:obj\package /os:10_GE_X64
if ($LASTEXITCODE) {throw 'Catalog generation failed'}
Write-Host 'Unsigned development package in obj/package'
