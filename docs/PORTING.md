# Porting guide: pyMEP (IronPython / pyRevit) to DCForge (C#)

DCForge is pyMEP rebuilt as a native Revit add-in. The goal of every port
is **the same tool**: same ribbon button, same dialogs, same prompts in the
same order, same messages, same transaction names, same numbers, same files
on disk. Nothing is redesigned, "improved" or simplified on the way. When
the Python does something odd, the C# does the same odd thing (add a
comment if it looks like a bug - do not fix it silently).

The Python sources are the specification:

| what | where (pyMEP checkout) |
| --- | --- |
| button scripts | `pyMEP.extension/pyMEP.tab/<NN_Panel>.panel/.../<Name>.pushbutton/script.py` |
| shared modules | `pyMEP.extension/lib/pymep_*.py` |
| dialogs | `pyMEP.extension/lib/pymep_*.xaml` (and two next to their scripts) |
| tests | `tests/test_*.py` |

`content/ribbon.json` lists every button with its `source` (the script it
ports), its `bundle` name and its C# `class`.

## 1. Layout

```
version.txt                         the one version ("v1.0")
content/                            shipped next to the DLLs
  ribbon.json                       the whole ribbon: panels, buttons, tooltips, classes
  icons/<PanelKey>/<Name>.png       button icons (+ .dark.png)
  dashboard/  bridge/  ProjectSetup/   bundled HTML / JSON
src/DCForge.Core/                   PURE logic - no Revit, no WPF (netstandard2.0)
  Py.cs  Json.cs  Config.cs ...     Python semantics, JSON, settings
  Lib/<Class>.cs                    pure halves of the lib modules
src/DCForge/                        the add-in (one assembly per Revit year)
  Framework/                        the pyRevit-equivalent layer (commands, forms, output, ribbon)
  Lib/<Class>.Revit.cs              Revit halves of the lib modules
  UI/<Name>Window.xaml(.cs)         dialogs
  Commands/<PanelKey>/<Name>Command.cs   one file per ribbon button
src/DCForge.Loader/                 the small DLL Revit starts; it starts the installed version (section 12)
installer/                          the setup: DCForge.iss, build.ps1, trial.ps1, Revit's manifest
tests/DCForge.Tests/                xUnit tests of the pure logic
tools/check.sh                      build every Revit year + run the tests
tools/dev-install.ps1               point one Revit at a local build
```

`src/DCForge` compiles every file under `src/DCForge.Core` straight into
the add-in (one DLL ships). The separate Core project exists only so the
pure logic can be unit-tested anywhere. New `.cs` / `.xaml` files are picked
up automatically - no project file needs editing.

## 2. Build and test

```
tools/check.sh                 # all six Revit years + tests  (about 15 s warm)
tools/check.sh 2024 2026       # two years + tests
dotnet build src/DCForge -p:RevitYear=2026 -v q -nologo
dotnet test tests/DCForge.Tests -v q -nologo
```

Revit 2022-2024 build for .NET Framework 4.8, 2025-2026 for .NET 8, 2027
for .NET 10 - **code must compile for all six**, so stay inside what .NET
Framework 4.8 / netstandard2.0 offer:

* no `Math.Clamp` (use `Py.Clamp`), `HashCode`, `TakeLast`, `SkipLast`,
  `ToHashSet()` (write `new HashSet<T>(seq)`), `Dictionary.TryAdd`,
  `GetValueOrDefault` (use `Py.Get`), `KeyValuePair` deconstruction,
  `string.Contains(char)`, `string.Split(string)` (use `Py.Split`),
  `string.Join(char, ...)`, `Path.GetRelativePath`, the tuple-returning
  `Zip`;
* no ranges / indices (`a[^1]`, `a[1..]`), no records, no `init`, no
  default interface members, no `Span<T>`;
* value tuples, local functions, pattern matching, `out var`, string
  interpolation, `?.` and `??` are all fine (`LangVersion` 12).

Symbols per year: `REVIT2022` ... `REVIT2027` and `REVIT2022_OR_GREATER` ...
`REVIT2027_OR_GREATER`; `Session.RevitYear` is the same number as a const.

## 3. Names

**Modules** become static classes in namespace `DCForge.Lib`:

