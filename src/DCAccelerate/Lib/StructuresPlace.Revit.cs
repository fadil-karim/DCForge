using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_structures_place.py (the parameter names and
    // the report text live in src/DCAccelerate.Core/Lib/StructuresPlace.cs).
    public static partial class StructuresPlace
    {
        // ------------------------------------------------------------------
        // family symbol discovery
        // ------------------------------------------------------------------

        /// <summary>
        /// [(label, FamilySymbol), ...] for placeable family types, sorted by
        /// 'Family : Type' (case-insensitive). The label is what the picker
        /// shows.
        /// </summary>
        public static List<(string label, FamilySymbol sym)> ListFamilySymbols(Document doc)
        {
            var output = new List<(string label, FamilySymbol sym)>();
            foreach (Element el in new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)))
            {
                var sym = el as FamilySymbol;
                if (sym == null) continue;
                try
                {
                    string fam = sym.Family.Name;
                    string typ = LandXmlPlace2.ElName(sym);
                    if (string.IsNullOrEmpty(typ)) typ = "?";
                    output.Add((Py.Fmt("{} : {}", fam, typ), sym));
                }
                catch (Exception)
                {
                }
            }
            Py.Sort(output, t => t.label.ToLowerInvariant());
            return output;
        }

        /// <summary>Activate the symbol (and regenerate) when it is not active yet.</summary>
        public static void Activate(Document doc, FamilySymbol sym)
        {
            if (!sym.IsActive)
            {
                sym.Activate();
                doc.Regenerate();
            }
        }

        /// <summary>Set a built-in Double parameter; true when it was written.</summary>
        public static bool SetParamDouble(Element inst, BuiltInParameter bip, double valueInternal)
        {
            try
            {
                Parameter p = inst.get_Parameter(bip);
                if (p != null && !p.IsReadOnly)
                {
                    p.Set(valueInternal);
                    return true;
                }
            }
            catch (Exception)
            {
            }
            return false;
        }

        /// <summary>
        /// Set the first matching instance parameter (by name) to a length,
        /// given in metres -> internal feet. Returns the matched parameter
        /// name, or null.
        /// </summary>
        public static string SetNamedParamLengthM(Element inst, IEnumerable<string> names, object valueM)
        {
            foreach (string nm in names)
            {
                try
                {
                    Parameter p = inst.LookupParameter(nm);
                    if (p != null && !p.IsReadOnly)
                    {
                        p.Set(RevitUtil.Mm2Ft(Times1000(valueM)));
                        return nm;
                    }
                }
                catch (Exception)
                {
                }
            }
            return null;
        }

        /// <summary>
        /// value_m * 1000.0 for a value read from an export / a row: a number
        /// (or a bool, which Python multiplies as 0 / 1); anything else raises
        /// TypeError there - an exception here, which the callers swallow per
        /// parameter as the Python did.
        /// </summary>
        public static double Times1000(object valueM)
        {
            if (valueM is string || valueM == null)
                throw new InvalidOperationException("unsupported operand type(s) for *");
            return Py.Float(valueM) * 1000.0;
        }

        // ------------------------------------------------------------------
        // main
        // ------------------------------------------------------------------

        /// <summary>
        /// Place one instance of <paramref name="symbol"/> at each row.
        ///
        /// rows: dicts with name, x, y (survey metres), rim_m, invert_m, z_m.
        /// symbol: the FamilySymbol to place. hostLevelName: the level to host
        /// the instances on. worksetName: "" -> active workset.
        /// offEM/offNM/offZM/rotDeg: the survey transform; any null is read
        /// from Settings (Config.GetLandXmlSurveyTransform), which falls back
        /// to the site defaults.
        /// Returns (created, failed, skipped, mode).
        /// </summary>
        public static (int created, int failed, int skipped, string mode) PlaceStructures(
            Document doc, IList<IDictionary<string, object>> rows, FamilySymbol symbol, string hostLevelName,
            string worksetName = "", double? offEM = null, double? offNM = null, double? offZM = null,
            double? rotDeg = null, Action<string> log = null)
        {
            if (offEM == null || offNM == null || offZM == null || rotDeg == null)
            {
                double sE, sN, sZ, sRot;
                try
                {
                    double[] s = Config.GetLandXmlSurveyTransform();
                    sE = s[0]; sN = s[1]; sZ = s[2]; sRot = s[3];
                }
                catch (Exception)
                {
                    sE = LandXmlPlace2.HEL18_OFF_E_M;
                    sN = LandXmlPlace2.HEL18_OFF_N_M;
                    sZ = LandXmlPlace2.HEL18_OFF_Z_M;
                    sRot = LandXmlPlace2.HEL18_ROT_DEG;
                }
                if (offEM == null) offEM = sE;
                if (offNM == null) offNM = sN;
                if (offZM == null) offZM = sZ;
                if (rotDeg == null) rotDeg = sRot;
            }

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
            {
                var names = new List<string>();
                foreach (Element l in new FilteredElementCollector(doc).OfClass(typeof(Level)))
                {
                    string n = LandXmlPlace2.ElName(l);
                    if (!string.IsNullOrEmpty(n)) names.Add(n);
                }
                string avail = string.Join(", ", names);
                throw new ValueError(Py.Fmt("Level '{}' not found. Available: {}",
                                            hostLevelName, avail.Length > 0 ? avail : "(none)"));
            }

            // ---- transform (explicit first, model-derived fallback) --------
            // Same construction as place_landxml_pipes: both candidates share
            // MakeSurveyFn and off_z_m, so structures and pipes always land
            // in one frame whichever transform wins.
            LandXmlPlace2.SurveyFn toInternalExplicit =
                LandXmlPlace2.MakeSurveyFn(offEM.Value, offNM.Value, rotDeg.Value, offZM.Value);
            var mp = LandXmlPlace2.ModelSurveyPosition(doc);
            LandXmlPlace2.SurveyFn toInternalModel = mp != null
                ? LandXmlPlace2.MakeSurveyFn(mp.Value.e0M, mp.Value.n0M, mp.Value.rotDeg, offZM.Value)
                : null;

            // X/Y go to the survey position; Z is forced to 0. The manhole's
            // real rim/invert levels are written as PARAMETERS (below), not as
            // the geometric Z - this keeps placement independent of the
            // model's vertical datum (base point / survey point), which is
            // what kept throwing the elevation off.
            Func<LandXmlPlace2.SurveyFn, (List<(XYZ p, IDictionary<string, object> r)> pts, double maxAbs)> transformAll = fn =>
            {
                var output = new List<(XYZ p, IDictionary<string, object> r)>();
                double mAbs = 0.0;
                foreach (IDictionary<string, object> r in rows)
                {
                    var q = fn(Py.Float(r["x"]), Py.Float(r["y"]), Py.Float(r["z_m"]));
                    var p = new XYZ(q.X, q.Y, 0.0);
                    output.Add((p, r));
                    double mm = PyMax(PyMax(Math.Abs(p.X), Math.Abs(p.Y)), Math.Abs(p.Z));
                    if (mm > mAbs) mAbs = mm;
                }
                return (output, mAbs);
            };

            var chosen = LandXmlPlace2.ChooseSurveyTransform(transformAll, toInternalModel, toInternalExplicit,
                                                              hasModel: toInternalModel != null);
            List<(XYZ p, IDictionary<string, object> r)> pts = chosen.pts;
            string mode = chosen.mode;

            if (chosen.maxAbs > LandXmlPlace2.LIMIT_FT)
            {
                var enPairs = new List<(double e, double n)>();
                foreach (IDictionary<string, object> r in rows) enPairs.Add((Py.Float(r["x"]), Py.Float(r["y"])));
                throw LandXmlPlace2.SurveyTransformError("structures", chosen.tried, enPairs, offEM.Value, offNM.Value);
            }

            Say(log, Py.Fmt("Transform used: **{}**", mode));
            Say(log, Py.Fmt("Family: **{}**, level **{}**", RevitUtil.SafeName(symbol), hostLevelName));

            // ---- workset ---------------------------------------------------
            WorksetId wsId = null;
            if (!string.IsNullOrEmpty(worksetName) && doc.IsWorkshared)
            {
                foreach (Workset ws in new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset))
                {
                    if (Py.Strip(ws.Name) == Py.Strip(worksetName))
                    {
                        wsId = ws.Id;
                        break;
                    }
                }
            }

            // ---- place -----------------------------------------------------
            int created = 0;
            int failed = 0;
            var placed = new List<(FamilyInstance inst, IDictionary<string, object> r)>();

            var t = new Transaction(doc, Brand.Text("Place LandXML structures"));
            t.Start();
            try
            {
                Activate(doc, symbol);
            }
            catch (Exception)
            {
            }
            foreach ((XYZ p, IDictionary<string, object> r) in pts)
            {
                try
                {
                    FamilyInstance inst = doc.Create.NewFamilyInstance(p, symbol, lvl, StructuralType.NonStructural);
                    if (wsId != null)
                    {
                        Parameter wp = inst.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
                        if (wp != null && !wp.IsReadOnly) wp.Set((int)RevitUtil.IdValue(wsId));
                    }
                    created += 1;
                    placed.Add((inst, r));
                }
                catch (Exception)
                {
                    failed += 1;
                }
            }
            t.Commit();

            Say(log, Py.Fmt("Created **{}** instances (failed {}).", created, failed));

            // ---- params (Mark + rim/invert) in a second, isolated pass -----
            int markSet = 0;
            int offsetSet = 0;
            int rimSet = 0;
            int invSet = 0;
            var rimParamHits = new Dictionary<string, int>();
            var invParamHits = new Dictionary<string, int>();
            if (placed.Count > 0)
            {
                var t2 = new Transaction(doc, Brand.Text("Structure params"));
                t2.Start();
                try
                {
                    doc.Regenerate();
                }
                catch (Exception)
                {
                }
                foreach ((FamilyInstance inst, IDictionary<string, object> r) in placed)
                {
                    var sub = new SubTransaction(doc);
                    try
                    {
                        sub.Start();
                        // Mark = structure name
                        try
                        {
                            Parameter markP = inst.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                            if (markP != null && !markP.IsReadOnly)
                            {
                                markP.Set(LandXmlPlace2.CleanMark((string)r["name"]));
                                markSet += 1;
                            }
                        }
                        catch (Exception)
                        {
                        }
                        // PRIMARY: drive the standard vertical parameter so the
                        // manhole sits at its real elevation. The instance is
                        // hosted on a level at 0; set "Offset from Host" (and
                        // "Elevation from Level" as a fallback) to the rim/cover
                        // level. This is what positions a standard level-based
                        // family vertically.
                        object rim = Py.Get(r, "rim_m");
                        if (rim != null)
                        {
                            double offFt = RevitUtil.Mm2Ft(Times1000(rim));
                            foreach (BuiltInParameter bip in new[] { BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM,
                                                                     BuiltInParameter.INSTANCE_ELEVATION_PARAM })
                            {
                                try
                                {
                                    Parameter op = inst.get_Parameter(bip);
                                    if (op != null && !op.IsReadOnly)
                                    {
                                        op.Set(offFt);
                                        offsetSet += 1;
                                        break;
                                    }
                                }
                                catch (Exception)
                                {
                                }
                            }
                        }
                        // Also write rim/invert to named schedule parameters if
                        // the family happens to have them (harmless if not).
                        if (rim != null)
                        {
                            string hit = SetNamedParamLengthM(inst, RIM_PARAM_NAMES, rim);
                            if (!string.IsNullOrEmpty(hit))
                            {
                                rimSet += 1;
                                rimParamHits[hit] = Py.Get(rimParamHits, hit, 0) + 1;
                            }
                        }
                        object inv = Py.Get(r, "invert_m");
                        if (inv != null)
                        {
                            string hit = SetNamedParamLengthM(inst, INVERT_PARAM_NAMES, inv);
                            if (!string.IsNullOrEmpty(hit))
                            {
                                invSet += 1;
                                invParamHits[hit] = Py.Get(invParamHits, hit, 0) + 1;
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
                t2.Commit();
            }

            foreach (string line in ParamReport(created, failed, mode, markSet, offsetSet, rimSet, invSet,
                                                rimParamHits, invParamHits))
                Say(log, line);
            return (created, failed, rows.Count - created - failed, mode);
        }

        // Python's max(a, b): a unless b is strictly larger.
        private static double PyMax(double a, double b)
        {
            return b > a ? b : a;
        }
    }
}
