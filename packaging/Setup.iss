#ifndef SourceFolder
  #error Supply SourceFolder and OutputFolder on the compiler command line
#endif
#ifndef LongestRelativePath
  #error Supply the length of the longest relative installation filename
#endif
#define AppVersion GetFileProductVersion(SourceFolder + "\ImageEditor.exe")
#ifdef Acceptance
  #define ClassRoot "Software\ImageEditor.Build\Tests\" + Acceptance
  #define StartFolder "{app}\TestShortcuts\Start"
  #define DesktopFolder "{app}\TestShortcuts\Desktop"
#else
  #define ClassRoot "Software\Classes"
  #define StartFolder "{userprograms}"
  #define DesktopFolder "{userdesktop}"
#endif
[Setup]
#ifdef Acceptance
AppId=ImageEditor.Acceptance.{#Acceptance}
#else
AppId={{C22279BD-C654-46A3-8E76-37856AA2C433}
#endif
AppName=Image Editor
AppVersion={#AppVersion}
AppVerName=Image Editor {#AppVersion}
VersionInfoVersion={#GetVersionNumbersString(SourceFolder + "\ImageEditor.exe")}
VersionInfoDescription=Image Editor Setup
VersionInfoProductName=Image Editor
VersionInfoProductVersion={#GetVersionNumbersString(SourceFolder + "\ImageEditor.exe")}
SetupIconFile=..\src\Editor.Desktop\Assets\ImageEditor.ico
OutputDir={#OutputFolder}
OutputBaseFilename=ImageEditor-Setup
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
DefaultDirName={localappdata}\Programs\Image Editor
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
UsePreviousAppDir=not IsProbe
UsePreviousTasks=not IsProbe
WizardStyle=modern dark
Compression=lzma2/normal
SolidCompression=yes
Uninstallable=not IsProbe
#ifdef Acceptance
CreateUninstallRegKey=no
#else
CreateUninstallRegKey=not IsProbe
#endif
UninstallDisplayIcon={app}\ImageEditor.exe
UninstallDisplayName=Image Editor
CloseApplications=yes
RestartApplications=no
#ifndef Acceptance
ChangesAssociations=not IsProbe
#endif

[Tasks]
Name: "start"; Description: "Start menu shortcut"
Name: "desktop"; Description: "Desktop shortcut"; Flags: unchecked
Name: "projects"; Description: "Add Image Editor to Open with for .imedproj files"; Flags: unchecked

[Files]
Source: "{#SourceFolder}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{#StartFolder}\Image Editor"; Filename: "{app}\ImageEditor.exe"; Tasks: start; Check: not IsProbe
Name: "{#DesktopFolder}\Image Editor"; Filename: "{app}\ImageEditor.exe"; Tasks: desktop; Check: not IsProbe

[Registry]
#ifdef Acceptance
Root: HKCU; Subkey: "{#ClassRoot}"; Flags: uninsdeletekey
#endif
Root: HKCU; Subkey: "{#ClassRoot}\ImageEditor.Document"; ValueType: string; ValueData: "Image Editor project"; Flags: uninsdeletekey; Tasks: projects; Check: not IsProbe
Root: HKCU; Subkey: "{#ClassRoot}\ImageEditor.Document\DefaultIcon"; ValueType: string; ValueData: """{app}\ImageEditor.exe"",0"; Tasks: projects; Check: not IsProbe
Root: HKCU; Subkey: "{#ClassRoot}\ImageEditor.Document\shell\open\command"; ValueType: string; ValueData: """{app}\ImageEditor.exe"" ""%1"""; Tasks: projects; Check: not IsProbe
Root: HKCU; Subkey: "{#ClassRoot}\.imedproj\OpenWithProgids"; ValueType: none; ValueName: "ImageEditor.Document"; Flags: uninsdeletevalue; Tasks: projects; Check: not IsProbe

[Run]
Filename: "{app}\ImageEditor.exe"; Description: "Open Image Editor"; Flags: postinstall nowait skipifsilent; Check: not IsProbe

[Code]
function IsProbe: Boolean;
begin
  Result := ExpandConstant('{param:EditorProbe|0}') = '1';
end;

// Check the actual file tree before Setup starts replacing program files.
// Include the trailing separator and leave room for the terminating NUL.
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if Length(AddBackslash(ExpandConstant('{app}'))) + {#LongestRelativePath} >= 260 then
  begin
    Result := 'The installation folder is too long for one or more app files. ' +
      'Choose a shorter folder or use the suggested location. ' +
      'The folder path can have up to ' + IntToStr(258 - {#LongestRelativePath}) + ' characters.';
    Log(Result);
  end;
end;
