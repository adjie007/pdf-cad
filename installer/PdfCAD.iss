; Installer per pengguna, tanpa hak admin, supaya pembaruan otomatis bisa mengganti exe.
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

[Setup]
AppId={{6F3A1C52-9D4E-4B7A-A1F0-7C2E5B9D8E14}
AppName=Pdf CAD
AppVersion={#AppVersion}
LicenseFile=..\LICENSE
DefaultDirName={localappdata}\Programs\PdfCAD
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
OutputDir=..\dist
OutputBaseFilename=PdfCAD-Setup
SetupIconFile=..\assets\logo.ico
WizardImageFile=..\assets\wizard.bmp
WizardSmallImageFile=..\assets\wizard-small.bmp
DisableWelcomePage=no
UninstallDisplayIcon={app}\PdfCAD.exe
WizardStyle=modern
Compression=lzma2
SolidCompression=yes

[Tasks]
Name: "desktopicon"; Description: "Buat ikon di desktop"

[Files]
Source: "..\dist\PdfCAD.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Pdf CAD"; Filename: "{app}\PdfCAD.exe"
Name: "{autodesktop}\Pdf CAD"; Filename: "{app}\PdfCAD.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\PdfCAD.exe"; Description: "Jalankan Pdf CAD"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: files; Name: "{app}\PdfCAD.exe.old"
Type: files; Name: "{app}\PdfCAD.exe.new"