| pymep_ module | class | | pymep_ module | class |
| --- | --- | --- | --- | --- |
| annotate | `Annotate` | | lines_custom_ui | `LinesCustomUi` |
| bridge | `Bridge` | | lines_to_pipes | `LinesToPipes` |
| bridge_dialog | `BridgeDialog` | | log | `DCForge.Framework.Logger` |
| bridge_revit | `BridgeRevit` | | manhole_export | `ManholeExport` |
| bridge_sync | `BridgeSync` | | merge_pipes | `MergePipes` |
| build | `Build` | | mesh | `MeshLib` |
| bulk_change | `BulkChange` | | net_param | `NetParam` |
| cad_lines | `CadLines` | | nodes_track | `NodesTrack` |
| chamber_links | `ChamberLinks` | | param_rw | `ParamRw` |
| chamber_sections | `ChamberSections` | | path | `PathLib` |
| cobie | `Cobie` | | pickui | `DCForge.Framework.EnterFinishesPick` |
| cobie_revit | `CobieRevit` | | pile_sequence | `PileSequence` |
| cobie_ui | `CobieUi` | | pipe_to_family | `PipeToFamily` |
| conduit | `ConduitLib` | | pipesizes | `PipeSizes` |
| config | `DCForge.Core.Config` | | place_coords | `PlaceCoords` |
| connect | `Connect` | | project_data_ui | `ProjectDataUi` |
| connect_fixtures | `ConnectFixtures` | | project_files | `ProjectFiles` |
| csv | `DCForge.Core.Csv` | | replace_structure | `ReplaceStructure` |
| csv_params | `CsvParams` | | revit | `RevitUtil` |
| dashboard | `Dashboard` | | ribbon | `DCForge.Core.RibbonPanels` |
| dashboard_launch | `DashboardLaunch` | | section_cut | `SectionCut` |
| dashboard_pipes | `DashboardPipes` | | sheet_setup | `SheetSetup` |
| dim_rules_ui | `DimRulesUi` | | structures_place | `StructuresPlace` |
| drainage_networks | `DrainageNetworks` | | topo_align | `TopoAlign` |
| export | `Export` | | topo_cut | `TopoCut` |
| fence | `Fence` | | update | `Updater` |
| fence_revit | `FenceRevit` | | vt_compat | `VtCompat` |
| gully_connect | `GullyConnect` | | vt_deserialize | `VtDeserialize` |
| json | `DCForge.Core.Json` | | vt_schema | `VtSchema` |
| kerb_run | `KerbRun` | | vt_serialize | `VtSerialize` |
| landxml_place2 | `LandXmlPlace2` | | | |

* A function keeps its name, PascalCased word by word, leading underscores
  dropped: `get_od` -> `GetOd`, `ft2mm` -> `Ft2Mm`, `_snap_to_grid` ->
  `SnapToGrid`. Module constants keep their spelling (`PIPE_CATS`,
  `DEFAULT_SPACING_MM`). A class defined in a module keeps its name, nested
  in or next to the module's class.
* **Pure code** (no Revit, no WPF type anywhere in the signature or body)
  goes to `src/DCForge.Core/Lib/<Class>.cs`. **Revit-facing code** goes to
  `src/DCForge/Lib/<Class>.Revit.cs`. A module with both is one
  `public static partial class` split over the two files. Everything a
  Python test exercises MUST land in the Core half (see section 9).
* **Commands** live in ONE flat namespace: `DCForge.Commands.<Name>Command`
  in `src/DCForge/Commands/<PanelKey>/<Name>Command.cs` - the exact class
  and folder are given by `content/ribbon.json`. Helper classes and
  functions of a script are nested inside its command class (the namespace
  is shared by 61 commands - nothing but the command class may sit in it).
  A big script may be split into `partial` files
  (`ChamberPlansCommand.Geometry.cs`).
* **Dialogs**: `pymep_merge_pipes.xaml` -> `src/DCForge/UI/MergePipesWindow.xaml`
  with `x:Class="DCForge.UI.MergePipesWindow"` and a code-behind
  `MergePipesWindow.xaml.cs`.

## 4. A command

```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DCForge.Core;
using DCForge.Framework;
using DCForge.Lib;

namespace DCForge.Commands
{
    /// <summary>Modelling > Quick Merge (port of 02b_QuickMerge.pushbutton/script.py).</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class QuickMergeCommand : DcfCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "QuickMerge");
            ...
            if (picked.Count == 0)
            {
                Forms.Alert("Nothing selected.", exitscript: true);
                throw Script.Exit();          // tells the compiler the code stops here
            }
            using (var t = new Transaction(Doc, "Quick merge pipes"))
            {
                t.Start();
                ...
                t.Commit();
            }
            log.Log("### Done");
            log.Close();
        }
    }
}
```

`Doc`, `UiDoc`, `UiApp` are properties of the command (`revit.doc`,
`revit.uidoc`, `__revit__`); lib code that used the pyRevit globals reads
`Session.Doc` / `Session.UiDoc` / `Session.UiApp`. The script body runs
top to bottom in `Run()`; module-level functions of the script become
private methods (or nested static classes) of the command.

How a run ends, exactly as under pyRevit: `Run()` returning = succeeded;
`throw Script.Exit();` (= `script.exit()`) = cancelled, silently; any other
exception = traceback in the output window + cancelled.

## 5. pyRevit -> DCForge

