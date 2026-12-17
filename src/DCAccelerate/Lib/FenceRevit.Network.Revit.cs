using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_fence_revit.py, part 3: the fence NETWORK -
    // shared by Fence Network and Update Fence. The planning (corners, double
    // posts, stations, marks) is FenceRevit.PlanNetwork in the Core half.
    public static partial class FenceRevit
    {
        /// <summary>
        /// Model a fence NETWORK inside the caller's open Transaction.
        /// <paramref name="terrains"/> are the terrain items - stations drape
        /// onto whichever of the terrain surfaces the ray actually hits.
        ///
        /// Strategy: CORNERS FIRST, then the in-between posts.
        ///
        ///   - a corner is ANY intersection of the lines: shared endpoints,
        ///     mid-line crossings, and T-junctions (a line ending on another's
        ///     run);
        ///   - at each corner the incident configuration nearest the TOP of
        ///     the config list wins, and its END post + foundation stand
        ///     there;
        ///   - when the winner's END PRIORITY is ON, every OTHER line that
        ///     TERMINATES at that corner places its own end post right next to
        ///     the winner's, on its own line - offset so the two end foundation
        ///     circles TOUCH (family 'Diameter' parameters);
        ///   - each line then fills in between at its config's spacing,
        ///     counted from the corner (or from its double post) - the
        ///     leftover only SHORTENS the last bay, so posts never double up
        ///     along a run.
        ///
        /// Returns (records, notes, placed, missed). Raises ValueError (before
        /// anything is placed) on the sanity cap or when nothing is mappable.
        /// <paramref name="markOpts"/> = (enabled, prefix) from
        /// Fence.MarkSettings: when enabled EVERY post + foundation gets a
        /// Mark, numbered clockwise from the top-priority line.
        /// <paramref name="tocOpts"/> = (param name, equation) from
        /// Fence.TocSettings: every foundation gets the evaluated TOC written.
        /// </summary>
        public static (List<JObj> Records, List<string> Notes, int Placed, int Missed) ModelNetwork(
            Document doc, IEnumerable<CurveElement> lineEls, IList<TerrainItem> terrains, IDictionary<string, object> cfgs,
            View3D view3d, Action<string> say = null, (bool Enabled, string Prefix)? markOpts = null,
            (string Param, string Formula)? tocOpts = null)
        {
            var notes = new List<string>();

            void Note(string msg)
            {
                notes.Add(msg);
                if (say != null) say(msg);
            }

            List<CurveElement> lines = lineEls.ToList();
            List<Level> levels = SortedLevels(doc);
            ReferenceIntersector ri = MakeIntersector(view3d, links: AnyLinked(terrains));
            HashSet<object> terrainId = TerrainKeys(terrains);
            double rayZ = RayStartZ(terrains.Concat(lines.Select(l => (TerrainItem)l)));

            // ---- lines -> configs by style, corners, doubles, stations, marks
            var netLines = lines.Select(el => new NetLine
            {
                Tag = el, Id = RevitUtil.IdValue(el.Id), Style = LineStyleName(el), Poly = Tessellate(el),
            });
            NetworkPlan plan = PlanNetwork(
                netLines, cfgs, markOpts, Mm2Ft, Ft2Mm,
                lbl => SymbolDiameterFt(SymbolByLabel(doc, lbl, Fence.FOUNDATION_CATEGORIES)),
                Note);
            bool markOn = plan.MarkOn;

            // ---- place: corners FIRST, then doubles, then in-between ---------
            var records = new List<JObj>();
            int missed = 0;
            var tocProblems = new List<string>();
            var symCache = new Dictionary<(string Label, string What), FamilySymbol>();

            FamilySymbol Sym(string label, IEnumerable<string> cats, string what)
            {
                var key = (label, what);
                FamilySymbol cached;
                if (symCache.TryGetValue(key, out cached)) return cached;
                FamilySymbol sym = !string.IsNullOrEmpty(label) ? SymbolByLabel(doc, label, cats) : null;
                if (!string.IsNullOrEmpty(label) && sym == null)
                    Note(Py.Fmt("! {} family '{}' is NOT in this model - skipped", what, label));
                symCache[key] = sym;
                return sym;
            }

            void Put(NetPut put)
            {
                IDictionary<string, object> cfg = put.Cfg;
                bool useEnds = put.UseEnds;
                var labels = PutFamilies(cfg, useEnds);
                FamilySymbol postSym = Sym(labels.Post, Fence.POST_CATEGORIES, "post");
                FamilySymbol fndSym = Sym(labels.Foundation, Fence.FOUNDATION_CATEGORIES, "foundation");
                FamilySymbol primary = postSym, secondary = fndSym;
                if (primary == null)
                {
                    primary = fndSym;
                    secondary = null;
                }
                if (primary == null) return;
                XYZ hit = TopmostHit(doc, ri, new XYZ(put.X, put.Y, rayZ), terrainId);
                if (hit == null)
                {
                    missed += 1;
                    return;
                }
                Level lvl = LevelFor(levels, hit.Z);
                object rot = Get(cfg, "rotation_deg");
                double ang = Math.Atan2(put.Tangent.Y, put.Tangent.X) +
                             Py.Radians(Py.Float(Py.Truthy(rot) ? rot : (object)0.0));
                foreach (FamilySymbol sy in new[] { primary, secondary })
                {
                    if (sy == null) continue;
                    try
                    {
                        if (!sy.IsActive)
                        {
                            sy.Activate();
                            doc.Regenerate();
                        }
                    }
                    catch (Exception) { }
                }
                FamilyInstance inst;
                try
                {
                    inst = PlaceOne(doc, primary, hit, lvl, ang);
                }
                catch (Exception ex)
                {
                    Note(Py.Fmt("! placement failed: {}", ex.Message));
                    return;
                }
                object ep = Get(cfg, "easting_param"), np = Get(cfg, "northing_param");
                var coords = (Py.Truthy(ep) ? Py.Str(ep) : Fence.EASTING_PARAM,
                              Py.Truthy(np) ? Py.Str(np) : Fence.NORTHING_PARAM);
                if (IsFoundation(inst))
                {
                    SetCoordParams(doc, inst, hit, coords.Item1, coords.Item2);
                    if (tocOpts != null) SetToc(doc, inst, hit, tocOpts.Value.Param, tocOpts.Value.Formula, tocProblems);
                    ApplyFndDims(doc, inst, hit, FndDimsOf(cfg, useEnds), tocProblems);
                }
                else
                {
                    ApplyPostDims(doc, inst, hit, PostDimsOf(cfg, useEnds), tocProblems);
                }
                if (markOn) SetMark(inst, put.Mark);
                var rec = new JObj { ["uid"] = inst.UniqueId };
                if (secondary != null)
                {
                    try
                    {
                        FamilyInstance fInst = PlaceOne(doc, secondary, hit, lvl, ang);
                        rec["foundation_uid"] = fInst.UniqueId;
                        SetCoordParams(doc, fInst, hit, coords.Item1, coords.Item2);
                        if (tocOpts != null)
                            SetToc(doc, fInst, hit, tocOpts.Value.Param, tocOpts.Value.Formula, tocProblems);
                        ApplyFndDims(doc, fInst, hit, FndDimsOf(cfg, useEnds), tocProblems);
                        if (markOn) SetMark(fInst, put.Mark);
                    }
                    catch (Exception ex)
                    {
                        Note(Py.Fmt("! foundation placement failed: {}", ex.Message));
                    }
                }
                records.Add(rec);
            }

            foreach (NetPut put in plan.Puts) Put(put);
            // panels: one per bay, centred, aligned to the line, width = bay
            var netMissed = new List<double>();
            foreach (NetEdge e in plan.Edges)
            {
                string pnlLbl = S(Get(e.Cfg, "panel"));
                if (pnlLbl.Length == 0) continue;
                FamilySymbol pnlSym = Sym(pnlLbl, Fence.PANEL_CATEGORIES, "panel");
                if (pnlSym == null) continue;
                object wp = Get(e.Cfg, "panel_width_param");
                PlacePanels(doc, pnlSym, e.Poly, e.PostStations, terrainId, ri, rayZ, levels, records, netMissed,
                            Py.Truthy(wp) ? Py.Str(wp) : null);
            }
            missed += netMissed.Count;
            if (tocProblems.Count > 0) Note(Py.Fmt("! TOC: {}", tocProblems[0]));

            return (records, notes, records.Count, missed);
        }

        /// <summary>ModelNetwork on ONE terrain item (the Python accepted either).</summary>
        public static (List<JObj> Records, List<string> Notes, int Placed, int Missed) ModelNetwork(
            Document doc, IEnumerable<CurveElement> lineEls, TerrainItem terrain, IDictionary<string, object> cfgs,
            View3D view3d, Action<string> say = null, (bool Enabled, string Prefix)? markOpts = null,
            (string Param, string Formula)? tocOpts = null)
        {
            return ModelNetwork(doc, lineEls, new List<TerrainItem> { terrain }, cfgs, view3d, say, markOpts, tocOpts);
        }
    }
}
