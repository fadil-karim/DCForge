; DCAutomate installer (Inno Setup 6 or newer)
;
; One setup for colleagues, with nothing else to install first. Per-user, no
; admin rights. It
;   1. copies this DCAutomate build to %APPDATA%\DCAutomate\versions\v<version>
;      (the folder DCAutomate > Install Update installs into as well) and makes
;      it the version Revit starts (%APPDATA%\DCAutomate\current.txt);
;   2. registers DCAutomate with every Revit it has a build for: DCAutomate.addin
;      and the small loader it names, in
;      %APPDATA%\Autodesk\Revit\Addins\<year>.
; Uninstall removes all of that; settings and project data stay.
;
; The product was called DCForge up to v1.2 and DCAccelerate in v1.3. This
; setup takes the place of a copy installed under either name: to Windows it
; is the same product (same AppId, one entry under Apps), it installs into
; DCAutomate's own folder, and when it is done it removes what the former name
; left with Revit and under %APPDATA% (RemoveFormerNames, below). Two manifests
; with one add-in id would otherwise fight over every Revit start.
;
; Built by installer\build.ps1, which builds the add-in for every Revit year,
; stages it under installer\stage\ and passes the version in:
;   ISCC.exe /DAppVersion=1.2 DCAutomate.iss

#ifndef AppVersion
  #define AppVersion "0.0"
#endif