| pyRevit / Python | C# |
| --- | --- |
| `revit.doc`, `revit.uidoc`, `__revit__` | `Doc`, `UiDoc`, `UiApp` (command) / `Session.Doc`, `Session.UiDoc`, `Session.UiApp` |
| `script.exit()` | `throw Script.Exit();` |
| `output = script.get_output()` | `Output output = Script.GetOutput();` |
| `output.print_md(text)` | `output.PrintMd(text)` |
| `output.print_table(table_data=rows, columns=[..], title="..")` | `output.PrintTable(rows, new[] { .. }, title: "..")` - rows are `IEnumerable<IEnumerable<object>>` (`List<object[]>`, `List<List<object>>`) |
| `output.linkify(id)`, `output.linkify(ids, title=..)` | `output.Linkify(id)`, `output.Linkify(ids, title)` - returns Markdown link text for `PrintMd` / table cells |
| `output.update_progress(i, n)` | `output.UpdateProgress(i, n)` |
| `output.self_destruct(s)`, `.hide()`, `.show()`, `.close()` | `SelfDestruct(s)`, `Hide()`, `Show()`, `Close()` |
| `log = pymep_log.Logger(output, "Name")`; `log("..")`; `log.close()` | `var log = new Logger(output, "Name");` `log.Log("..");` `log.Close();` - pass `log.Log` where a function wants a log callback (`Action<string>`) |
| `log.log_path`, `log.keep_open` | `log.LogPath`, `log.KeepOpen` |
| `forms.alert(msg)` | `Forms.Alert(msg)` |
| `forms.alert(msg, title=.., sub_msg=.., expanded=.., footer=.., warn_icon=False)` | `Forms.Alert(msg, title: .., subMsg: .., expanded: .., footer: .., warnIcon: false)` |
| `forms.alert(msg, exitscript=True)` | `Forms.Alert(msg, exitscript: true); throw Script.Exit();` |
| `forms.alert(msg, yes=True, no=True)` -> bool | `Forms.Alert(msg, yes: true, no: true)` -> `bool` |
| `forms.alert(msg, ok=False, yes=True, no=True, exitscript=True)` | same named arguments; throws the exit itself on No / close |
| `forms.alert(msg, options=["A", "B"])` -> chosen text or None | `Forms.Alert(msg, new[] { "A", "B" })` -> the option string or `null` |
| `forms.SelectFromList.show(items, title=.., button_name=.., multiselect=False)` | `Forms.SelectFromList(items, title: .., buttonName: ..)` -> item or `null` |
| `forms.SelectFromList.show(items, multiselect=True, ...)` | `Forms.SelectManyFromList(items, ...)` -> `List<T>` or `null` |
| `name_attr="Name"` / option objects | `name: x => x.Name` (the text shown per item); `isChecked: x => ..` pre-ticks |
| `forms.ask_for_string(default=.., prompt=.., title=..)` | `Forms.AskForString(@default: .., prompt: .., title: ..)` -> text or `null` |
| `forms.CommandSwitchWindow.show(opts, message=..)` | `Forms.CommandSwitch(opts, message)` |
| `forms.pick_file(file_ext="csv", init_dir=.., title=..)` | `Forms.PickFile("csv", initDir: .., title: ..)` -> path or `null` |
| `forms.pick_file(files_filter="CSV (*.csv)|*.csv", multi_file=True)` | `Forms.PickFiles(filesFilter: "..")` -> `List<string>` or `null` |
| `forms.save_file(file_ext=.., default_name=..)` | `Forms.SaveFile(fileExt: .., defaultName: ..)` |
| `forms.pick_folder(title=..)` | `Forms.PickFolder(title)` |
| `with forms.ProgressBar(title=.., cancellable=True, step=..) as pb:` `pb.update_progress(i, n)`, `pb.cancelled` | `using (var pb = new Forms.ProgressBar(title, cancellable: true, step: ..)) { pb.UpdateProgress(i, n); pb.Cancelled }` |
| `class W(forms.WPFWindow)` + `W().ShowDialog()` | a compiled window class, section 6 |
| `revit.get_selection()` `.element_ids` `.elements` `.set_to(ids)` | `RevitSelection.Get()` `.ElementIds` `.Elements` `.SetTo(ids)` |
| `with revit.Transaction("name"):` | `RevitTx.Run(Doc, "name", () => { ... });` |
| `with Transaction(doc, "name") as t: t.Start() ... t.Commit()` | `using (var t = new Transaction(doc, "name")) { t.Start(); ... t.Commit(); }` |
| `pymep_revit.quiet(t)` | `RevitUtil.Quiet(t)` |
| `with EnterFinishesPick(uiapp):` | `using (new EnterFinishesPick(UiApp)) { ... }` |
| `class F(ISelectionFilter)` with a one-line `AllowElement` | `new PickFilter(e => e is Pipe)` - or port the class, nested in the command |
| `except OperationCanceledException:` (Esc during a pick) | `catch (Autodesk.Revit.Exceptions.OperationCanceledException)` |
| `eid.IntegerValue` / `eid.Value` / `id_value(eid)` | `RevitUtil.IdValue(eid)` (a `long`) |
| `ElementId(n)` / `make_id(n)` | `RevitUtil.MakeId(n)` |
| `int(BuiltInCategory.OST_X)` compared with a category id | `RevitUtil.CatValue(BuiltInCategory.OST_X)` vs `RevitUtil.IdValue(cat.Id)` |
| `os.startfile(p)`, `webbrowser.open(p)`, `Process.Start(p)` | `Shell.Open(p)` (`Shell.Reveal(p)` = show in Explorer) |
| `traceback.format_exc()` | `Py.FormatExc(ex)` |
| `os.path.join(os.path.dirname(__file__), "x.html")`, `script.get_bundle_file(..)` | `Script.ContentFile("folder", "x.html")` (bundled files live under `content/`) |
| `pymep_config.load_settings()` / `save_settings(s)` | `Config.LoadSettings()` / `Config.SaveSettings(s)` (a `JObj`) |
| `pymep_config.get_export_folder(doc.Title)` | `Config.GetExportFolder(doc.Title)` |
| `sessionmgr.reload_pyrevit()` | not needed - ask before porting such a line |
| `sys._pymep_pipeline` (the Sheets Full Pipeline hand-off) | `PipelineHandoff.Pipe` (may be `null`), `PipelineHandoff.PipeOrEmpty` for `getattr(sys, "_pymep_pipeline", None) or {}` - same keys |
| `exec(compile(open(script).read(), ..))` of another button's script | `RunStep(new OtherCommand())` inside a command - same context, exceptions (`ScriptExit` included) reach the caller |

