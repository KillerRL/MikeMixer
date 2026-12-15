@echo off
setlocal
cd /d "%~dp0.."
for /f "delims=" %%i in ('"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -property installationPath') do set "VS=%%i"
call "%VS%\VC\Auxiliary\Build\vcvars64.bat" || exit /b 1
cl /nologo /EHsc /std:c++17 /Foobj\label.obj /Feobj\label.exe Driver\LabelEndpoints.cpp ole32.lib uuid.lib || exit /b 1
cl /nologo /O2 /EHsc Driver\test.cpp /Foobj\fifo.obj /Feobj\fifo.exe || exit /b 1
obj\fifo.exe || exit /b 1
set "K=%CD%\obj\wdk\c"
set V=10.0.26100.0
set "INCLUDE=%K%\Include\%V%\km;%K%\Include\%V%\km\crt;%K%\Include\wdf\kmdf\1.33;%INCLUDE%"
set "LIB=%K%\Lib\%V%\km\x64;%K%\Lib\wdf\kmdf\x64\1.33;%LIB%"
if not exist obj\km mkdir obj\km
if not exist obj\package mkdir obj\package
cl /nologo /MP /kernel /GS /guard:cf /O2 /Zl /GR- /Gz /W3 /D_AMD64_ /DAMD64 /D_WIN64 /D_NEW_DELETE_OPERATORS_ /D_WIN32_WINNT=0x0A00 /DNTDDI_VERSION=0x0A00000B /DKMDF_VERSION_MAJOR=1 /DKMDF_VERSION_MINOR=33 /Foobj\km\ /c Driver\src\*.cpp || exit /b 1
link /nologo /driver /subsystem:native /entry:FxDriverEntry /nodefaultlib /guard:cf /integritycheck /dynamicbase /nxcompat /out:obj\package\MikeAudio.sys obj\km\*.obj ntoskrnl.lib hal.lib wmilib.lib portcls.lib stdunk.lib libcntpr.lib BufferOverflowFastFailK.lib WdfLdr.lib WdfDriverEntry.lib || exit /b 1
