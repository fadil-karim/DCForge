using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Conduits > Pipes to Conduits (port of
    /// 09_Conduits.panel/00_PipesToConduits.pushbutton/script.py) - a conduit
    /// on every selected pipe's line, at the pipe's nominal size, behind a
    /// dialog.
    ///
    /// Select pipes and click (nothing selected drops into pick mode after
    /// the dialog - pick pipes, then ENTER or Finish). Each STRAIGHT pipe
    /// gets a conduit on the same line, hosted on the pipe's reference
    /// level, taking the pipe's nominal diameter, workset and Mark. The
    /// pipes are left untouched - delete them once you're happy.
    ///
    /// The dialog picks the CONDUIT TYPE and shows the STANDARD it follows
    /// (Electrical Settings > Conduit Settings > Sizes). Missing pipe sizes
    /// are to be CREATED on that standard in their own committed step BEFORE
    /// any conduit is placed; with size creation off (or when the standard
    /// refuses) the conduit snaps to the nearest existing size instead.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class PipesToConduitsCommand : DcaCommand
    {
        private Logger _log;

        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "PipesToConduits");
            _log = log;

            log.Log("### Pipes to Conduits");

            // -----------------------------------------------------------------
            // 1. Pre-selection (pick mode comes AFTER the dialog when empty)
            // -----------------------------------------------------------------
            var pipes = new List<Pipe>();
            foreach (ElementId eid in UiDoc.Selection.GetElementIds())
            {
                if (Doc.GetElement(eid) is Pipe el) pipes.Add(el);
            }

            // -----------------------------------------------------------------
            // 2. Conduit types + the STANDARD each one follows
            // -----------------------------------------------------------------
            List<ConduitType> ctypes = new FilteredElementCollector(Doc).OfClass(typeof(ConduitType))
                .Cast<ConduitType>().ToList();
            if (ctypes.Count == 0)
            {
                Forms.Alert("This model has no CONDUIT TYPES - load or create one " +
                            "first (Electrical > Conduit).", exitscript: true);
                throw Script.Exit();
            }

            var byName = new Dictionary<string, ConduitType>();
            var stdByName = new Dictionary<string, string>();
            foreach (ConduitType ct in ctypes)
            {
                string nm = RevitUtil.SafeName(ct);
                byName[nm] = ct;
                stdByName[nm] = StandardOf(ct);
            }

            Dictionary<string, List<double>> sizesByStd = ReadSizeSettings();
            List<string> stdKeys = Py.Sorted(sizesByStd.Keys);
            if (stdKeys.Count > 0)
            {
                log.Log(Py.Fmt("Conduit standards in this model: {}.",
                               string.Join(", ", stdKeys.Select(k => Py.Fmt("{} ({} sizes)", k, sizesByStd[k].Count)))));
            }
            else
            {
                log.Log("NOTE: no conduit standards found - sizes can't be created, " +
                        "diameters snap to the type's existing sizes.");
            }

            // -----------------------------------------------------------------
            // 3. The dialog
            // -----------------------------------------------------------------
            JObj settings = Config.LoadSettings();
            (string remType, bool remAdd, double remWall) = ConduitLib.ConduitSettings(settings);
            var win = new ConduitWindow(Py.Sorted(byName.Keys), remType, remAdd, remWall, pipes.Count,
                                        stdKeys, stdByName, sizesByStd);
            win.ShowDialog();
            if (win.Result == null)
            {
                Forms.Alert("Cancelled - nothing was created.", exitscript: true);
                throw Script.Exit();
            }

            ConduitWindow.Choice result = win.Result;
            ConduitType ctype = byName[result.Type];
            bool addSizes = result.AddSizes;
            double? wallMm = result.Wall;
            string stdName = result.Std;

            try
            {
                settings[ConduitLib.SETTINGS_CONDUIT_TYPE] = result.Type;
                settings[ConduitLib.SETTINGS_CONDUIT_ADD_SIZES] = addSizes;
                if (wallMm.HasValue && wallMm.Value != 0) settings[ConduitLib.SETTINGS_CONDUIT_WALL] = wallMm.Value;
                Config.SaveSettings(settings);
            }
            catch (Exception)
            {
            }

            string reportedStd = Py.Get(stdByName, result.Type, null);
            log.Log(Py.Fmt("Conduit type: **{}** - standard **{}** (type reports '{}').",
                           result.Type, string.IsNullOrEmpty(stdName) ? "(none)" : stdName,
                           string.IsNullOrEmpty(reportedStd) ? "?" : reportedStd));
            if (addSizes)
            {
                log.Log(Py.Fmt("Missing sizes WILL be created on '{}': trade = outer = the " +
                               "pipe size, inner = trade - 2 x {:g} mm.", stdName, wallMm));
            }
            else
            {
                log.Log("Size creation is OFF - diameters snap to the standard's " +
                        "existing sizes.");
            }

            // -----------------------------------------------------------------
            // 4. Pick mode when nothing was pre-selected
            // -----------------------------------------------------------------
            if (pipes.Count == 0)
            {
                log.Log("Pick the pipes in the view, then press **ENTER** (or hit " +
                        "Finish on the options bar).");
                try
                {
                    IList<Reference> refs;
                    using (new EnterFinishesPick(UiApp))
                    {
                        refs = UiDoc.Selection.PickObjects(
                            ObjectType.Element, new PickFilter(e => e is Pipe, (r, p) => false),
                            "Pick the PIPES to turn into conduits - click them or " +
                            "drag a selection box, then press ENTER (or hit FINISH)");
                    }
                    var seen = new HashSet<long>();
                    foreach (Reference r in refs)
                    {
                        if (seen.Contains(RevitUtil.IdValue(r.ElementId))) continue;
                        seen.Add(RevitUtil.IdValue(r.ElementId));
                        if (Doc.GetElement(r.ElementId) is Pipe el) pipes.Add(el);
                    }
                }
                catch (Exception)
                {
                    pipes = new List<Pipe>();
                }
            }

            if (pipes.Count == 0)
            {
                Forms.Alert("No pipes selected - nothing to do.", exitscript: true);
                throw Script.Exit();
            }

            log.Log(Py.Fmt("**{}** pipe(s) selected.", pipes.Count));

            // -----------------------------------------------------------------
            // 5. Read the pipes: line, nominal, level
            // -----------------------------------------------------------------
            Level anyLevel = null;
            foreach (Level l in new FilteredElementCollector(Doc).OfClass(typeof(Level)).Cast<Level>())
            {
                if (anyLevel == null || l.Elevation < anyLevel.Elevation) anyLevel = l;
            }
            if (anyLevel == null)
            {
                Forms.Alert("This model has no levels - nothing to host the " +
                            "conduits on.", exitscript: true);
                throw Script.Exit();
            }

            var rows = new List<(Pipe P, Line Crv, double Dia, ElementId LvlId)>();
            int skippedCurved = 0;
            int skippedNodia = 0;
            foreach (Pipe p in pipes)
            {
                Location loc = p.Location;
                Curve crv0 = loc is LocationCurve lc ? lc.Curve : null;
                if (!(crv0 is Line crv))
                {
                    skippedCurved += 1;        // conduits are straight-only
                    continue;
                }
                double? dia = Dbl(p, BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
                if (dia == null || dia.Value == 0)
                {
                    skippedNodia += 1;
                    continue;
                }
                Level lvl = null;
                try
                {
                    lvl = p.ReferenceLevel;
                }
                catch (Exception)
                {
                }
                rows.Add((p, crv, dia.Value, lvl != null ? lvl.Id : anyLevel.Id));
            }

            if (rows.Count == 0)
            {
                Forms.Alert(Py.Fmt("Nothing usable: {} curved pipe(s) skipped (conduits " +
                                   "are straight-only), {} with no diameter.",
                                   skippedCurved, skippedNodia), exitscript: true);
                throw Script.Exit();
            }

            List<double> wantedMm = Py.Sorted(rows.Select(r => Py.Round(RevitUtil.Ft2Mm(r.Dia), 3)).Distinct());
            log.Log(Py.Fmt("Pipe sizes: {}.",
                           string.Join(", ", wantedMm.Select(v => Py.Fmt("{:g} mm", v)))));

            // -----------------------------------------------------------------
            // 6. CREATE the missing sizes on the standard - own transaction,
            //    committed and verified BEFORE any conduit is placed
            // -----------------------------------------------------------------
            List<double> availMm = AvailFor(sizesByStd, stdName);
            var added = new List<(double Trade, double Inner)>();
            var addFailed = new List<(double Trade, string Reason)>();

            if (addSizes && !string.IsNullOrEmpty(stdName))
            {
                List<double> toAdd = ConduitLib.MissingSizes(availMm, wantedMm);
                if (toAdd.Count > 0)
                {
                    var t1 = new Transaction(Doc, Brand.Text("Conduit sizes for standard ") + stdName);
                    t1.Start();
                    ConduitSizeSettings css = null;
                    try
                    {
                        css = ConduitSizeSettings.GetConduitSizeSettings(Doc);
                    }
                    catch (Exception ex)
                    {
                        log.Log(Py.Fmt("Couldn't open the conduit size settings: {}", ex.Message));
                    }
                    // the standard's sizes as they were before this run - the
                    // bend radius of every new size is scaled from them
                    List<(double Outer, double Bend)> shapes = css != null ? SizeShapes(css, stdName)
                                                                            : new List<(double Outer, double Bend)>();
                    foreach (double w in toAdd)
                    {
                        if (css == null)
                        {
                            addFailed.Add((w, "size settings unavailable"));
                            continue;
                        }
                        double inner = ConduitLib.InnerFromTrade(w, wallMm.Value);
                        try
                        {
                            // trade size = outer diameter = the pipe's size; inner
                            // from the thickness the dialog asked for
                            double outerFt = RevitUtil.Mm2Ft(w);
                            double bendFt = ConduitLib.BendRadiusFor(shapes, outerFt);
                            css.AddSize(stdName, new ConduitSize(outerFt, RevitUtil.Mm2Ft(inner), outerFt,
                                                                 bendFt, true, true));
                            added.Add((w, inner));
                        }
                        catch (Exception ex)
                        {
                            addFailed.Add((w, Py.Fmt("{}", ex.Message)));
                        }
                    }
                    t1.Commit();
                    try
                    {
                        Doc.Regenerate();
                    }
                    catch (Exception)
                    {
                    }
                    // re-read what REALLY landed - the size list the conduits get
                    sizesByStd = ReadSizeSettings();
                    availMm = AvailFor(sizesByStd, stdName);
                    log.Log(Py.Fmt("Standard '{}' now defines {} size(s).", stdName, availMm.Count));
                    foreach (var a in added)
                        log.Log(Py.Fmt("- created {:g} mm (trade = outer, inner {:g} mm).", a.Trade, a.Inner));
                    foreach (var f in addFailed)
                        log.Log(Py.Fmt("- could NOT create {:g} mm: {}", f.Trade, f.Reason));
                }
                else
                {
                    log.Log(Py.Fmt("Standard '{}' already has every pipe size.", stdName));
                }
            }

            List<double> stillMissing = ConduitLib.MissingSizes(availMm, wantedMm);
            if (stillMissing.Count > 0)
            {
                log.Log(Py.Fmt("Sizes still missing from '{}' (their conduits SNAP to the " +
                               "nearest existing size): {}.",
                               string.IsNullOrEmpty(stdName) ? "(no standard)" : stdName,
                               string.Join(", ", stillMissing.Select(v => Py.Fmt("{:g} mm", v)))));
            }

            // -----------------------------------------------------------------
            // 7. Place - one conduit per pipe
            // -----------------------------------------------------------------
            int created = 0;
            int failed = 0;
            int diaSet = 0;
            int diaFailed = 0;
            var snapped = new Dictionary<double, double>();         // want_mm -> used_mm

            var t = new Transaction(Doc, Brand.Text("Pipes to Conduits"));
            t.Start();

            foreach (var row in rows)
            {
                Pipe p = row.P;
                double dia = row.Dia;
                var sub = new SubTransaction(Doc);
                try
                {
                    sub.Start();
                    Conduit c = Conduit.Create(Doc, ctype.Id, row.Crv.GetEndPoint(0), row.Crv.GetEndPoint(1), row.LvlId);
                    double want = Py.Round(RevitUtil.Ft2Mm(dia), 3);
                    (double? use, bool exact) = availMm.Count > 0 ? ConduitLib.PickSize(availMm, want) : (null, false);
                    try
                    {
                        Parameter dp = c.get_Parameter(BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM);
                        if (dp != null && !dp.IsReadOnly)
                        {
                            dp.Set(use.HasValue ? RevitUtil.Mm2Ft(use.Value) : dia);
                            double got = dp.AsDouble();
                            double target = use ?? want;
                            if (Math.Abs(RevitUtil.Ft2Mm(got) - target) <= ConduitLib.SIZE_TOL_MM)
                            {
                                diaSet += 1;
                                if (use.HasValue && !exact) snapped[want] = use.Value;
                            }
                            else
                            {
                                diaFailed += 1;
                            }
                        }
                        else
                        {
                            diaFailed += 1;
                        }
                    }
                    catch (Exception ex)
                    {
                        diaFailed += 1;
                        log.Log(Py.Fmt("- diameter refused on pipe {} ({:g} mm): {}", p.Id, want, ex.Message));
                    }
                    // keep the pipe's workset and Mark
                    try
                    {
                        if (Doc.IsWorkshared)
                        {
                            Parameter wp = p.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
                            Parameter wc = c.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
                            if (wp != null && wc != null && !wc.IsReadOnly)
                                wc.Set(wp.AsInteger());
                        }
                    }
                    catch (Exception)
                    {
                    }
                    try
                    {
                        Parameter mk = p.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                        Parameter mc = c.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                        if (mk != null && mc != null && !mc.IsReadOnly && !string.IsNullOrEmpty(mk.AsString()))
                            mc.Set(mk.AsString());
                    }
                    catch (Exception)
                    {
                    }
                    sub.Commit();
                    created += 1;
                }
                catch (Exception ex)
                {
                    try
                    {
                        sub.RollBack();
                    }
                    catch (Exception)
                    {
                    }
                    failed += 1;
                    log.Log(Py.Fmt("- failed on pipe {}: {}", p.Id, ex.Message));
                }
            }

            t.Commit();

            // -----------------------------------------------------------------
            // 8. Report
            // -----------------------------------------------------------------
            log.Log(Py.Fmt("Created **{}** conduit(s), diameters set on {}, diameter refused " +
                           "on {}, failed {}.", created, diaSet, diaFailed, failed));
            foreach (double wnt in Py.Sorted(snapped.Keys))
            {
                log.Log(Py.Fmt("- {:g} mm pipe SNAPPED to the nearest conduit size " +
                               "{:g} mm.", wnt, snapped[wnt]));
            }
            if (skippedCurved != 0)
                log.Log(Py.Fmt("Skipped {} CURVED pipe(s) - conduits are straight-only.", skippedCurved));
            if (skippedNodia != 0)
                log.Log(Py.Fmt("Skipped {} pipe(s) with no diameter.", skippedNodia));
            log.Log("The pipes are untouched - delete them once you're happy.");

            var msg = new List<string>
            {
                Py.Fmt("Created: {}", created),
                Py.Fmt("Diameters set: {}", diaSet),
            };
            if (added.Count > 0)
                msg.Add(Py.Fmt("Sizes created on '{}': {}", stdName,
                               string.Join(", ", added.Select(a => Py.Fmt("{:g}", a.Trade)))));
            if (addFailed.Count > 0)
                msg.Add(Py.Fmt("Sizes refused: {} (see report)", addFailed.Count));
            if (snapped.Count > 0)
                msg.Add(Py.Fmt("Snapped to nearest size: {}", snapped.Count));
            if (diaFailed != 0)
                msg.Add(Py.Fmt("Diameter refused: {} (see report)", diaFailed));
            if (skippedCurved != 0)
                msg.Add(Py.Fmt("Curved pipes skipped: {}", skippedCurved));
            if (failed != 0)
                msg.Add(Py.Fmt("Failed: {}", failed));
            msg.Add("");
            msg.Add("The pipes are untouched.");
            Forms.Alert(string.Join("\n", msg), title: "Pipes to Conduits");
            log.Close();
        }

        /// <summary>
        /// (outer diameter, bend radius) in feet of every size the standard
        /// <paramref name="stdName"/> defines; empty when it cannot be read.
        /// </summary>
        private static List<(double Outer, double Bend)> SizeShapes(ConduitSizeSettings css, string stdName)
        {
            var res = new List<(double Outer, double Bend)>();
            try
            {
                foreach (KeyValuePair<string, ConduitSizes> kv in css)
                {
                    if (kv.Key != stdName) continue;
                    foreach (ConduitSize cs in kv.Value)
                        res.Add((cs.OuterDiameter, cs.BendRadius));
                }
            }
            catch (Exception)
            {
                res.Clear();
            }
            return res;
        }

        /// <summary>list(sizes_by_std.get(std_name) or [])</summary>
        private static List<double> AvailFor(Dictionary<string, List<double>> sizesByStd, string stdName)
        {
            List<double> got = stdName != null ? Py.Get(sizesByStd, stdName, null) : null;
            return got != null ? new List<double>(got) : new List<double>();
        }

        /// <summary>
        /// The type's Standard parameter as TEXT, however this Revit build
        /// stores it (string, display string, or an element id).
        /// </summary>
        private string StandardOf(ConduitType ct)
        {
            Parameter sp;
            try
            {
                sp = ct.get_Parameter(BuiltInParameter.CONDUIT_STANDARD_TYPE_PARAM);
            }
            catch (Exception)
            {
                sp = null;
            }
            if (sp == null)
            {
                try
                {
                    sp = ct.LookupParameter("Standard");
                }
                catch (Exception)
                {
                    sp = null;
                }
            }
            if (sp == null) return "";
            try
            {
                string v = sp.AsString();
                if (!string.IsNullOrEmpty(v)) return v;
            }
            catch (Exception)
            {
            }
            try
            {
                string v = sp.AsValueString();
                if (!string.IsNullOrEmpty(v)) return v;
            }
            catch (Exception)
            {
            }
            try
            {
                ElementId eid = sp.AsElementId();
                if (eid != null && eid != ElementId.InvalidElementId)
                {
                    Element el = Doc.GetElement(eid);
                    if (el != null && !string.IsNullOrEmpty(el.Name)) return el.Name;
                }
            }
            catch (Exception)
            {
            }
            return "";
        }

        /// <summary>
        /// {standard key: [nominal mm, ...]} straight from the document's
        /// conduit size settings - called again after sizes are added so the
        /// report shows what REALLY landed.
        /// </summary>
        private Dictionary<string, List<double>> ReadSizeSettings()
        {
            var res = new Dictionary<string, List<double>>();
            try
            {
                foreach (KeyValuePair<string, ConduitSizes> kv in ConduitSizeSettings.GetConduitSizeSettings(Doc))
                {
                    var mmList = new List<double>();
                    foreach (ConduitSize cs in kv.Value)
                        mmList.Add(RevitUtil.Ft2Mm(cs.NominalDiameter));
                    res[kv.Key] = mmList;
                }
            }
            catch (Exception ex)
            {
                _log.Log(Py.Fmt("NOTE: couldn't read the conduit size settings: {}", ex.Message));
            }
            return res;
        }

        private static double? Dbl(Element el, BuiltInParameter bip)
        {
            try
            {
                Parameter p = el.get_Parameter(bip);
                if (p != null && p.HasValue) return p.AsDouble();
            }
            catch (Exception)
            {
            }
            return null;
        }
    }
}
