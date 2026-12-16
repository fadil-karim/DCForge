using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using DCForge.Core;

namespace DCForge.Lib
{
    // Revit half of lib/pymep_dashboard.py, part 2: place_dashboard_structures.
    public static partial class Dashboard
    {
        // math.radians as IronPython 2.7 computes it (x * (pi / 180)) - the
        // same reasoning as LandXmlPlace2's private copy
        private static double Radians(double degrees)
        {
            return degrees * (Math.PI / 180.0);
        }

        /// <summary>clean_mark(row name), "?" when it cannot be made (_mark_of).</summary>
        private static string MarkOf(StructRow r)
        {
            var s = r.Name as string;
            return s != null ? LandXmlPlace2.CleanMark(s) : "?";
        }

        /// <summary>
        /// Place every row with its layer's type. Sizes and levels are
        /// written to INSTANCE parameters only. <paramref name="layerWorksetMap"/>
        /// ({layer: workset name, "" = active}) wins over the single
        /// <paramref name="worksetName"/>. <paramref name="systemTypeMap"/>
        /// ({lower layer: PipingSystemType ElementId}) makes each instance
        /// take its layer-named system type - the same automation as the
        /// pipes; families with no writable system parameter are counted and
        /// reported, never failed. Returns (created, failed, mode, instances).
        /// </summary>
        public static (int created, int failed, string mode, List<FamilyInstance> instances) PlaceDashboardStructures(
            Document doc, IList<StructRow> rows, IDictionary<string, FamilySymbol> symbolsByLayer, string hostLevelName,
            string worksetName = "", Action<string> log = null, IDictionary<string, string> paramMap = null,
            (List<SolvedPoint> pts, string mode, (double e, double n, double z, double rot) offs)? ptsInfo = null,
            IDictionary<string, string> layerWorksetMap = null, IDictionary<string, ElementId> systemTypeMap = null)
        {
            if (rows == null || rows.Count == 0)
                throw new ValueError("No structures to place.");

            Level lvl = null;
            foreach (Element l in new FilteredElementCollector(doc).OfClass(typeof(Level)))
            {
                if (LandXmlPlace2.ElName(l) == hostLevelName)
                {
                    lvl = (Level)l;
                    break;
                }
            }
            if (lvl == null)
                throw new ValueError(Py.Fmt("Level '{}' not found.", hostLevelName));

            // ---- transform: pre-solved by SolvePoints (or solved now) ------
            if (ptsInfo == null)
                ptsInfo = SolvePoints(doc, rows, log);
            List<SolvedPoint> pts = ptsInfo.Value.pts;
            string mode = ptsInfo.Value.mode;
            var offs = ptsInfo.Value.offs;

            // ---- worksets: one per layer (map wins over the single name) ---
            var wsByLayer = new Dictionary<string, WorksetId>();
            if (doc.IsWorkshared)
            {
                var wanted = new Dictionary<string, string>();
                if (layerWorksetMap != null && layerWorksetMap.Count > 0)
                {
                    foreach (var kv in layerWorksetMap) wanted[kv.Key] = kv.Value;
                }
                else if (!string.IsNullOrEmpty(worksetName))
                {
                    foreach (string lay in symbolsByLayer.Keys) wanted[lay] = worksetName;
                }
                if (wanted.Values.Any(v => Py.Strip(v ?? "").Length > 0))
                {
                    var idsByName = new Dictionary<string, WorksetId>();
                    foreach (Workset ws in new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset))
                        idsByName[Py.Strip(ws.Name)] = ws.Id;
                    foreach (var kv in wanted)
                    {
                        WorksetId wid = Py.Get(idsByName, Py.Strip(kv.Value ?? ""));
                        if (wid != null) wsByLayer[kv.Key] = wid;
                    }
                }
            }

            // ---- place -----------------------------------------------------
            int created = 0;
            int failed = 0;
            var placed = new List<(FamilyInstance inst, StructRow r, XYZ p, double pz)>();