The dialogs' default title is the running command's bundle name, exactly as
under pyRevit - do not pass a title the Python did not pass.

## 6. A dialog

Copy the XAML **verbatim**, add `x:Class`, keep every `x:Name` and every
handler name (snake_case and all):

```xml
<Window x:Class="DCForge.UI.MergePipesWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" ...>
```

```csharp
using System;
using System.Windows;
using System.Windows.Controls;
using DCForge.Core;
using DCForge.Framework;
using Document = Autodesk.Revit.DB.Document;      // aliases - see below
using ElementId = Autodesk.Revit.DB.ElementId;

namespace DCForge.UI
{
    public partial class MergePipesWindow : Window
    {
        public MergePipesWindow(Document doc)
        {
            InitializeComponent();
            Wpf.Setup(this);              // Revit as owner, icon, Esc closes - what forms.WPFWindow did
            ...
        }

        private void on_ok(object sender, RoutedEventArgs e) { ... }
    }
}
```

* `forms.WPFWindow.__init__(self, XAML_PATH)` = `InitializeComponent(); Wpf.Setup(this);`
  The Python `self.some_tb` named elements are the generated fields
  `some_tb`. Results the script read off the window (`dlg.result`) become
  public properties.
* **Never import `Autodesk.Revit.DB` or `Autodesk.Revit.UI` wholesale in a
  file that uses WPF types**: `TextBox`, `ComboBox`, `Grid`, `Line`,
  `Color`, `Visibility`, `TextRange`, `Binding`, `Transform`, `Point`,
  `Rectangle`, `Ellipse`, `Arc`, `Curve`, `View`, `Panel`, `Control`,
  `Selection` ... exist on both sides. Alias the handful of Revit types
  you need (`using XYZ = Autodesk.Revit.DB.XYZ;`).
* Handlers wired in XAML (`SelectionChanged`, `Checked`, `TextChanged`) can
  fire during `InitializeComponent()`, before later-named fields exist -
  Python's dynamic attributes hid this. Null-guard them
  (`if (ok_b == null) return;`).
* Bindings (`{Binding Name}`) need real C# classes with public properties
  where the Python used plain objects / dicts; keep the Python's explicit
  `Items.Refresh()` calls.
* Text the code-behind puts on screen that mentions the product goes
  through `Brand.Text(...)` (section 8). Static XAML text is handled by
  `Wpf.Setup`.
* A dialog shown modelessly (`.Show()`) while Revit keeps working is closed
  by its command; anything still open when a command ends is closed for it.
* If two scripts drive ONE XAML with different code-behind, make one XAML
  copy per window class.
* A `script.exit()` inside a handler is still `throw Script.Exit();`.

## 7. Python semantics (the part that silently changes numbers)

pyMEP ran on **IronPython 2.7**. `DCForge.Core.Py` reproduces it:

