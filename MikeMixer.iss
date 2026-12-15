[Setup]
AppId=MikeMixer.Experimental
AppName=MikeMixer Experimental
AppVersion={#AppVersion}
VersionInfoVersion=0.1.0.3
SetupIconFile=MikeMixer.ico
DefaultDirName={localappdata}\Programs\MikeMixer Experimental
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
WizardStyle=modern
InfoBeforeFile={#Stage}\Licenca-e-marca.txt
OutputDir=release
OutputBaseFilename=MikeMixer-{#AppVersion}-win-x64-Setup
Compression=lzma2/fast
SolidCompression=yes
UninstallDisplayIcon={app}\MikeMixer.exe
CloseApplications=no
RestartApplications=no

[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Messages]
ptbr.WizardInfoBefore=Licença MIT e uso da marca
ptbr.InfoBeforeLabel=Confira a licença do código e os termos de uso do nome e do logotipo do MikeMixer. Uma cópia ficará na pasta de instalação.

[Types]
Name: "full"; Description: "Mesa com cabos virtuais e USBIP-Win2 x64"
Name: "compact"; Description: "Somente a mesa, sem cabos USB"
Name: "custom"; Description: "Personalizada"; Flags: iscustom

[Components]
Name: "desk"; Description: "MikeMixer e .NET Desktop 8"; Types: full compact custom; Flags: fixed
Name: "usb"; Description: "Cabos USB e driver (pode pedir administrador e reinício)"; Types: full

[InstallDelete]
Type: files; Name: "{app}\MikeUsb.exe"; Check: not WizardIsComponentSelected('usb') and FileExists(ExpandConstant('{app}\MikeMixer.exe'))

[Files]
Source: "obj\USBip.exe"; Flags: dontcopy
Source: "USBIP-Win2-LICENSE.txt"; DestDir: "{app}"; Components: usb
Source: "{#Stage}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: recursesubdirs ignoreversion
Source: "obj\MikeLoop.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "UsbBridge\target\release\MikeUsb.exe"; DestDir: "{app}"; Components: usb; Flags: ignoreversion
Source: "UsbBridge\USBIP-Audio-LICENSE.txt"; DestDir: "{app}"
Source: "NAudio-LICENSE.txt"; DestDir: "{app}"
Source: "README.md"; DestDir: "{app}"; DestName: "LEIA-ME.md"
Source: "Driver\README.md"; DestDir: "{app}"; DestName: "MikeAudio.md"

[Icons]
Name: "{userprograms}\MikeMixer Experimental"; Filename: "{app}\MikeMixer.exe"

[Code]
const
  UsbKey = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{199505b0-b93d-4521-a8c7-897818e0205a}_is1';
var
  DriverAdded: Boolean;

function UsbInstalled: Boolean;
var
  Dir: String;
begin
  Result := RegQueryStringValue(HKLM64, UsbKey, 'InstallLocation', Dir) and
    (Dir <> '') and FileExists(AddBackslash(Dir) + 'usbip.exe') and
    FileExists(AddBackslash(Dir) + 'libusbip.dll');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Exe: String;
  Code: Integer;
begin
  Result := '';
  if not WizardIsComponentSelected('usb') then exit;
  if UsbInstalled then begin
    Log('USBIP-Win2 already installed');
    exit;
  end;
  Result := 'Verifique a instalação existente do USBIP-Win2 ou escolha Somente a mesa.';
  if RegKeyExists(HKLM64, UsbKey) then exit;
  Result := 'O driver requer Windows x64 versão 1903 ou posterior. Escolha Somente a mesa.';
  if (not IsX64) or (GetWindowsVersion < $0A0047BA) then exit;
  ExtractTemporaryFile('USBip.exe');
  Exe := ExpandConstant('{tmp}\USBip.exe');
  Result := 'Falha na verificação do USBIP-Win2.';
  if CompareText(GetSHA256OfFile(Exe), '38cad6d4432b52d5bb9409d9ad03b72fdffc4ada4cd3a48fbeca1a2752a8518a') <> 0 then exit;
  Result := 'USBIP-Win2 não instalado. Autorize a instalação como administrador ou escolha Somente a mesa.';
  if not ShellExec('runas', Exe, '/TYPE=compact /SILENT /NORESTART /RESTARTEXITCODE=3010', '',
    SW_SHOWNORMAL, ewWaitUntilTerminated, Code) then exit;
  if ((Code <> 0) and (Code <> 3010)) or not UsbInstalled then exit;
  DriverAdded := True;
  Result := '';
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if (CurPageID = wpFinished) and DriverAdded then
    WizardForm.FinishedLabel.Caption := 'Instalação concluída. Reinicie o Windows antes de usar os cabos virtuais.';
end;