            var t = new Transaction(doc, Brand.Text("Place dashboard structures"));
            t.Start();
            var activated = new HashSet<ElementId>();
            foreach (FamilySymbol sym in symbolsByLayer.Values)
            {
                if (!activated.Add(sym.Id)) continue;   // set(symbols_by_layer.values())
                try
                {
                    StructuresPlace.Activate(doc, sym);
                }
                catch (Exception)
                {
                }
            }
            var errors = new Dictionary<string, int>();
            double rotBase = Radians(offs.rot);
            foreach (SolvedPoint sp in pts)
            {
                StructRow r = sp.Row;
                var p = new XYZ(sp.X, sp.Y, 0.0);
                double pz = sp.Pz;
                FamilySymbol sym = symbolsByLayer[r.Layer];
                FamilyInstance inst = null;
                try
                {
                    inst = doc.Create.NewFamilyInstance(p, sym, lvl, StructuralType.NonStructural);
                }
                catch (Exception ex1)
                {
                    try
                    {
                        // some families refuse the level overload - place
                        // free, the level association is cosmetic for these
                        // placeholders
                        inst = doc.Create.NewFamilyInstance(p, sym, StructuralType.NonStructural);
                    }
                    catch (Exception ex2)
                    {
                        string msg = Py.Slice(Py.Fmt("{} / {}", ex1.Message, ex2.Message), null, 160);
                        errors[msg] = Py.Get(errors, msg, 0) + 1;
                    }
                }
                if (inst == null)
                {
                    failed += 1;
                    continue;
                }
                // plan rotation: survey transform rotation + per-structure rotation
                double rot = rotBase + Radians(r.RotDeg);
                if (Math.Abs(rot) > 1e-9)
                {
                    try
                    {
                        Line axis = Line.CreateBound(p, new XYZ(p.X, p.Y, p.Z + 10.0));
                        ElementTransformUtils.RotateElement(doc, inst.Id, axis, rot);
                    }
                    catch (Exception)
                    {
                    }
                }
                try
                {
                    WorksetId wsId = Py.Get(wsByLayer, r.Layer);
                    if (wsId != null)
                    {
                        Parameter wp = inst.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
                        if (wp != null && !wp.IsReadOnly) wp.Set((int)RevitUtil.IdValue(wsId));
                    }
                }
                catch (Exception)
                {
                }
                created += 1;
                placed.Add((inst, r, p, pz));
            }
            t.Commit();
            Say(log, Py.Fmt("Created **{}** instances (failed {}).", created, failed));
            if (errors.Count > 0)
            {
                Say(log, Py.Fmt("Placement errors (family '{}'):", RevitUtil.SafeName(symbolsByLayer.Values.First())));
                foreach (string line in PlacementErrorLines(errors)) Say(log, line);
            }

            // ---- instance params, isolated pass ----------------------------
            var hits = new Dictionary<string, int>();
            Action<string> hit = name => hits[name] = Py.Get(hits, name, 0) + 1;

            Func<Element, IEnumerable<string>, string, string> tryText = (el, names, value) =>
            {
                foreach (string nm in names)
                {
                    try
                    {
                        Parameter pp = el.LookupParameter(nm);
                        if (pp != null && !pp.IsReadOnly)
                        {
                            pp.Set(value);
                            return nm;
                        }
                    }
                    catch (Exception)
                    {
                    }
                }
                return null;
            };

            int markSet = 0;
            int offsetSet = 0;
            int moved = 0;
            int sysSet = 0;
            int sysRo = 0;

            // True when the layer-named system type stuck on the instance.
            Func<Element, StructRow, bool> trySystemType = (el, r) =>
            {
                ElementId stid = Py.Get(systemTypeMap, Py.Strip(r.Layer ?? "").ToLowerInvariant());
                if (stid == null) return false;
                try
                {
                    Parameter p = el.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM);
                    if (p != null && !p.IsReadOnly)
                    {
                        p.Set(stid);
                        return true;
                    }
                }
                catch (Exception)
                {
                }
                try
                {
                    Parameter p = el.LookupParameter("System Type");
                    if (p != null && !p.IsReadOnly && p.StorageType == StorageType.ElementId)
                    {
                        p.Set(stid);
                        return true;
                    }
                }
                catch (Exception)
                {
                }
                return false;
            };