| Python 2 | C# | note |
| --- | --- | --- |
| `"{} of {:.2f}".format(a, b)` | `Py.Fmt("{} of {:.2f}", a, b)` | keep the ORIGINAL format string; `{:,}` `{:>8}` `{!r}` `{0[key]}` all work |
| `"%s %d %.1f" % (a, b, c)` | `Py.Pct("%s %d %.1f", a, b, c)` | |
| `"{name}".format(name=x)` | `Py.FmtKw("{name}", new Dictionary<string, object> { { "name", x } })` | |
| `str(x)` | `Py.Str(x)` | floats: `"%.12g"` as IronPython does it (`str(3498151.6589)` is `3498151.65890`), `1.0` stays `1.0`, bools `True`/`False`, `None`, ints past 32 bits are longs |
| `repr(x)` | `Py.Repr(x)` | floats: `"%.17g"` (`repr(0.1)` is `0.10000000000000001`), longs end in `L` |
| `round(x)`, `round(x, n)` | `Py.Round(x)`, `Py.Round(x, n)` | half AWAY from zero, returns a float. Never `Math.Round` |
| `int(round(x))` | `Py.RoundInt(x)` | |
| `int(x)` (float) / `int("12")` | `Py.Int(x)` / `Py.Int(s)` | truncates / raises `ValueError`; nan -> `ValueError`, inf -> `OverflowError`; `Py.Long(x)` past 32 bits |
| `float(s)` | `Py.Float(s)`, `Py.TryFloat(s, out d)` | never culture-sensitive |
| `a // b`, `a % b` | `Py.FloorDiv(a, b)`, `Py.Mod(a, b)` | floor, sign of the divisor |
| `a / b` on two ints | `Py.FloorDiv(a, b)` **unless** the module has `from __future__ import division` | check the top of every module |
| `math.floor(x)`, `math.ceil(x)` | `Math.Floor(x)`, `Math.Ceiling(x)` | floats in Python 2 too |
| `s.split()`, `s.split(",")`, `s.strip()`, `s.splitlines()` | `Py.Split(s)`, `Py.Split(s, ",")`, `Py.Strip(s)`, `Py.SplitLines(s)` | .NET namesakes differ |
| `s.startswith(p)`, `p in s`, `s.find(p)` | `Py.StartsWith`, `Py.In`, `Py.Find` | ordinal - the .NET defaults are culture-sensitive |
| `s.lower()`, `s.upper()` | `s.ToLowerInvariant()`, `s.ToUpperInvariant()` | |
| `s[a:b]`, `lst[a:b]`, `lst[-1]` | `Py.Slice(s, a, b)`, `Py.Slice(lst, a, b)`, `Py.At(lst, -1)` | |
| `d.get(k, dflt)`, `d.setdefault(k, v)`, `d.pop(k, None)` | `Py.Get(d, k, dflt)`, `Py.SetDefault(d, k, v)`, `Py.Pop(d, k)` | |
| `sorted(xs, key=f)`, `xs.sort(key=f, reverse=True)` | `Py.Sorted(xs, f)`, `Py.Sort(xs, f, reverse: true)` | STABLE; strings ordinal; a key may be a value tuple. Never `List.Sort` (unstable) |
| `min(xs, key=f)`, `max(xs, key=f)` | `Py.MinBy(xs, f)`, `Py.MaxBy(xs, f)` | first winner on ties |
| `if x:` | `Py.Truthy(x)` or the explicit test | `None`, `0`, `0.0`, `""`, empty containers are false |
| `raise ValueError(..)`, `KeyError`, `RuntimeError`, `TypeError`, `AttributeError`, `IndexError`, `OverflowError`, `ZeroDivisionError` | `throw new ValueError(..)` ... | classes in `DCForge.Core` - do not nest private copies |
| `except Exception:` | `catch (Exception)` - **but** see below | |
| `math.degrees`, `radians`, `hypot`, `copysign` | `Py.Degrees`, `Py.Radians`, `Py.Hypot`, `Py.CopySign` | IronPython's arithmetic: `r / (pi / 180)`, `d * (pi / 180)` |

More rules:

* **Culture**: every number -> text and text -> number conversion is
  invariant. Never `x.ToString()`, `double.Parse(s)`, `string.Format(..)`,
  `$"{x}"` on a number without `Py.Inv` - a German Windows must print
  `1.5`. Prefer `Py.Fmt` / `Py.Str` / `Py.F(x, 2)`.
* **Ints vs floats**: keep them as the Python had them. `1` and `1.0` print
  differently and divide differently.
* **`script.exit()` is not an `Exception` in Python.** `except Exception:`
  does not stop it, `catch (Exception)` does. When a `try` body can leave
  the script (`script.exit()`, an alert with `exitscript`, a helper that
  does either) write `catch (Exception ex) when (!(ex is ScriptExit))`. A
  bare `except:` does catch it - plain `catch (Exception)` there.
* **`params object[]` trap**: `Py.Fmt("{}", list)` spreads a `object[]`
  into the arguments. Pass one array / list argument as `(object)list`.
* **Dictionaries** keep insertion order (`Dictionary`, `JObj`) - iterate
  them the way the Python did. A Python `set` that is iterated for output
  becomes a `List` + `HashSet` pair (or `Distinct()`), so the order is the
  insertion order.
