# DCAutomate

**Digital Construction Automation** - an automation kit for MEP modelling in
Revit, as a native Revit add-in. The ribbon tab, the dialogs and the files
say DCAutomate for short.

DCAutomate is [pyMEP](https://github.com/fadil-karim/pyMEP) rebuilt in C#: the
same ribbon tab, the same tools, the same dialogs and messages, with nothing
to install first. No pyRevit, no Python. It reads and writes the same
settings and project data as pyMEP, so the two can be used side by side and a
model started with one carries on in the other.

| path | what it is |
| --- | --- |
| [`docs/GUIDE.md`](docs/GUIDE.md) | the full tool guide - every panel and button |
| [`src/DCAutomate/`](src/DCAutomate/) | the add-in: ribbon, commands, dialogs, everything that talks to Revit |
| [`src/DCAutomate.Core/`](src/DCAutomate.Core/) | the logic that needs no Revit (geometry, parsing, file formats), unit-tested |
| [`src/DCAutomate.Loader/`](src/DCAutomate.Loader/) | the small DLL Revit starts; it starts the installed DCAutomate version |
| [`src/DCAutomate.Handover/`](src/DCAutomate.Handover/) | what lets a copy installed under an earlier name (DCForge, DCAccelerate) start DCAutomate |
| [`content/`](content/) | the ribbon layout, icons, dashboards and bundled data files |
| [`installer/`](installer/) | the setup and how it is built - see its [README](installer/README.md) |
| [`tests/`](tests/) | the unit tests |
| [`docs/PORTING.md`](docs/PORTING.md) | how pyMEP's Python maps onto this code, for whoever ports the next change |

## Install

Download `DCAutomate-Setup.exe` from the newest
[GitHub Release](../../releases) and run it.
Per user, no admin rights, nothing else needed. Restart Revit afterwards:
DCAutomate appears as its own ribbon tab. Revit asks once whether to load the
add-in - choose **Always Load**.

Works with Revit 2022, 2023, 2024, 2025, 2026 and 2027.

## Update

Use **DCAutomate > Install Update** in the ribbon to download and install the
newest release in one go, or run a newer `DCAutomate-Setup.exe`. Any earlier
release can be put back from
**Settings > Updates > Install a specific version**.

## Coming from an earlier name

Up to v1.2 this add-in was called DCForge, and v1.3 went out as
DCAccelerate. An installed copy of either comes across either way:

- **Install Update** in the old tab installs DCAutomate like any other
  update. A ribbon tab cannot change its name while Revit runs, so the tab
  says DCAutomate from the next Revit start. Such a copy stays in the folders
  it was installed in and keeps updating itself there.
- **`DCAutomate-Setup.exe`** installs DCAutomate in its own folders and takes
  the earlier name out in the same go: its versions, its entry in Windows'
  list of apps and its registration with Revit. Revit then asks once more
  whether to load the add-in, because the loader has a new name.

Settings and project data are untouched either way - they were never kept
under the product's name. [`installer/README.md`](installer/README.md) has
the details.

## Coming from pyMEP

Nothing to migrate. DCAutomate keeps its settings in
`%APPDATA%\pyRevit\pyMEP_settings.json` and its per-model data under
`%APPDATA%\pyRevit\pyMEP_exports\`, exactly where pyMEP keeps them, and the
names it writes into a model (shared parameters, schemas, family and type
names) are pyMEP's. Both can be installed at the same time.

The tools behave as pyMEP's do, with one kind of exception: a bug found in
pyMEP is fixed here once the owner says so. Section 13.3 of
[`docs/PORTING.md`](docs/PORTING.md) lists every one of them; there pyMEP
still does the old thing.

## Building from source

Needs the .NET SDK (8 and 10). The Revit API comes from NuGet reference
packages, so everything builds and the tests run without Revit, on Windows,
Linux or macOS.

```
tools/check.sh                # every Revit year + the unit tests
tools/check.sh 2025           # one Revit year + the unit tests
dotnet build src/DCAutomate -c Release -p:RevitYear=2025
dotnet test tests/DCAutomate.Tests
```

To run a local build in Revit without the installer:

```powershell
powershell -ExecutionPolicy Bypass -File tools\dev-install.ps1 -Year 2025
```

One build per Revit year: .NET Framework 4.8 for Revit 2022 - 2024, .NET 8
for 2025 and 2026, .NET 10 for 2027.

**Checking number text against IronPython.** pyMEP runs on IronPython, and
IronPython prints some numbers differently on .NET Framework (Revit 2022 -
2024) than on .NET 8 and later. `tools/pyparity.ps1` runs some 40,000
formatting cases through IronPython 2.7.12 itself and through DCAutomate on the
runtime named, and fails on any difference; the build workflow runs it on
both:

```powershell
tools\pyparity.ps1 -Framework net48      # Windows only
tools\pyparity.ps1 -Framework net8.0     # also runs under pwsh on Linux
```

**Checking dashboard exports.** `tools/VerifyExports` checks the 3D utilities
viewer's dashboard exports (`STRUCTS-*.json`, `PIPES-*.json`) against the
LandXML they came from. It is pyMEP's `scripts/verify_exports.py` rebuilt as
a console program and needs only the .NET 8 SDK:

```
dotnet build tools/VerifyExports -c Release
dotnet tools/VerifyExports/bin/Release/net8.0/VerifyExports.dll --xml network.xml --structs STRUCTS-x.json [--pipes PIPES-x.json]
```

Every check prints a PASS or FAIL line. The exit code is 0 when all pass,
1 otherwise, and 2 for a bad command line.

## Releases

Every push to `main` is a release, numbered `v1.0`, `v1.1`, `v1.2` ...
(`version.txt`). Once the push has built and tested green, the `build`
workflow publishes the GitHub release itself: the tag, the words in
`release.txt`, and four files - `DCAutomate-Setup.exe`, `DCAutomate.zip`, and
the package twice more as `DCAccelerate.zip` and `DCForge.zip`, the names a
copy installed under an earlier name looks for. **Install Update** offers a
release as soon as its package is there.

## License

MIT - see [LICENSE](LICENSE).

The code that makes numbers read exactly as they do in pyMEP is derived from
IronPython 2.7.12 (Apache License 2.0); see
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). Both files are installed
with every version.
