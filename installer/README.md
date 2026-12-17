# DCAccelerate installer

`DCAccelerate-Setup.exe` gives colleagues one install with nothing to install
first: no pyRevit, no Python, no admin rights. It puts DCAccelerate in the user's
profile and registers it with every supported Revit (2022 - 2027). Restart
Revit and DCAccelerate is there as its own ribbon tab.

## Getting one

Every GitHub release carries three files (Releases page > the version > Assets):

| File | What it is for |
| --- | --- |
| `DCAccelerate-Setup.exe` | The installer. Send colleagues this file. |
| `DCAccelerate.zip` | The same build as a package. **DCAccelerate > Install Update** downloads it; nobody needs to open it by hand. |
| `DCForge.zip` | The same package once more, byte for byte, under the name a copy installed as DCForge looks for (see [Coming from DCForge](#coming-from-dcforge)). Nobody needs to download it by hand either. |

The `build` workflow builds them on a Windows runner for every push and
tries the installer out; for a push to `main` it then publishes the release
with the three files on it. A release somebody makes by hand on the Releases
page gets its files from the `release` workflow a few minutes later; until
they are there **Install Update** does not offer it.

A build of any branch is kept by the `build` workflow as a workflow artifact
(Actions > build > the run > Artifacts), for trying something in Revit
before it is released.

## What the installer does, step by step

1. Copies the build to `%APPDATA%\DCAccelerate\versions\v<version>` - the folder
   **Install Update** installs into as well. A version that is already there
   is replaced; one that a running Revit has loaded is left alone and the
   install lands beside it (`v<version>_<date>_<time>`).
2. Writes `%APPDATA%\DCAccelerate\current.txt`: one line, the name of the version
   folder Revit starts from now on.
3. Registers DCAccelerate with every supported Revit year: `DCAccelerate.addin` and the
   small loader it names go to
   `%APPDATA%\Autodesk\Revit\Addins\<year>\` (the loader in a `DCAccelerate`
   subfolder).
4. Takes out a copy installed under the former name, DCForge, if there is
   one (see [Coming from DCForge](#coming-from-dcforge)).
5. Says so. After a Revit restart DCAccelerate appears as its own tab. Revit asks
   once per Revit version whether to load the add-in - choose **Always Load**.

Settings and project data are not the installer's: they stay where pyMEP
keeps them (`%APPDATA%\pyRevit\pyMEP_settings.json`,
`%APPDATA%\pyRevit\pyMEP_exports\`), so DCAccelerate and pyMEP read the same
settings and the same data, and an uninstall leaves both alone.

Silent install, for an IT rollout: `DCAccelerate-Setup.exe /VERYSILENT /SUPPRESSMSGBOXES`.

Uninstall (Windows Settings > Apps > DCAccelerate) removes every installed
version, the pointer and DCAccelerate's manifest and loader from every Revit.

## Why a loader

Revit asks "load this unsigned add-in?" again for every add-in DLL it has
not seen before, and the DCAccelerate DLL is new with every release. So Revit's
manifest does not name the DCAccelerate DLL. It names `DCAccelerate.Loader.dll`, a few
hundred lines that read `current.txt`, load the DCAccelerate build for the
running Revit from that version folder and hand over to it.

That makes an update one new folder and one changed line:

```
%APPDATA%\Autodesk\Revit\Addins\<year>\DCAccelerate.addin                     never changes
%APPDATA%\Autodesk\Revit\Addins\<year>\DCAccelerate\DCAccelerate.Loader.dll   never changes
%APPDATA%\DCAccelerate\current.txt                                            "v1.7"
%APPDATA%\DCAccelerate\versions\v1.7\                                         version.txt, LICENSE.txt,
                                                                              THIRD-PARTY-NOTICES.txt, content\,
                                                                              bin\R<year>\DCAccelerate.1.7.dll
                                                                              bin\R<year>\DCForge.1.7.dll (below)
```

If the version `current.txt` names cannot start, the loader starts the
newest installed version that can and says which one is running, so a bad
update never leaves Revit without DCAccelerate. Old version folders are cleared
out at the next Revit start, never one a running Revit still has loaded.

**The loader only changes together with its own version number**
(`LoaderVersion` in `src/DCAccelerate.Loader/DCAccelerate.Loader.csproj`). The setup
replaces an installed loader only with a newer one, so an unchanged loader
keeps Revit quiet; a test fails when the loader's sources change without the
version being raised. Change it only when there is no other way: every user
gets Revit's question once more, and only a new setup can deliver it -
**Install Update** never touches Revit's Addins folder.

## Coming from DCForge

Up to v1.2 the product was called DCForge, and a copy installed under that
name has DCForge's manifest, loader and folder:

```
%APPDATA%\Autodesk\Revit\Addins\<year>\DCForge.addin
%APPDATA%\Autodesk\Revit\Addins\<year>\DCForge\DCForge.Loader.dll
%APPDATA%\DCForge\current.txt
%APPDATA%\DCForge\versions\v1.2\bin\R<year>\DCForge.1.2.dll
```

Its **Install Update** only offers a release that carries `DCForge.zip`, and
its loader only starts `bin\R<year>\DCForge.<version>.dll` with the class
`DCForge.Framework.App`. Both are still there for it:

- Every release carries the package a second time as `DCForge.zip`.
- Every package holds, beside the add-in, a small assembly of that name and
  with that class (`src\DCAccelerate.Handover`, a few lines). It starts the
  DCAccelerate build next to it and does nothing else.

So **DCForge > Install Update** installs DCAccelerate like any other update. The
running Revit keeps its DCForge tab - a tab cannot change its name while
Revit runs, and the update says so - and the next Revit start shows DCAccelerate.
A copy that came across this way stays in `%APPDATA%\DCForge`, started by
DCForge's loader, and keeps updating itself there: DCAccelerate notices where it
runs from and installs later versions into the same folder. Windows' list of
apps goes on calling it DCForge.

Running `DCAccelerate-Setup.exe` once ends that. Both setups share one
application id, so the new one takes the old one's place in Windows' list of
apps, installs to `%APPDATA%\DCAccelerate` and then removes what DCForge left:
its manifest and loader from every Revit year and the whole
`%APPDATA%\DCForge` folder. Close Revit first - the setup asks - because a
running Revit keeps its files open; what could not be removed then goes
with the next run of a setup or with the uninstall. Revit asks once more per
Revit version whether to load the add-in, because `DCAccelerate.Loader.dll` is a
file it has not seen.

Settings and project data are never touched: they were never kept under the
product's name.

Dropping this again is a decision for the owner: a release without
`DCForge.zip` is invisible to a copy still installed as DCForge, and a
package without the small assembly cannot be started by DCForge's loader.
A copy living in `%APPDATA%\DCForge` refuses to install such a package and
says to run the setup instead, so nothing breaks - it just stops updating
itself until the setup has been run.

## Building locally

Needs the .NET SDK (8 and 10) and PowerShell; the installer itself also needs
Windows and [Inno Setup](https://jrsoftware.org/isinfo.php) 6 or newer.

```powershell
powershell -ExecutionPolicy Bypass -File installer\build.ps1
```

The script builds the add-in, the loader and the small assembly for copies
installed as DCForge for every Revit year, stages them under
`installer\stage\`, zips the package to `dist\DCAccelerate.zip`, copies that to
`dist\DCForge.zip` and compiles `DCAccelerate.iss` into `dist\DCAccelerate-Setup.exe`.

| Switch | Effect |
| --- | --- |
| `-NoInstaller` | Stop after the zip. Works on any OS, no Inno Setup needed. |
| `-Years 2024,2025` | Build only these Revit years. |
| `-Iscc <path>` | Where `ISCC.exe` is, when it is not in a usual place. |

`installer\trial.ps1` tries the finished setup out for real - install,
reinstall beside a loaded version, plain reinstall, uninstall - and checks
the result on disk each time. Given the last setup that was called DCForge
(`-FormerSetup`), it first installs that one, lets DCForge's own updater and
loader take the new package, and then runs the DCAccelerate setup over it - once
with Revit holding DCForge's files open, once without. The build server runs
all of it on every push. It uninstalls DCAccelerate (and DCForge) at the end, so
it refuses to run anywhere else without `-Force`.

## Trying a build without the installer

```powershell
powershell -ExecutionPolicy Bypass -File tools\dev-install.ps1 -Year 2025
powershell -ExecutionPolicy Bypass -File tools\dev-install.ps1 -Year 2025 -Remove
```

The first builds `src\DCAccelerate` for that Revit year and points Revit straight
at the built DLL; the second takes it out again (and brings an installed
DCAccelerate back). Close Revit before rebuilding - it keeps the DLL open.

## Signing

Nothing is signed. Revit therefore asks once per Revit version whether to
load the add-in, and Windows SmartScreen may warn about the setup the first
time it is run ("More info" > "Run anyway"). With a code-signing certificate
both go away: sign the loader, the add-in DLLs and the setup in
`installer\build.ps1` before the package is zipped and the setup compiled.
