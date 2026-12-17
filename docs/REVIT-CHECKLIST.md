# What still needs a look in Revit

Nobody can run Revit on the build machines. Every tool is verified by
compiling it against the Revit API of each year from 2022 to 2027 and by
unit tests of its pure logic, most of them checked against the original
pyMEP Python run by IronPython 2.7.12; on Windows, a smoke test also loads
the layout of every dialog on each year's runtime. Nothing that touches a
model, a pick, a transaction or a live dialog has been run. This list is
what a person has to do in Revit before trusting a tool; deliberate
differences from pyMEP are in `docs/PORTING.md` section 13.

Use a copy of a real project. Unless a point says otherwise, compare with
what pyMEP does on the same model. Where a point says what pyMEP does in
brackets, DCAutomate differs on purpose: those are the pyMEP bugs fixed in
v1.1 (`docs/PORTING.md` 13.3), none of which has been seen working in
Revit yet.

## General pass

- [ ] Run `DCAutomate-Setup.exe` on a machine with one Revit of 2022-2024 and one of 2025+; both start with no load warning beyond the first "load this add-in?" question.
- [ ] The DCAutomate tab shows the 20 panels in pyMEP's order, the Setup panel titled "DCAutomate v<version>".
- [ ] The name is longer than pyMEP's and nothing was laid out again for it: the Setup panel's title is not cut off, and neither is any window title, group heading or button that carries the name (Settings is the densest: "DCAutomate Settings", "Panels shown on the DCAutomate tab").
- [ ] Every button has its icon in the light theme and, on 2024+, after switching to the dark theme; Angled Kerb, Flat Kerb and Pipes to Conduits have none (as in pyMEP) - check they still look acceptable.
- [ ] The stacked buttons named icon-only (Apply Edits, Network Settings, Create Pipe Sizes, Structure to Pipe, Family at Pipe Top) show as big icons without labels.
- [ ] Settings: every category opens; change a value, Apply, reopen - it is kept in `%APPDATA%\pyRevit\pyMEP_settings.json`; hiding a panel under Ribbon hides it.
- [ ] Settings > Updates: the version list loads; "Install a specific version" installs an older one.
- [ ] Install Update: installs the newest release, the ribbon switches over without a restart (or says it will at the next start); the old version folder is gone after the next start. No update has been watched in Revit yet; the first one from v1.4 on is the first between two versions called DCAutomate.
- [ ] Open one dialog-heavy tool (Merge Pipes, Bulk Change) on 2022-2024 and on 2025+: layout, fonts, Esc closes, the window sits over Revit.
- [ ] A tool's error shows a traceback in the output window and leaves the model unchanged; a cancelled pick ends silently.
- [ ] A German (or other comma-decimal) Windows prints `1.5`, not `1,5`, in an output table.
- [ ] Spot-check a few printed numbers against pyMEP on 2022-2024 and on 2025+ (the Element Coordinates table, a "{:.3f}" value). The number text is checked against IronPython on both runtimes by `tools/pyparity.ps1`; pyMEP itself prints some numbers differently on the two (a `repr` such as `1.115` on 2022-2024 reads `1.1150000000000000` on 2025+), and DCAutomate follows it on each.

## Coming from an earlier name

Up to v1.2 the add-in was called DCForge and v1.3 went out as DCAccelerate;
v1.4 is the first DCAutomate. On every push the build server installs the
real DCForge v1.2 setup and the real DCAccelerate v1.3 setup in turn, lets
that copy's own updater and loader take the new package (the DCForge copy
once more by way of v1.3), and runs the DCAutomate setup over it - but it has
no Revit, so none of the following has been seen. "The old name" below is
DCForge or DCAccelerate, whichever the machine has.

