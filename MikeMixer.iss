[Setup]
AppId=MikeMixer.Experimental
AppName=MikeMixer Experimental
AppVersion={#AppVersion}
VersionInfoVersion=0.1.0.2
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
Name: "full"; Description: "Mesa com cabos virtuais (requer USBIP-Win2 x64 instalado separadamente)"
Name: "compact"; Description: "Somente a mesa, sem cabos USB"
Name: "custom"; Description: "Personalizada"; Flags: iscustom

[Components]
Name: "desk"; Description: "MikeMixer e .NET Desktop 8"; Types: full compact custom; Flags: fixed
Name: "usb"; Description: "Cabos USB locais (requer USBIP-Win2 x64)"; Types: full

[InstallDelete]
Type: files; Name: "{app}\MikeUsb.exe"; Check: not WizardIsComponentSelected('usb') and FileExists(ExpandConstant('{app}\MikeMixer.exe'))

[Files]
Source: "{#Stage}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: recursesubdirs ignoreversion
Source: "obj\MikeLoop.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "UsbBridge\target\release\MikeUsb.exe"; DestDir: "{app}"; Components: usb; Flags: ignoreversion
Source: "UsbBridge\USBIP-Audio-LICENSE.txt"; DestDir: "{app}"
Source: "NAudio-LICENSE.txt"; DestDir: "{app}"
Source: "README.md"; DestDir: "{app}"; DestName: "LEIA-ME.md"
Source: "Driver\README.md"; DestDir: "{app}"; DestName: "MikeAudio.md"

[Icons]
Name: "{userprograms}\MikeMixer Experimental"; Filename: "{app}\MikeMixer.exe"
Name: "{userprograms}\USBIP-Win2 (download para MikeMixer)"; Filename: "https://github.com/vadimgrn/usbip-win2/releases"; Components: usb