            var hExpect = new List<(FamilyInstance inst, StructRow r, double hM)>();   // read back after commit
            int hMissing = 0;   // rows where no height could be derived at all
            Func<string, string[], List<string>> namesFor = (key, fallback) =>
            {
                if (paramMap == null) return fallback.ToList();
                string nm = Py.Get(paramMap, key);
                return !string.IsNullOrEmpty(nm) ? new List<string> { nm } : new List<string>();
            };
            List<string> H_NAMES = namesFor("H", HEIGHT_PARAM_NAMES);
            if (placed.Count > 0)
            {
                var t2 = new Transaction(doc, Brand.Text("Dashboard structure params"));
                t2.Start();
                try
                {
                    doc.Regenerate();
                }
                catch (Exception)
                {
                }
                double lvlElev = lvl.Elevation;

                List<string> L_NAMES = namesFor("L", LENGTH_PARAM_NAMES);
                List<string> W_NAMES = namesFor("W", WIDTH_PARAM_NAMES);
                List<string> D_NAMES = namesFor("DIA", DIA_PARAM_NAMES);
                foreach ((FamilyInstance inst, StructRow r, XYZ p, double pz) in placed)
                {
                    var sub = new SubTransaction(doc);
                    try
                    {
                        sub.Start();
                        try
                        {
                            Parameter markP = inst.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                            if (markP != null && !markP.IsReadOnly)
                            {
                                // clean_mark of a name that is not text raises there
                                markP.Set(LandXmlPlace2.CleanMark((string)r.Name));
                                markSet += 1;
                            }
                        }
                        catch (Exception)
                        {
                        }
                        // Offset from level = structure Z (sump) minus the level
                        // elevation - with your Level 0 at 0 this is simply the Z.
                        double offFt = pz - lvlElev;
                        bool ok = false;
                        foreach (BuiltInParameter bip in new[] { BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM,
                                                                 BuiltInParameter.INSTANCE_ELEVATION_PARAM })
                        {
                            try
                            {
                                Parameter op = inst.get_Parameter(bip);
                                if (op != null && !op.IsReadOnly)
                                {
                                    if (Math.Abs(op.AsDouble() - offFt) > 1e-6)
                                        op.Set(offFt);
                                    offsetSet += 1;
                                    ok = true;
                                    break;
                                }
                            }
                            catch (Exception)
                            {
                            }
                        }
                        if (!ok && Math.Abs(offFt) > 1e-6)
                        {
                            // family exposes no offset param - physically move it up
                            try
                            {
                                ElementTransformUtils.MoveElement(doc, inst.Id, new XYZ(0, 0, offFt));
                                moved += 1;
                            }
                            catch (Exception)
                            {
                            }
                        }
                        if (r.RimM != null)
                        {
                            string nm = SetAllNamedLengthM(inst, StructuresPlace.RIM_PARAM_NAMES, r.RimM);
                            if (!string.IsNullOrEmpty(nm)) hit(nm);
                        }
                        if (r.SumpM != null)
                        {
                            string nm = SetAllNamedLengthM(inst, StructuresPlace.INVERT_PARAM_NAMES, r.SumpM);
                            if (!string.IsNullOrEmpty(nm)) hit(nm);
                        }
                        // chamber height: rim - sump pins it (depth_m only as
                        // the fallback) - the SAME H AnchorZ placed with
                        double? hM = RowHeightM(r);
                        if (hM != null)
                        {
                            string nm = SetAllNamedLengthM(inst, H_NAMES, hM.Value);
                            if (!string.IsNullOrEmpty(nm)) hit(nm);
                            hExpect.Add((inst, r, hM.Value));
                        }
                        else
                        {
                            hMissing += 1;
                        }
                        if (r.Shape == "box")
                        {
                            if (r.LengthM != null)
                            {
                                string nm = SetAllNamedLengthM(inst, L_NAMES, r.LengthM);
                                if (!string.IsNullOrEmpty(nm)) hit(nm);
                            }
                            if (r.WidthM != null)
                            {
                                string nm = SetAllNamedLengthM(inst, W_NAMES, r.WidthM);
                                if (!string.IsNullOrEmpty(nm)) hit(nm);
                            }
                        }
                        else
                        {
                            if (Py.Truthy(r.DiaM))
                            {
                                string nm = SetAllNamedLengthM(inst, D_NAMES, r.DiaM);
                                if (!string.IsNullOrEmpty(nm)) hit(nm);
                            }
                        }
                        {
                            string nm = tryText(inst, LAYER_PARAM_NAMES, r.Layer);
                            if (!string.IsNullOrEmpty(nm)) hit(nm);
                        }
                        if (systemTypeMap != null && systemTypeMap.Count > 0)
                        {
                            if (trySystemType(inst, r)) sysSet += 1;
                            else sysRo += 1;
                        }
                        if (Py.Truthy(r.Desc))
                        {
                            try
                            {
                                Parameter cp = inst.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                                // Comments is a text parameter: only a text desc can land there
                                if (cp != null && !cp.IsReadOnly && r.Desc is string)
                                    cp.Set((string)r.Desc);
                            }
                            catch (Exception)
                            {
                            }
                        }
                        sub.Commit();
                    }
                    catch (Exception)
                    {
                        try
                        {
                            sub.RollBack();
                        }
                        catch (Exception)
                        {
                        }
                    }
                }
                try
                {
                    doc.Regenerate();
                }
                catch (Exception)
                {
                }
                t2.Commit();
            }