- [ ] On a machine with DCForge v1.2 or DCAccelerate v1.3, Install Update in the old tab offers the newest version and installs it. The message afterwards says the ribbon only takes the new name when Revit starts; the session carries on under the old name and its tools still work.
- [ ] Restart Revit: no "load this add-in?" question, one tab, called DCAutomate, the Setup panel titled "DCAutomate v<version>", every button runs. `%APPDATA%\<old name>\versions` holds only the new version after that start.
- [ ] The same on a machine where DCForge v1.2 took v1.3 with its own Install Update (tab DCAccelerate, files in `%APPDATA%\DCForge`): Install Update installs the newest version, and after a restart there is one tab, DCAutomate.
- [ ] In such a copy, Install Update's report carries the note that it was installed under the old name. When the next version is out, Install Update installs it into `%APPDATA%\<old name>\versions`, the session switches over without a restart, and the next Revit start runs it.
- [ ] In such a copy, Settings > Updates lists v1.4 and later only.
- [ ] Run `DCAutomate-Setup.exe` with Revit closed on a machine with the old name (as installed, or a copy that came across through Install Update): Windows' list of apps shows DCAutomate once and the old name not at all; `%APPDATA%\<old name>` and the old `.addin` manifests are gone; Revit asks once per Revit version whether to load the add-in and then shows one tab, DCAutomate.
- [ ] Run `DCAutomate-Setup.exe` while Revit runs with the old name loaded: the setup asks to close Revit first and names what it replaces. Going on anyway and restarting Revit gives one DCAutomate tab and no "could not start" message; whatever was left in `%APPDATA%\<old name>` goes with the next run of a setup or with the uninstall.
- [ ] `DCAutomate-Setup.exe` on a machine that never had an earlier name installs as before and asks nothing about one.
- [ ] After either way across: settings, hidden panels and per-model exports are as they were. With a repository address saved in Settings > Updates under the old name, Install Update still finds the releases.
- [ ] A keyboard shortcut and a Quick Access Toolbar entry assigned to a button of the old tab. Expected: gone, because Revit files them under the tab's name; assigning them again works. Say so if Revit keeps them after all - the guide says to expect otherwise.
- [ ] Uninstall DCAutomate: no tab in any Revit, `%APPDATA%\DCAutomate`, `%APPDATA%\DCAccelerate` and `%APPDATA%\DCForge` gone, settings and exports still there.

## Setup

### Project Files
- [ ] Set, replace, open and remove the dashboard data file; the status line shows a failure to open.
- [ ] Open and the folder button open the file and the folder on 2022-2024 and on 2025+ (pyMEP only managed on 2022-2024).

### Project Setup
- [ ] Run with the bundled `default.json` on a workshared model: worksets, piping system types (duplicated, abbreviation set), filters, view templates with overrides and workset visibility.
- [ ] Run twice: everything reports Skipped.
- [ ] The four-option TaskDialog, the pre-ticked stage list, the layer assignment window (rows, Assign then refresh).
- [ ] Filters with text rules on 2022 and on 2023+.
- [ ] Force a failure mid-run: the TransactionGroup rolls back.

### Settings
- [ ] See the general pass.

### Install Update
- [ ] See the general pass; also with a `DCAutomate.zip` already in Downloads and no network.

## Civil 3D Conversion

### Open Project Data / New Data
- [ ] The dashboard opens in the browser from the installed version's folder, preloaded (Open Project Data) or empty (New Data).

### Place Structures
- [ ] The window: rows per layer, the category > family > parameter cascade (it opens and rolls back a probe transaction while the dialog is up), remembered defaults.
- [ ] Placement with model georeference and with Settings offsets; the "No georeference" alert flow; the selection and zoom at the end.
- [ ] `RBS_PIPING_SYSTEM_TYPE_PARAM` takes the system type on the chamber families used.

### Place Pipes
- [ ] The window and a full placement: transactions, workset parameter, segment and diameter, Marks.
- [ ] The rescue dialog when no survey transform fits; "save offset to Settings".

### Create Pipe Sizes
- [ ] The sizes are added to the segment; the picker opens with every size ticked (pyMEP: unticked). Untick some: only ticked ones count, not highlighted ones.
- [ ] Should Revit refuse a size, its log line reads "FAILED - " and Revit's own reason (pyMEP: a note about a constructor taking five arguments); the same in Place Pipes.

### Structure to Pipe
- [ ] Replace one and several structures with pipes.

### Family at Pipe Top
- [ ] The window's cascade and search; placement on pipes and on structures, the vertical nudge, delete hosts.

## Electrical

### Encasement
- [ ] Export, Compute (in-process analysis; the two HTML views open in the browser), Build ducts, connect elbows and set radii.
- [ ] Re-run: the previous build is found and the delete prompt works; the output window closes itself as set.
- [ ] In the exported fittings CSV, `OD_mm` is filled for fittings whose family has no "Outside Diameter" parameter, from the round connector (pyMEP: empty). Check the duct bank still comes out the size expected.
- [ ] A cover value with a comma or text gives the "Invalid cover value" alert.

