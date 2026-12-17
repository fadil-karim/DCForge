using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Civil 3D Conversion > Place Pipes (port of
    /// 01_Civil3DConversion.panel/02_PlacePipes.pushbutton/script.py) - read
    /// a dashboard export (MODEL-*.json or PIPES-*.json) and place Revit
    /// pipes, driven from ONE setup window:
    ///
    ///   * browse to the export - layers list with per-row workset assignment
    ///     (pre-filled from the export's workset map / previous runs),
    ///   * pipe type / system type / segment / host level dropdowns
    ///     (Settings-configured names preselected),
    ///   * option: every pipe takes the piping system type named exactly like
    ///     its layer (created by Project Setup); unmapped layers fall back to
    ///     the picked system type.
    ///
    /// Placement mechanics are those of Model Pipes: the export's circular
    /// sizes are ensured on the picked Segment (idempotent, non-fatal), the
    /// survey transform tries the Settings offsets then the model's own
    /// position - with the place-at-internal-origin rescue when neither fits
    /// - and every pipe gets its Mark, snapped diameter, workset and 'Pipe
    /// Segment'. Rectangular duct-bank rows are skipped: only circular runs
    /// become pipes.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class PlacePipesCommand : DcaCommand
    {
        private const string ACTIVE = PlacePipesWindow.ACTIVE;
        private const string COORD_MODEL = PlacePipesWindow.COORD_MODEL;
        private const string COORD_SETTINGS = PlacePipesWindow.COORD_SETTINGS;
        private const string DATUM_SETTINGS = PlacePipesWindow.DATUM_SETTINGS;

        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "DashboardPlacePipes");
            Document doc = Doc;

            string defaultPt = Config.GetPipeTypeName();
            string defaultSt = Config.GetPipeSystemTypeName();
            string defaultLvl = Config.GetPipeHostLevelName();
            string defaultSeg = Config.GetLandXmlSegmentName();
            JObj savedMap = Config.GetDashboardLayerWorksetMap();
            List<string> worksets = LandXmlPlace2.ListWorksets(doc);
            var mp = LandXmlPlace2.ModelSurveyPosition(doc);
            bool hasGeoref = mp != null && (Math.Abs(mp.Value.e0M) > 1e-6
                                            || Math.Abs(mp.Value.n0M) > 1e-6);

            log.Log("### Place Pipes from dashboard export");

            var win = new PlacePipesWindow(doc, worksets, savedMap, hasGeoref,
                                           defaultPt, defaultSt, defaultLvl, defaultSeg);
            win.ShowDialog();
            PlacePipesWindow.PlaceResult res = win.Result;
            if (res == null)
            {
                log.Log("Cancelled.");
                log.Close();
                throw Script.Exit();
            }

            JObj meta = win.Meta;
            List<JObj> rows = win.Rows;
            int skippedBox = win.SkippedBox;
            foreach (string n in win.Notes)
                log.Log(n);
            if (Py.Truthy(meta.Get("source")))
            {
                object scope = meta.Get("scope");
                log.Log(Py.Fmt("Source: **{}**   scope: {}", meta.Get("source"),
                               Py.Truthy(scope) ? scope : "?"));
            }
            List<string> chosenLayers = res.Layers;
            Dictionary<string, string> layerWorksetMap = res.WsMap;
            string pipeTypeName = res.PipeType;
            string systemTypeName = res.SystemType;
            string segmentName = res.Segment;
            string hostLevelName = res.Level;
            log.Log("Layers: " + string.Join(", ", chosenLayers.Select(l =>
            {
                string w = Py.Get(layerWorksetMap, l, null);
                return Py.Fmt("{} -> {}", l, !string.IsNullOrEmpty(w) ? w : ACTIVE);
            })));
            log.Log(Py.Fmt("Coordinates: **{}**", res.PreferModel ? COORD_MODEL : COORD_SETTINGS));
            log.Log(Py.Fmt("Pipe type **{}**, fallback system **{}**, segment **{}**, level " +
                           "**{}**.", pipeTypeName, systemTypeName,
                           !string.IsNullOrEmpty(segmentName) ? segmentName : "(routing preferences)",
                           hostLevelName));

            // vertical datum: site levels are measured ABOVE the picked level,
            // so a 47.85 m invert lands 47.85 m over it and the displayed
            // elevations read the site values (the numeric Settings Z stays
            // available as the fallback option)
            string datumLevelName = res.DatumLevel ?? "";
            double? datumOffZ = null;
            if (datumLevelName.Length != 0)
            {
                foreach (Level lv in new FilteredElementCollector(doc).OfClass(typeof(Level)))
                {
                    if (RevitUtil.SafeName(lv) == datumLevelName)
                    {
                        datumOffZ = LandXmlPlace2.DatumOffZM(lv.Elevation);
                        break;
                    }
                }
                if (datumOffZ == null)
                {
                    Forms.Alert(Py.Fmt("Level '{}' disappeared - nothing was placed.", datumLevelName),
                                exitscript: true);
                    throw Script.Exit();
                }
                log.Log(Py.Fmt("Vertical datum: site levels measured above level **{}** " +
                               "(internal {:+.3f} m).", datumLevelName, -datumOffZ.Value));
            }
            else
            {
                log.Log("Vertical datum: numeric Z offset from Settings.");
            }
            try
            {
                JObj s0 = Config.LoadSettings();
                s0["landxml_datum_level"] = datumLevelName.Length != 0 ? datumLevelName : DATUM_SETTINGS;
                Config.SaveSettings(s0);
            }
            catch (Exception)
            {
            }

            // Persist only when workshared (the non-workshared branch forces ''
            // and would clobber real names) - same rule as before.
            if (worksets.Count != 0)
            {
                var merged = new JObj(savedMap);
                foreach (KeyValuePair<string, string> kv in layerWorksetMap)
                    merged[kv.Key] = kv.Value;
                try
                {
                    Config.SaveDashboardLayerWorksetMap(merged);
                }
                catch (Exception)
                {
                }
            }

            // layer-named system types (same automation as Place Structures) --
            Dictionary<string, ElementId> networkSystemMap = null;
            if (res.LayerSystems)
            {
                var byName = new Dictionary<string, ElementId>();
                foreach (Element pst in new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType)))
                {
                    // a system type without a name raised here in the Python too
                    string nm = Py.Strip(LandXmlPlace2.ElName(pst)).ToLowerInvariant();
                    if (nm.Length != 0 && !byName.ContainsKey(nm))
                        byName[nm] = pst.Id;
                }
                networkSystemMap = new Dictionary<string, ElementId>();
                var missing = new List<string>();
                foreach (string lay in chosenLayers)
                {
                    ElementId stid = Py.Get(byName, Py.Strip(lay).ToLowerInvariant(), null);
                    if (stid != null)
                        networkSystemMap[lay] = stid;
                    else
                        missing.Add(lay);
                }
                log.Log(Py.Fmt("Layer-named system types found for **{}** of {} layer(s){}.",
                               networkSystemMap.Count, chosenLayers.Count,
                               missing.Count != 0
                                   ? Py.Fmt(" - falling back to '{}' for: {} (run Project Setup from " +
                                            "this export to create them)",
                                            systemTypeName, string.Join(", ", missing))
                                   : ""));
                if (networkSystemMap.Count == 0)
                    networkSystemMap = null;
            }

            // ---------------------------------------------------------------
            // Ensure the export's circular sizes exist on the picked Segment
            // (identical to Model Pipes; idempotent, non-fatal)
            // ---------------------------------------------------------------
            var chosenSet = new HashSet<string>(chosenLayers);
            string segName = !string.IsNullOrEmpty(segmentName) ? segmentName : Config.GetLandXmlSegmentName();
            if (string.IsNullOrEmpty(segName))
            {
                log.Log("Pipe sizes: no segment picked or configured - skipped " +
                        "(use Create Pipe Sizes for a manual run).");
            }
            else
            {
                PipeSegment segment = null;
                foreach ((string nm, PipeSegment sg) in PipeSizes.ListPipeSegments(doc))
                {
                    if (nm == segName)
                    {
                        segment = sg;
                        break;
                    }
                }
                if (segment == null)
                {
                    log.Log(Py.Fmt("Pipe sizes: segment '{}' not found in this model - skipped.", segName));
                }
                else
                {
                    try
                    {
                        List<JObj> sizes = DashboardPipes.DistinctCircularSizes(
                            rows.Where(r => r["layer"] is string && chosenSet.Contains((string)r["layer"])));
                        if (sizes.Count != 0)
                        {
                            var (added, present, failedSz) = PipeSizes.AddSizesToSegment(doc, segment, sizes, log: log.Log);
                            log.Log(Py.Fmt("Pipe sizes on '{}': added {}, already present {}, " +
                                           "failed {}.", segName, added, present, failedSz));
                        }
                        else
                        {
                            log.Log("Pipe sizes: no circular sizes in this export - " +
                                    "nothing to add.");
                        }
                    }
                    catch (Exception ex) when (!(ex is ScriptExit))
                    {
                        log.Log(Py.Fmt("Pipe sizes: could not update segment '{}' (non-fatal): {}",
                                       segName, ex.Message));
                    }
                }
            }

            // ---------------------------------------------------------------
            // Place - same engine as Model Pipes; on a transform failure,
            // offer the export origin as the offset (same rescue the
            // structure placer offers)
            // ---------------------------------------------------------------
            List<JObj> pRows = DashboardPipes.PlacementRows(rows, onlyCircular: true, layers: chosenSet);

            (int created, int failed, int skipped, string mode, int diaSet, int markSet) Place(
                double? offE = null, double? offN = null, double? offZ = null, double? rot = null)
            {
                if (offZ == null)
                    offZ = datumOffZ;    // null -> Settings, as before
                return LandXmlPlace2.PlaceLandXmlPipes(
                    doc, pRows, layerWorksetMap,
                    pipeTypeName: pipeTypeName, systemTypeName: systemTypeName,
                    hostLevelName: hostLevelName,
                    offEM: offE, offNM: offN, offZM: offZ, rotDeg: rot,
                    networkFilter: chosenSet, log: log.Log,
                    segmentName: !string.IsNullOrEmpty(segmentName) ? segmentName : null,
                    networkSystemMap: networkSystemMap,
                    preferModel: res.PreferModel,
                    datumFromLevel: datumOffZ != null);
            }

            try
            {
                (int created, int failed, int skipped, string mode, int diaSet, int markSet) placed;
                try
                {
                    placed = Place();
                }
                catch (RuntimeError ex)
                {
                    // Transform failure happens BEFORE anything is created.
                    log.Log(Py.Fmt("{}", ex.Message));
                    object oRaw = meta.Get("origin");
                    var o = Py.Truthy(oRaw) ? (IDictionary<string, object>)oRaw : new JObj();
                    object oe = Py.Get(o, "easting", null), on = Py.Get(o, "northing", null);
                    if (oe == null || on == null)
                        throw;
                    string choice = Forms.Alert(
                        Py.Fmt("{}\n\nI can place the site at the model's INTERNAL ORIGIN " +
                               "instead, using the export origin as the offset:\n" +
                               "    E {:.3f}    N {:.3f}    rot 0\n\n" +
                               "Everything stays correctly positioned relative to itself; " +
                               "you can set shared coordinates later.", ex.Message, oe, on),
                        new[] { "Place at internal origin", "Place + save offset to Settings", "Cancel" },
                        title: "No usable survey transform");
                    if (string.IsNullOrEmpty(choice) || !Py.StartsWith(choice, "Place"))
                    {
                        Forms.Alert("Cancelled - nothing was created.", exitscript: true);
                        throw Script.Exit();
                    }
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
                        catch (Exception ex2) when (!(ex2 is ScriptExit))
                        {
                            log.Log(Py.Fmt("Could not save Settings: {}", ex2.Message));
                        }
                    }
                    placed = Place(offE: Py.Float(oe), offN: Py.Float(on),
                                   offZ: datumOffZ ?? 0.0,
                                   rot: 0.0);
                }

                Forms.Alert(
                    Py.Fmt("Done.\n\nPlaced: {}\nFailed: {}\nShort-skipped: {}\n" +
                           "Diameters set: {}\nMarks set: {}\nDuct-bank rows skipped: {}\n\n" +
                           "Transform: {}", placed.created, placed.failed, placed.skipped, placed.diaSet,
                           placed.markSet, skippedBox, placed.mode),
                    title: "Pipes modelled");
            }
            catch (Exception ex) when (!(ex is ScriptExit))
            {
                log.Log(Py.Fmt("Error: {}", ex.Message));
                log.Log(Py.FormatExc(ex));
                Forms.Alert(Py.Fmt("{}:\n\n{}", AlignToTopoLogic.ExcTypeName(ex), ex.Message));
            }
            finally
            {
                log.Close();
            }
        }
    }
}
