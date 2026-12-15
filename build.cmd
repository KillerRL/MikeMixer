@echo off
setlocal
cd /d "%~dp0"
if not exist obj mkdir obj
if /i "%~1"=="setup" (
  set "PSModulePath=%SystemRoot%\System32\WindowsPowerShell\v1.0\Modules"
  powershell.exe -NoProfile -NonInteractive -File "%~dp0PrepareUsbip.ps1" || exit /b 1
)
if not defined CARGO_HOME set "CARGO_HOME=%USERPROFILE%\.cargo"
set "RUSTFLAGS=%RUSTFLAGS% --remap-path-prefix=%CARGO_HOME%=cargo"
cargo build --release --locked --manifest-path UsbBridge\Cargo.toml || exit /b 1
for /f "delims=" %%i in ('"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -property installationPath') do set "VS=%%i"
call "%VS%\VC\Auxiliary\Build\vcvars64.bat" || exit /b 1
if not exist obj mkdir obj
cl /nologo /O2 /MT /EHsc /std:c++17 /LD Loop.cpp /Foobj\Loop.obj /Feobj\MikeLoop.dll /link mmdevapi.lib ole32.lib avrt.lib runtimeobject.lib || exit /b 1
if /i "%~1"=="setup" goto setup
dotnet publish -c Release -o dist --source https://api.nuget.org/v3/index.json || exit /b 1
copy /y obj\MikeLoop.dll dist\MikeLoop.dll
copy /y UsbBridge\target\release\MikeUsb.exe dist\MikeUsb.exe || exit /b 1
copy /y UsbBridge\USBIP-Audio-LICENSE.txt dist\USBIP-Audio-LICENSE.txt
copy /y README.md dist\LEIA-ME.md
copy /y NAudio-LICENSE.txt dist\NAudio-LICENSE.txt
copy /y Driver\README.md dist\MikeAudio.md
exit /b %errorlevel%

:setup
set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if not exist "%ISCC%" set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not exist "%ISCC%" exit /b 1
for /f "delims=" %%v in ('dotnet msbuild MikeMixer.csproj -getProperty:Version') do set "VERSION=%%v"
if not defined VERSION exit /b 1
set "STAGE=obj\setup-%VERSION%-%RANDOM%"
mkdir "%STAGE%" || exit /b 1
dotnet publish MikeMixer.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -o "%STAGE%" --source https://api.nuget.org/v3/index.json || exit /b 1
rem Read the shipped documents directly and keep accents in the Windows wizard.
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; $brand=Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $env:STAGE 'MARCA.md'); $mit=Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $env:STAGE 'LICENSE'); $lines=@(($brand -replace '(?m)^#+ ','' -replace [char]96,'').Trim(),'',('-' * 60),'',$mit.Trim()); Set-Content -LiteralPath (Join-Path $env:STAGE 'Licenca-e-marca.txt') -Value $lines -Encoding UTF8" || exit /b 1
"%ISCC%" /Qp "/DStage=%STAGE%" "/DAppVersion=%VERSION%" MikeMixer.iss || exit /b 1