## Drainage

### Gully to MH
- [ ] One gully + one manhole, and several gullies to one manhole; the number prompts and their defaults.
- [ ] Detection by name: a gully and a manhole whose only telling word is in the TYPE name are told apart, as in pyMEP (a placed family's own name is its type's name).
- [ ] With "auto-close output" on, the output window closes when the run ends or a prompt is cancelled (pyMEP: it stays open), and the log file is free to delete.
- [ ] Ask for a diameter exactly half-way between two routing sizes (70 mm between 65 and 75): the pipe gets the size pyMEP gives it.

### Merge Pipes
- [ ] Merge a collinear run: reconnection at both ends, workset, diameter, parameters carried over.
- [ ] Pick mode: the modeless window accepts typing while Revit's pick runs; Esc in it, Enter to finish.

### Quick Merge
- [ ] Merge a selection; the report lists the runs.

### Connect Fixtures
- [ ] The dialog; fixtures connected to a main with drop pipe, elbows and tee; invert and main slope options.

## Pipe Networks

### Lines to Pipes
- [ ] The dialog: style and workset filters, the editable diameter keeping its text when the segment changes, the custom-slope window (drawing, clicks).
- [ ] Pipes, tees, elbows and 3-way joins created; invert markers read; the record saved.

### Update Pipes
- [ ] Move some lines, update: pipes updated in place, stale ones deleted, fittings rebuilt, the record merged.

### Connect Inflow to Collector
- [ ] The dialog cascade at start (category > family > type restored), search, "Dia from", enabling rules.
- [ ] Aim mode on a model with several collector worksets; forced main resize and re-grade; tee splitting; network stamping.

### Update Nodes
- [ ] Move a node and run: its branch rebuilt, the main healed, removed nodes cleaned up.

## Networks

### Drainage
- [ ] Scan, stamping of `pyMEP_Network`, the JSON written, the dashboard opens with the data.

### Apply Edits
- [ ] Re-grade a main (also a tee-split one), move to a workset, rebuild branches; the edits file renamed `.applied.json`.
- [ ] A hand-made edits file without a `saved` stamp is applied once; the next run says "These edits were already applied." until the file is saved again (pyMEP: applied on every run).

### Network Settings
- [ ] The window saves its values.

## Topography

### Align to Topo
- [ ] Align families to a toposurface and to a toposolid (2024+); the summary counts.

### Cut Toposolid
- [ ] On 2024+: cut a toposolid with a few elements. The cuts appear and the undo list has one "Cut Toposolid with element N" per element; undoing one takes that element's cut and its `pyMEP_TopoCutVoid_N` family with it. Each family is loaded and its type activated inside its element's transaction - the step to watch (pyMEP does both with no transaction open and is expected to fail every element with "family build failed").
- [ ] On 2022 and on 2023: with elements selected the tool stops with "This version of Revit has no Toposolids." (pyMEP: a traceback on 2022, a pick that can never succeed on 2023).

### Drape Floor to Topo
- [ ] The dialog; ray hits and the geometry fallback; the slab-shape edit on 2022-2023 (DrawPoint), 2024 (DrawPoint + DeletePoint), 2025+ (AddPoint).
- [ ] On Revit 2024.0 (not .1): points that cannot be deleted are counted as "not deleted".

## Fencing

### Fence Configs
- [ ] Both dialogs open; double-click a row to edit; Add new, Move up / down, Delete.
- [ ] The search boxes narrow the post / foundation / panel combos and keep focus.
- [ ] The column-size list follows the picked post family.
- [ ] Picks and terrains that are not in the model are tinted red.
- [ ] Export the settings and import them again (also a file that is not a fence settings export).

### Place New Fence
- [ ] The dialog; pick a line and a terrain; posts, foundations and panels placed on the terrain by ray-cast.
- [ ] End posts / foundations, rotation, marks, survey coordinates and top-of-concrete parameters written.
- [ ] A terrain in a linked model; the record added to `fences.json`.