* **Tuples** become value tuples `(double x, double y)`; a function
  returning `None` or a tuple returns a nullable tuple.
* **Text files**: `PyFile.Read(path)` (`open(p).read()`, newlines as `\n`),
  `PyFile.Write(path, text)` (text mode: `\n` -> CRLF on Windows, UTF-8
  without BOM), `PyFile.Append`. CSV: `PyCsv.Reader / DictReader /
  FormatRow`, `Csv.WriteCsv / ReadCsvDicts`.
* **JSON**: `Json.Parse / Load / Dumps / Dump` behave like Python's `json`
  (and pyMEP's ASCII-safe writer). Objects are `JObj` (ordered), arrays
  `JArr`. **Whole numbers come back as `long`, never `int`** - `(int)obj`
  on a boxed long throws; use `JObj.GetInt / GetLong / GetDouble / GetStr /
  GetBool / GetObj / GetArr` or `Py.Float(obj)`.
* **Invisible characters**: never put zero-width / private-use / BOM
  characters in a source file - write a backslash-u escape. (Beware: some
  editors and tools decode such escapes while saving; a conformance test
  catches what slips through. `(char)0x200B` is always safe.)
* IronPython conveniences to spell out: `out` parameters came back as
  tuples (`ok, res = curve.Intersect(c2)`), indexed properties were
  subscripts (`elem.Parameter[bip]` -> `elem.get_Parameter(bip)`,
  `elem.Geometry[opts]` -> `elem.get_Geometry(opts)`,
  `elem.BoundingBox[view]` -> `elem.get_BoundingBox(view)`), `ConnectorSet`
  and friends are non-generic (`foreach (Connector c in set)`), and
  `isinstance(x, Pipe)` is `x is Pipe`.

### 7.1 IronPython 2.7.12 is the reference - quirks included

`Py.Str`, `Py.Repr`, `Py.Fmt`, `Py.Pct`, `Py.Round`, `Py.Int`, `Py.Float`,
the math helpers, `Py.Strip` / `Split` / `SplitLines`, `Json.Dumps` and
`PyCsv.FormatRow` are ports of IronPython 2.7.12's own code
(`src/DCForge.Core/PyIron.cs`: `DoubleOps`, `Int32Ops`, `BigIntegerOps`,
`StringFormatter`, `NewStringFormatter`, `StringFormatSpec`, `MathUtils`,
the `csv` writer; Apache 2.0) calling the same .NET methods, so they print
what pyRevit printed on the same runtime (.NET Framework 4.8 for Revit
2022-2024, .NET 8 for 2025+). `tests/DCForge.Tests/PyIronGeneratedTests.cs`
holds about 40,000 cases whose expected text IronPython 2.7.12 computed.

**Never "correct" these towards CPython.** What looks like a bug is what
the user saw in pyMEP. Surprising cases (IronPython 2.7.12 on .NET 8, CPython 3 for comparison):

| expression | IronPython | CPython 3 |
| --- | --- | --- |
| `repr(0.1)`, `repr(304.8)` | `0.10000000000000001`, `304.80000000000001` | `0.1`, `304.8` |
| `str(3498151.6589)` | `3498151.65890` | `3498151.6589` |
| `"{:.2f}".format(325.125)`, `"{:.3f}".format(-4.9365)` | `325.13`, `-4.937` (ties away from zero, 15 digits) | `325.12`, `-4.936` |
| `"{:.2f}".format(123456789012345.678)` | `123456789012346.00` (15 significant digits) | `123456789012345.67` |
| `u"1{0:032.9f}".format(1e15 + 0.5)` (Bulk Change sort key) | `10000001000000000000000.000000000` | `10000001000000000000000.500000000` |
| `"%.2f" % (1e15 + 0.5)` | `1000000000000000.50` (`%` is exact) | same |
| `"{:.3g}".format(1234.5)` | `1.24e+03` | `1.23e+03` |
| `"{:g}".format(1e-05)`, `"{:G}".format(1e-10)` | `0.00001`, `0` | `1e-05`, `1E-10` |
| `"{:#g}".format(1.5)` | `1.5` | `1.50000` |
| `"{:.3}".format(0.123456)` | `0.12` | `0.123` |
| `"{:.2f}".format(True)`, `"{:5}".format(True)` | `1`, `    1` | `1.00`, `    1` |
| `"{:d}".format(1.5)` | `ValueError: Unknown format code 'd' for object of type 'float'` | same |
| `"%x" % -2147483648` | `-(0000000` | `-80000000` |
| `"%c" % 65536`, `"%c" % True` | `OverflowError`, `TypeError` | U+10000, `\x01` |
| `repr(99999999999999984.0)` | `ValueError: Valid values are between 0 and 99, inclusive.` | `9.999999999999998e+16` |
| `round(1e17, 6)` then `repr` | the same `ValueError` | `1e+17` |
| `int(float("inf"))`, `int(float("nan"))` | `OverflowError`, `ValueError` | same |
| `float("inf ")`, `float(" inf")` | `ValueError`, `inf` | `inf`, `inf` |
| `u"\x1c x\u3000".strip()` | `u"\x1c x"` (whitespace is .NET's `char.IsWhiteSpace` minus U+001C-U+001F) | `"x"` |
| `u"a\x0bb\x0cc\x1cd\x85e".splitlines()` | splits only on `\n`, `\r`, `\r\n`, U+2028 | splits on all of them |
| `json.dumps(x, indent=2)` | every `,` before a line break is `", "` (lines end in a space) | `","` |
| `json.dumps(u"caf\xe9")` (ensure_ascii) | crashes (`UnicodeEncodeError`) | `"caf\u00e9"` |
| `math.degrees(1e308)` | `OverflowError: math range error` | `inf` |

Deliberate differences - the only places DCForge does not follow
IronPython:

| case | IronPython | DCForge | why |
| --- | --- | --- | --- |
| an int or long with a float presentation and a precision: `"{:.3f}".format(5)` | `ValueError: Precision not allowed in integer format specifier` | `5.000` (formats `float(n)`; `{:.2d}` still raises) | a C# argument typed `int` may have been a float in pyMEP; the one pyMEP case that hit it (Place Pipes rescue dialog, whole-number origin) is a bug nobody wants kept |
| JSON with `ensure_ascii=True` and non-ASCII text | crashes | escapes `\uXXXX` as CPython / `pymep_json` do | pyMEP's own writer (`pymep_json`) already works around the crash |
| JSON object key order | dict hash order | insertion order (`JObj`), or sorted with `sort_keys` | files are equal in content, not in key order; everything pyMEP reads back is order-free |
| `System.Int64` values (`ElementId.Value` on Revit 2024+) | repr `5L` | an `int` when it fits 32 bits, a long (`L`) past it | the C# type does not say whether the Python value was an int or a long |
| `float32` / `decimal` arguments | `SingleOps` / `Decimal` formatting | converted to the double with the same shortest text | pyMEP never formats them |
| number formatting culture | the thread culture in a few `ToString()` calls | invariant | a German Windows must print `1.5` |

`Py3` (`Py3.Repr`, `Py3.Str`, `Py3.Round`) is the CPython 3 behaviour
(shortest round-trip repr, half-even rounding) - only for code ported from
CPython 3 scripts (`conduit_analysis/`), never for IronPython code.

## 8. Names on screen: pyMEP -> DCForge

The product is called **DCForge** on screen; **data keeps its pyMEP
names** so an existing project carries on without migration.

* Keep the ported strings as they are (`"pyMEP - Merge Pipes"`). The
  framework swaps the visible product name at the point of display:
  `Forms.*` (messages, titles, options), `Output.PrintMd` / table titles
  and headers, `Logger`, and `Wpf.Setup` for a window's title and static
  texts.
* Text the framework cannot see is wrapped by hand in `Brand.Text(...)`:
  **transaction names**, `TaskDialog`s built directly, text assigned to
  controls from code-behind, text written into exported files that a
  person reads.
* **Never change data identifiers**: `pyMEP_settings.json`,
  `%APPDATA%\pyRevit\pyMEP_exports`, the shared parameter `pyMEP_Network`,
  the group `pyMEP COBie`, `pyMEP_TopoCut...`, `pymep_version`, JSON
  `kind` values, registry / file names, view / filter / type names the
  tools create or look up. `Brand.Text` leaves anything that looks like an
  identifier, path or file name alone.
* Reword only what would now be untrue: "reload pyRevit" -> "restart
  Revit"; "the extension" -> "the add-in"; a message citing a pyMEP version
  number. Paths under `%APPDATA%\pyRevit` are still true - keep them.

## 9. Tests

* Port every test of the matching `tests/test_*.py` one to one into
  `tests/DCForge.Tests/<Class>Tests.cs` (xUnit; same cases, same expected
  values, test names carried over in PascalCase or snake_case). The code
  under test therefore has to live in `src/DCForge.Core`.
* Two of pyMEP's test files have no counterpart because the compiler does
  their job here: `test_defined_names.py` (a name used but defined nowhere
  is a build error in C#) and `test_wpf_imports.py` (the order in which a
  script imports WPF does not exist as a problem).
* Many Python tests pull pure functions out of Revit-importing modules /
  scripts by AST. Port those functions into the Core half of the module;
  for helpers that live in a *script*, create
  `src/DCForge.Core/Lib/<Name>Logic.cs` (`public static class <Name>Logic`,
  namespace `DCForge.Lib`) and have the command call it.
* Where a Python test drives Revit-facing logic through a fake object
  (duck typing), write that logic against a small interface in Core, give
  it a thin Revit adapter in `src/DCForge`, and port the test with a fake
  implementation.
* `python3` (with numpy) is installed and the Python sources import fine
  outside Revit for the pure modules: use them to produce golden values
  for extra differential checks where a module has little test coverage.
  Remember CPython 3 differs from IronPython 2.7 (`round`, `/`, `str` of
  floats) - the port follows IronPython.
* **Golden doubles**: compare a computed double with a golden value through
  `Ulp.Same(expected, actual)` / `Ulp.IsSame` (tests/DCForge.Tests/Ulp.cs),
  never by comparing bits yourself. `sin`, `cos`, `atan2`, `pow` and their
  relatives come from the platform's maths library, and Windows and Linux
  disagree in the last digit for some inputs; the tests run on both. The
  helper is exact on Linux, where the golden values are made, and allows
  about nine significant digits elsewhere.
* Tests touching `Config` / `Updater` statics or `%APPDATA%` go in
  `[Collection("config")]` and use `ConfigSandbox`.
* `tools/check.sh` must end with all six years building and every test
  passing.
* **Dialogs** have a check of their own on Windows, `tools\uismoke.ps1`
  (the build server runs it): `tests/DCForge.UiSmoke` loads each year's
  built add-in the way the loader does and brings up the layout of every
  dialog on that year's runtime - base class constructed, the dialog's own
  constructor skipped, `InitializeComponent()`, measure and arrange. It
  fails on a layout that does not load (a missing resource, a value WPF
  refuses, a layout the runtime cannot find). It cannot judge a dialog whose
  handlers fire while the layout loads and need what the constructor sets
  up; it says so instead of passing it. Keep handlers that can fire during
  loading (`Checked`, `SelectionChanged`, `TextChanged` on a control with a
  value in the XAML) safe to run before the constructor's own lines.

## 10. Revit API differences between 2022 and 2027

The Python handled API changes with `try/except` or `hasattr`; C# decides
at compile time. Use `#if REVIT2024_OR_GREATER ... #else ... #endif` and
keep both behaviours. Known breaks:

| area | old | new |
| --- | --- | --- |
| element ids | `IntegerValue`, `new ElementId(int)` (gone in 2026) | `Value`, `new ElementId(long)` (2024+) -> `RevitUtil.IdValue / MakeId` |
| parameter groups | `BuiltInParameterGroup`, `Definition.ParameterGroup` (gone in 2025) | `GroupTypeId`, `GetGroupTypeId()` (2022+) |
| parameter types | `ParameterType` (gone in 2023) | `SpecTypeId`, `GetDataType()` (2022+) |
| units | `DisplayUnitType` (gone in 2022) | `UnitTypeId` / `ForgeTypeId` - all years |
| toposolids | - | `Toposolid` exists from 2024 only |
| slab shape editing | `floor.SlabShapeEditor`, `DrawPoint` | `GetSlabShapeEditor()`, `AddPoint` (2024+) |
| floors | `doc.Create.NewFloor` (gone in 2023) | `Floor.Create` (2022+) |

Where a tool needs an API a Revit year does not have, that year's build
shows the same "not available" message the Python showed there.
When in doubt, compile all six years - the reference assemblies are the
authority, not this table.

## 11. Working in parallel

Several people (or agents) port at once, each in their own worktree:

* Create only the files of your own package. **Do not edit shared files**:
  anything under `Framework/`, `src/DCForge.Core/*.cs` (the top level),
  the project files, `content/ribbon.json`, existing tests. If the
  framework lacks something or has a bug, say so in your report instead of
  patching around it - a private workaround in 20 places is worse than one
  fix.
* Depend only on what is already in the repository. A module that another
  package of the same wave is porting does not exist yet for you.
* Finish with `tools/check.sh` green, commit on your branch, and report:
  files created, tests ported (count), anything not ported or ported with
  a deviation (and why), framework gaps, and open questions.

## 12. Install, update, release

pyMEP was a folder pyRevit scanned; an update overwrote it and pyRevit
reloaded. A compiled add-in cannot work that way - Revit locks the DLL it
has loaded and asks about every unsigned DLL it has not seen. So:

* Each version lives in a folder of its own,
  `%APPDATA%\DCForge\versions\<name>`, and
  `%APPDATA%\DCForge\current.txt` names the one Revit starts.
* Revit's manifest names `DCForge.Loader.dll` (`src/DCForge.Loader`), which
  reads that file, loads `bin\R<year>\DCForge.<version>.dll` from the
  version folder and calls `DCForge.Framework.App`. If that version does not
  start it tries the others, newest first.
* `Updater` (the port of `pymep_update`) keeps pyMEP's flow and messages -
  resolve the newest release, download, verify, deploy - but "deploy" means
  a new version folder plus moving the pointer, and "reload pyRevit" became
  switching the ribbon over in the running session (`App.SwitchTo`) or
  restarting Revit.
* The loader is frozen: see `CLAUDE.md` before touching it.

`installer/README.md` describes the setup and the build; `CLAUDE.md` the
release flow.
