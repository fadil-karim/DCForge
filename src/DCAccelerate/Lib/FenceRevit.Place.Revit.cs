using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_fence_revit.py, part 2: placing, moving and
    // writing parameters onto the instances.
    public static partial class FenceRevit
    {
        private static void RotateAbout(Document doc, ElementId elemId, XYZ pt, double angle)
        {
            if (Math.Abs(angle) <= 1e-9) return;
            Line axis = Line.CreateBound(new XYZ(pt.X, pt.Y, pt.Z), new XYZ(pt.X, pt.Y, pt.Z + 1.0));
            ElementTransformUtils.RotateElement(doc, elemId, axis, angle);
        }

        /// <summary>
        /// One draped, rotated instance at the hit point (the public face of
        /// the drape-and-rotate placement - the Path panel's kerbs use it too).
        /// </summary>
        public static FamilyInstance PlaceOne(Document doc, FamilySymbol symbol, XYZ hit, Level lvl, double ang)
        {
            FamilyInstance inst = doc.Create.NewFamilyInstance(
                new XYZ(hit.X, hit.Y, hit.Z), symbol, lvl, StructuralTypeOf(symbol));
            // belt and braces: the level overload usually honours the Z, but
            // forcing the offset makes it certain (structural columns carry
            // it as the base-level offset instead)
            if (lvl != null)
            {
                foreach (BuiltInParameter bip in new[]
                         {
                             BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM,
                             BuiltInParameter.INSTANCE_ELEVATION_PARAM,
                             BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM,
                         })
                {
                    try
                    {
                        Parameter par = inst.get_Parameter(bip);
                        if (par != null && !par.IsReadOnly)
                        {
                            par.Set(hit.Z - lvl.Elevation);
                            break;
                        }
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
            }
            RotateAbout(doc, inst.Id, hit, ang);
            return inst;
        }

        /// <summary>
        /// Write a slope ANGLE into the named parameter: an Angle-typed
        /// parameter gets RADIANS (Revit internal), a plain number gets the
        /// degrees, a text parameter the degrees to 2 decimals. Returns true
        /// when written.
        /// </summary>
        public static bool SetAngleParam(Element inst, string name, double angleDeg)
        {
            if (inst == null || string.IsNullOrEmpty(name)) return false;
            try
            {
                Parameter par = inst.LookupParameter(name);
                if (par == null || par.IsReadOnly) return false;
                if (par.StorageType == StorageType.Double)
                {
                    bool isAngle = false;
                    try
                    {
                        isAngle = par.Definition.GetDataType().Equals(SpecTypeId.Angle);
                    }
                    catch (Exception)
                    {
#if !REVIT2023_OR_GREATER
                        try
                        {
#pragma warning disable CS0618
                            isAngle = Py.In("Angle", par.Definition.ParameterType.ToString());
#pragma warning restore CS0618
                        }
                        catch (Exception) { }
#endif
                    }
                    par.Set(isAngle ? Py.Radians(angleDeg) : angleDeg);
                    return true;
                }
                if (par.StorageType == StorageType.String)
                {
                    par.Set(Py.Fmt("{:.2f}", angleDeg));
                    return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        /// <summary>
        /// Drive the panel family's width to the bay: the config's own spacing
        /// parameter NAME first, then the usual suspects; false when none
        /// exists (the family keeps its native size).
        /// </summary>
        public static bool SetPanelWidth(Element inst, double widthFt, string paramName = null)
        {
            var names = new List<string> { "Width", "width", "Panel Width", "Length", "length" };
            if (!string.IsNullOrEmpty(paramName)) names.Insert(0, paramName);
            foreach (string nm in names)
            {
                try
                {
                    Parameter par = inst.LookupParameter(nm);
                    if (par != null && !par.IsReadOnly)
                    {
                        par.Set(widthFt);
                        return true;
                    }
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return false;
        }

        /// <summary>
        /// Internal point -> (EASTING, NORTHING) in the model's SHARED (survey)
        /// coordinates, internal feet - what a setting-out schedule wants.
        /// Falls back to the internal XY when the model has no project
        /// location.
        /// </summary>
        public static (double E, double N) SurveyXy(Document doc, XYZ pt)
        {
            try
            {
                Transform tf = doc.ActiveProjectLocation.GetTotalTransform().Inverse;
                XYZ sp = tf.OfPoint(pt);
                return (sp.X, sp.Y);
            }
            catch (Exception)
            {
                return (pt.X, pt.Y);
            }
        }

        private static bool IsFoundation(Element el)
        {
            try
            {
                return el.Category != null &&
                       RevitUtil.IdValue(el.Category.Id) == RevitUtil.CatValue(BuiltInCategory.OST_StructuralFoundation);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Write the placement point's survey EASTING / NORTHING into the
        /// instance's parameters of those names. A Length parameter gets the
        /// internal value (displays in the project units), a Text parameter
        /// the value in METRES to 3 decimals. Instances without the parameters
        /// are silently left alone.
        /// </summary>
        public static void SetCoordParams(Document doc, Element inst, XYZ pt, string eastName, string northName)
        {
            if (inst == null) return;
            var en = SurveyXy(doc, pt);
            foreach (var nv in new[] { (eastName, en.E), (northName, en.N) })
            {
                string nm = nv.Item1;
                double val = nv.Item2;
                if (string.IsNullOrEmpty(nm)) continue;
                try
                {
                    Parameter par = inst.LookupParameter(nm);
                    if (par == null || par.IsReadOnly) continue;
                    if (par.StorageType == StorageType.Double)
                        par.Set(val);
                    else if (par.StorageType == StorageType.String)
                        par.Set(Py.Fmt("{:.3f}", UnitUtils.ConvertFromInternalUnits(val, UnitTypeId.Meters)));
                }
                catch (Exception)
                {
                    continue;
                }
            }
        }

        /// <summary>
        /// {parameter name: value} for the TOC equation - the foundation's
        /// INSTANCE parameters (Doubles as millimetres), its TYPE's filling
        /// the gaps.
        /// </summary>
        private static Dictionary<string, object> TocParams(Document doc, Element inst)
        {
            var outD = new Dictionary<string, object>();

            void Scan(Element el, bool overwrite)
            {
                ParameterSet pars;
                try { pars = el.Parameters; }
                catch (Exception) { return; }
                foreach (Parameter par in pars)
                {
                    try
                    {
                        string nm = par.Definition.Name;
                        if (!par.HasValue) continue;
                        StorageType st = par.StorageType;
                        if (st == StorageType.Double)
                        {
                            if (overwrite || !outD.ContainsKey(nm))
                                outD[nm] = UnitUtils.ConvertFromInternalUnits(par.AsDouble(), UnitTypeId.Millimeters);
                        }
                        else if (st == StorageType.Integer)
                        {
                            if (!outD.ContainsKey(nm)) outD[nm] = (double)par.AsInteger();
                        }
                        else if (st == StorageType.String)
                        {
                            try
                            {
                                double v = Py.Float(par.AsString());
                                if (!outD.ContainsKey(nm)) outD[nm] = v;
                            }
                            catch (Exception) { }
                        }
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
            }

            Scan(inst, true);
            try
            {
                Element typ = doc.GetElement(inst.GetTypeId());
                if (typ != null) Scan(typ, false);
            }
            catch (Exception) { }
            return outD;
        }

        /// <summary>(z_mm, e_m, n_m) of a placement point in the SURVEY basis.</summary>
        private static (double ZMm, double EM, double NM) SurveyZen(Document doc, XYZ pt)
        {
            XYZ sp;
            try
            {
                Transform tf = doc.ActiveProjectLocation.GetTotalTransform().Inverse;
                sp = tf.OfPoint(pt);
            }
            catch (Exception)
            {
                sp = pt;
            }
            return (UnitUtils.ConvertFromInternalUnits(sp.Z, UnitTypeId.Millimeters),
                    UnitUtils.ConvertFromInternalUnits(sp.X, UnitTypeId.Meters),
                    UnitUtils.ConvertFromInternalUnits(sp.Y, UnitTypeId.Meters));
        }

        /// <summary>
        /// A FAMILY TYPE parameter (the post's COLUMN SIZE): set it to the
        /// type picked in the config, matched by 'Family : Type' or the plain
        /// type name.
        /// </summary>
        private static void SetTypeParam(Document doc, Element inst, string name, string label, List<string> problems = null)
        {
            try
            {
                Parameter par = inst.LookupParameter(name);
                if (par == null || par.IsReadOnly)
                {
                    NoteProblem(problems, Py.Fmt("parameter '{}' is missing or read-only on the post", name));
                    return;
                }
                if (par.StorageType != StorageType.ElementId)
                {
                    NoteProblem(problems, Py.Fmt("'{}' is not a type parameter", name));
                    return;
                }
                // the family's own options first (nested types), then any
                // loose symbol carrying the label
                try
                {
                    // inst.Symbol: a non-family element fails here, as the AttributeError did
                    foreach (ElementId eid in ((FamilyInstance)inst).Symbol.Family.GetFamilyTypeParameterValues(par.Id))
                    {
                        Element el = doc.GetElement(eid);
                        if (el != null && (FamTypeLabel(el) == label || ElementName(el) == label))
                        {
                            par.Set(eid);
                            return;
                        }
                    }
                }
                catch (Exception) { }
                foreach (FamilySymbol fs in new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)))
                {
                    try
                    {
                        if (FamTypeLabel(fs) == label || ElementName(fs) == label)
                        {
                            par.Set(fs.Id);
                            return;
                        }
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
                NoteProblem(problems, Py.Fmt("column size '{}' is not among the family's options", label));
            }
            catch (Exception) { }
        }

        /// <summary>
        /// Write the config's POST dimensions: Column Size (family type),
        /// Foundation Depth, Height. Empty fields leave the parameter alone;
        /// number fields take equations too.
        /// </summary>
        public static void ApplyPostDims(Document doc, Element inst, XYZ pt, IDictionary<string, string> dims,
                                         List<string> problems = null)
        {
            if (inst == null || dims == null || dims.Count == 0) return;
            SetAssignments(doc, inst, pt, PostAssignments(dims), problems);
            string label = ColSizeLabel(dims);
            if (label.Length > 0)
            {
                SetTypeParam(doc, inst, Fence.COL_SIZE_PARAM, label, problems);
            }
        }

        /// <summary>
        /// Write the config's FOUNDATION dimensions: Embedment, Diameter,
        /// Depth - empty fields leave the parameter alone.
        /// </summary>
        public static void ApplyFndDims(Document doc, Element inst, XYZ pt, IDictionary<string, string> dims,
                                        List<string> problems = null)
        {
            if (inst == null || dims == null || dims.Count == 0) return;
            SetAssignments(doc, inst, pt, FndAssignments(dims), problems);
        }

        /// <summary>
        /// Write the config's 'Parameter = equation' lines onto a POST: each
        /// right-hand side may use the post's OWN parameters by name, z / e / n
        /// from the survey-basis point, and quoted TEXT. Numbers land as
        /// millimetres on Length parameters, whole numbers on Integer ones,
        /// '{:g}' text on Text ones; quoted text needs a Text parameter.
        /// Problems are collected, placement never fails.
        /// </summary>
        public static void SetAssignments(Document doc, Element inst, XYZ pt, IList<(string Name, string Expr)> assigns,
                                          List<string> problems = null)
        {
            if (inst == null || assigns == null || assigns.Count == 0) return;
            var zen = SurveyZen(doc, pt);
            Dictionary<string, object> pvals = TocParams(doc, inst);
            foreach (var a in assigns)
            {
                string name = a.Name;
                object val;
                try
                {
                    val = Fence.EvalAssign(a.Expr, zen.ZMm, zen.EM, zen.NM, pvals);
                }
                catch (ValueError ex)
                {
                    NoteProblem(problems, Py.Fmt("'{}': {}", name, ex.Message));
                    continue;
                }
                try
                {
                    Parameter par = inst.LookupParameter(name);
                    if (par == null || par.IsReadOnly)
                    {
                        NoteProblem(problems, Py.Fmt("parameter '{}' is missing or read-only on the post", name));
                        continue;
                    }
                    if (val is string text)
                    {
                        if (par.StorageType == StorageType.String)
                            par.Set(Py.Fmt("{}", text));
                        else
                            NoteProblem(problems, Py.Fmt("'{}' gets TEXT but is not a text parameter", name));
                    }
                    else if (par.StorageType == StorageType.Double)
                    {
                        par.Set(Mm2Ft(Py.Float(val)));
                    }
                    else if (par.StorageType == StorageType.Integer)
                    {
                        par.Set(Py.RoundInt(Py.Float(val)));
                    }
                    else if (par.StorageType == StorageType.String)
                    {
                        par.Set(Py.Fmt("{:g}", val));
                    }
                }
                catch (Exception)
                {
                    continue;
                }
            }
        }

        /// <summary>
        /// TOC: evaluate the equation at the placement point and write the
        /// result into the named instance parameter. The equation may use the
        /// foundation's OWN parameters by name (instance first, then type -
        /// lengths in mm) plus z / e / n from the SURVEY-basis point. A Length
        /// parameter gets the value as millimetres (converted to internal), a
        /// Text parameter the number to 1 decimal. The FIRST failure reason is
        /// appended to <paramref name="problems"/> when a list is given.
        /// </summary>
        public static void SetToc(Document doc, Element inst, XYZ pt, string paramName, string formula,
                                  List<string> problems = null)
        {
            if (inst == null || string.IsNullOrEmpty(paramName)) return;
            double val;
            try
            {
                var zen = SurveyZen(doc, pt);
                val = Fence.EvalToc(formula, zen.ZMm, zen.EM, zen.NM, TocParams(doc, inst));
            }
            catch (Exception ex)
            {
                if (problems != null && problems.Count == 0) problems.Add(Py.Fmt("{}", ex.Message));
                return;
            }
            try
            {
                Parameter par = inst.LookupParameter(paramName);
                if (par == null || par.IsReadOnly)
                {
                    if (problems != null && problems.Count == 0)
                        problems.Add(Py.Fmt("parameter '{}' is missing or read-only on the foundation", paramName));
                    return;
                }
                if (par.StorageType == StorageType.Double)
                    par.Set(Mm2Ft(val));
                else if (par.StorageType == StorageType.String)
                    par.Set(Py.Fmt("{:.1f}", val));
            }
            catch (Exception) { }
        }

        /// <summary>Write the Mark instance parameter - silently skipped when the element has none or it is read-only.</summary>
        public static void SetMark(Element inst, object value)
        {
            if (inst == null || !Py.Truthy(value)) return;
            try
            {
                Parameter par = inst.LookupParameter("Mark");
                if (par == null) par = inst.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                if (par != null && !par.IsReadOnly) par.Set(Py.Fmt("{}", value));
            }
            catch (Exception) { }
        }

        /// <summary>
        /// One panel per BAY between consecutive posts: placed at the bay's
        /// CENTRE, aligned to the line, draped, width driven to the bay
        /// length. <paramref name="skip"/> spans (corner post -> its DOUBLE
        /// post) get no panel. Appends to records / missed in place.
        /// </summary>
        public static void PlacePanels(Document doc, FamilySymbol panelSymbol, IList<(double X, double Y, double Z)> poly,
                                       IList<double> postStations, object terrainId, ReferenceIntersector ri, double rayZ,
                                       IList<Level> levels, List<JObj> records, List<double> missed,
                                       string widthParam = null, IList<(double Lo, double Hi)> skip = null)
        {
            if (panelSymbol == null || postStations.Count < 2) return;
            try
            {
                if (!panelSymbol.IsActive)
                {
                    panelSymbol.Activate();
                    doc.Regenerate();
                }
            }
            catch (Exception) { }
            foreach (var bay in Fence.PanelBays(Py.Sorted(postStations), Mm2Ft(Fence.PANEL_MIN_MM), skip: skip))
            {
                double mid = bay.Centre, width = bay.Width;
                var pa = Fence.PointAt(poly, mid);
                var p = pa.Point.Value;
                var tang = pa.Tangent;
                XYZ hit = TopmostHit(doc, ri, new XYZ(p.X, p.Y, rayZ), terrainId);
                if (hit == null)
                {
                    missed.Add(mid);
                    continue;
                }
                Level lvl = LevelFor(levels, hit.Z);
                double ang = Math.Atan2(tang.Y, tang.X);
                try
                {
                    FamilyInstance inst = PlaceOne(doc, panelSymbol, hit, lvl, ang);
                    SetPanelWidth(inst, width, widthParam);
                    records.Add(new JObj { ["uid"] = inst.UniqueId, ["station_ft"] = mid, ["angle"] = ang, ["panel"] = true });
                }
                catch (Exception) { }
            }
        }

        /// <summary>
        /// Place at every station, draped and rotated - the line's direction
        /// plus <paramref name="extraRot"/> (radians, the config's custom
        /// rotation). <paramref name="pick"/>(d) returns (symbol,
        /// foundation symbol) for the station - either may be null (a station
        /// picking (null, null) is silently left empty).
        /// <paramref name="coordParams"/> = (easting, northing) parameter
        /// names - every FOUNDATION placed gets the survey coordinates written
        /// into them. Runs inside the caller's open Transaction. Returns
        /// (records, missed, failed, why): records =
        /// [{"uid", "station_ft", "angle"(, "foundation_uid")}] for the
        /// registry, missed = stations with no terrain hit, failed = count of
        /// placement errors (first reason in why).
        /// </summary>
        public static (List<JObj> Records, List<double> Missed, int Failed, string Why) PlaceInstances(
            Document doc, Func<double, (FamilySymbol Primary, FamilySymbol Secondary)> pick,
            IList<(double X, double Y, double Z)> poly, IList<double> dists, object terrainId, ReferenceIntersector ri,
            double rayZ, IList<Level> levels, double extraRot = 0.0, FamilySymbol panelSymbol = null,
            string panelWidthParam = null, (string East, string North)? coordParams = null, IList<string> marks = null,
            (string Param, string Formula)? toc = null, List<string> tocProblems = null,
            IDictionary<string, object> cfg = null)
        {
            var records = new List<JObj>();
            var missed = new List<double>();
            int failed = 0;
            string failedReason = null;
            var activated = new HashSet<long>();
            double length = Fence.PolyLength(poly);
            var endSts = dists.Where(d => d <= 1e-6 || d >= length - 1e-6).ToList();
            for (int dI = 0; dI < dists.Count; dI++)
            {
                double d = dists[dI];
                string mark = marks != null && marks.Count > 0 && dI < marks.Count ? marks[dI] : null;
                var picked = pick(d);
                FamilySymbol symbol = picked.Primary, foundationSymbol = picked.Secondary;
                if (symbol == null && foundationSymbol != null)
                {
                    symbol = foundationSymbol;
                    foundationSymbol = null;
                }
                if (symbol == null) continue;
                foreach (FamilySymbol s in new[] { symbol, foundationSymbol })
                {
                    if (s == null || activated.Contains(RevitUtil.IdValue(s.Id))) continue;
                    activated.Add(RevitUtil.IdValue(s.Id));
                    try
                    {
                        if (!s.IsActive)
                        {
                            s.Activate();
                            doc.Regenerate();
                        }
                    }
                    catch (Exception) { }
                }
                var pa = Fence.PointAt(poly, d);
                var p = pa.Point.Value;
                var tang = pa.Tangent;
                XYZ hit = TopmostHit(doc, ri, new XYZ(p.X, p.Y, rayZ), terrainId);
                if (hit == null)
                {
                    missed.Add(d);
                    continue;
                }
                Level lvl = LevelFor(levels, hit.Z);
                double ang = Math.Atan2(tang.Y, tang.X) + extraRot;
                FamilyInstance inst;
                try
                {
                    inst = PlaceOne(doc, symbol, hit, lvl, ang);
                }
                catch (Exception ex)
                {
                    failed += 1;
                    if (failedReason == null) failedReason = Py.Fmt("{}", ex.Message);
                    continue;
                }
                bool useEnds = endSts.Any(x => x == d);
                if (IsFoundation(inst))
                {
                    if (coordParams != null) SetCoordParams(doc, inst, hit, coordParams.Value.East, coordParams.Value.North);
                    if (toc != null) SetToc(doc, inst, hit, toc.Value.Param, toc.Value.Formula, tocProblems);
                    if (cfg != null) ApplyFndDims(doc, inst, hit, FndDimsOf(cfg, useEnds), tocProblems);
                }
                else if (cfg != null)
                {
                    ApplyPostDims(doc, inst, hit, PostDimsOf(cfg, useEnds), tocProblems);
                }
                SetMark(inst, mark);
                var rec = new JObj { ["uid"] = inst.UniqueId, ["station_ft"] = d, ["angle"] = ang };
                if (foundationSymbol != null)
                {
                    try
                    {
                        FamilyInstance fInst = PlaceOne(doc, foundationSymbol, hit, lvl, ang);
                        rec["foundation_uid"] = fInst.UniqueId;
                        if (coordParams != null)
                            SetCoordParams(doc, fInst, hit, coordParams.Value.East, coordParams.Value.North);
                        if (toc != null) SetToc(doc, fInst, hit, toc.Value.Param, toc.Value.Formula, tocProblems);
                        if (cfg != null) ApplyFndDims(doc, fInst, hit, FndDimsOf(cfg, useEnds), tocProblems);
                        SetMark(fInst, mark);
                    }
                    catch (Exception ex)
                    {
                        failed += 1;
                        if (failedReason == null) failedReason = Py.Fmt("foundation: {}", ex.Message);
                    }
                }
                records.Add(rec);
            }
            PlacePanels(doc, panelSymbol, poly, dists, terrainId, ri, rayZ, levels, records, missed, panelWidthParam);
            return (records, missed, failed, failedReason);
        }

        private static void MoveOne(Document doc, Element el, XYZ hit, double rotDelta)
        {
            XYZ loc = ((LocationPoint)el.Location).Point;
            var delta = new XYZ(hit.X - loc.X, hit.Y - loc.Y, hit.Z - loc.Z);
            if (delta.GetLength() > 1e-9) ElementTransformUtils.MoveElement(doc, el.Id, delta);
            RotateAbout(doc, el.Id, hit, rotDelta);
        }

        /// <summary>
        /// MOVE each stored instance (and its foundation, when the record has
        /// one that still exists) to its new station: pairs = [(instance
        /// record, element, new station)]. The rotation applied is the DELTA
        /// from the stored angle (which includes any config rotation), so user
        /// tweaks on top survive AND a changed config rotation lands.
        /// <paramref name="coordParams"/> = (easting, northing) parameter names
        /// - moved FOUNDATIONS get their survey coordinates refreshed. Returns
        /// (records, missed, failed) like PlaceInstances.
        /// </summary>
        public static (List<JObj> Records, List<double> Missed, int Failed) MoveInstances(
            Document doc, IEnumerable<(JObj Inst, Element El, double Station)> pairs,
            IList<(double X, double Y, double Z)> poly, object terrainId, ReferenceIntersector ri, double rayZ,
            double extraRot = 0.0, (string East, string North)? coordParams = null,
            (string Param, string Formula)? toc = null, List<string> tocProblems = null,
            IDictionary<string, object> cfg = null)
        {
            var records = new List<JObj>();
            var missed = new List<double>();
            int failed = 0;
            double length = Fence.PolyLength(poly);
            foreach (var pr in pairs)
            {
                JObj instD = pr.Inst;
                Element el = pr.El;
                double d = pr.Station;
                var pa = Fence.PointAt(poly, d);
                var p = pa.Point.Value;
                var tang = pa.Tangent;
                XYZ hit = TopmostHit(doc, ri, new XYZ(p.X, p.Y, rayZ), terrainId);
                if (hit == null)
                {
                    missed.Add(d);
                    records.Add(instD);      // stays where it is
                    continue;
                }
                try
                {
                    object a = Get(instD, "angle");
                    double oldAng = Py.Float(Py.Truthy(a) ? a : (object)0.0);
                    double newAng = Math.Atan2(tang.Y, tang.X) + extraRot;
                    MoveOne(doc, el, hit, newAng - oldAng);
                    bool useEnds = d <= 1e-6 || d >= length - 1e-6;
                    if (IsFoundation(el))
                    {
                        if (coordParams != null) SetCoordParams(doc, el, hit, coordParams.Value.East, coordParams.Value.North);
                        if (toc != null) SetToc(doc, el, hit, toc.Value.Param, toc.Value.Formula, tocProblems);
                        if (cfg != null) ApplyFndDims(doc, el, hit, FndDimsOf(cfg, useEnds), tocProblems);
                    }
                    else if (cfg != null)
                    {
                        ApplyPostDims(doc, el, hit, PostDimsOf(cfg, useEnds), tocProblems);
                    }
                    var rec = new JObj { ["uid"] = Get(instD, "uid"), ["station_ft"] = d, ["angle"] = newAng };
                    object fUid = Get(instD, "foundation_uid");
                    if (Py.Truthy(fUid))
                    {
                        try
                        {
                            Element fEl = doc.GetElement(Py.Str(fUid));
                            if (fEl != null)
                            {
                                MoveOne(doc, fEl, hit, newAng - oldAng);
                                rec["foundation_uid"] = fUid;
                                if (coordParams != null)
                                    SetCoordParams(doc, fEl, hit, coordParams.Value.East, coordParams.Value.North);
                                if (toc != null) SetToc(doc, fEl, hit, toc.Value.Param, toc.Value.Formula, tocProblems);
                                if (cfg != null) ApplyFndDims(doc, fEl, hit, FndDimsOf(cfg, useEnds), tocProblems);
                            }
                        }
                        catch (Exception)
                        {
                            failed += 1;
                        }
                    }
                    records.Add(rec);
                }
                catch (Exception)
                {
                    failed += 1;
                    records.Add(instD);
                }
            }
            return (records, missed, failed);
        }
    }
}