            // ---- height read-back: a silent no-op write is how bases end up
            // at the wrong level, so every H is verified LOUDLY --------------
            if (hExpect.Count > 0)
            {
                double tolFt = RevitUtil.Mm2Ft(1.0);
                int hOk = 0;
                var hBad = new List<(string mark, string why)>();
                foreach ((FamilyInstance inst, StructRow r, double hM) in hExpect)
                {
                    double wantFt = RevitUtil.Mm2Ft(hM * 1000.0);
                    string status = "not-found";
                    foreach (string nm in H_NAMES)
                    {
                        IList<Parameter> plist;
                        try
                        {
                            plist = inst.GetParameters(nm);
                        }
                        catch (Exception)
                        {
                            plist = null;
                        }
                        if (plist == null || plist.Count == 0) continue;
                        foreach (Parameter p in plist)
                        {
                            try
                            {
                                if (p.StorageType != StorageType.Double) continue;
                                if (Math.Abs(p.AsDouble() - wantFt) <= tolFt)
                                {
                                    status = "ok";
                                    break;
                                }
                                status = p.IsReadOnly ? "read-only or formula-driven" : "value did not stick";
                            }
                            catch (Exception)
                            {
                            }
                        }
                        if (status == "ok") break;
                    }
                    if (status == "ok") hOk += 1;
                    else hBad.Add((MarkOf(r), status));
                }
                foreach (string line in HeightReport(hExpect.Count, hOk, hMissing, hBad)) Say(log, line);
            }
            else
            {
                foreach (string line in HeightReport(0, 0, hMissing, new List<(string mark, string why)>())) Say(log, line);
            }

            // ---- geometry QA: does the SOLID actually span sump..rim? -------
            var qa = new List<QaInput>();
            foreach ((FamilyInstance inst, StructRow r, XYZ p, double pz) in placed)
            {
                object rim = r.RimM, sump = r.SumpM;
                double originM = r.ZM;
                if (rim == null || sump == null) continue;
                BoundingBoxXYZ bb;
                try
                {
                    bb = inst.get_BoundingBox(null);
                }
                catch (Exception)
                {
                    bb = null;
                }
                if (bb == null) continue;
                qa.Add(new QaInput
                {
                    Mark = MarkOf(r), Rim = Float(rim), Sump = Float(sump), Origin = originM, Pz = pz,
                    BbMaxZ = bb.Max.Z, BbMinZ = bb.Min.Z,
                });
            }
            foreach (string line in GeometryQaReport(qa)) Say(log, line);

            foreach (string line in SystemTypeReport(systemTypeMap != null && systemTypeMap.Count > 0, sysSet, sysRo))
                Say(log, line);
            Say(log, HostedLine(offsetSet, moved, markSet));
            if (placed.Count > 0)
            {
                foreach (string line in SpanReport(placed.Select(x => x.p.X).ToList(),
                                                   placed.Select(x => x.p.Y).ToList(),
                                                   placed.Select(x => x.pz).ToList()))
                    Say(log, line);
            }
            Say(log, HitsLine(hits.ToList()));
            return (created, failed, mode, placed.Select(x => x.inst).ToList());
        }
    }
}
