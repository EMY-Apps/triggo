; Triggo — tek tık kurulum (Inno Setup 6)
; Yönetici izni istemez, sihirbaz sayfası göstermez: çift tıkla → kurulur → açılır.
; Derleme: build.ps1 bu dosyayı otomatik kullanır.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceExe
  #define SourceExe "..\Triggo.exe"
#endif

[Setup]
AppId={{7D3C1E52-6B0A-4C35-9E7F-4D2A1B8C6F01}
AppName=Triggo
AppVersion={#AppVersion}
AppVerName=Triggo {#AppVersion}
AppPublisher=emy-apps
AppPublisherURL=https://github.com/emy-apps/triggo
AppCopyright=Copyright (c) 2026 emy-apps. Tüm hakları saklıdır.
DefaultDirName={localappdata}\Programs\Triggo
DefaultGroupName=Triggo
PrivilegesRequired=lowest
DisableWelcomePage=yes
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
DisableFinishedPage=yes
UninstallDisplayIcon={app}\Triggo.exe
UninstallDisplayName=Triggo
SetupIconFile=..\src\Triggo\Assets\triggo.ico
OutputBaseFilename=Triggo-Setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
; Açıksa kapatmayı teklif et (uygulamanın tek-kopya kilidi)
AppMutex=Triggo.SingleInstance.v1
CloseApplications=yes

[Languages]
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Triggo"; Filename: "{app}\Triggo.exe"
Name: "{autodesktop}\Triggo"; Filename: "{app}\Triggo.exe"

[Registry]
; Uygulama "Windows ile başlat" açılınca bu değeri kendisi yazar; kaldırırken temizle
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "Triggo"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\Triggo.exe"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Makrolar ve ayarlar uygulama klasöründeki "data" içinde durur
Type: filesandordirs; Name: "{app}\data"
