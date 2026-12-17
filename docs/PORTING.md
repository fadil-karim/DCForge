# Porting guide: pyMEP (IronPython / pyRevit) to DCAccelerate (C#)

DCAccelerate is pyMEP rebuilt as a native Revit add-in. The goal of every port
is **the same tool**: same ribbon button, same dialogs, same prompts in the
same order, same messages, same transaction names, same numbers, same files
on disk. Nothing is redesigned, "improved" or simplified on the way. When
the Python does something odd, the C# does the same odd thing (add a
comment if it looks like a bug - do not fix it silently; section 13.3
says what happens to it then).

Where DCAccelerate does differ - on purpose, or because a pyMEP bug is fixed
here at the owner's word - section 13 lists it.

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
version.txt                              the one version ("v1.0")
content/                                 shipped next to the DLLs
  ribbon.json                            the whole ribbon: panels, buttons, tooltips, classes
  icons/<PanelKey>/<Name>.png            button icons (+ .dark.png)
  dashboard/  bridge/  ProjectSetup/     bundled HTML / JSON
src/DCAccelerate.Core/                   PURE logic - no Revit, no WPF (netstandard2.0)
  Py.cs  Json.cs  Config.cs ...          Python semantics, JSON, settings
  Lib/<Class>.cs                         pure halves of the lib modules
src/DCAccelerate/                        the add-in (one assembly per Revit year)
  Framework/                             the pyRevit-equivalent layer (commands, forms, output, ribbon)
  Lib/<Class>.Revit.cs                   Revit halves of the lib modules
  UI/<Name>Window.xaml(.cs)              dialogs
  Commands/<PanelKey>/<Name>Command.cs   one file per ribbon button
src/DCAccelerate.Loader/                 the small DLL Revit starts; it starts the installed version (section 12)
src/DCAccelerate.Handover/               what a copy installed as DCForge starts instead; it starts the add-in (section 12)
installer/                               the setup: DCAccelerate.iss, build.ps1, trial.ps1, Revit's manifest
tests/DCAccelerate.Tests/                xUnit tests of the pure logic
tools/check.sh                           build every Revit year + run the tests
tools/dev-install.ps1                    point one Revit at a local build
```

`src/DCAccelerate` compiles every file under `src/DCAccelerate.Core` straight into
the add-in (one DLL ships). The separate Core project exists only so the
pure logic can be unit-tested anywhere. New `.cs` / `.xaml` files are picked
up automatically - no project file needs editing.

## 2. Build and test

```
tools/check.sh                 # all six Revit years + tests  (about 15 s warm)
tools/check.sh 2024 2026       # two years + tests
dotnet build src/DCAccelerate -p:RevitYear=2026 -v q -nologo
dotnet test tests/DCAccelerate.Tests -v q -nologo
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

**Modules** become static classes in namespace `DCAccelerate.Lib`:

| pymep_ module | class | | pymep_ module | class |
| --- | --- | --- | --- | --- |
| annotate | `Annotate` | | lines_custom_ui | `LinesCustomUi` |
| bridge | `Bridge` | | lines_to_pipes | `LinesToPipes` |
| bridge_dialog | `BridgeDialog` | | log | `DCAccelerate.Framework.Logger` |
| bridge_revit | `BridgeRevit` | | manhole_export | `ManholeExport` |
| bridge_sync | `BridgeSync` | | merge_pipes | `MergePipes` |
| build | `Build` | | mesh | `MeshLib` |
| bulk_change | `BulkChange` | | net_param | `NetParam` |
| cad_lines | `CadLines` | | nodes_track | `NodesTrack` |
| chamber_links | `ChamberLinks` | | param_rw | `ParamRw` |
| chamber_sections | `ChamberSections` | | path | `PathLib` |
| cobie | `Cobie` | | pickui | `DCAccelerate.Framework.EnterFinishesPick` |
| cobie_revit | `CobieRevit` | | pile_sequence | `PileSequence` |
| cobie_ui | `CobieUi` | | pipe_to_family | `PipeToFamily` |
| conduit | `ConduitLib` | | pipesizes | `PipeSizes` |
| config | `DCAccelerate.Core.Config` | | place_coords | `PlaceCoords` |
| connect | `Connect` | | project_data_ui | `ProjectDataUi` |
| connect_fixtures | `ConnectFixtures` | | project_files | `ProjectFiles` |
| csv | `DCAccelerate.Core.Csv` | | replace_structure | `ReplaceStructure` |
| csv_params | `CsvParams` | | revit | `RevitUtil` |
| dashboard | `Dashboard` | | ribbon | `DCAccelerate.Core.RibbonPanels` |
| dashboard_launch | `DashboardLaunch` | | section_cut | `SectionCut` |
| dashboard_pipes | `DashboardPipes` | | sheet_setup | `SheetSetup` |
| dim_rules_ui | `DimRulesUi` | | structures_place | `StructuresPlace` |
| drainage_networks | `DrainageNetworks` | | topo_align | `TopoAlign` |
| export | `Export` | | topo_cut | `TopoCut` |
| fence | `Fence` | | update | `Updater` |
| fence_revit | `FenceRevit` | | vt_compat | `VtCompat` |
| gully_connect | `GullyConnect` | | vt_deserialize | `VtDeserialize` |
| json | `DCAccelerate.Core.Json` | | vt_schema | `VtSchema` |
| kerb_run | `KerbRun` | | vt_serialize | `VtSerialize` |
| landxml_place2 | `LandXmlPlace2` | | | |

* A function keeps its name, PascalCased word by word, leading underscores
  dropped: `get_od` -> `GetOd`, `ft2mm` -> `Ft2Mm`, `_snap_to_grid` ->
  `SnapToGrid`. Module constants keep their spelling (`PIPE_CATS`,
  `DEFAULT_SPACING_MM`). A class defined in a module keeps its name, nested
  in or next to the module's class.
* **Pure code** (no Revit, no WPF type anywhere in the signature or body)
  goes to `src/DCAccelerate.Core/Lib/<Class>.cs`. **Revit-facing code** goes to
  `src/DCAccelerate/Lib/<Class>.Revit.cs`. A module with both is one
  `public static partial class` split over the two files. Everything a
  Python test exercises MUST land in the Core half (see section 9).
* **Commands** live in ONE flat namespace: `DCAccelerate.Commands.<Name>Command`
  in `src/DCAccelerate/Commands/<PanelKey>/<Name>Command.cs` - the exact class
  and folder are given by `content/ribbon.json`. Helper classes and
  functions of a script are nested inside its command class (the namespace
  is shared by 61 commands - nothing but the command class may sit in it).
  A big script may be split into `partial` files
  (`ChamberPlansCommand.Geometry.cs`).
