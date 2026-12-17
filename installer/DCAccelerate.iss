; DCAccelerate installer (Inno Setup 6 or newer)
;
; One setup for colleagues, with nothing else to install first. Per-user, no
; admin rights. It
;   1. copies this DCAccelerate build to %APPDATA%\DCAccelerate\versions\v<version>
;      (the folder DCAccelerate > Install Update installs into as well) and makes
;      it the version Revit starts (%APPDATA%\DCAccelerate\current.txt);
;   2. registers DCAccelerate with every Revit it has a build for: DCAccelerate.addin
;      and the small loader it names, in
;      %APPDATA%\Autodesk\Revit\Addins\<year>.
; Uninstall removes all of that; settings and project data stay.
;
; Built by installer\build.ps1, which builds the add-in for every Revit year,
; stages it under installer\stage\ and passes the version in:
;   ISCC.exe /DAppVersion=1.2 DCAccelerate.iss

#ifndef AppVersion
  #define AppVersion "0.0"
#endif

[Setup]
AppId={{796E7EF6-0592-498B-A9AD-FC7AF0369A89}
AppName=DCAccelerate
AppVersion={#AppVersion}
AppVerName=DCAccelerate v{#AppVersion}
AppPublisher=Glent Group
DefaultDirName={userappdata}\DCAccelerate
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=DCAccelerate-Setup
SetupIconFile=dcaccelerate.ico
UninstallDisplayIcon={app}\dcaccelerate.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName=DCAccelerate v{#AppVersion} (Revit add-in)
SetupLogging=yes
; a running Revit keeps what it has loaded and picks the new version up at its
; next start: nothing to close, nothing to restart
CloseApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
; The build itself, in a version folder of its own (VersionDir, below).
Source: "stage\DCAccelerate\*"; DestDir: "{code:VersionDir}"; Flags: recursesubdirs createallsubdirs ignoreversion
; Revit's side, staged as Addins\<year>\DCAccelerate.addin + Addins\<year>\DCAccelerate\DCAccelerate.Loader.dll.
; No "ignoreversion" on purpose: a loader that is already there is only replaced
; by a NEWER loader, so Revit keeps seeing the add-in DLL it was told to trust.
Source: "stage\Addins\*"; DestDir: "{userappdata}\Autodesk\Revit\Addins"; Flags: recursesubdirs createallsubdirs
Source: "dcaccelerate.ico"; DestDir: "{app}"; Flags: ignoreversion

[UninstallDelete]
; every version (Install Update adds folders the setup never saw) and the pointer
Type: filesandordirs; Name: "{app}"

[Messages]
FinishedLabelNoIcons=DCAccelerate v{#AppVersion} is installed.%n%nStart (or restart) Revit: DCAccelerate appears as its own ribbon tab. If Revit asks whether to load the add-in, choose Always Load.%n%nLater updates can come from DCAccelerate > Install Update inside Revit, or from a newer DCAccelerate setup.

[Code]
const
  { TFileStream modes: open for reading and writing, share with nobody }
  OpenReadWrite = $0002;
  ShareExclusive = $0010;

var
  { the folder under versions\ this run installs into: "v1.2", or
    "v1.2_20261216_101500" when a running Revit holds on to v1.2 }
  VersionFolder: String;

function RevitIsRunning(): Boolean;
var
  ResultCode: Integer;
begin
  Result := Exec(ExpandConstant('{cmd}'),
                 '/C tasklist /FI "IMAGENAME eq Revit.exe" /NH | find /I "Revit.exe"',
                 '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
end;

{ A DLL that a running Revit has loaded cannot be opened for writing. }
function FileIsLocked(const FileName: String): Boolean;
var
  Stream: TFileStream;
begin
  Result := False;
  try
    Stream := TFileStream.Create(FileName, OpenReadWrite or ShareExclusive);
    Stream.Free;
  except
    Result := True;
  end;
end;

{ True when a Revit session still runs the version in Dir (bin\R<year>\*.dll). }
function VersionInUse(const Dir: String): Boolean;
var
  Years, Dlls: TFindRec;
  Bin: String;
begin
  Result := False;
  Bin := Dir + '\bin';
  if FindFirst(Bin + '\*', Years) then
  try
    repeat
      if ((Years.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0) and (Years.Name <> '.') and (Years.Name <> '..') then
        if FindFirst(Bin + '\' + Years.Name + '\*.dll', Dlls) then
        try
          repeat
            if FileIsLocked(Bin + '\' + Years.Name + '\' + Dlls.Name) then
              Result := True;
          until Result or not FindNext(Dlls);
        finally
          FindClose(Dlls);
        end;
    until Result or not FindNext(Years);
  finally
    FindClose(Years);
  end;
end;

{ Decide where this version goes. One that is on the machine already is
  replaced - unless a running Revit has it loaded: then it stays as it is and
  this install lands beside it, exactly as DCAccelerate > Install Update does it.
  The old copy is moved out of the way in one step before it is deleted, so
  a version is never left half-deleted under its own name (the loader skips
  the ".__" names, and DCAccelerate clears them at its next start). }
procedure ChooseVersionFolder();
var
  Versions, Base, Stamp, Aside: String;
begin
  VersionFolder := 'v{#AppVersion}';
  Versions := ExpandConstant('{app}\versions\');
  Base := Versions + VersionFolder;
  if DirExists(Base) then
  begin
    Stamp := GetDateTimeString('yyyymmdd"_"hhnnss', '-', ':');
    Aside := Versions + '.__old_' + VersionFolder + '_' + Stamp;
    if (not VersionInUse(Base)) and RenameFile(Base, Aside) then
      DelTree(Aside, True, True, True)
    else
      VersionFolder := VersionFolder + '_' + Stamp;
  end;
end;

function VersionDir(Param: String): String;
begin
  if VersionFolder = '' then
    Result := ExpandConstant('{app}\versions\v{#AppVersion}')
  else
    Result := ExpandConstant('{app}\versions\') + VersionFolder;
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  if RevitIsRunning() then
    SuppressibleMsgBox('Revit seems to be running. The install will still work, but DCAccelerate only shows up after Revit is restarted.', mbInformation, MB_OK, IDOK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
    ChooseVersionFolder()
  else if CurStep = ssPostInstall then
  begin
    { the pointer Revit's loader follows: this version starts from now on }
    if not SaveStringToFile(ExpandConstant('{app}\current.txt'), VersionFolder + #13#10, False) then
      SuppressibleMsgBox('The file that tells Revit which DCAccelerate version to start could not be written:' + #13#10 +
                         ExpandConstant('{app}\current.txt') + #13#10#13#10 +
                         'Revit will start the newest installed version.', mbError, MB_OK, IDOK);
  end;
end;

{ Take DCAccelerate out of every Revit: the manifests and loaders this setup put
  there, and any a later version added for a newer Revit. }
procedure RemoveFromRevit();
var
  Root, Dir: String;
  Year: TFindRec;
begin
  Root := ExpandConstant('{userappdata}\Autodesk\Revit\Addins');
  if FindFirst(Root + '\*', Year) then
  try
    repeat
      if ((Year.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0) and (Year.Name <> '.') and (Year.Name <> '..') then
      begin
        Dir := Root + '\' + Year.Name;
        if FileExists(Dir + '\DCAccelerate\DCAccelerate.Loader.dll') then
        begin
          DeleteFile(Dir + '\DCAccelerate.addin');
          DeleteFile(Dir + '\DCAccelerate\DCAccelerate.Loader.dll');
          RemoveDir(Dir + '\DCAccelerate');
        end;
      end;
    until not FindNext(Year);
  finally
    FindClose(Year);
  end;
end;

function InitializeUninstall(): Boolean;
begin
  Result := True;
  if RevitIsRunning() then
    Result := SuppressibleMsgBox('Revit seems to be running, and it holds on to the DCAccelerate files it has loaded.' + #13#10#13#10 +
                                 'Close Revit first so everything can be removed, then click OK.', mbInformation, MB_OKCANCEL, IDOK) = IDOK;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    RemoveFromRevit();
end;
