# DCAutomate installer

`DCAutomate-Setup.exe` gives colleagues one install with nothing to install
first: no pyRevit, no Python, no admin rights. It puts DCAutomate in the user's
profile and registers it with every supported Revit (2022 - 2027). Restart
Revit and DCAutomate is there as its own ribbon tab.

## Getting one

Every GitHub release carries four files (Releases page > the version > Assets):

| File | What it is for |
| --- | --- |
| `DCAutomate-Setup.exe` | The installer. Send colleagues this file. |
| `DCAutomate.zip` | The same build as a package. **DCAutomate > Install Update** downloads it; nobody needs to open it by hand. |
| `DCAccelerate.zip`, `DCForge.zip` | The same package twice more, byte for byte, under the names a copy installed as DCAccelerate or as DCForge looks for (see [Coming from an earlier name](#coming-from-an-earlier-name)). Nobody needs to download them by hand either. |

The `build` workflow builds them on a Windows runner for every push and
tries the installer out; for a push to `main` it then publishes the release
with the four files on it. A release somebody makes by hand on the Releases
page gets its files from the `release` workflow a few minutes later; until
they are there **Install Update** does not offer it.

A build of any branch is kept by the `build` workflow as a workflow artifact
(Actions > build > the run > Artifacts), for trying something in Revit
before it is released.

## What the installer does, step by step

1. Copies the build to `%APPDATA%\DCAutomate\versions\v<version>` - the folder
   **Install Update** installs into as well. A version that is already there
   is replaced; one that a running Revit has loaded is left alone and the
   install lands beside it (`v<version>_<date>_<time>`).
2. Writes `%APPDATA%\DCAutomate\current.txt`: one line, the name of the version
   folder Revit starts from now on.
3. Registers DCAutomate with every supported Revit year: `DCAutomate.addin` and the
   small loader it names go to
   `%APPDATA%\Autodesk\Revit\Addins\<year>\` (the loader in a `DCAutomate`
   subfolder).
4. Takes out a copy installed under an earlier name (DCForge, DCAccelerate)
   if there is one (see [Coming from an earlier name](#coming-from-an-earlier-name)).
5. Says so. After a Revit restart DCAutomate appears as its own tab. Revit asks
   once per Revit version whether to load the add-in - choose **Always Load**.

Settings and project data are not the installer's: they stay where pyMEP
keeps them (`%APPDATA%\pyRevit\pyMEP_settings.json`,
`%APPDATA%\pyRevit\pyMEP_exports\`), so DCAutomate and pyMEP read the same
settings and the same data, and an uninstall leaves both alone.

Silent install, for an IT rollout: `DCAutomate-Setup.exe /VERYSILENT /SUPPRESSMSGBOXES`.

Uninstall (Windows Settings > Apps > DCAutomate) removes every installed
version, the pointer and DCAutomate's manifest and loader from every Revit.

## Why a loader

Revit asks "load this unsigned add-in?" again for every add-in DLL it has
not seen before, and the DCAutomate DLL is new with every release. So Revit's
manifest does not name the DCAutomate DLL. It names `DCAutomate.Loader.dll`, a few
hundred lines that read `current.txt`, load the DCAutomate build for the
running Revit from that version folder and hand over to it.

That makes an update one new folder and one changed line:

```
%APPDATA%\Autodesk\Revit\Addins\<year>\DCAutomate.addin                   never changes
%APPDATA%\Autodesk\Revit\Addins\<year>\DCAutomate\DCAutomate.Loader.dll   never changes
%APPDATA%\DCAutomate\current.txt                                          "v1.7"
%APPDATA%\DCAutomate\versions\v1.7\                                       version.txt, LICENSE.txt,
                                                                          THIRD-PARTY-NOTICES.txt, content\,
                                                                          bin\R<year>\DCAutomate.1.7.dll
                                                                          bin\R<year>\DCAccelerate.1.7.dll and
                                                                          bin\R<year>\DCForge.1.7.dll (below)
```

If the version `current.txt` names cannot start, the loader starts the
newest installed version that can and says which one is running, so a bad
update never leaves Revit without DCAutomate. Old version folders are cleared
out at the next Revit start, never one a running Revit still has loaded.

**The loader only changes together with its own version number**
(`LoaderVersion` in `src/DCAutomate.Loader/DCAutomate.Loader.csproj`). The setup
replaces an installed loader only with a newer one, so an unchanged loader
keeps Revit quiet; a test fails when the loader's sources change without the
version being raised. Change it only when there is no other way: every user
gets Revit's question once more, and only a new setup can deliver it -
**Install Update** never touches Revit's Addins folder.

## Coming from an earlier name

The product was called DCForge up to v1.2 and DCAccelerate in v1.3. A copy
installed under one of those names has that name's manifest, loader and
folder - for DCForge:

```
%APPDATA%\Autodesk\Revit\Addins\<year>\DCForge.addin
%APPDATA%\Autodesk\Revit\Addins\<year>\DCForge\DCForge.Loader.dll
%APPDATA%\DCForge\current.txt
%APPDATA%\DCForge\versions\v1.2\bin\R<year>\DCForge.1.2.dll
```

and the same with `DCAccelerate` in every place for a copy installed by the
v1.3 setup. Its **Install Update** only offers a release that carries the
package under its own name (`DCForge.zip`, `DCAccelerate.zip`), and its
loader only starts `bin\R<year>\<name>.<version>.dll` with the class
`<name>.Framework.App`. Both are still there for each of them:

- Every release carries the package again as `DCAccelerate.zip` and as
  `DCForge.zip`.
- Every package holds, beside the add-in, one small assembly per earlier
  name, with that name and that class (`src\DCAutomate.Handover`, a few
  lines). It starts the DCAutomate build next to it and does nothing else.

So **Install Update** in the old tab installs DCAutomate like any other
update. The running Revit keeps its old tab - a tab cannot change its name
while Revit runs, and the update says so - and the next Revit start shows
DCAutomate. A copy that came across this way stays in the folder it was
installed in (`%APPDATA%\DCForge` or `%APPDATA%\DCAccelerate`), started by
that name's loader, and keeps updating itself there: DCAutomate notices where
it runs from and installs later versions into the same folder. Windows' list
of apps goes on calling it by the earlier name.

A copy that was installed as DCForge and took v1.3 with its own Install
Update never left `%APPDATA%\DCForge`: it is DCForge's loader that starts
it, and it is v1.3's Install Update that installs the next version - which
is why a package needs both small assemblies even there.

Running `DCAutomate-Setup.exe` once ends that. All the setups share one
application id, so the new one takes the old one's place in Windows' list of
apps, installs to `%APPDATA%\DCAutomate` and then removes what the earlier
names left: their manifests and loaders from every Revit year and the whole
`%APPDATA%\DCForge` and `%APPDATA%\DCAccelerate` folders. Close Revit
first - the setup asks - because a running Revit keeps its files open; what
could not be removed then goes with the next run of a setup or with the
uninstall. Revit asks once more per Revit version whether to load the
add-in, because `DCAutomate.Loader.dll` is a file it has not seen.

Settings and project data are never touched: they were never kept under the
product's name.

Dropping one of the names again is a decision for the owner: a release
without `DCForge.zip` is invisible to a copy still installed as DCForge, and
a package without that name's small assembly cannot be started by DCForge's
loader - and the same for DCAccelerate. A copy living in one of those
folders refuses to install such a package and says to run the setup
instead, so nothing breaks - it just stops updating itself until the setup
has been run.

## Building locally

Needs the .NET SDK (8 and 10) and PowerShell; the installer itself also needs
Windows and [Inno Setup](https://jrsoftware.org/isinfo.php) 6 or newer.

```powershell
powershell -ExecutionPolicy Bypass -File installer\build.ps1
```

The script builds the add-in, the loader and the small assemblies for copies
installed under an earlier name for every Revit year, stages them under
`installer\stage\`, zips the package to `dist\DCAutomate.zip`, copies that to
`dist\DCAccelerate.zip` and `dist\DCForge.zip` and compiles `DCAutomate.iss`
into `dist\DCAutomate-Setup.exe`.

| Switch | Effect |
| --- | --- |
| `-NoInstaller` | Stop after the zip. Works on any OS, no Inno Setup needed. |
| `-Years 2024,2025` | Build only these Revit years. |
| `-Iscc <path>` | Where `ISCC.exe` is, when it is not in a usual place. |

`installer\trial.ps1` tries the finished setup out for real - install,
reinstall beside a loaded version, plain reinstall, uninstall - and checks
the result on disk each time. Given the last setup of an earlier name
(`-FormerSetup`: `DCForge-Setup.exe` from v1.2 or `DCAccelerate-Setup.exe`
from v1.3), it first installs that one, lets that copy's own updater and
loader take the new package, and then runs the DCAutomate setup over it - once
with Revit holding the old files open, once without. With `-Via` and the
v1.3 package as well, the DCForge copy takes v1.3 first and v1.3's updater
takes the new package. The build server runs all three ways on every push.
The trial uninstalls DCAutomate (and the earlier names) at the end, so it
refuses to run anywhere else without `-Force`.

## Trying a build without the installer

```powershell
powershell -ExecutionPolicy Bypass -File tools\dev-install.ps1 -Year 2025
powershell -ExecutionPolicy Bypass -File tools\dev-install.ps1 -Year 2025 -Remove
```

The first builds `src\DCAutomate` for that Revit year and points Revit straight
at the built DLL; the second takes it out again (and brings an installed
DCAutomate back). Close Revit before rebuilding - it keeps the DLL open.

## Signing

Nothing is signed. Revit therefore asks once per Revit version whether to
load the add-in, and Windows SmartScreen may warn about the setup the first
time it is run ("More info" > "Run anyway"). With a code-signing certificate
both go away: sign the loader, the add-in DLLs and the setup in
`installer\build.ps1` before the package is zipped and the setup compiled.
