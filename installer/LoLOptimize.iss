; LoL Optimizer installer (Inno Setup 6). Built by installer\build.ps1.
; Test builds install into <project>\test-install by default; pass /DRelease for Program Files.

#define Project ExtractFileDir(ExtractFileDir(SourcePath))
#define AppExe Project + "\dist\LoL-Optimize.exe"
#define AppVersion GetVersionNumbersString(AppExe)
#define ShortVersion Copy(AppVersion, 1, RPos(".", AppVersion) - 1)

[Setup]
AppId={{6B1E3C52-8E0B-4E7A-9C3D-2F51A6D0B7E4}
AppName=LoL Optimizer
AppVersion={#ShortVersion}
AppVerName=LoL Optimizer {#ShortVersion}
AppPublisher=LoL Optimizer · GPL-3.0
AppPublisherURL=https://github.com/Unde2Sky/LoL-Resource-Preloader
AppCopyright=GPL-3.0 · 基于 Unde2Sky/LoL-Resource-Preloader
VersionInfoVersion={#AppVersion}
#ifdef Release
DefaultDirName={autopf}\LoL Optimize
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
OutputBaseFilename=LoL-Optimize-Setup-{#ShortVersion}
#else
DefaultDirName={#Project}\test-install
PrivilegesRequired=lowest
OutputBaseFilename=LoL-Optimize-Setup-{#ShortVersion}-test
#endif
UsePreviousAppDir=yes
DisableProgramGroupPage=yes
LicenseFile={#Project}\LICENSE
OutputDir={#Project}\dist
SetupIconFile={#Project}\assets\LoL-Preloader.ico
UninstallDisplayIcon={app}\LoL-Optimize.exe
UninstallDisplayName=LoL Optimizer
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; The app runs elevated, so Restart Manager cannot close it; the shared mutex tells the user instead.
AppMutex=Local\LoLResourcePreloader
CloseApplications=no

[Languages]
#if FileExists(SourcePath + "ChineseSimplified.isl")
Name: "chs"; MessagesFile: "ChineseSimplified.isl"
#else
Name: "en"; MessagesFile: "compiler:Default.isl"
#endif

[Tasks]
#ifdef Release
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
#else
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
#endif

[Files]
Source: "{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Project}\dist\*.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Project}\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\LoL Optimizer"; Filename: "{app}\LoL-Optimize.exe"
Name: "{autodesktop}\LoL Optimizer"; Filename: "{app}\LoL-Optimize.exe"; Tasks: desktopicon

[Run]
; shellexec lets Windows show the UAC prompt the app's manifest asks for.
Filename: "{app}\LoL-Optimize.exe"; Description: "{cm:LaunchProgram,LoL Optimizer}"; Flags: postinstall nowait skipifsilent shellexec

[Code]
// Puts back what the app's system page changed, with the same rule as src\LocalOption.cs:
// only when the value still equals what we wrote (Expected) or the original; otherwise leave it.
const
  Slots = 'Software\LoLOptimize\Restore\';

function ReadValue(Key, Name: String; Dword: Boolean; var Value: String): Boolean;
var
  N: Cardinal;
begin
  if Dword then begin
    Result := RegQueryDWordValue(HKCU, Key, Name, N);
    if Result then Value := IntToStr(N);
  end else
    Result := RegQueryStringValue(HKCU, Key, Name, Value);
end;

function RestoreSlot(Id, Key: String; Dword: Boolean; var Note: String): Boolean;
var
  Slot, Name, Current, Original, Expected: String;
  HasCurrent, HasOriginal, HasExpected: Boolean;
begin
  Result := True;
  Slot := Slots + Id;
  if not RegQueryStringValue(HKCU, Slot, 'Name', Name) or (Name = '') then Exit;
  HasCurrent := ReadValue(Key, Name, Dword, Current);
  HasOriginal := RegQueryStringValue(HKCU, Slot, 'Original', Original);
  HasExpected := RegQueryStringValue(HKCU, Slot, 'Expected', Expected);
  if not (((HasCurrent = HasExpected) and ((not HasCurrent) or (Current = Expected))) or
          ((HasCurrent = HasOriginal) and ((not HasCurrent) or (Current = Original)))) then begin
    Note := Note + #13#10 + Id + '：已被其他程序修改，保留现状';
    Result := False;
    Exit;
  end;
  if not HasOriginal then
    RegDeleteValue(HKCU, Key, Name)
  else if Dword then
    RegWriteDWordValue(HKCU, Key, Name, StrToIntDef(Original, 0))
  else
    RegWriteStringValue(HKCU, Key, Name, Original);
  RegDeleteKeyIncludingSubkeys(HKCU, Slot);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Ids: TArrayOfString;
  I: Integer;
  Id: String;
  Note: String;
  Clean: Boolean;
begin
  if CurUninstallStep <> usUninstall then Exit;
  if RegGetSubkeyNames(HKCU, 'Software\LoLOptimize\Restore', Ids) and (GetArrayLength(Ids) > 0) then
    if SuppressibleMsgBox('还原 LoL Optimizer 在「系统优化」页做过的 Windows 设置吗？' + #13#10 +
       '只还原本软件改过、且之后没被其他程序改动的项。', mbConfirmation, MB_YESNO, IDYES) = IDYES then begin
      Clean := True;
      for I := 0 to GetArrayLength(Ids) - 1 do begin
        Id := Ids[I];
        if (Id = 'Compatibility') or (Pos('Compatibility-', Id) = 1) then begin
          if not RestoreSlot(Id, 'Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers', False, Note) then Clean := False;
        end else if (Id = 'Graphics') or (Pos('Graphics-', Id) = 1) then begin
          if not RestoreSlot(Id, 'Software\Microsoft\DirectX\UserGpuPreferences', False, Note) then Clean := False;
        end else if Id = 'History' then begin
          if not RestoreSlot(Id, 'Software\Microsoft\Windows\CurrentVersion\GameDVR', True, Note) then Clean := False;
        end;
      end;
      if not Clean then
        SuppressibleMsgBox('以下设置未还原：' + Note, mbInformation, MB_OK, IDOK);
    end;
  if DirExists(ExpandConstant('{localappdata}\LoLOptimize')) then
    if SuppressibleMsgBox('同时删除本机配置与绑核缓存（%LOCALAPPDATA%\LoLOptimize）吗？',
       mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
      DelTree(ExpandConstant('{localappdata}\LoLOptimize'), True, True, True);
end;