### Update Fence
- [ ] Move a fence line: posts moved or rebuilt; edit its configuration: rebuilt with the new families.
- [ ] A configuration whose family has been removed from the model: reported failed, and the old posts still stand (pyMEP: already deleted). Load the family and run again: rebuilt.
- [ ] A network whose rebuild stops (a spacing small enough to pass the 2000 cap): reported failed with the same reason, its posts still there (pyMEP: gone). The delete is undone by rolling back a sub-transaction - watch that Revit accepts it.
- [ ] New lines touching a recorded network are adopted; superseded network records are merged; posts deleted by hand drop the fence.
- [ ] The summary table and the closing alert.

### Fence Network
- [ ] Lines in several styles bound to configurations: corners, double posts, in-between stations, marks, panels.
- [ ] The preview / confirmation and the renamed-style hint.
- [ ] On host terrain the network is recorded. On a linked terrain too: the report ends "Recorded as fence network N", and after moving a line Update Fence rebuilds it on the link (pyMEP: "could not record the network for updates", and Update Fence never sees it). Unload the link: Update Fence skips it.
- [ ] Run again over the same lines: the older network record is superseded.

## Path

### Angled Kerb
- [ ] The dialog; pick a line and a terrain; kerbs placed with angle and length parameters, slope fit on.

### Flat Kerb
- [ ] As above, flat kerbs at the set spacing.

## Chamber Drawing Setup

### Sheets Full Pipeline
- [ ] The dialog: the chamber list shows every chamber as it opens (pyMEP: empty until a type is ticked or a Mark is typed); ticking a type narrows it.
- [ ] One full run: plans, sections, two sheets, dimensions; then one Ctrl+Z undoes it all.
- [ ] Cancel during the sheets step: everything rolled back.

### Chamber Plans
- [ ] The live preview; crop-region rotation; scope box copy / move / rotate; template detach and re-attach; `ViewPlan.Create` fallbacks; `View.IsCallout` on 2022 and 2027.

### Create Sections
- [ ] Per-side combos and visibility toggles, the chamber tick list; one run with a linked model; renaming; the links file.

### Sheet Setup
- [ ] The tick list, search, All / None; viewport sizes and positions, templates and scale; the links-file merge.

### Update Section Positions
- [ ] Move and rotate a chamber, run: its sections follow, on 2022-2023 and on 2024+.

### Match Sections
- [ ] The preview; the two-pass rename.

### Dimension Section
- [ ] Dimension strings on a section from rules (reference planes, pipes).
- [ ] A rule with "only planes within the chamber's visible outline", on a chamber with a plane well beyond its visible box: the string is remade without that plane and the row ends ", outside the outline: z5" (pyMEP: never drops one). Check that the right planes go - z rules and x / y rules, and a section looking each way (x1 on the left, x1 on the right).
- [ ] The same rule with fewer than two planes inside: the row reads "NOT created - fewer than two planes left inside the outline".
- [ ] A chamber whose reference planes give no geometry: the extent note says "probe" and the strings sit off the planes, not the box (pyMEP: never "probe").

## Parameters

### Bulk Change
- [ ] The grid, sorting, selection, column filters, writing values, the settings round trip.
- [ ] The type column and an element-id parameter that points at a type read as in pyMEP; one that points at a room, space or area shows its name (pyMEP: empty).
- [ ] A whole number past 32 bits (3000000000) typed for an Integer parameter is refused at the cell with "too large for an Integer parameter" and nothing is written (pyMEP: "Set refused" after trying).

### CSV to Parameter
- [ ] Combo refills, the selection-scope box, Browse, Preview in the browser, Apply.
- [ ] Rooms, spaces, areas and HVAC zones are labelled with their names in the preview (pyMEP: "element").
- [ ] 3000000000 for an Integer parameter is an invalid row in the preview, "too large for an Integer parameter", and is not written.
- [ ] Writing to length (mm) and force (kN) parameters through SetValueString and the unit fallback.

### Replicate Parameter
- [ ] The unit prompts and angle snapping on real parameters.

## Project Data Transfer

### Export Project Data
- [ ] Export templates, filters, levels, patterns, line styles; on 2024+ filters with built-in-parameter rules are in the file, written as 2022 / 2023 write them (pyMEP: skipped there).
- [ ] A filter with a rule whose value is a type ("Type equals ...", "System Type equals ...") or a room is exported (pyMEP: skipped, "id rule target N has no name"); in the JSON a type's reference carries `"family"`.

