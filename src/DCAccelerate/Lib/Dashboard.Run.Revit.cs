using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.UI;

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_dashboard.py, part 3: the shared button flow
    // (run_place and its prompts).
    public static partial class Dashboard
    {
        /// <summary>A family type as the legacy picker lists it (the Python's SymOpt).</summary>
        private sealed class SymOpt
        {
            public FamilySymbol Sym;
            public string Name;
        }

        /// <summary>
        /// Family picker with the load-an-.rfa fallback loop (legacy list
        /// flow, kept for reuse). Returns (label, FamilySymbol).
        /// </summary>
        public static (string label, FamilySymbol sym) PickFamilySymbol(Document doc, Logger log, string what)
        {
            List<(string label, FamilySymbol sym)> syms = ListChamberSymbols(doc);
            if (syms.Count == 0)
                syms = StructuresPlace.ListFamilySymbols(doc);
            if (syms.Count == 0)
            {
                Forms.Alert("This project contains zero placeable family types - load a family first.", exitscript: true);
                throw Script.Exit();
            }

            SymOpt symPick = Forms.SelectFromList(syms.Select(s => new SymOpt { Sym = s.sym, Name = s.label }),
                                                  title: Py.Fmt("Pick the family for {}", what),
                                                  buttonName: "Use this family", name: o => o.Name);
            if (symPick == null)
            {
                Forms.Alert("No family picked.", exitscript: true);
                throw Script.Exit();
            }
            log.Log(Py.Fmt("Family for {}: **{}**", what, symPick.Name));
            return (symPick.Name, symPick.Sym);
        }

        /// <summary>
        /// The L/W/H/DIA -> instance-parameter mapping prompts for one family.
        /// Returns the param map (or null when unprobeable).
        /// </summary>
        public static Dictionary<string, string> MapParams(Document doc, Logger log, FamilySymbol baseSymbol,
                                                           string famLabel, IList<string> keys)
        {
            List<string> pnames = ProbeInstanceParamNames(doc, baseSymbol);
            Dictionary<string, string> paramMap = null;
            if (pnames.Count > 0)
            {
                paramMap = new Dictionary<string, string>();
                const string SKIP = "(skip - do not write this one)";
                foreach (string k in keys)
                {
                    string ku = k.ToUpperInvariant();
                    List<string> ordered = OrderParamNames(pnames, ku);
                    ordered.Add(SKIP);
                    string pick = Forms.SelectFromList(ordered,
                                                       title: Py.Fmt("Map '{}' -> which instance parameter of {}?", k, famLabel),
                                                       buttonName: Py.Fmt("Map {}", k));
                    if (string.IsNullOrEmpty(pick))
                    {
                        Forms.Alert("Mapping cancelled.", exitscript: true);
                        throw Script.Exit();
                    }
                    paramMap[k] = pick == SKIP ? null : pick;
                }
                log.Log(Py.Fmt("Param map ({}): ", famLabel) + string.Join(", ",
                    keys.Select(k => Py.Fmt("{} -> {}", k, string.IsNullOrEmpty(paramMap[k]) ? "(skip)" : paramMap[k]))));
            }
            else
            {
                log.Log("Could not probe the family's instance parameters - falling " +
                        "back to automatic name matching (L/W/H/DIA tried first).");
            }
            return paramMap;
        }

        /// <summary>
        /// DetectVerticalAnchor + the manual fallback dialog. Never ASSUMES -
        /// the Generic Box / Cylinder families insert at the TOP and grow
        /// down, which used to hang every chamber one height too low.
        /// </summary>
        public static string ResolveAnchor(Document doc, Logger log, FamilySymbol baseSymbol, string famLabel,
                                           IDictionary<string, string> paramMap)
        {
            string anchor = null;
            string hName = paramMap != null ? Py.Get(paramMap, "H") : null;
            if (!string.IsNullOrEmpty(hName))
            {
                (string a, string why) = DetectVerticalAnchor(doc, baseSymbol, hName);
                anchor = a;
                if (!string.IsNullOrEmpty(anchor))
                    log.Log(Py.Fmt("Vertical origin detected for {}: **{}** ({})", famLabel, anchor, why));
                else
                    log.Log(Py.Fmt("Vertical origin probe inconclusive for {}: {}", famLabel, why));
            }
            if (anchor == null)
            {
                string pick = Forms.Alert(
                    Py.Fmt("Where is the insertion point of '{}' vertically?\n\n" +
                           "Base - the family grows UP from its origin\n" +
                           "Top - the family grows DOWN from its origin (typical for " +
                           "chambers modelled from cover level)\n" +
                           "Mid-height - origin at half height", famLabel),
                    ANCHOR_OPTIONS, title: "Family vertical origin");
                if (string.IsNullOrEmpty(pick) || pick == "Cancel")
                {
                    Forms.Alert("Cancelled.", exitscript: true);
                    throw Script.Exit();
                }
                anchor = ORIGIN_VALUES[pick];
                log.Log(Py.Fmt("Vertical origin (picked by user) for {}: **{}**", famLabel, anchor));
            }
            return anchor;
        }

        private sealed class FamRun
        {
            public string Label;
            public FamilySymbol Symbol;
            public Dictionary<string, string> ParamMap;
            public string Anchor;
        }

        /// <summary>
        /// The Place Structures button: ONE setup window (export, layers +
        /// per-layer worksets, category-first family pickers, layer-named
        /// system type option), then the parameter-mapping prompts, vertical
        /// origin probe, transform and placement. <paramref name="shape"/>
        /// optionally restricts to 'box' / 'cyl' (legacy entry points).
        /// </summary>
        public static void RunPlace(string shape = null)
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "DashboardPlaceStructures");
            Document doc = Session.Doc;

            log.Log("### Place chambers from a dashboard export");
            log.Log(Py.Fmt("pymep_dashboard **v{}**", VERSION));

            JObj savedMap = Config.GetDashboardLayerWorksetMap();
            List<string> worksets = LandXmlPlace2.ListWorksets(doc);

            var mp0 = LandXmlPlace2.ModelSurveyPosition(doc);
            bool hasGeoref = mp0 != null && (Math.Abs(mp0.Value.e0M) > 1e-6 || Math.Abs(mp0.Value.n0M) > 1e-6);

            var win = new PlaceStructuresWindow(doc, worksets, savedMap, hasGeoref, shape);
            win.ShowDialog();
            PlaceStructuresWindow.PlaceResult res = win.Result;
            if (res == null)
            {
                log.Log("Cancelled.");
                log.Close();
                throw Script.Exit();
            }

            JObj meta = res.Meta;
            List<StructRow> rows = res.Rows;
            Dictionary<string, List<StructRow>> byLayer = RowsByLayer(rows);
            Dictionary<string, string> layerWorksetMap = res.WsMap;
            log.Log(Py.Fmt("Export **{}** - scope: *{}* - generated {}",
                           meta.Get("source"), meta.Get("scope"), meta.Get("generated")));
            log.Log(Py.Fmt("**{}** structures across **{}** layers.", rows.Count, byLayer.Count));
            foreach (string lay in Py.Sorted(byLayer.Keys, k => k.ToLowerInvariant()))
            {
                string ws = Py.Get(layerWorksetMap, lay);
                log.Log(Py.Fmt("  - {}  x{}  ->  {}", lay, byLayer[lay].Count, string.IsNullOrEmpty(ws) ? ACTIVE : ws));
            }

            if (worksets.Count > 0)
            {
                var merged = new JObj(savedMap);
                foreach (var kv in layerWorksetMap) merged[kv.Key] = kv.Value;
                try
                {
                    Config.SaveDashboardLayerWorksetMap(merged);
                }
                catch (Exception)
                {
                }
            }

            // per-shape parameter mapping + vertical origin (from the window)
            List<string> shapes = new[] { "box", "cyl" }.Where(s => res.Fams.ContainsKey(s)).ToList();
            var fams = new Dictionary<string, FamRun>();
            foreach (string sp in shapes)
            {
                PlaceStructuresWindow.FamChoice fc = res.Fams[sp];
                string famLabel = fc.Label;
                FamilySymbol baseSymbol = fc.Symbol;
                Dictionary<string, string> paramMap = fc.ParamMap;
                string anchor = fc.Anchor;
                log.Log(Py.Fmt("Family for {}: **{}**", sp == "box" ? "BOX chambers" : "CYLINDRICAL chambers", famLabel));
                if (paramMap != null)
                    log.Log(ParamMapLine(famLabel, paramMap));
                else
                    log.Log("No probeable instance parameters - automatic name matching (L/W/H/DIA tried first).");
                if (anchor == null)
                {
                    // window said Auto-detect: probe, dialog fallback when the
                    // probe cannot tell
                    anchor = ResolveAnchor(doc, log, baseSymbol, famLabel, paramMap);
                }
                else
                {
                    log.Log(Py.Fmt("Vertical origin ({}): **{}**", famLabel, anchor));
                }
                fams[sp] = new FamRun { Label = famLabel, Symbol = baseSymbol, ParamMap = paramMap, Anchor = anchor };
            }

            // The height parameter must be DRIVABLE before hundreds of
            // chambers are placed with their family-default height - stop
            // loudly if not.
            foreach (string sp in shapes)
            {
                Dictionary<string, string> pm = fams[sp].ParamMap;
                IList<string> hNames = pm != null && !string.IsNullOrEmpty(Py.Get(pm, "H"))
                    ? new List<string> { pm["H"] }
                    : (IList<string>)HEIGHT_PARAM_NAMES;
                (bool ok, string hNm, string why) = ProbeHeightWritable(doc, fams[sp].Symbol, hNames);
                if (!ok)
                {
                    Forms.Alert(Py.Fmt("The chamber height cannot be driven on family " +
                                       "'{}': {}.\n\nNothing was placed - fix the family " +
                                       "(H must be a writable INSTANCE length parameter) " +
                                       "or map a different parameter, then run again.", fams[sp].Label, why),
                                exitscript: true);
                    throw Script.Exit();
                }
                log.Log(Py.Fmt("Height parameter ({}): **{}** is instance-writable.", fams[sp].Label, hNm));
            }

            // Rewrite every row's Z to the level the family ORIGIN must sit
            // at, BEFORE SolvePoints / the offset writer consume z_m
            // downstream. AnchorZ gets the SAME computed height the parameter
            // write drives (H = rim - sump, depth only as fallback), so the
            // derived end of the chamber always lands on the other level.
            foreach (StructRow r in rows)
                r.ZM = AnchorZ(fams[r.Shape].Anchor, r.RimM, r.SumpM, r.ZM, heightM: RowHeightM(r));
            foreach (string sp in shapes)
                log.Log(Py.Fmt("Placement Z basis ({}): origin at **{}** -> offset driven to **{}**.",
                               sp, fams[sp].Anchor, ANCHOR_BASIS[fams[sp].Anchor]));

            // host level (auto)
            List<Level> levels = Py.Sorted(new FilteredElementCollector(doc).OfClass(typeof(Level)).ToElements()
                                               .Cast<Level>(), lv => lv.Elevation);
            if (levels.Count == 0)
            {
                Forms.Alert("This project has no levels.", exitscript: true);
                throw Script.Exit();
            }
            string defaultLvl = Config.GetPipeHostLevelName();
            string hostLevelName = null;
            foreach (Level lv in levels)
            {
                if (RevitUtil.SafeName(lv) == defaultLvl)
                {
                    hostLevelName = defaultLvl;
                    break;
                }
            }
            if (hostLevelName == null)
                hostLevelName = RevitUtil.SafeName(levels[0]);
            log.Log(Py.Fmt("Host level (auto): **{}**", hostLevelName));

            // layer-named system types (same automation as the pipes)
            Dictionary<string, ElementId> systemTypeMap = null;
            if (res.AssignSys)
            {
                var byName = new Dictionary<string, ElementId>();
                foreach (Element pst in new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType)))
                {
                    // (a type without any name would stop the Python here)
                    string nm = Py.Strip(LandXmlPlace2.ElName(pst) ?? "").ToLowerInvariant();
                    if (nm.Length > 0 && !byName.ContainsKey(nm)) byName[nm] = pst.Id;
                }
                systemTypeMap = new Dictionary<string, ElementId>();
                var missing = new List<string>();
                foreach (string lay in byLayer.Keys)
                {
                    ElementId stid = Py.Get(byName, Py.Strip(lay).ToLowerInvariant());
                    if (stid != null) systemTypeMap[Py.Strip(lay).ToLowerInvariant()] = stid;
                    else missing.Add(lay);
                }
                log.Log(SystemTypesFoundLine(systemTypeMap.Count, byLayer.Count, missing));
                if (systemTypeMap.Count == 0) systemTypeMap = null;
            }

            // transform once - fail here and NOTHING gets created
            log.Log(Py.Fmt("Coordinates: **{}**", res.PreferModel ? COORD_MODEL : COORD_SETTINGS));
            // vertical datum: site levels measured ABOVE the picked level
            // (same convention + remembered pick as Place Pipes)
            string datumLevelName = res.DatumLevel ?? "";
            double? datumOffZ = null;
            if (datumLevelName.Length > 0)
            {
                foreach (Element el in new FilteredElementCollector(doc).OfClass(typeof(Level)))
                {
                    var lv = (Level)el;
                    if (RevitUtil.SafeName(lv) == datumLevelName)
                    {
                        datumOffZ = LandXmlPlace2.DatumOffZM(lv.Elevation);
                        break;
                    }
                }
                if (datumOffZ == null)
                {
                    Forms.Alert(Py.Fmt("Level '{}' disappeared - nothing was placed.", datumLevelName), exitscript: true);
                    throw Script.Exit();
                }
                log.Log(Py.Fmt("Vertical datum: site levels measured above level **{}** (internal {:+.3f} m).",
                               datumLevelName, -datumOffZ.Value));
            }
            else
            {
                log.Log("Vertical datum: numeric Z offset from Settings.");
            }
            try
            {
                JObj s0 = Config.LoadSettings();
                s0["landxml_datum_level"] = datumLevelName.Length > 0 ? datumLevelName : DATUM_SETTINGS;
                Config.SaveSettings(s0);
            }
            catch (Exception)
            {
            }
            (List<SolvedPoint> pts, string mode, (double e, double n, double z, double rot) offs)? ptsInfo = null;
            try
            {
                ptsInfo = SolvePoints(doc, rows, log.Log, preferModel: res.PreferModel, offZM: datumOffZ,
                                      datumFromLevel: datumOffZ != null);
            }
            catch (Exception ex)
            {
                log.Log(Py.FormatExc(ex));
                var o = meta.Get("origin") as JObj ?? new JObj();
                object oe = o.Get("easting"), on = o.Get("northing");
                if (oe != null && on != null)
                {
                    string choice = Forms.Alert(
                        Py.Fmt("{}\n\nThis model has no usable georeference, so I can " +
                               "place the site at the model's INTERNAL ORIGIN instead, " +
                               "using the export origin as the offset:\n" +
                               "    E {:.3f}    N {:.3f}    rot 0\n\n" +
                               "Everything stays correctly positioned relative to itself " +
                               "(model X/Y will equal the dashboard's local metres); you " +
                               "can set shared coordinates later.", ex.Message, oe, on),
                        new[] { "Place at internal origin", "Place + save offset to Settings", "Cancel" },
                        title: "No georeference");
                    if (!string.IsNullOrEmpty(choice) && Py.StartsWith(choice, "Place"))
                    {
                        if (Py.In("save", choice))
                        {
                            try
                            {
                                JObj s = Config.LoadSettings();
                                s["landxml_off_e_m"] = Py.Str(oe);
                                s["landxml_off_n_m"] = Py.Str(on);
                                s["landxml_off_z_m"] = "0.0";
                                s["landxml_rot_deg"] = "0.0";
                                Config.SaveSettings(s);
                                log.Log(Py.Fmt("Saved to Settings: E {}  N {}  Z 0  rot 0", oe, on));
                            }
                            catch (Exception ex2)
                            {
                                log.Log(Py.Fmt("Could not save Settings: {}", ex2.Message));
                            }
                        }
                        ptsInfo = SolvePoints(doc, rows, log.Log, forceOffset: (Float(oe), Float(on), 0.0, 0.0),
                                              offZM: datumOffZ, datumFromLevel: datumOffZ != null);
                    }
                }
                if (ptsInfo == null)
                {
                    Forms.Alert(Py.Fmt("Transform failed - nothing was created.\n\n{}\n\nFull details are in the output window.",
                                       ex.Message), exitscript: true);
                    throw Script.Exit();
                }
            }

            // place - one pass per shape, same pre-solved transform
            int created = 0;
            int failed = 0;
            var instances = new List<FamilyInstance>();
            string mode = ptsInfo.Value.mode;
            try
            {
                foreach (string sp in shapes)
                {
                    List<StructRow> spRows = rows.Where(r => r.Shape == sp).ToList();
                    Dictionary<string, FamilySymbol> symbolsByLayer = EnsureLayerTypes(
                        doc, fams[sp].Symbol, new HashSet<string>(spRows.Select(r => r.Layer)), log.Log);
                    var spPts = (ptsInfo.Value.pts.Where(pt => pt.Row.Shape == sp).ToList(),
                                 ptsInfo.Value.mode, ptsInfo.Value.offs);
                    var placedRes = PlaceDashboardStructures(
                        doc, spRows, symbolsByLayer, hostLevelName: hostLevelName,
                        layerWorksetMap: layerWorksetMap, log: log.Log,
                        paramMap: fams[sp].ParamMap, ptsInfo: spPts, systemTypeMap: systemTypeMap);
                    created += placedRes.created;
                    failed += placedRes.failed;
                    mode = placedRes.mode;
                    instances.AddRange(placedRes.instances);
                }
            }
            catch (Exception ex) when (!(ex is ScriptExit))
            {
                log.Log(Py.FormatExc(ex));
                Forms.Alert(Py.Fmt("Placement stopped: {}\n\nFull details are in the output window.", ex.Message),
                            exitscript: true);
                throw Script.Exit();
            }
            if (instances.Count > 0)
            {
                try
                {
                    List<ElementId> ids = instances.Select(i => i.Id).ToList();
                    RevitSelection.Get().SetTo(ids);
                    try
                    {
                        log.Log(Py.Fmt("All placed instances are now SELECTED. First one: {}", output.Linkify(ids[0])));
                    }
                    catch (Exception)
                    {
                    }
                    UIDocument uidoc = Session.UiDoc;
                    uidoc.ShowElements(ids);
                }
                catch (Exception)
                {
                }
            }
            if (created == 0)
                Forms.Alert(Py.Fmt("Nothing was placed ({} attempted).\n\nThe exact " +
                                   "placement errors are listed in the output window - " +
                                   "send them to me. Most likely causes: the family " +
                                   "rejects point placement (work-plane based) or the " +
                                   "survey offset in Settings doesn't match this model.", rows.Count));
            else
                Forms.Alert(Py.Fmt("Placed {} of {} chambers at true elevations.\n" +
                                   "Transform: {}\n\nThey are SELECTED and the view has " +
                                   "zoomed to them. The output window shows the offsets, " +
                                   "the position span and the parameter report.", created, rows.Count, mode));
        }
    }
}