* **Dialogs**: `pymep_merge_pipes.xaml` -> `src/DCAccelerate/UI/MergePipesWindow.xaml`
  with `x:Class="DCAccelerate.UI.MergePipesWindow"` and a code-behind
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
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    /// <summary>Modelling > Quick Merge (port of 02b_QuickMerge.pushbutton/script.py).</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class QuickMergeCommand : DcaCommand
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

## 5. pyRevit -> DCAccelerate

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
<Window x:Class="DCAccelerate.UI.MergePipesWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" ...>
```

```csharp
using System;
using System.Windows;
using System.Windows.Controls;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using Document = Autodesk.Revit.DB.Document;      // aliases - see below
using ElementId = Autodesk.Revit.DB.ElementId;

namespace DCAccelerate.UI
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

pyMEP ran on **IronPython 2.7**. `DCAccelerate.Core.Py` reproduces it:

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
| `raise ValueError(..)`, `KeyError`, `RuntimeError`, `TypeError`, `AttributeError`, `IndexError`, `OverflowError`, `ZeroDivisionError` | `throw new ValueError(..)` ... | classes in `DCAccelerate.Core` - do not nest private copies |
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
  insertion order. Where the set's order decides a result and not just a
  listing - `min()` over a set of numbers - walk it in IronPython's order:
  `LandXmlPlace2.SetOrder` (ints and floats).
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
(`src/DCAccelerate.Core/PyIron.cs`: `DoubleOps`, `Int32Ops`, `BigIntegerOps`,
`StringFormatter`, `NewStringFormatter`, `StringFormatSpec`, `MathUtils`,
the `csv` writer; Apache 2.0) calling the same .NET methods, so they print
what pyRevit printed on the same runtime (.NET Framework 4.8 for Revit
2022-2024, .NET 8 for 2025+). `tests/DCAccelerate.Tests/PyIronGeneratedTests.cs`
holds about 40,000 cases whose expected text IronPython 2.7.12 computed on
.NET 8, and `tools/pyparity.ps1` (section 9) runs the same cases against
IronPython on either runtime.

**The two runtimes print differently, and so did pyMEP.** IronPython
itself gives another text on .NET Framework for about 1,100 of those cases,
because the .NET number formatter changed underneath it: `repr(1.115)` is
`1.115` on Revit 2022-2024 and `1.1150000000000000` on 2025+,
`str(3498151.6589)` is `3498151.6589` and `3498151.65890`. The helpers
follow on both without any switch of their own. Two spots need the runtime
looked at, both found by the parity check:

- `float("-0.0")` keeps its sign in IronPython although .NET Framework's
  parser drops it, so `PyIron.LiteralParseFloat` and `Json.Parse` put it
  back.
- `"%c"` of a long goes through the runtime's own `BigInteger` to `char`
  operator. .NET 7 and later have one; .NET Framework has none, and there
  IronPython refuses a long with a `TypeError`. `PyIron` asks the runtime
  which it is. (A long that fits 32 bits is an int to DCAccelerate - see the
  table of deliberate differences - so only larger values show it.)

**Never "correct" these towards CPython.** What looks like a bug is what
the user saw in pyMEP. Surprising cases (IronPython 2.7.12 on .NET 8, CPython 3
for comparison; the first two rows read like CPython on .NET Framework):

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

Rules that follow from it:

- `int(text)` is `Py.Int(s)` (32 bits) or `Py.Long(s)` (64 bits). Both read
  text the way IronPython's own parser does - whitespace around the number
  and after the sign, Arabic-Indic digits - and raise its two `ValueError`
  texts: `invalid literal for int() with base 10: '<repr>'` and, for a
  trailing `L` among others, `invalid integer number literal`.
- A writer whose Python calls the standard `json` module escapes DEL as
  `\u007f`; a `pymep_json` writer leaves it raw. Bridge and COBie files are
  written by the standard module, so their writers replace DEL after
  `Json.Dumps`; every other writer leaves it alone.
- `json.dumps(indent=N)` keeps `", "` in front of every line break unless
  the Python passes `separators`. Only `pymep_vt_schema` does
  (`VtSchema.Dumps` passes `itemSeparator: ","`).
- Use the Core exception classes (`ValueError`, `TypeError`, ...) and
  `Py.Hypot` / `Py.Radians` / `Py.Degrees`, never a private copy: the shared
  ones follow IronPython's formulas to the last bit (`x * (pi / 180)`, not
  `x * pi / 180`) and raise its `OverflowError` where it does.
- `tests/DCAccelerate.Tests/JsonWritersTests.cs` holds every JSON file layout
  byte for byte as IronPython wrote it; a new writer gets its case there.
- A .NET enum never equals an int in IronPython (`c.Shape == 0` is always
  False; `int(c.Shape) == 0` works), and only the int 0 converts into an
  enum argument (`note.AddLeader(1)` raises `TypeError`). Where the Python
  compares an enum with a number or passes a number for one, what
  IronPython did with it is a pyMEP bug. The two places so far
  (`get_od`'s round connector, Annotate's leader side) do what was meant
  and are in section 13.3.