### Import Project Data
- [ ] The dialog, the picker over it, Topmost; the mapping window, whose "n of m redirected" line follows the combos as they change (pyMEP: counted once).
- [ ] Import a file whose filter rule points at a type: the rule lands on the type of that family and name; a type name that exists in two families goes to the right one; a target the model lacks is listed as missing.
- [ ] A file exported by pyMEP imports as it does in pyMEP (levels, phases, materials as rule targets).
- [ ] Import on 2022 (three-argument string rules) and on 2023+.
- [ ] Force a failure: the group rolls back.

## Annotate

### Annotate
- [ ] Label placement, leader side and end; the dialog's slots, suffixes and preview.
- [ ] Every label has its leader: a label right of its bank from the left of its text; a label left of its bank, and any label on an exactly horizontal run, from the right (pyMEP: those two are bare).
- [ ] Look at a label left of its bank whose text is wider than the offset: the text runs over the bank, as in pyMEP, and the new leader comes back under it. Say if the text should be mirrored instead.
- [ ] Leaders leave the text at mid-height on every label (pyMEP: wherever the text type attaches them).

### Pipe End Elev
- [ ] Spot elevations placed; the value override with metric and with imperial project units.
- [ ] A pipe whose outside-diameter parameter is empty takes its round connector's diameter (pyMEP: no diameter). Check the elevation it gives - the connector's diameter may be the nominal one.

### Pipe Dia+Slope
- [ ] Labels placed; the workset picker on a workshared model.

## Conduits

### Pipes to Conduits
- [ ] The dialog, the pick with Enter to finish; conduits created.
- [ ] With "create the MISSING sizes on the type's conduit standard" ticked: the sizes are added to the standard and each conduit takes its pipe's size (pyMEP: every size "could NOT create", conduits snapped to the nearest existing one). Open the conduit sizes in Electrical Settings: a new size's bend radius is scaled from the nearest existing size - say if another rule is wanted.

## Manhole Plan

### Export Manholes
- [ ] From a project and from a family document: the edit-family loop, the JSON written.

## COBie

### COBie Uniclass
- [ ] The dialog, parameter binding, values written to instances and types.
- [ ] A Uniclass CSV saved as "CSV UTF-8" (it starts with a byte-order mark) loads and its accented titles read right (pyMEP: skipped, or garbled); an older CSV in a Windows code page reads as it did.
- [ ] A parameter named with a letter beyond Latin-1 (a Greek delta, a Polish l with a stroke) gets the same GUID in two projects, each with a fresh `pyMEP_shared_parameters.txt` (pyMEP: a different one every time).
- [ ] A rule value of 3000000000 for an Integer parameter reports "FAILED: '3000000000' is too large for an Integer parameter" (pyMEP: "FAILED: Set refused").

### COBie Check
- [ ] The report.

## Struct

### Add to Pile Sequence
- [ ] The dialog's cascades; plan points from location points and bounding boxes; Mark writes; the preview page.

### Number Unmarked Piles
- [ ] As above, numbering unmarked piles.

## Site

### Place at Coordinates
- [ ] Each placement kind: view-based, line-based, beams, adaptive, hosted, work plane, columns; the offset write-back.

### Element Coordinates
- [ ] The table and the clipboard copy.
- [ ] A picked room, space or area is labelled with its category and name, "Rooms - Office 101" (pyMEP: the category alone).

### Move to Coordinates
- [ ] Picking and the move; rooms, spaces and areas are labelled as in Element Coordinates.

## Bridges

### Bridge Builder
- [ ] Pick posts; the builder page opens with the posts, types and levels.

### Build Bridge
- [ ] Members, end cuts, joins, stiffeners, railings and the deck created; the registry written.
- [ ] Should the deck fail, its result gives Revit's own reason (pyMEP: "'Document' object has no attribute 'NewSlopedFloor'").

### Update Bridges
- [ ] After moving posts or saving a newer design: re-curving, retyping, deck kept / moved / rebuilt, hosted elements, post tops; the "layout updated" status.

### Delete Bridges
- [ ] Delete with and without the elements.

## CAD Coordination

### Copy CAD Lines
- [ ] The layer grid's tick boxes update the count; lines drawn at the detail plane; the probe line.
