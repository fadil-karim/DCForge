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
what pyMEP does on the same model.

## General pass

- [ ] Run `DCForge-Setup.exe` on a machine with one Revit of 2022-2024 and one of 2025+; both start with no load warning beyond the first "load this add-in?" question.
- [ ] The DCForge tab shows the 20 panels in pyMEP's order, the Setup panel titled "DCForge v<version>".
- [ ] Every button has its icon in the light theme and, on 2024+, after switching to the dark theme; Angled Kerb, Flat Kerb and Pipes to Conduits have none (as in pyMEP) - check they still look acceptable.
- [ ] The stacked buttons named icon-only (Apply Edits, Network Settings, Create Pipe Sizes, Structure to Pipe, Family at Pipe Top) show as big icons without labels.
- [ ] Settings: every category opens; change a value, Apply, reopen - it is kept in `%APPDATA%\pyRevit\pyMEP_settings.json`; hiding a panel under Ribbon hides it.
- [ ] Settings > Updates: the version list loads; "Install a specific version" installs an older one.
- [ ] Install Update: installs the newest release, the ribbon switches over without a restart (or says it will at the next start); the old version folder is gone after the next start.
- [ ] Open one dialog-heavy tool (Merge Pipes, Bulk Change) on 2022-2024 and on 2025+: layout, fonts, Esc closes, the window sits over Revit.
- [ ] A tool's error shows a traceback in the output window and leaves the model unchanged; a cancelled pick ends silently.
- [ ] A German (or other comma-decimal) Windows prints `1.5`, not `1,5`, in an output table.
- [ ] Spot-check a few printed numbers against pyMEP on 2022-2024 and on 2025+ (the Element Coordinates table, a "{:.3f}" value). The number text is checked against IronPython on both runtimes by `tools/pyparity.ps1`; pyMEP itself prints some numbers differently on the two (a `repr` such as `1.115` on 2022-2024 reads `1.1150000000000000` on 2025+), and DCForge follows it on each.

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
- [ ] See the general pass; also with a `DCForge.zip` already in Downloads and no network.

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
- [ ] The sizes are added to the segment; the picker offers them unticked; ticked versus highlighted items - only ticked ones should count.

### Structure to Pipe
- [ ] Replace one and several structures with pipes.

### Family at Pipe Top
- [ ] The window's cascade and search; placement on pipes and on structures, the vertical nudge, delete hosts.

## Electrical

### Encasement
- [ ] Export, Compute (in-process analysis; the two HTML views open in the browser), Build ducts, connect elbows and set radii.
- [ ] Re-run: the previous build is found and the delete prompt works; the output window closes itself as set.
- [ ] A cover value with a comma or text gives the "Invalid cover value" alert.

## Drainage

### Gully to MH
- [ ] One gully + one manhole, and several gullies to one manhole; the number prompts and their defaults.
- [ ] Detection by name: a gully and a manhole whose only telling word is in the TYPE name (pyMEP ignored type names; confirm DCForge does the same).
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
- [ ] A hand-made edits file without a `saved` stamp is applied again on every run, as in pyMEP.

### Network Settings
- [ ] The window saves its values.

## Topography

### Align to Topo
- [ ] Align families to a toposurface and to a toposolid (2024+); the summary counts.

### Cut Toposolid
- [ ] On 2024+: cut a toposolid with elements; the void family is built, loaded and activated (no model transaction is open at that point - if Revit refuses, every element fails).
- [ ] On 2022: the tool stops with the "OST_Toposolid" traceback, as in pyMEP.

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
- [ ] A configuration whose family has been removed from the model: reported failed, and the old posts are already deleted (as in pyMEP).
- [ ] New lines touching a recorded network are adopted; superseded network records are merged; posts deleted by hand drop the fence.
- [ ] The summary table and the closing alert.

### Fence Network
- [ ] Lines in several styles bound to configurations: corners, double posts, in-between stations, marks, panels.
- [ ] The preview / confirmation and the renamed-style hint.
- [ ] On host terrain the network is recorded; on a linked terrain the log says it could not be recorded (as in pyMEP).
- [ ] Run again over the same lines: the older network record is superseded.

## Path

### Angled Kerb
- [ ] The dialog; pick a line and a terrain; kerbs placed with angle and length parameters, slope fit on.

### Flat Kerb
- [ ] As above, flat kerbs at the set spacing.

## Chamber Drawing Setup

### Sheets Full Pipeline
- [ ] The dialog (the chamber list fills only after a type is ticked or a Mark is typed - as in pyMEP).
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
- [ ] Dimension strings on a section from rules (reference planes, pipes); "only planes within the outline" drops nothing and the extent note never says "probe" (as in pyMEP).

## Parameters

### Bulk Change
- [ ] The grid, sorting, selection, column filters, writing values, the settings round trip.
- [ ] The type column and an element-id parameter that points at a type or a room read as in pyMEP (a room shows empty).
- [ ] A whole number past 32 bits (3000000000) into an Integer parameter is reported "Set refused", as in pyMEP.

### CSV to Parameter
- [ ] Combo refills, the selection-scope box, Browse, Preview in the browser, Apply.
- [ ] Rooms, spaces and areas are labelled "element" in the preview, as in pyMEP.
- [ ] Writing to length (mm) and force (kN) parameters through SetValueString and the unit fallback.

### Replicate Parameter
- [ ] The unit prompts and angle snapping on real parameters.

## Project Data Transfer

### Export Project Data
- [ ] Export templates, filters, levels, patterns, line styles; on 2024+ filters with built-in-parameter rules are skipped (as in pyMEP).
- [ ] A filter with a rule whose value is a type ("Type equals ...") is skipped with "id rule target N has no name", as in pyMEP.

### Import Project Data
- [ ] The dialog, the picker over it, Topmost; the mapping window.
- [ ] Import on 2022 (three-argument string rules) and on 2023+.
- [ ] Force a failure: the group rolls back.

## Annotate

### Annotate
- [ ] Label placement, leader side and end; the dialog's slots, suffixes and preview.
- [ ] A label placed right of its bank has no leader, one placed left has (as in pyMEP).

### Pipe End Elev
- [ ] Spot elevations placed; the value override with metric and with imperial project units.
- [ ] A pipe whose outside-diameter parameter is empty is treated as it is in pyMEP (the connector is not asked).

### Pipe Dia+Slope
- [ ] Labels placed; the workset picker on a workshared model.

## Conduits

### Pipes to Conduits
- [ ] The dialog, the pick with Enter to finish; conduits created; missing sizes reported as not created (as in pyMEP).

## Manhole Plan

### Export Manholes
- [ ] From a project and from a family document: the edit-family loop, the JSON written.

## COBie

### COBie Uniclass
- [ ] The dialog, parameter binding, values written to instances and types; a UTF-8 Uniclass CSV shows garbled titles (as in pyMEP).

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
- [ ] A picked room is labelled with its category alone, as in pyMEP.

### Move to Coordinates
- [ ] Picking and the move.

## Bridges

### Bridge Builder
- [ ] Pick posts; the builder page opens with the posts, types and levels.

### Build Bridge
- [ ] Members, end cuts, joins, stiffeners, railings and the deck created; the registry written.

### Update Bridges
- [ ] After moving posts or saving a newer design: re-curving, retyping, deck kept / moved / rebuilt, hosted elements, post tops; the "layout updated" status.

### Delete Bridges
- [ ] Delete with and without the elements.

## CAD Coordination

### Copy CAD Lines
- [ ] The layer grid's tick boxes update the count; lines drawn at the detail plane; the probe line.