- `os.path.getmtime` is `PyFile.GetMtime`: an int of whole seconds
  (IronPython's `stat` cuts the file time off). Never read a file time
  with fractions where the Python sorted, compared or stored one.
  `os.path.getsize` is a long.
- Code inside `try: ... except Exception: pass` is where pyMEP fails
  without anybody noticing: a name Revit does not have, an argument
  IronPython will not convert, a format an int refuses. Check what the
  block really did under IronPython before porting what it was meant to
  do; when the two differ it is a pyMEP bug, and section 13.3 says how
  those are handled.
- `el.Name` cannot be read under IronPython on an element type, a room,
  space or area, a form, an array or an HVAC zone: those classes declare
  `Name` again with a setter only, so the plain read raises
  `AttributeError` and `getattr(el, "Name", d)` gives `d`. Where the
  Python reads `.Name` bare on something that can be one of them, pyMEP
  got the error or the fallback; DCAccelerate reads the name. Section 13.3
  lists the places and what a real name changed in each - reading it is
  not always the whole fix (a wall instance's `Name` is its type's name,
  families share type names). `Element.Name.GetValue(el)` and
  `Element.Name.__get__(el)` do read the name in pyMEP too.
- A Python long - a whole number past 32 bits - handed to a .NET method
  with an `int` and a `double` overload goes to the double one:
  `Parameter.Set(int(v))` becomes `Set(double)` there, which Revit refuses
  on an Integer parameter. DCAccelerate refuses such a number with its reason
  before the write (section 13.3).

Deliberate differences - the only places DCAccelerate does not follow
IronPython:

| case | IronPython | DCAccelerate | why |
| --- | --- | --- | --- |
| an int or long with a float presentation and a precision: `"{:.3f}".format(5)` | `ValueError: Precision not allowed in integer format specifier` | `5.000` (formats `float(n)`; `{:.2d}` still raises) | a C# argument typed `int` may have been a float in pyMEP; the two pyMEP cases that hit it (Place Pipes' rescue dialog and Place Structures' "No georeference" alert, whole-number origin) are bugs nobody wants kept |
| JSON with `ensure_ascii=True` and non-ASCII text | crashes | escapes `\uXXXX` as CPython / `pymep_json` do | pyMEP's own writer (`pymep_json`) already works around the crash |
| JSON object key order | dict hash order | insertion order (`JObj`), or sorted with `sort_keys` | files are equal in content, not in key order; everything pyMEP reads back is order-free |
| `System.Int64` values (`ElementId.Value` on Revit 2024+) | repr `5L` | an `int` when it fits 32 bits, a long (`L`) past it | the C# type does not say whether the Python value was an int or a long |
| `float32` / `decimal` arguments | `SingleOps` / `Decimal` formatting | converted to the double with the same shortest text | pyMEP never formats them |
| `int(text)` past 64 bits (`Py.Long`), past 32 bits (`Py.Int`) | a long of any size | `ValueError` with the invalid-literal text; a .NET `OverflowException` from `Py.Int` | no stored id or count in pyMEP's data is that large; ids are read with `Py.Long` |
| `float(None)` | `SystemError` (a .NET null reference) | `TypeError` | every caller catches `Exception`; the text is never shown |
| number formatting culture | the thread culture in a few `ToString()` calls | invariant | a German Windows must print `1.5` |

`Py3` (`Py3.Repr`, `Py3.Str`, `Py3.Round`) is the CPython 3 behaviour
(shortest round-trip repr, half-even rounding) - only for code ported from
CPython 3 scripts (`conduit_analysis/`), never for IronPython code.

## 8. Names on screen: pyMEP -> DCAccelerate

The product is called **DCAccelerate** on screen; **data keeps its pyMEP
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
* Two wordings keep the name pyMEP because they mean the other product:
  "older pyMEP" (a model or file made by an earlier pyMEP has no recorded
  original, a different layout, ...) and "pyMEP v1.2.3" - a three-part
  version is pyMEP's, DCAccelerate's have two parts (the import log names the
  version that wrote the file). `Brand.Text` leaves both alone;
  `tests/DCAccelerate.Tests/FrameworkCoreTests.cs` holds the cases.

## 9. Tests

* Port every test of the matching `tests/test_*.py` one to one into
  `tests/DCAccelerate.Tests/<Class>Tests.cs` (xUnit; same cases, same expected
  values, test names carried over in PascalCase or snake_case). The code
  under test therefore has to live in `src/DCAccelerate.Core`.
* Two of pyMEP's test files have no counterpart because the compiler does
  their job here: `test_defined_names.py` (a name used but defined nowhere
  is a build error in C#) and `test_wpf_imports.py` (the order in which a
  script imports WPF does not exist as a problem).
* Many Python tests pull pure functions out of Revit-importing modules /
  scripts by AST. Port those functions into the Core half of the module;
  for helpers that live in a *script*, create
  `src/DCAccelerate.Core/Lib/<Name>Logic.cs` (`public static class <Name>Logic`,
  namespace `DCAccelerate.Lib`) and have the command call it.
* Where a Python test drives Revit-facing logic through a fake object
  (duck typing), write that logic against a small interface in Core, give
  it a thin Revit adapter in `src/DCAccelerate`, and port the test with a fake
  implementation.
* `python3` (with numpy) is installed and the Python sources import fine
  outside Revit for the pure modules: use them to produce golden values
  for extra differential checks where a module has little test coverage.
  Remember CPython 3 differs from IronPython 2.7 (`round`, `/`, `str` of
  floats) - the port follows IronPython.
* **Golden doubles**: compare a computed double with a golden value through
  `Ulp.Same(expected, actual)` / `Ulp.IsSame` (tests/DCAccelerate.Tests/Ulp.cs),
  never by comparing bits yourself. `sin`, `cos`, `atan2`, `pow` and their
  relatives come from the platform's maths library, and Windows and Linux
  disagree in the last digit for some inputs; the tests run on both. The
  helper is exact on Linux, where the golden values are made, and allows
  about nine significant digits elsewhere.
* Tests touching `Config` / `Updater` statics or `%APPDATA%` go in
  `[Collection("config")]` and use `ConfigSandbox`.
* `tools/check.sh` must end with all six years building and every test
  passing.
* **Number text against IronPython itself**: `tools/pyparity.ps1 -Framework
  net48|net8.0` hosts IronPython 2.7.12 on that runtime
  (`tools/PyParity/Host`), lets it compute the expected text of every case
  of `tools/PyParity/gen.py`, and runs the Core helpers against them
  (`tools/PyParity/Check`). It ends with "IronPython parity on <framework>:
  N cases, M differences" and fails unless M is 0. net8.0 runs anywhere
  (`pwsh tools/pyparity.ps1 -Framework net8.0`); net48 needs Windows, and
  the build server runs both on every push. A new case goes into `gen.py`;
  `PyParityHost gen.py tests/DCAccelerate.Tests/PyIronGeneratedTests.cs --xunit`
  on .NET 8 then rewrites the checked-in tests. IronPython is restored for
  these two programs only - nothing of it ships.
* **Dialogs** have a check of their own on Windows, `tools\uismoke.ps1`
  (the build server runs it): `tests/DCAccelerate.UiSmoke` loads each year's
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
  anything under `Framework/`, `src/DCAccelerate.Core/*.cs` (the top level),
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
  `%APPDATA%\DCAccelerate\versions\<name>`, and
  `%APPDATA%\DCAccelerate\current.txt` names the one Revit starts.
* Revit's manifest names `DCAccelerate.Loader.dll` (`src/DCAccelerate.Loader`), which
  reads that file, loads `bin\R<year>\DCAccelerate.<version>.dll` from the
  version folder and calls `DCAccelerate.Framework.App`. If that version does not
  start it tries the others, newest first.
* `Updater` (the port of `pymep_update`) keeps pyMEP's flow and messages -
  resolve the newest release, download, verify, deploy - but "deploy" means
  a new version folder plus moving the pointer, and "reload pyRevit" became
  switching the ribbon over in the running session (`App.SwitchTo`) or
  restarting Revit.
* The loader is frozen: see `CLAUDE.md` before touching it.
* Up to v1.2 the product was called DCForge, and a copy installed under
  that name is carried across rather than left behind. Its loader only
  starts `bin\R<year>\DCForge.<version>.dll` with the class
  `DCForge.Framework.App`, so every package holds that assembly beside the
  add-in (`src/DCAccelerate.Handover`: it starts the DCAccelerate build next to it,
  nothing else), and its Install Update only sees a release that carries
  `DCForge.zip`, so every release carries the package under that name as
  well. A copy that came across this way runs from DCForge's folder;
  `Updater.RunningFrom` is told so at start-up and the updater then
  installs later versions there too. The setup removes DCForge and puts
  everything under DCAccelerate's own names. `CLAUDE.md`, "The name before this
  one", says what has to be kept for this to go on working.

`installer/README.md` describes the setup and the build; `CLAUDE.md` the
release flow.

## 13. Differences from pyMEP

Everything below was checked against the code as it is now. Number text,
JSON text and the other IronPython runtime quirks are section 7.1, not
repeated here. Groups follow the ribbon (`content/ribbon.json`); "All
tools" comes first and the console tool outside the ribbon last.

What was compared mechanically and found identical: the 20 panel titles,
the 61 button titles and authors, the order of panels and buttons (the
order pyMEP's startup hook sorted the tab into), all 37 dialog layouts
apart from the root line carrying `x:Class`, and all 118 icons (byte for
byte). The three bundled HTML pages differ only where visible text names
the product.

### 13.1 Left behind on purpose

These served pyRevit or the external Python and mean nothing in a
compiled add-in. Of pyMEP's 2004 Python functions, the ones listed here
are the only ones without a C# counterpart.

**All tools**

* The `sys.modules` purge at the top of the scripts (pyRevit reload
  plumbing), `XAML_PATH` / `__file__` lookups of dialog files, and the
  `__title__` / `__author__` / `__doc__` module globals (the ribbon reads
  `content/ribbon.json`).
* API fallbacks that only ran on Revit 2021 and older: `DisplayUnitType`,
  `UnitType`, `LabelUtils.GetLabelFor`, `FormatOptions.DisplayUnits`, the
  `ParameterType` / `BuiltInParameterGroup` branches where every built year
  takes the `SpecTypeId` / `GroupTypeId` one, `doc.Create.NewFloor` and
  similar. Where the Python's `try` / `hasattr` chose per year, the C#
  chooses at compile time (section 10).
* pyMEP's `test_defined_names.py` and `test_wpf_imports.py` (section 9).
* The startup hook (`startup.py`, `_reorder_pymep_panels`). DCAccelerate builds
  the tab in the hook's order directly; its other job, turning named stack
  buttons into big icon-only ones, is `RibbonBuilder.DressIconOnly` at the
  first idle. `RibbonBuilder.ReorderPanels` runs only after an update has
  switched a running session over (`App.SwitchIn`).

**Setup**

* Settings: the "conduit_analysis folder" and "Python executable" fields
  and their keys `script_folder` / `python_exe` (`get_script_folder`,
  `get_python_exe`, `on_browse_script`). Nothing runs an external Python.
  The keys stay in a shared settings file untouched.

**Electrical - Encasement**

* Everything around starting `run_analysis.py` as a process: reading the
  Python and script-folder settings, the "conduit_analysis folder is not
  set" and "run_analysis.py not found" alerts, the "Python:" / "Script:"
  log lines, the "### ERROR launching Python" branch, `_collect_stderr`,
  and `run_analysis.parse_args` (argparse; `ConduitAnalysis.Options` holds
  the same defaults). See 13.2 for what replaces them.

**Chamber Drawing Setup - Sheets Full Pipeline**

* `_panel_dir`, `PANEL_DIR` and the `STEP_*` script paths: the steps are
  `RunStep(new XCommand())` (section 5), not `exec` of another script.

### 13.2 Deliberate differences

**All tools**

* Product name. pyMEP shows "pyMEP"; DCAccelerate shows "DCAccelerate" in the tab,
  captions, messages, the output window, the log and transaction names
  ("pyMEP: Bulk change ..." reads "DCAccelerate: Bulk change ..."), through
  `Brand.Text` (section 8). Data names stay pyMEP's so both products work
  on the same models and files. The consequence for text that meant the
  real pyMEP is in 13.4.
* The windows pyRevit provided. The alert, the list picker, the option
  switch, the text prompt, the progress bar and the output window are
  DCAccelerate's own (`Forms`, `Output`, section 5): pyRevit is GPL and none of
  its code, layouts or style sheets is copied. They take the same
  arguments, show the same texts and return the same values. Their look
  follows pyRevit's without being a pixel copy - most visibly the output
  window, which lays out the same Markdown, tables and clickable element
  links with WPF text instead of an HTML page, so fonts and spacing differ
  a little. The tools' own dialogs are pyMEP's XAML unchanged.
* Seven tooltips are reworded because the original would now be untrue:
  Settings (no Python executable), Install Update (the DCAccelerate package and
  releases), Encasement (no external `.py`, no "Requires Python 3 with
  numpy"), Quick Merge ("the output report"), Angled Kerb and Flat Kerb (no
  "IronPython 2.7", years up to 2027), Chamber Plans (no XAML file name,
  no IronPython ASCII note).
* Where pyMEP crashed with a traceback on a value it formatted, DCAccelerate may
  show the alert instead: an integer formatted with a precision prints as a
  float (section 7.1). Visible in Place Pipes' "No usable survey transform"
  rescue dialog and Place Structures' "No georeference" alert when the
  export's origin easting / northing is a whole JSON number: pyMEP failed
  with `ValueError: Precision not allowed in integer format specifier`.
* Exceptions keep their kind and the branch they take; a few values pyMEP
  would have crashed on are now read leniently, listed per tool below.
  All of them need a hand-edited or damaged file or settings value.
* A JSON file that starts with a byte-order mark is read (`PyFile.Read`
  drops the mark). pyMEP read the settings file and the fence, node,
  line, chamber-link and project-file registries with plain `open()`;
  IronPython's `json.load` failed on the mark and the tool carried on as
  if the file were empty. For `fences.json` that meant Update Fence found
  nothing recorded, and the next Place New Fence or Fence Network wrote
  the file anew with only its own record. pyMEP never writes the mark;
  only a file saved by hand in an editor that adds one has it.

**Setup**

* Install Update. pyMEP downloaded a zip of the repository (latest
  release, else the newest tag, else the default branch) over its
  extension folder and reloaded pyRevit. DCAccelerate installs the newest
  release that carries `DCAccelerate.zip` into a version folder of its own
  (`%APPDATA%\DCAccelerate\versions\<name>`), moves the pointer Revit's loader
  follows, and switches the running session over, or the next Revit start
  does (section 12). There is no default-branch fallback: a branch holds
  sources, not a build. A compiled DLL cannot be replaced while Revit has
  it loaded. A package with nothing in it that the installed loader could
  start for the running Revit is refused before anything is changed
  ("this version has no build for Revit <year>").
* The update repository is read from the settings key
  `dcaccelerate_github_repo` (`Config.GITHUB_REPO_KEY`), not pyMEP's
  `github_repo`: the settings file is shared and the two products update
  from different repositories. A saved value naming pyMEP's repositories
  (`Config.LEGACY_GITHUB_REPOS`) reads as DCAccelerate's default, and so does
  the address the repository had while the product was called DCForge.
  A value saved under that time's key, `dcforge_github_repo`, is read
  while the new key is not set. When the built-in address does not answer,
  the repository is looked up under its former name
  (`Updater.FallbackRepo`), which GitHub keeps answering for.
* Project Setup: a config naming a method of an enum ("equals") for a
  classification or detail level is reported as unknown; pyMEP looked it
  up in `dir()` and failed later with a TypeError
  (`ProjectSetupLib.EnumMember`).
* A settings file whose content is valid JSON but not an object (`[]`)
  counts as empty (`Config.LoadSettings`); pyMEP handed the list on and
  every tool crashed at its first `settings.get`.
* Project Files: Open and the folder button work in every year
  (`ProjectFilesWindow.StartProcess` starts the file through the Windows
  shell). pyMEP called `Process.Start(path)`, which goes through the
  shell on .NET Framework only: on Revit 2025 and later it showed
  "Couldn't open it: ..." / "Couldn't open the folder: ..." instead.

**Electrical - Encasement**

* The conduit analysis runs in-process (`EncasementLogic.RunAnalysis` ->
  `ConduitAnalysis.Run`) instead of `python run_analysis.py`. Its stdout is
  shown under "### Script output" as the process output was; an exception
  counts as a failed process (exit 1, the traceback under "### stderr").
  The folder is passed as it is, not with trailing backslashes stripped
  (that only served command-line quoting). Outputs go to the export folder,
  as they did through the child's working directory. No Python or numpy
  needs to be installed.

**Civil 3D Conversion**

* Open Project Data / New Data: the dashboard page is the one in the installed
  version's `content\dashboard\` (`Config.DashboardDir`); an update
  replaces it with the version, instead of a file dropped into the
  extension.
* Place Pipes: layers are sorted by their text in lower case; a layer that
  is not text (`"layer": 5`) sorts by its `str()` where pyMEP crashed. The
  Coordinates combo shows "DCAccelerate Settings offsets ..." as Place
  Structures' does.
* Place Structures: a layer that is not text is held as its `str()`
  (pyMEP crashed on `.lower()` later); a description that is not text is
  not written to Comments. The Coordinates combo shows "DCAccelerate Settings
  offsets ..." but saves pyMEP's text in `place_structs_defaults.coords`,
  so the remembered choice stays shared.

**Pipe Networks**

* Lines to Pipes / Update Pipes: record entries of the wrong JSON type
  (`line_pipes`, `fitting_lines`, `custom_slopes` not objects,
  `fitting_uids` not a list) count as empty, and non-text uids are ignored
  (`LinesToPipesLogic.RecordObj` / `RecordArr`). pyMEP iterated them and
  failed inside a `try` or with a traceback.
* Connect Inflow: a stored `collector` in `node_branches.json` that is not
  text is skipped when collecting the names in use; pyMEP crashed in
  `next_collector_name`.

**Networks**

* Drainage / Apply Edits: a record's collector, an edit's network name or
  node label that is not text is read through `str()`; non-text
  `node_uids` entries are ignored for membership. pyMEP raised at various
  points.

**Fencing**

* Fence Configs: "this is not a pyMEP fence settings export" (a file
  without the `_pymep` marker) reads "... DCAccelerate fence settings export";
  the marker itself is data and unchanged.
* Place New Fence / Update Fence / Fence Network: equations (top of
  concrete, parameter assignments) are evaluated by a Python 2 expression
  interpreter written for DCAccelerate (`Fence.PyExpr`) instead of Python's
  `eval`; see 13.4 for its limits.

**Chamber Drawing Setup**

* Sheet Setup (headless, from the pipeline): `scale` must be a whole
  number (`SheetSetupLogic.ScaleValue`, ValueError otherwise); pyMEP
  passed anything to `View.Scale`. The pipeline always passes one.
* Sheets Full Pipeline, step 4: an id from Create Sections that does not
  resolve to a view is dropped; pyMEP passed it on to Dimension Section.
  The ids always are views.
* Sheets Full Pipeline: were a step ever to leave its own transaction
  open, DCAccelerate would roll back that transaction and keep the pipeline's
  transaction group; pyMEP lost the whole group. No step does.

**Parameters**

* CSV to Parameter: a CSV with a UTF-16 big-endian byte-order mark is read
  big-endian, as the Python code intends (`CsvParams.DecodeBytes`).
  IronPython's own codec ignored that mark and produced garbage.
* Bulk Change: remembered schedule, category, family, type and column
  values in the settings are used only when they have the expected JSON
  type; anything else is ignored instead of failing.
* CSV to Parameter: a remembered CSV path (`csv_params_csv`) that is not
  text is ignored when the dialog opens; pyMEP failed in
  `os.path.isfile`.

**Project Data Transfer**

* Export Project Data: `pymep_version` (the key name is data) holds
  DCAccelerate's version (`Config.GetLocalVersion()`), and is left out when that
  is empty, as pyMEP left it out when its `version.txt` could not be read.
  Only `schema_version` is checked on import, so both products read each
  other's files.
* Import Project Data: an empty file is refused with "... (re-export it
  with pyMEP)" (`ImportProjectDataLogic.EMPTY_FILE`) instead of "re-export
  with pyMEP v1.145.0 or newer", which would show a DCAccelerate version that
  never existed.
* Import Project Data: the inner transactions are disposed, so an
  exception mid-import rolls the open transaction back and the group
  rollback succeeds. In pyMEP the open transaction made the group rollback
  fail (silently) and Revit cleaned up. The traceback still reaches the
  output window.
* Import Project Data: a file that is not UTF-8 is read as Latin-1
  (`PyFile.Read`) instead of failing with "could not read".
* Import Project Data: in the name-mapping window a row without a name
  (a file `validate_document` already reports) counts as "" for the search
  box; in pyMEP the search stopped filtering at that row.

**COBie**

* COBie Uniclass: a rule set containing an accented Latin-1 letter is
  saved with `\u00XX` escapes (section 7.1); IronPython's `json.dumps`
  crashed and left an empty rules file. A rules file starting with a
  byte-order mark is accepted.

**Bridges**

* Code that called plain `json.dumps` on non-ASCII text crashed in pyMEP;
  DCAccelerate escapes it (section 7.1).

### 13.3 pyMEP bugs fixed here

pyMEP has each of these bugs today. DCAccelerate v1.0 reproduced them on
purpose; v1.1 fixed them at the owner's word, in DCAccelerate only, so here the
two products differ by design. Each entry says what DCAccelerate does, what
pyMEP does, and where the code is. Where a fix needed something the Python
gives no answer for - a rule, a wording - the entry says so: that part is
DCAccelerate's own and has no script to be compared with.

A bug found in pyMEP later is still not fixed silently. Reproduce it, list
it at the end of this section under "Kept as pyMEP has it" and leave the
decision to the owner.

**Civil 3D Conversion**

* Create Pipe Sizes, Place Pipes: a size Revit refuses is logged with
  Revit's own reason after "FAILED -". pyMEP caught the failure of the
  5-argument `MEPSize` constructor and retried with three arguments, a
  constructor no Revit year has, so the line always read "FAILED -
  MEPSize() takes exactly 5 arguments (3 given)". `PipeSizes.MakeMepsize`
  (`src/DCAccelerate/Lib/PipeSizes.Revit.cs`).
* Create Pipe Sizes: the picker opens with every size ticked, as the log
  line before it says ("All are pre-selected in the picker"). pyMEP shows
  them unticked. `CreatePipeSizesCommand.Run`.

**Drainage**

* Gully to MH closes its log when the run ends, and when a prompt or the
  point pick is cancelled: the log file is released and the output window
  follows the auto-close and never-show settings like every other tool's.
  pyMEP's script never calls `log.close()`, so its window always stays
  open. `GullyToManholeCommand.Run`, `AskNum`.

**Networks**

* Apply Edits: an edits file without a `saved` stamp is known by its file
  time in whole seconds ("mtime:1785319200"), so it is applied once and
  reported as already applied until the file changes. pyMEP's fallback
  `"mtime:{:.0f}".format(os.path.getmtime(path))` raises inside its `try`
  (IronPython's file time is an int and `{:.0f}` refuses an int), the file
  gets no stamp and is applied again on every run. The dashboard writes
  `saved` on every save, so only a hand-made file gets here.
  `DrainageNetworks.EditsStamp`.

**Topography**

* Cut Toposolid on Revit 2022 and 2023 stops, once the selection has
  passed its checks, with the alert "This version of Revit has no
  Toposolids. / Cut Toposolid works in Revit 2024 and later." - DCAccelerate's
  wording. pyMEP on 2022 stops with the traceback "'type' object has no
  attribute 'OST_Toposolid'"; on 2023, where the category exists and the
  element does not, it asks for a Toposolid to be picked and refuses
  whatever is picked. `CutToposolidCommand.AllToposolids` (null below
  2024).
* Cut Toposolid loads each void family, activates its type, places the
  cutter and cuts inside the one transaction named after the element; the
  family document is built, saved and closed before it, with nothing open
  in the model. A failure while loading or activating rolls the element
  back and counts as "family build failed", one while placing or cutting
  as "cut failed", and the undo list keeps one entry per element. pyMEP
  loads the family and activates its type with no transaction open in the
  model. Revit takes changes to a model only inside a transaction, so
  there every element is expected to end in "family build failed (...)";
  nobody has run either product's tool in Revit yet (the checklist asks).
  `TopoCut.CutToposolidFromElements`, `SaveFamilyDoc`, `LoadSavedFamily`.

**Fencing**

* Fence Network records a network modelled on LINKED terrain: the record's
  `terrain_uid` is `FenceRevit.TerrainUid(terrains[0])`, "linkUid::
  elementUid" as Place New Fence stores it, and Update Fence finds the
  terrain again through the link. pyMEP reads `terrains[0].UniqueId`,
  which a (link, element) pair does not have: the log says "! could not
  record the network for updates: 'tuple' object has no attribute
  'UniqueId'" and Update Fence never sees that network.
  `FenceNetworkCommand.Run`.
* Update Fence keeps a fence's posts when it cannot rebuild it. A single
  fence has its post, foundation and end families resolved, and the
  "places nothing" check made, before the old posts are deleted. A network
  has its posts deleted and is re-modelled inside one sub-transaction,
  rolled back when the rebuild stops with a ValueError (the sanity cap, no
  line mapped to a configuration). The row reads "failed" with the same
  reason as before; posts and record stay as they were. pyMEP deletes
  first, so "failed" leaves the record pointing at posts that are gone.
  `UpdateFenceCommand.Run`.
* Update Fence: a network row planned as "SUPERSEDED" is processed as
  superseded (`Row.Superseded`). pyMEP tests `row.get("superseded_by")` for
  truth, so when the record kept has id 0 or none the stacked network is
  rebuilt a second time. DCAccelerate's own addition, for registries only a
  hand edit can produce: a superseded record that shares its id with the
  record kept is not dropped by that id, which would take the kept record
  with it (`UpdateFenceLogic.DropSuperseded`).

**Chamber Drawing Setup**

* Sheets Full Pipeline: the chamber list shows every chamber when the
  dialog opens. pyMEP leaves it empty until a type is ticked or the Mark
  search is typed in. `SheetsPipelineWindow` constructor (`FillChambers`).
* Dimension Section reads where a string's references sit back off the
  string (`DimensionSectionCommand.RefPositions`). pyMEP's `_ref_positions`
  hands 3-tuples to functions that read `pt.X` and always returns `[]`, so
  there the two things built on it never act. Here they do:
  * the rule option "only planes within the chamber's visible outline"
    drops the planes more than 100 mm beyond the chamber's visible box and
    remakes the string without them; the row ends ", outside the outline:
    z5";
  * when a chamber's planes have no readable geometry, the throwaway
    dimension through them gives the extent, and the report note says
    "probe".

  None of this code had ever run, and three things in it are DCAccelerate's
  own, because the Python as written would have given wrong strings:
  * segments are put in order along the dimension line before they are
    chained (`ChamberSections.PositionsFromSegments`); the Python takes
    them as Revit lists them, which need not be along the line;
  * positions are matched to planes by rank, numbers rising with position
    as the Python assumes (z1 lowest, x1 leftmost) - unless the first and
    last plane's own geometry shows the numbers falling across this view,
    a section looking the other way; then the rank is counted from the
    other end (`DimensionSectionLogic.OutsidePlanes`);
  * when fewer than two planes are left inside the outline the row says
    so at once ("NOT created - fewer than two planes left inside the
    outline"). The Python goes on to try the string the other way up - a
    vertical one for x and y planes, a horizontal one for z planes - with
    every plane again, and reports whatever Revit says to that.

**Parameters**

* CSV to Parameter labels a room, space, area or HVAC zone with its name
  in the preview. pyMEP's `element_label` reads `el.Name`, which
  IronPython cannot read on them (section 7.1), and shows "element".
  `CsvToParameterCommand.ElementLabel`.
* Bulk Change and CSV to Parameter show the name of a room, space or area
  held in an element-id parameter; pyMEP shows "". Types are named by
  their own name as well, the same text their type-name parameter gave.
  `ParamRw.ElementName`.
* Bulk Change and CSV to Parameter: a whole number outside 32 bits for an
  Integer parameter is refused before anything is written, with "too
  large for an Integer parameter" or "too small for an Integer parameter"
  (DCAccelerate's wording) in the CSV preview and the cell check. pyMEP
  attempts the write and reports "Set refused": `int(v)` is a long there,
  IronPython hands a long to `Parameter.Set(double)`, and Revit refuses a
  double on an Integer parameter. `CsvParams.ToInteger`.

**Project Data Transfer**

* Export Project Data on Revit 2024 and later writes filters with a rule
  on a built-in parameter, exactly as 2022 and 2023 write them (the
  parameter's enum name). pyMEP skips each such filter there with "'Int64'
  object has no attribute 'IntegerValue'". `VtSerialize.ParamIdentity`.
* Filter rules that point at a type, room, space or area are exported and
  resolved; pyMEP skips the filter on export ("id rule target N has no
  name") and never resolves a reference to a type, because both read
  `el.Name` (section 7.1). `VtSerialize.ElementRef`,
  `VtDeserialize.ResolveElementRef`. With real names the Python's lookup
  as written would pick wrong elements - a wall carries its type's name,
  families share type names - so the rest is DCAccelerate's own:
  * a reference to a type also carries `"family"`, the type's family name
    (`VtSerialize.ElementRefOf`). The key is new; references to anything
    else are written as before, and pyMEP ignores a key it does not know;
  * a reference with `family` is looked up among the types only; one
    without, among the instances and then, when it names a category,
    among that category's types by name;
  * an element matches only when it would itself be written as that
    reference (`VtDeserialize.ElementRefMatches`): a reference without a
    category matches only elements without a built-in category, and one
    whose category this Revit does not know matches nothing. pyMEP scans
    every element by name in both cases;
  * only a single match resolves. None, or two of one name, leaves the
    rule target unresolved ("no element named '...' in category ...") as
    a missing one is. pyMEP takes the first it meets.

  For what pyMEP could export - levels, phases, materials and the like,
  whose names are unique in their category - the result is the same as
  pyMEP's.
* Import Project Data: the mapping window's "n of m redirected" count
  follows the combos. pyMEP counts once, when the window opens.
  `MapListWindow.RefreshCount`.

**Annotate**

* Annotate gives every label its leader. pyMEP leaves a label bare when
  its leader should leave the right-hand side of the text - a label
  placed to the left of its bank, and every label on an exactly
  horizontal run: the script imports `TextNoteLeaderType`, a name Revit
  does not have, falls back to the ints 0 and 1 for the two sides, and
  IronPython turns only the int 0 into an enum argument, so `AddLeader(1)`
  raises `TypeError` into the `except` around it. Here both sides add a
  straight leader ending at the bank; the label is placed where pyMEP
  places it. `AnnotateCommand.Run`.
* Annotate attaches leaders at the middle of the label's text
  (`LeaderLeftAttachment` / `LeaderRightAttachment` =
  `LeaderAtachement.Midpoint`). pyMEP's block for it names
  `LeftAttachment` / `RightAttachment` and `Midline`, which Revit does not
  have; it fails inside its `try` and the leader leaves the text where
  the text type puts it. `AnnotateCommand.Run`.
* Annotate, Pipe End Elev and the pipework export behind Encasement: an
  element without an outside-diameter value takes the diameter of its
  first round connector, as `get_od` means to. pyMEP compares
  `Connector.Shape` with the int 0, which IronPython never finds equal
  (section 7.1), and has no diameter for it. Most visible in the fittings
  CSV, whose `OD_mm` is now filled for fittings without an "Outside
  Diameter" parameter. `RevitUtil.GetOd`.

**Conduits**

* Pipes to Conduits creates the missing conduit sizes, so each conduit
  takes its pipe's own size. pyMEP calls `ConduitSize` with five arguments
  where Revit's constructor takes six, logs "could NOT create X mm:
  ConduitSize() takes exactly 6 arguments (5 given)" for every size and
  snaps the conduits to the nearest existing one; behind that, `AddSize`
  returns nothing, so even a working constructor would be reported
  "refused (AddSize returned False)". The sixth argument is the bend
  radius, which the script never names, so the rule for it is DCAccelerate's
  own: the bend radius of the standard's size with the nearest outer
  diameter (the smaller on a tie), scaled by the ratio of the outer
  diameters; six times the outer diameter when the standard has no size
  to scale from (`ConduitLib.BendRadiusFor`, `BEND_RADIUS_FACTOR`). A size
  Revit refuses is still listed under "Sizes refused" with Revit's
  reason. `PipesToConduitsCommand.Run`.

**COBie**

* COBie Uniclass decodes the Uniclass CSV tables as UTF-8 and drops a
  leading byte-order mark; a file that is not valid UTF-8 is read one
  character per byte, which is what pyMEP does to every file. In pyMEP
  UTF-8 titles come out garbled and a file starting with a byte-order mark
  is skipped ("no Code / Title columns"). `Cobie.ParseTableCsv(byte[])`,
  `CobieRevit.LoadTables`.
* COBie Uniclass: a parameter name with a character above U+00FF gets a
  stable GUID too. pyMEP hashes a name one byte per character and cannot
  hash such a name; the error is swallowed and Revit picks a GUID that
  differs from project to project. The derivation is DCAccelerate's own: the
  lower-cased name as UTF-8, hashed in a second namespace,
  `uuid5(namespace, "utf-8")`, which cannot repeat a GUID of the first.
  Every other name keeps exactly the GUID pyMEP gives it. A shared
  parameter file that already defines such a name keeps the GUID it has.
  `Cobie.ParamGuid`.
* COBie: a whole number outside 32 bits for an Integer parameter fails
  with "'<value>' is too large for an Integer parameter" (or "too
  small"; DCAccelerate's wording). pyMEP reports a bare "Set refused", for the
  reason given under Parameters. `CobieRevit.WriteText`.

**Site**

* Element Coordinates and Move to Coordinates label a room, space or area
  with its category and name ("Rooms - Office 101"). pyMEP shows the
  category alone: `_label` reads `el.Name`, which IronPython cannot read
  on them. `ElementCoordinatesCommand.Label`,
  `MoveToCoordinatesCommand.Label`.

**Bridges**

* Build / Update Bridges: when `Floor.Create` fails for the deck, the
  deck result carries Revit's own message. pyMEP falls back to
  `doc.Create.NewSlopedFloor`, which no built year has, and reports
  "'Document' object has no attribute 'NewSlopedFloor'". Should
  `Floor.Create` return nothing without failing, the message is "Revit
  made no deck floor" (DCAccelerate's wording). `BridgeRevit.CreateDeck`.

**Kept as pyMEP has it**

* Gully to MH: the script's name test reads the element's name, its
  family's name and - which fails under IronPython and is swallowed - its
  type's name. v1.0 listed that as a bug ("never sees the type name"). It
  is not one: a placed family's own name is its type's name, so the type
  name is the first part of the text in both products. Reading it a
  second time would only add matches across the joins (a type starting
  "FG..." after the family name would read as " fg", a gully). Left as it
  is. `GullyConnect.NameBlob(Element)`.

### 13.4 Not reproduced exactly

**All tools**

* Error text. Where pyMEP printed `str(ex)` of an exception, DCAccelerate
  prints `ex.Message`. For Revit and .NET exceptions that is the same
  text. It differs where the Python raised a Python-native error on bad
  data (`AttributeError`, `TypeError`, IronPython's `IOError` "[Errno 2]"
  prefixes, the json module's parse messages): the step that fails and
  what is rolled back are the same, the wording is .NET's or `Json.Parse`'s.
  Where a message shows `type(ex).__name__`, `Py.ExcName(ex)` gives the
  name IronPython showed (`Exception` for a Revit API exception,
  `SystemError` for an invalid operation or a null reference, `ValueError`
  for a bad argument). Only damaged files, settings or models reach these.
* Order. IronPython 2.7 iterates dicts and sets in hash order, not
  insertion order. Lines to Pipes, Update Pipes, Merge Pipes and Match
  Sections emulate it for int and long keys (`LinesToPipes.IpyDictOrder`,
  `MergePipes.IpyKeyOrder`), and the routing sizes a diameter snaps to
  are walked in the set's order (`LandXmlPlace2.SetOrder`: Place Pipes,
  Gully to MH, Connect Fixtures and the tools built on them); everywhere
  else DCAccelerate uses first-seen order. Visible only in ties:
  * names equal apart from letter case, in a list sorted by lower case
    (Family at Pipe Top's categories and families, Connect Inflow's
    workset list, Align to Topo's types, Bulk Change's families / types /
    parameters, Pipe Dia+Slope's worksets, Copy CAD Lines' styles and
    layers, Place at Coordinates' categories, the node / type pickers of
    the drainage tools);
  * two candidate types with the same label (Sheets Full Pipeline, Create
    Sections), two chamber marks of the same length matching one view
    name (Sheet Setup, Sheets Full Pipeline);
  * Drape Floor's "they landed on:" categories with equal hit counts;
  * equally frequent "Why some failed" reasons (Copy CAD Lines), which of
    `obstacle_x` / `obstable_x` wins when both hold values (Export
    Manholes);
  * the order of notes: Import Project Data's "subcategory not in this
    model" notes and its view-range planes (file order), the order ids are
    deleted or listed as kept by Delete / Update Bridges, the key order of
    `members` in `bridges.json`.
* Python ints have no size limit; here they do. Integers longer than 64
  bits are "not a number" where Python carried on with a long: Sheet
  Setup's scale, plane numbers, Sheets Full Pipeline's number fields, pile
  marks (more than 18 digits), a Collection or BendIdx number beyond 32
  bits in Encasement's bends CSV (the run ends in "Build Connections
  failed").

**Electrical - Encasement**

* The analysis is pyMEP's CPython 3 code (`conduit_analysis/`) and follows
  CPython 3.12+ (`Py3`, `ConduitAnalysis.Num`): float sums are
  Neumaier-compensated as in 3.12+, so an older Python could differ in the
  last bit of a bend-radius average (not visible in the 2- and 4-decimal
  CSVs).
* Input CSVs are read as UTF-8 (byte-order mark kept as Python's utf-8
  codec does) with Latin-1 for bytes that are not UTF-8; the chain-order
  and centreline CSVs are written UTF-8. The Python used the Windows
  locale code page. Differs only for non-ASCII element or type names.
* Output lines end in "\n"; the child process on Windows wrote "\r\n". The
  Markdown and the log read the same.

**Pipe Networks**

* Merge Pipes: an element id beyond 32 bits falls back to insertion order
  in the emulated dict order (IronPython hashed it as a long).
* Lines to Pipes: a style slope written with non-Latin digits (`\u0663`)
  is not read as a number; IronPython's `float()` took it.

**Networks**

* Apply Edits: when one network edit reshapes two or more main lines, the
  branches are rebuilt in file order instead of IronPython's dict order of
  the rebuilt lines. Each branch is rebuilt against its own main, so the
  result should be the same. `DrainageNetworks.ApplyEdits`.

**Fencing**

* Fence Network: when two configurations are bound to the same line
  style, the one that wins follows the order of the configurations in the
  settings (`FenceNetworkLogic.Bound`); pyMEP took IronPython's hash order.
* Fence Configs: configurations, and the keys inside each, are written to
  `pyMEP_settings.json` in insertion order, not IronPython's dict order.
  The settings export is written with sorted keys and is unaffected.
* Fence Network: where several lines meet at a corner, double posts are
  placed in ascending line order (`FenceRevit.PlanNetwork`); IronPython's
  int-keyed dict order matches that for small line indices and can differ
  from about seven lines on. Only the order of placement and of the
  "no Diameter" notes can change, not positions or marks. The "(NOT in the
  model: ...)" list of named terrains is in configuration order.
* Equations: the interpreter (`Fence.PyExpr`) rejects, as a syntax error,
  what an equation has no use for - lambda, list / dict / set displays,
  comprehensions, keyword or star arguments, complex numbers. An integer
  result too large for 64 bits becomes a float where Python made a long.
  Syntax-error wording is reproduced for the common cases only, and
  `'{}{}'.format(1)` says "tuple index out of range" where IronPython says
  "index out of range: 1".

**Project Data Transfer**

* Import Project Data: in the mapping window a filter with no name always
  stays "(import as is)": the result cannot hold a null key. Only files
  that validation already flags reach it.

**Bridges**

* `member_ids` read from `bridges.json` are converted to whole numbers; a
  float id is written back as an integer.

**Outside the ribbon - Verify Exports (`tools/VerifyExports`)**

* The port of `scripts/verify_exports.py` (CPython 3) prints only the
  first and the last line of an uncaught traceback; the exit code and the
  stdout before it are the same.
* Malformed XML and JSON fail with the same exception type and a
  different message after the colon. `Json.Parse` accepts leading zeros,
  `1.` and raw control characters where CPython's json refuses them.
* The "flat" list follows XML order (the Python iterated a set whose
  order changes per process). `str.lower()` is `ToLowerInvariant`; file
  errors use the Linux texts.