[Setup]
AppId={{796E7EF6-0592-498B-A9AD-FC7AF0369A89}
AppName=DCAutomate
AppVersion={#AppVersion}
AppVerName=DCAutomate v{#AppVersion}
AppPublisher=Glent Group
DefaultDirName={userappdata}\DCAutomate
; never the folder of an earlier install: that may be a former name's, which goes
UsePreviousAppDir=no
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=DCAutomate-Setup
SetupIconFile=dcautomate.ico
UninstallDisplayIcon={app}\dcautomate.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName=DCAutomate v{#AppVersion} (Revit add-in)
SetupLogging=yes
; a running Revit keeps what it has loaded and picks the new version up at its
; next start: nothing to close, nothing to restart
CloseApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
; The build itself, in a version folder of its own (VersionDir, below).
Source: "stage\DCAutomate\*"; DestDir: "{code:VersionDir}"; Flags: recursesubdirs createallsubdirs ignoreversion
; Revit's side, staged as Addins\<year>\DCAutomate.addin + Addins\<year>\DCAutomate\DCAutomate.Loader.dll.
; No "ignoreversion" on purpose: a loader that is already there is only replaced
; by a NEWER loader, so Revit keeps seeing the add-in DLL it was told to trust.
Source: "stage\Addins\*"; DestDir: "{userappdata}\Autodesk\Revit\Addins"; Flags: recursesubdirs createallsubdirs
Source: "dcautomate.ico"; DestDir: "{app}"; Flags: ignoreversion

[UninstallDelete]
; every version (Install Update adds folders the setup never saw) and the pointer
Type: filesandordirs; Name: "{app}"

[Messages]
FinishedLabelNoIcons=DCAutomate v{#AppVersion} is installed.%n%nStart (or restart) Revit: DCAutomate appears as its own ribbon tab. If Revit asks whether to load the add-in, choose Always Load.%n%nLater updates can come from DCAutomate > Install Update inside Revit, or from a newer DCAutomate setup.

[Code]
const
  { TFileStream modes: open for reading and writing, share with nobody }
  OpenReadWrite = $0002;
  ShareExclusive = $0010;
  { how many names the product had before this one (FormerName, below) }
  FormerCount = 2;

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
  this install lands beside it, exactly as DCAutomate > Install Update does it.
  The old copy is moved out of the way in one step before it is deleted, so
  a version is never left half-deleted under its own name (the loader skips
  the ".__" names, and DCAutomate clears them at its next start). }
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

{ ---- the names before this one -----------------------------------------------
  The product was called DCForge up to v1.2 and DCAccelerate in v1.3. A copy
  installed under one of those names - or one that came over to DCAutomate
  through that copy's own Install Update and still runs from its folder - has,
  for DCForge:

    %APPDATA%\Autodesk\Revit\Addins\<year>\DCForge.addin
    %APPDATA%\Autodesk\Revit\Addins\<year>\DCForge\DCForge.Loader.dll
    %APPDATA%\DCForge   (versions\, current.txt and DCForge's uninstaller) }

{ The former names, newest first: I runs from 0 to FormerCount - 1. }
function FormerName(I: Integer): String;
begin
  if I = 0 then
    Result := 'DCAccelerate'
  else
    Result := 'DCForge';
end;

function FormerDir(I: Integer): String;
begin
  Result := ExpandConstant('{userappdata}') + '\' + FormerName(I);
end;

function FormerNameInstalled(I: Integer): Boolean;
var
  Root, Former: String;
  Year: TFindRec;
begin
  Former := FormerName(I);
  Result := DirExists(FormerDir(I));
  Root := ExpandConstant('{userappdata}\Autodesk\Revit\Addins');
  if (not Result) and FindFirst(Root + '\*', Year) then
  try
    repeat
      if ((Year.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0) and (Year.Name <> '.') and (Year.Name <> '..') then
        Result := FileExists(Root + '\' + Year.Name + '\' + Former + '.addin') or
                  FileExists(Root + '\' + Year.Name + '\' + Former + '\' + Former + '.Loader.dll');
    until Result or not FindNext(Year);
  finally
    FindClose(Year);
  end;
end;

{ The former names found on this machine, as a text to show ("DCForge",
  "DCAccelerate and DCForge"); empty when there is none. }
function FormerNamesInstalled(): String;
var
  I: Integer;
begin
  Result := '';
  for I := 0 to FormerCount - 1 do
    if FormerNameInstalled(I) then
    begin
      if Result <> '' then
        Result := Result + ' and ';
      Result := Result + FormerName(I);
    end;
end;

{ Take one former name off the machine. The manifests go first and always
  can: from then on no Revit starts that name's loader again. What a Revit
  that is still running holds on to (the loader and the version it has
  loaded) stays where it is, does nothing, and goes the next time a DCAutomate
  setup or its uninstaller runs with Revit closed. }
procedure RemoveFormerName(I: Integer);
var
  Root, Dir, Former: String;
  Year: TFindRec;
begin
  Former := FormerName(I);
  Root := ExpandConstant('{userappdata}\Autodesk\Revit\Addins');
  if FindFirst(Root + '\*', Year) then
  try
    repeat
      if ((Year.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0) and (Year.Name <> '.') and (Year.Name <> '..') then
      begin
        Dir := Root + '\' + Year.Name;
        if FileExists(Dir + '\' + Former + '.addin') then
          DeleteFile(Dir + '\' + Former + '.addin');
        if FileExists(Dir + '\' + Former + '\' + Former + '.Loader.dll') then
          DeleteFile(Dir + '\' + Former + '\' + Former + '.Loader.dll');
        RemoveDir(Dir + '\' + Former);
      end;
    until not FindNext(Year);
  finally
    FindClose(Year);
  end;
  { never the folder this setup has just installed into }
  if DirExists(FormerDir(I)) and (CompareText(RemoveBackslash(ExpandConstant('{app}')), RemoveBackslash(FormerDir(I))) <> 0) then
    DelTree(FormerDir(I), True, True, True);
end;

procedure RemoveFormerNames();
var
  I: Integer;
begin
  for I := 0 to FormerCount - 1 do
    RemoveFormerName(I);
end;

function InitializeSetup(): Boolean;
var
  Former: String;
begin
  Result := True;
  if RevitIsRunning() then
  begin
    Former := FormerNamesInstalled();
    if Former <> '' then
      Result := SuppressibleMsgBox('Revit seems to be running. DCAutomate takes the place of ' + Former + ', which Revit holds on to while it runs.' + #13#10#13#10 +
                                   'Close Revit first so ' + Former + ' can be removed completely, then click OK.', mbInformation, MB_OKCANCEL, IDOK) = IDOK
    else
      SuppressibleMsgBox('Revit seems to be running. The install will still work, but DCAutomate only shows up after Revit is restarted.', mbInformation, MB_OK, IDOK);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
    ChooseVersionFolder()
  else if CurStep = ssPostInstall then
  begin
    { the pointer Revit's loader follows: this version starts from now on }
    if not SaveStringToFile(ExpandConstant('{app}\current.txt'), VersionFolder + #13#10, False) then
      SuppressibleMsgBox('The file that tells Revit which DCAutomate version to start could not be written:' + #13#10 +
                         ExpandConstant('{app}\current.txt') + #13#10#13#10 +
                         'Revit will start the newest installed version.', mbError, MB_OK, IDOK);
    { DCAutomate is in place: a copy under a former name, if there is one, goes }
    RemoveFormerNames();
  end;
end;

{ Take DCAutomate out of every Revit: the manifests and loaders this setup put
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
        if FileExists(Dir + '\DCAutomate\DCAutomate.Loader.dll') then
        begin
          DeleteFile(Dir + '\DCAutomate.addin');
          DeleteFile(Dir + '\DCAutomate\DCAutomate.Loader.dll');
          RemoveDir(Dir + '\DCAutomate');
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
    Result := SuppressibleMsgBox('Revit seems to be running, and it holds on to the DCAutomate files it has loaded.' + #13#10#13#10 +
                                 'Close Revit first so everything can be removed, then click OK.', mbInformation, MB_OKCANCEL, IDOK) = IDOK;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    RemoveFromRevit();
    { whatever a running Revit kept the setup from taking with it }
    RemoveFormerNames();
  end;
end;
