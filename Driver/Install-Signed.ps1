param([Parameter(Mandatory)][string]$Package)
$ErrorActionPreference='Stop'
$path=(Resolve-Path -LiteralPath $Package).Path
$catalog=Join-Path $path 'MikeAudio.cat'
$signTool="\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\signtool.exe"
$signTool=Join-Path $env:SystemDrive $signTool
$devcon=Join-Path $PSScriptRoot '..\obj\wdk\c\tools\10.0.26100.0\x64\devcon.exe'
if ((Get-AuthenticodeSignature $catalog).Status -ne 'Valid') {throw 'Catalog unsigned or untrusted. No changes made.'}
foreach($name in 'MikeAudio.inf','MikeAudio.sys'){
    & $signTool verify /kp /c $catalog (Join-Path $path $name)
    if ($LASTEXITCODE) {throw 'Kernel signature check failed'}
}
if (!([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrator')) {throw 'Administrator privileges required'}
if (Get-PnpDevice -Class MEDIA | Where-Object {$_.HardwareID -contains 'ROOT\MikeMixerAudio'}) {throw 'Already registered. Do not create duplicate root nodes.'}
& $devcon install (Join-Path $path 'MikeAudio.inf') 'Root\MikeMixerAudio'
if($LASTEXITCODE -eq 1) {Write-Warning 'Restart required. No automatic restart.'}
elseif ($LASTEXITCODE) {throw 'Device installation failed'}
