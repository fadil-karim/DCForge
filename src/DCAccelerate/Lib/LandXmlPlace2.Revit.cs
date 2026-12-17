using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_landxml_place2.py (the pure steps - the survey
    // transform, the transform choice, the row handling and the snapping -
    // live in src/DCAccelerate.Core/Lib/LandXmlPlace2.cs).
    public static partial class LandXmlPlace2
    {
        // -------------------------------------------------------------------
        // the model's georeference, as ModelSurveyPosition reads it
        // -------------------------------------------------------------------

        /// <summary>A Revit ProjectPosition seen through IProjectPosition.</summary>
        private sealed class RevitProjectPosition : IProjectPosition
        {
            private readonly ProjectPosition _pos;
            public RevitProjectPosition(ProjectPosition pos) { _pos = pos; }
            public double EastWest { get { return _pos.EastWest; } }
            public double NorthSouth { get { return _pos.NorthSouth; } }
            public double Elevation { get { return _pos.Elevation; } }
            public double Angle { get { return _pos.Angle; } }
        }

        /// <summary>A Revit ProjectLocation seen through IProjectLocation.</summary>
        private sealed class RevitProjectLocation : IProjectLocation
        {
            private readonly ProjectLocation _loc;
            public RevitProjectLocation(ProjectLocation loc) { _loc = loc; }

            public IProjectPosition GetProjectPosition(double x, double y, double z)
            {
                // XYZ.Zero for the origin, as the Python passed it
                XYZ pt = (x == 0.0 && y == 0.0 && z == 0.0) ? XYZ.Zero : new XYZ(x, y, z);
                ProjectPosition pos = _loc.GetProjectPosition(pt);
                return pos == null ? null : new RevitProjectPosition(pos);
            }
        }

        /// <summary>A Revit Document seen through ISurveyDoc (what ModelSurveyPosition reads).</summary>
        public sealed class SurveyDoc : ISurveyDoc
        {
            private readonly Document _doc;
            public SurveyDoc(Document doc) { _doc = doc; }

            public IProjectLocation ActiveProjectLocation
            {
                get
                {
                    ProjectLocation loc = _doc.ActiveProjectLocation;
                    return loc == null ? null : new RevitProjectLocation(loc);
                }
            }
        }

        /// <summary>
        /// model_survey_position(doc): (e0_m, n0_m, rot_deg, elev0_m) from the
        /// model's own georeference, null when unavailable. See the Core
        /// overload for the full story.
        /// </summary>
        public static (double e0M, double n0M, double rotDeg, double elev0M)? ModelSurveyPosition(Document doc)
        {
            return ModelSurveyPosition(new SurveyDoc(doc));
        }

        /// <summary>The Revit XYZ of a point a SurveyFn returned.</summary>
        public static XYZ ToXyz((double X, double Y, double Z) p)
        {
            return new XYZ(p.X, p.Y, p.Z);
        }

        // -------------------------------------------------------------------
        // robust name read (mirrors the Dynamo node)
        // -------------------------------------------------------------------

        /// <summary>
        /// An element's name: Element.Name, then the type-name parameters;
        /// null when none of them gives one. (The Python read Element.Name
        /// through reflection and then through IronPython's own attribute
        /// lookup; from C# both are the one property, so it is read once.)
        /// </summary>
        public static string ElName(Element el)
        {
            try
            {
                string v = el.Name;
                if (!string.IsNullOrEmpty(v)) return v;
            }
            catch (Exception)
            {
            }
            foreach (BuiltInParameter bip in new[] { BuiltInParameter.SYMBOL_NAME_PARAM, BuiltInParameter.ALL_MODEL_TYPE_NAME })
            {
                try
                {
                    Parameter p = el.get_Parameter(bip);
                    if (p != null)
                    {
                        string s = p.AsString();
                        if (!string.IsNullOrEmpty(s)) return s;
                    }
                }
                catch (Exception)
                {
                }
            }
            return null;
        }

        /// <summary>The first element of class <paramref name="cls"/> whose ElName is <paramref name="name"/>, or null.</summary>
        public static Element ByName(Document doc, Type cls, string name)
        {
            foreach (Element el in new FilteredElementCollector(doc).OfClass(cls))
            {
                try
                {
                    if (ElName(el) == name) return el;
                }
                catch (Exception)
                {
                }
            }
            return null;
        }

        /// <summary>The distinct names of the elements of class <paramref name="cls"/>, sorted.</summary>
        public static List<string> ListTypeNames(Document doc, Type cls)
        {
            var output = new List<string>();
            foreach (Element el in new FilteredElementCollector(doc).OfClass(cls))
            {
                string nm = ElName(el);
                if (!string.IsNullOrEmpty(nm)) output.Add(nm);
            }
            return Py.Sorted(new HashSet<string>(output));
        }

        /// <summary>The names of the user worksets, sorted ([] when the model is not workshared).</summary>
        public static List<string> ListWorksets(Document doc)
        {
            if (!doc.IsWorkshared) return new List<string>();
            var output = new List<string>();
            foreach (Workset ws in new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset))
            {
                try
                {
                    output.Add(ws.Name);
                }
                catch (Exception)
                {
                }
            }
            return Py.Sorted(output);
        }

        // -------------------------------------------------------------------
        // diameter snapping (mirrors the Dynamo routing_sizes_ft + snap)
        // -------------------------------------------------------------------

        /// <summary>
        /// The nominal sizes (ft) of the segments the pipe type routes
        /// through - every PipeSegment in the model when its routing
        /// preferences name none. The Python collected them in a set; the
        /// list comes back in the order IronPython iterated that set (which
        /// decides a tie in SnapFt).
        /// </summary>
        public static List<double> RoutingSizesFt(Document doc, PipeType pipeType)
        {
            var sizes = new List<double>();   // set.add order; SetOrder makes the set of it
            try
            {
                RoutingPreferenceManager rpm = pipeType.RoutingPreferenceManager;
                var segIdsAdded = new List<long>();
                int nrules;
                try
                {
                    nrules = rpm.GetNumberOfRules(RoutingPreferenceRuleGroupType.Segments);
                }
                catch (Exception)
                {
                    nrules = 0;
                }
                for (int i = 0; i < nrules; i++)
                {
                    try
                    {
                        RoutingPreferenceRule rule = rpm.GetRule(RoutingPreferenceRuleGroupType.Segments, i);
                        ElementId mid = rule.MEPPartId;
                        if (mid != null && mid != ElementId.InvalidElementId)
                            segIdsAdded.Add(RevitUtil.IdValue(mid));
                    }
                    catch (Exception)
                    {
                    }
                }
                var segs = new List<Element>();
                foreach (long sid in SetOrder(segIdsAdded))
                {
                    Element el = doc.GetElement(RevitUtil.MakeId(sid));
                    if (el != null) segs.Add(el);
                }
                if (segs.Count == 0)
                    segs = new FilteredElementCollector(doc).OfClass(typeof(PipeSegment)).ToElements().ToList();
                foreach (Element seg in segs)
                {
                    try
                    {
                        // AttributeError in the Python when the element is no segment
                        foreach (MEPSize s in ((Segment)seg).GetSizes())
                            sizes.Add(s.NominalDiameter);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
            catch (Exception)
            {
            }
            return SetOrder(sizes);
        }

        // ===================================================================
        // main
        // ===================================================================

        /// <summary>
        /// Place pipes from resolved LandXML rows, mirroring the Dynamo node.
        ///
        /// rows: dicts (from DashboardPipes.PlacementRows) - name, network,
        ///   dia_mm, sx,sy,sz, ex,ey,ez in survey-grid metres.
        /// networkWorksetMap: {network_name: workset_name} ("" = active).
        /// offEM/offNM/offZM/rotDeg: survey transform. If any is null it is
        ///   read from Settings (Config.GetLandXmlSurveyTransform), which falls
        ///   back to the site DEFAULT_LANDXML_* constants. Pass explicit values
        ///   only to override Settings for a one-off run.
        /// segmentName: optional Revit PipeSegment name - written to every
        ///   placed pipe's 'Pipe Segment' instance parameter, and its size list
        ///   becomes the diameter-snapping candidates. Null keeps the pipe
        ///   type's routing preferences.
        /// networkSystemMap: optional {network name: PipingSystemType
        ///   ElementId} - each pipe is created with its layer's system type,
        ///   falling back to systemTypeName for unmapped layers.
        /// datumFromLevel: true when offZM came from a picked DATUM LEVEL
        ///   (site levels measured above it). On a model whose shared
        ///   coordinates already lift the internal origin to the site
        ///   elevation, that convention would count the site height TWICE.
        ///   The model's shared elevation (ProjectPosition.Elevation) is folded
        ///   into the datum so it is counted ONCE; a model with no vertical
        ///   georeference is unchanged. Leave false for a numeric Settings Z.
        /// Returns (created, failed, skipped, mode, dia_set, mark_set). Throws
        /// ValueError when the pipe type / system type / level is missing and
        /// RuntimeError (SurveyTransformError) when no transform fits.
        /// </summary>
        public static (int created, int failed, int skipped, string mode, int diaSet, int markSet) PlaceLandXmlPipes(
            Document doc, IEnumerable<IDictionary<string, object>> rows, IDictionary<string, string> networkWorksetMap,
            string pipeTypeName, string systemTypeName, string hostLevelName,
            double? offEM = null, double? offNM = null, double? offZM = null, double? rotDeg = null,
            IEnumerable<string> networkFilter = null, Action<string> log = null,
            string segmentName = null, IDictionary<string, ElementId> networkSystemMap = null,
            bool? preferModel = null, bool datumFromLevel = false)
        {
            // Resolve transform from Settings unless the caller overrode it.
            if (offEM == null || offNM == null || offZM == null || rotDeg == null)
            {
                double sE, sN, sZ, sRot;
                try
                {
                    double[] s = Config.GetLandXmlSurveyTransform();
                    sE = s[0];
                    sN = s[1];
                    sZ = s[2];
                    sRot = s[3];
                }
                catch (Exception)
                {
                    sE = HEL18_OFF_E_M;
                    sN = HEL18_OFF_N_M;
                    sZ = HEL18_OFF_Z_M;
                    sRot = HEL18_ROT_DEG;
                }
                if (offEM == null) offEM = sE;
                if (offNM == null) offNM = sN;
                if (offZM == null) offZM = sZ;
                if (rotDeg == null) rotDeg = sRot;
            }
            double offE = offEM.Value, offN = offNM.Value, offZ = offZM.Value, rot = rotDeg.Value;

            HashSet<string> netFilter = networkFilter != null ? new HashSet<string>(networkFilter) : null;

            var pt = ByName(doc, typeof(PipeType), pipeTypeName) as PipeType;
            var st = ByName(doc, typeof(PipingSystemType), systemTypeName) as PipingSystemType;
            Level lvl = null;
            foreach (Level l in new FilteredElementCollector(doc).OfClass(typeof(Level)))
            {
                if (ElName(l) == hostLevelName)
                {
                    lvl = l;
                    break;
                }
            }

            if (pt == null || st == null || lvl == null)
            {
                var miss = new List<string>();
                if (pt == null)
                    miss.Add(Py.Fmt("PIPE TYPE '{}' not found. Available: {}", pipeTypeName,
                                    OrNone(string.Join(", ", ListTypeNames(doc, typeof(PipeType))))));
                if (st == null)
                    miss.Add(Py.Fmt("SYSTEM TYPE '{}' not found. Available: {}", systemTypeName,
                                    OrNone(string.Join(", ", ListTypeNames(doc, typeof(PipingSystemType))))));
                if (lvl == null)
                {
                    var names = new List<string>();
                    foreach (Element l in new FilteredElementCollector(doc).OfClass(typeof(Level)))
                        if (!string.IsNullOrEmpty(ElName(l))) names.Add(ElName(l));
                    miss.Add(Py.Fmt("LEVEL '{}' not found. Available: {}", hostLevelName,
                                    OrNone(string.Join(", ", names))));
                }
                throw new ValueError(string.Join("\n", miss));
            }

            // ---- transforms (explicit first, model-derived fallback) -------------
            // Both candidates share MakeSurveyFn AND the same z0, so the
            // vertical datum is identical whichever wins.
            (double e0M, double n0M, double rotDeg, double elev0M)? mp = ModelSurveyPosition(doc);
            double z0M = offZ;
            if (datumFromLevel && mp != null && Math.Abs(mp.Value.elev0M) > 1e-9)
            {
                // single-count the site height: the shared coordinates already
                // raise internal Z=0 by mp[3] metres, so placing z_site above the
                // datum level on top of that would display everything doubled
                z0M = offZ + mp.Value.elev0M;
                Say(log, Py.Fmt("Vertical datum: this model's shared coordinates already " +
                                "raise the internal origin by {:+.3f} m - counted ONCE, " +
                                "not added on top of the datum level.", mp.Value.elev0M));
            }
            SurveyFn toInternalExplicit = MakeSurveyFn(offE, offN, rot, z0M);
            SurveyFn toInternalModel = mp != null
                ? MakeSurveyFn(mp.Value.e0M, mp.Value.n0M, mp.Value.rotDeg, z0M)
                : null;

            // filter rows to chosen networks
            List<IDictionary<string, object>> work = WorkRows(rows, netFilter);

            var choice = ChooseSurveyTransform(fn => TransformAll(work, fn),
                                               toInternalModel, toInternalExplicit,
                                               hasModel: toInternalModel != null,
                                               preferModel: preferModel);
            var pts = choice.pts;
            double maxAbs = choice.maxAbs;
            string mode = choice.mode;

            if (maxAbs > LIMIT_FT)
                throw SurveyTransformError("pipe coordinates", choice.tried, EnPairs(work), offE, offN);

            Say(log, Py.Fmt("Transform used: **{}**", mode));
            Say(log, Py.Fmt("Pipe type **{}**, system **{}**, level **{}**",
                            pipeTypeName, systemTypeName, hostLevelName));

            // ---- optional pipe segment override -----------------------------------
            PipeSegment seg = null;
            if (!string.IsNullOrEmpty(segmentName))
            {
                try
                {
                    foreach ((string nm, PipeSegment sg) in PipeSizes.ListPipeSegments(doc))
                    {
                        if (nm == segmentName)
                        {
                            seg = sg;
                            break;
                        }
                    }
                }
                catch (Exception)
                {
                    seg = null;
                }
                if (seg == null)
                    Say(log, Py.Fmt("Pipe segment '{}' not found in this model - the " +
                                    "pipe type's routing preferences decide instead.", segmentName));
            }

            // ---- workset resolution (per network) --------------------------------
            var wsLookup = new Dictionary<string, WorksetId>();
            if (doc.IsWorkshared)
            {
                var existing = new Dictionary<string, WorksetId>();
                foreach (Workset ws in new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset))
                    existing[Py.Strip(ws.Name)] = ws.Id;
                if (networkWorksetMap != null)
                {
                    foreach (KeyValuePair<string, string> kv in networkWorksetMap)
                    {
                        string nm = Py.Strip(kv.Value ?? "");
                        if (nm.Length > 0 && existing.ContainsKey(nm))
                            wsLookup[kv.Key] = existing[nm];
                    }
                }
            }

            // ---- snapping --------------------------------------------------------
            var avail = new List<double>();
            if (seg != null)
            {
                try
                {
                    avail = PipeSizes.ExistingSegmentSizesMm(seg).Select(v => RevitUtil.Mm2Ft(v)).ToList();
                }
                catch (Exception)
                {
                    avail = new List<double>();
                }
                if (avail.Count > 0)
                    Say(log, Py.Fmt("Snapping diameters to the {} size(s) on segment " +
                                    "'{}'.", avail.Count, segmentName));
            }
            if (avail.Count == 0)
            {
                avail = RoutingSizesFt(doc, pt);
                if (avail.Count > 0)
                    Say(log, Py.Fmt("Pipe type routes through {} size(s); diameters will " +
                                    "snap to the nearest.", avail.Count));
                else
                    Say(log, "No readable sizes on the pipe type - diameters left " +
                             "at the type default (no corruption risk).");
            }

            // ---- PHASE 1: create pipes + worksets --------------------------------
            var created = new List<long>();
            var placed = new List<(Pipe pipe, double? snap, object name)>();
            int failed = 0;
            int skippedShort = 0;

            using (var t1 = new Transaction(doc, Brand.Text("LandXML pipes - place")))
            {
                t1.Start();
                foreach (var item in pts)
                {
                    try
                    {
                        XYZ p0 = ToXyz(item.p0);
                        XYZ p1 = ToXyz(item.p1);
                        if (p0.DistanceTo(p1) < MIN_PIPE_LEN_FT)
                        {
                            skippedShort += 1;
                            continue;
                        }
                        string net = item.net as string;   // a network that is no text matches no key
                        ElementId sid = null;
                        if (networkSystemMap != null && networkSystemMap.Count > 0 && net != null)
                            networkSystemMap.TryGetValue(net, out sid);
                        Pipe pipe = Pipe.Create(doc, sid ?? st.Id, pt.Id, lvl.Id, p0, p1);
                        WorksetId wsid = null;
                        if (net != null) wsLookup.TryGetValue(net, out wsid);
                        if (wsid != null)
                        {
                            Parameter wp = pipe.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
                            if (wp != null && !wp.IsReadOnly) wp.Set((int)RevitUtil.IdValue(wsid));
                        }
                        created.Add(RevitUtil.IdValue(pipe.Id));
                        placed.Add((pipe, SnapFt(item.dia, avail), item.name));
                    }
                    catch (Exception)
                    {
                        failed += 1;
                    }
                }
                t1.Commit();
            }
            Say(log, Py.Fmt("Phase 1: created **{}** pipes (failed {}, short-skipped {}).",
                            created.Count, failed, skippedShort));

            // ---- PHASE 2: Marks --------------------------------------------------
            int markSet = 0;
            if (placed.Count > 0)
            {
                using (var t2 = new Transaction(doc, Brand.Text("LandXML pipes - marks")))
                {
                    t2.Start();
                    try
                    {
                        doc.Regenerate();
                    }
                    catch (Exception)
                    {
                    }
                    foreach ((Pipe pipe, double? snap, object name) in placed)
                    {
                        if (!Py.Truthy(name)) continue;
                        try
                        {
                            Parameter markP = pipe.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                            if (markP != null && !markP.IsReadOnly)
                            {
                                // a name that is no text: re.sub raised TypeError, swallowed below
                                var text = name as string;
                                if (text == null) throw new ValueError("expected string or buffer");
                                markP.Set(CleanMark(text));
                                markSet += 1;
                            }
                        }
                        catch (Exception)
                        {
                        }
                    }
                    t2.Commit();
                }
            }

            // ---- PHASE 2b: pipe segment override (before diameters, so the ------
            // snapped size is valid for the segment that ends up on the pipe) ------
            int segSet = 0;
            if (placed.Count > 0 && seg != null)
            {
                // getattr(BuiltInParameter, "RBS_PIPE_SEGMENT_PARAM", None): present on every Revit year built for
                BuiltInParameter bip = BuiltInParameter.RBS_PIPE_SEGMENT_PARAM;
                bool writable = true;
                using (var t2b = new Transaction(doc, Brand.Text("LandXML pipes - segment")))
                {
                    t2b.Start();
                    try
                    {
                        doc.Regenerate();
                    }
                    catch (Exception)
                    {
                    }
                    foreach ((Pipe pipe, double? snap, object name) in placed)
                    {
                        if (!writable) break;
                        var sub = new SubTransaction(doc);
                        try
                        {
                            sub.Start();
                            Parameter sp = pipe.get_Parameter(bip);
                            if (sp == null || sp.IsReadOnly)
                            {
                                writable = false;
                                sub.RollBack();
                                break;
                            }
                            sp.Set(seg.Id);
                            sub.Commit();
                            segSet += 1;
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
                    t2b.Commit();
                }
                if (segSet > 0)
                    Say(log, Py.Fmt("'Pipe Segment' set to **{}** on **{}** pipes.", segmentName, segSet));
                else
                    Say(log, Py.Fmt("This Revit version keeps 'Pipe Segment' read-only " +
                                    "on instances - the pipe type's routing preferences " +
                                    "decide the segment (sizes were still added to " +
                                    "'{}').", segmentName));
            }

            // ---- PHASE 3: diameters (snapped, isolated) --------------------------
            int diaSet = 0;
            if (placed.Count > 0)
            {
                using (var t3 = new Transaction(doc, Brand.Text("LandXML pipes - diameters")))
                {
                    t3.Start();
                    try
                    {
                        doc.Regenerate();
                    }
                    catch (Exception)
                    {
                    }
                    foreach ((Pipe pipe, double? snap, object name) in placed)
                    {
                        if (snap == null || snap.Value == 0.0) continue;   // `if not snap`
                        var sub = new SubTransaction(doc);
                        try
                        {
                            sub.Start();
                            Parameter dp = pipe.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
                            if (dp != null && !dp.IsReadOnly)
                            {
                                dp.Set(snap.Value);
                                sub.Commit();
                                diaSet += 1;
                            }
                            else
                            {
                                sub.RollBack();
                            }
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
                    t3.Commit();
                }
            }

            Say(log, Py.Fmt("Phase 2/3: marks **{}**, diameters **{}**.", markSet, diaSet));
            Say(log, Py.Fmt("### Placed **{}**, failed **{}**, short-skipped **{}** " +
                            "(transform: {})", created.Count, failed, skippedShort, mode));
            return (created.Count, failed, skippedShort, mode, diaSet, markSet);
        }

        /// <summary>text or "(none)" when it is empty (the Python's `... or "(none)"`).</summary>
        private static string OrNone(string text)
        {
            return string.IsNullOrEmpty(text) ? "(none)" : text;
        }
    }
}
