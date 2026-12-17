using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DCAccelerate.Core;

using P2 = (double x, double y);

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_lines_to_pipes.py (the pure solver lives in
    // src/DCAccelerate.Core/Lib/LinesToPipes.cs).
    public static partial class LinesToPipes
    {
        // ---------------------------------------------------------------------------
        // Revit API access
        // ---------------------------------------------------------------------------

        /// <summary>
        /// The internal elevation of a model line's work plane (the lines are
        /// drawn ON the datum level - 'Level : Datum Level' in their
        /// properties), or null. This is the authoritative datum the typed
        /// marker inverts are measured above.
        /// </summary>
        public static double? WorkplaneZFt(Element el)
        {
            try
            {
                // el.SketchPlane: the elements that carry one in the API
                SketchPlane sp;
                if (el is CurveElement ce) sp = ce.SketchPlane;
                else if (el is Sketch sk) sp = sk.SketchPlane;
                else if (el is View v) sp = v.SketchPlane;
                else return null;                  // AttributeError in the Python
                if (sp != null)
                    return sp.GetPlane().Origin.Z;
            }
            catch (Exception) { }
            return null;
        }

        // the Revit side of the IMarker* interfaces MarkerZFt reads
        private sealed class RevitMarkerParam : IMarkerParam
        {
            private readonly Parameter _p;
            public RevitMarkerParam(Parameter p) { _p = p; }
            public bool HasValue { get { return _p.HasValue; } }
            public string StorageType { get { return _p.StorageType.ToString(); } }
            public double AsDouble() { return _p.AsDouble(); }
        }

        private sealed class RevitMarkerLevel : IMarkerLevel
        {
            private readonly Element _e;
            public RevitMarkerLevel(Element e) { _e = e; }
            // an element that is not a Level has neither attribute: the cast raises, as the Python's lookup did
            public double ProjectElevation { get { return ((Level)_e).ProjectElevation; } }
            public double Elevation { get { return ((Level)_e).Elevation; } }
        }

        private sealed class RevitMarkerElement : IMarkerElement
        {
            private readonly Element _el;
            public RevitMarkerElement(Element el) { _el = el; }
            public object LevelId { get { return _el.LevelId; } }
            public IMarkerParam LookupParameter(string name)
            {
                Parameter p = _el.LookupParameter(name);
                return p == null ? null : new RevitMarkerParam(p);
            }
        }

        private sealed class RevitMarkerDoc : IMarkerDoc
        {
            private readonly Document _doc;
            public RevitMarkerDoc(Document doc) { _doc = doc; }
            public IMarkerLevel GetElement(object id)
            {
                Element e = _doc.GetElement((ElementId)id);
                return e == null ? null : new RevitMarkerLevel(e);
            }
        }

        /// <summary>A marker's invert elevation in feet - see the pure overload for the rules.</summary>
        public static double MarkerZFt(Document doc, Element el, double locZFt, double? datumZFt = null)
        {
            return MarkerZFt(new RevitMarkerDoc(doc), new RevitMarkerElement(el), locZFt, datumZFt);
        }

        /// <summary>
        /// Placed marker families that pin a HEAD level: any family instance
        /// whose FAMILY name contains <paramref name="nameHint"/> (the user's
        /// 'Node - Invert Level' generic model). Returns (heads, unset):
        /// heads = [(element, (x_mm, y_mm), z_mm), ...] with z = the typed
        /// invert over the datum - ONLY markers whose 'Invert Level' parameter
        /// carries a real (non-zero) value pin anything; unset = [(element,
        /// (x_mm, y_mm)), ...], the markers with NO invert typed. An unset
        /// marker used to fall back to its placement height (its level/offset,
        /// ~the terrain it was dropped on), which silently pinned a branch
        /// metres above the network and forced that one run steeper than its
        /// grade - now the caller reports it instead.
        /// </summary>
        public static (List<(Element el, P2 xy, double z)> heads, List<(Element el, P2 xy)> unset) FindInvertMarkers(
            Document doc, string nameHint = "invert", double? datumZFt = null)
        {
            var out_ = new List<(Element el, P2 xy, double z)>();
            var unset = new List<(Element el, P2 xy)>();
            foreach (Element el in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)))
            {
                string fam;
                try
                {
                    fam = ((FamilyInstance)el).Symbol.Family.Name;
                }
                catch (Exception)
                {
                    continue;
                }
                if (!Py.In(nameHint, (fam ?? "").ToLowerInvariant()))
                    continue;
                XYZ p;
                try
                {
                    p = ((LocationPoint)el.Location).Point;
                }
                catch (Exception)
                {
                    continue;
                }
                if (p == null)
                    continue;
                bool typed = false;
                try
                {
                    Parameter prm = el.LookupParameter(INVERT_MARKER_PARAM);
                    if (prm != null && prm.HasValue &&
                            prm.StorageType == StorageType.Double &&
                            Math.Abs(prm.AsDouble()) > 1e-9)
                        typed = true;
                }
                catch (Exception) { }
                if (!typed)
                {
                    unset.Add((el, (p.X * MM_PER_FT, p.Y * MM_PER_FT)));
                    continue;
                }
                double zFt = MarkerZFt(doc, el, p.Z, datumZFt);
                out_.Add((el, (p.X * MM_PER_FT, p.Y * MM_PER_FT), zFt * MM_PER_FT));
            }
            return (out_, unset);
        }

        /// <summary>_gstyle_name: the line style name of a curve element, or null.</summary>
        public static string GstyleName(Element el)
        {
            try
            {
                return ((CurveElement)el).LineStyle.Name;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>_workset_name: the element's workset name, or null.</summary>
        public static string WorksetName(Document doc, Element el)
        {
            try
            {
                Workset ws = doc.GetWorksetTable().GetWorkset(el.WorksetId);
                return ws.Name;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Straight model lines matching the filters: [(element, (ax_mm,
        /// ay_mm), (bx_mm, by_mm), style_name), ...]. Arcs and splines never
        /// qualify - a pipe run is straight.
        /// </summary>
        public static List<(Element el, P2 a, P2 b, string style)> CollectLines(Document doc, string style = null,
                                                                               string workset = null)
        {
            var out_ = new List<(Element el, P2 a, P2 b, string style)>();
            foreach (Element el in new FilteredElementCollector(doc).OfClass(typeof(CurveElement)))
            {
                if (!(el is ModelLine))
                    continue;
                Line crv;
                try
                {
                    crv = ((CurveElement)el).GeometryCurve as Line;
                    if (crv == null)
                        continue;
                }
                catch (Exception)
                {
                    continue;
                }
                if (!string.IsNullOrEmpty(style) && GstyleName(el) != style)
                    continue;
                if (!string.IsNullOrEmpty(workset) && WorksetName(doc, el) != workset)
                    continue;
                XYZ a = crv.GetEndPoint(0);
                XYZ b = crv.GetEndPoint(1);
                out_.Add((el, (a.X * MM_PER_FT, a.Y * MM_PER_FT),
                          (b.X * MM_PER_FT, b.Y * MM_PER_FT),
                          GstyleName(el)));
            }
            return out_;
        }

        /// <summary>Sorted line-style names carried by the model's straight lines.</summary>
        public static List<string> LineStyleOptions(Document doc)
        {
            var names = new List<string>();
            var seen = new HashSet<string>();
            foreach (Element el in new FilteredElementCollector(doc).OfClass(typeof(CurveElement)))
            {
                if (!(el is ModelLine))
                    continue;
                string nm = GstyleName(el);
                if (!string.IsNullOrEmpty(nm) && seen.Add(nm))
                    names.Add(nm);
            }
            return Py.Sorted(names, s => s.ToLowerInvariant());
        }

        /// <summary>Sorted user workset names (empty when not workshared).</summary>
        public static List<string> WorksetOptions(Document doc)
        {
            try
            {
                var out_ = new List<string>();
                foreach (Workset w in new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset))
                    out_.Add(w.Name);
                return Py.Sorted(out_, s => s.ToLowerInvariant());
            }
            catch (Exception)
            {
                return new List<string>();
            }
        }

        /// <summary>_first_level_id: the first Level the collector finds, or null.</summary>
        public static ElementId FirstLevelId(Document doc)
        {
            foreach (Element l in new FilteredElementCollector(doc).OfClass(typeof(Level)))
                return l.Id;
            return null;
        }

        /// <summary>
        /// Point one pipe at a specific Pipe Segment (the 'Plastic - Schedule
        /// 40' style choice in the instance properties).
        /// </summary>
        public static void SetSegment(Element pipe, ElementId segmentId)
        {
            if (segmentId == null)
                return;
            try
            {
                Parameter p = pipe.get_Parameter(BuiltInParameter.RBS_PIPE_SEGMENT_PARAM);
                if (p != null && !p.IsReadOnly)
                    p.Set(segmentId);
            }
            catch (Exception) { }
        }

        /// <summary>
        /// What BuildNetworkPipes returns: {"pipes", "updated", "left",
        /// "fittings", "failed", "notes", "elements", "pieces_by_line",
        /// "fitting_elements", "fitting_lines", "reused_elements"}.
        /// </summary>
        public sealed class BuildResult
        {
            /// <summary>"pipes": pipes created.</summary>
            public int Pipes { get; set; }
            /// <summary>"updated": pool pipes re-curved in place.</summary>
            public int Updated { get; set; }
            /// <summary>"left": pool pipes still connected, left as they were.</summary>
            public int Left { get; set; }
            /// <summary>"fittings": tees, elbows and 3-way joins placed.</summary>
            public int Fittings { get; set; }
            public int Failed { get; set; }
            public List<string> Notes { get; set; }
            /// <summary>"elements": everything created (pipes, split halves, fittings).</summary>
            public List<Element> Elements { get; set; }
            /// <summary>"pieces_by_line": {line_index: [pipe, ...]} including split-off host halves.</summary>
            public Dictionary<int, List<Element>> PiecesByLine { get; set; }
            public List<Element> FittingElements { get; set; }
            /// <summary>"fitting_lines": [(fitting, [line_index, ...]), ...]</summary>
            public List<(Element fitting, List<int> lines)> FittingLines { get; set; }
            public List<Element> ReusedElements { get; set; }
        }

        /// <summary>
        /// Create OR UPDATE the pipes, tees and elbows of a solved plan in ONE
        /// transaction (warnings dismissed as they come). XY and the rises in
        /// sol.Depths are in mm - each line's slope is already inside its
        /// rise. <paramref name="segmentId"/> (optional) sets each pipe's Pipe
        /// Segment.
        ///
        /// <paramref name="reuse"/> ({line_index: [existing Pipe elements]})
        /// makes this an IN-PLACE update: each run takes a pipe from its line's
        /// pool and RE-SETS its location curve instead of creating a new
        /// element - the element id survives, so tags in drawings keep their
        /// host. Pool pipes that cannot be re-curved fall back to a fresh pipe
        /// (logged). The pools are consumed (the lists are the caller's own).
        /// </summary>
        public static BuildResult BuildNetworkPipes(Document doc, Solution sol, ElementId sysId, ElementId typeId,
                                                    double diaMm, double invertM, Action<string> log = null,
                                                    ElementId segmentId = null,
                                                    IDictionary<int, List<Element>> reuse = null)
        {
            void Say(string m)
            {
                if (log != null)
                    log(m);
            }

            ElementId lvlId = FirstLevelId(doc);
            if (lvlId == null)
                throw new RuntimeError("The model has no levels - cannot create pipes.");
            double diaFt = diaMm / MM_PER_FT;

            XYZ Xyz(int node, double riseMm)
            {
                P2 xy = sol.Nodes[node];
                double zM = NodeZM(riseMm, invertM);
                return new XYZ(xy.x / MM_PER_FT, xy.y / MM_PER_FT,
                               zM * 1000.0 / MM_PER_FT + diaFt / 2.0);
            }

            var pipesByLine = new Dictionary<int, List<(Run r, Element pipe)>>();
            var piecesByLine = new Dictionary<int, List<Element>>();
            var created = new List<Element>();
            var fittingElements = new List<Element>();
            var fittingLines = new List<(Element fitting, List<int> lines)>();   // (fitting, [line_index, ...]) per fitting
            var reusedElements = new List<Element>();
            int made = 0, updated = 0, fitted = 0, failed = 0, left = 0;
            var notes = new List<string>();

            using (var t = new Transaction(doc, Brand.Text("Lines to Pipes")))
            {
                ReplaceStructure.Quiet(t);
                t.Start();
                try
                {
                    foreach (Run r in sol.Runs)
                    {
                        XYZ pa = Xyz(r.A, sol.Depths[r.A]);
                        XYZ pb = Xyz(r.B, sol.Depths[r.B]);
                        Element pipe = null;
                        // (reuse or {}).get(line) or [] - the caller's own list, popped in place
                        List<Element> pool = null;
                        if (reuse != null) reuse.TryGetValue(r.Line, out pool);
                        if (pool == null || pool.Count == 0) pool = new List<Element>();
                        while (pool.Count > 0)
                        {
                            // take the pool pipe LYING CLOSEST to this run - FIFO
                            // cross-matched the pieces of a line split several ways
                            int bi = 0;
                            double? bd = null;
                            double mx = (pa.X + pb.X) / 2.0;
                            double my = (pa.Y + pb.Y) / 2.0;
                            for (int i2 = 0; i2 < pool.Count; i2++)
                            {
                                double d2;
                                try
                                {
                                    Curve oc = ((LocationCurve)pool[i2].Location).Curve;
                                    XYZ o0 = oc.GetEndPoint(0);
                                    XYZ o1 = oc.GetEndPoint(1);
                                    d2 = Math.Pow((o0.X + o1.X) / 2.0 - mx, 2) +
                                         Math.Pow((o0.Y + o1.Y) / 2.0 - my, 2);
                                }
                                catch (Exception)
                                {
                                    continue;
                                }
                                if (!bd.HasValue || d2 < bd.Value)
                                {
                                    bi = i2; bd = d2;
                                }
                            }
                            Element cand = pool[bi];
                            pool.RemoveAt(bi);
                            // a pipe still CONNECTED to anything (a node branch's
                            // tee, a fitting outside the update scope) cannot take
                            // a new curve - Revit invalidates the connections AT
                            // COMMIT ('modified to be in the opposite direction'),
                            // killing the whole update. Leave it exactly as it is.
                            bool stillConnected = false;
                            try
                            {
                                foreach (Connector c in ((MEPCurve)cand).ConnectorManager.Connectors)
                                {
                                    if (c.IsConnected)
                                    {
                                        stillConnected = true;
                                        break;
                                    }
                                }
                            }
                            catch (Exception) { }
                            if (stillConnected)
                            {
                                notes.Add(Py.Fmt("line {}: a pipe still has connected " +
                                                 "fittings - left AS IT IS, not " +
                                                 "re-graded (disconnect or rebuild its " +
                                                 "branches first)", r.Line));
                                pipe = cand;
                                left += 1;
                                reusedElements.Add(cand);
                                break;
                            }
                            // keep the pipe's EXISTING direction: writing a curve
                            // that runs the opposite way invalidates its
                            // connections ('modified to be in the opposite
                            // direction' - a Revit error that aborts the update)
                            XYZ q0 = pa, q1 = pb;
                            try
                            {
                                Curve oc = ((LocationCurve)cand.Location).Curve;
                                XYZ o0 = oc.GetEndPoint(0);
                                XYZ o1 = oc.GetEndPoint(1);
                                double dot = (o1.X - o0.X) * (pb.X - pa.X) +
                                             (o1.Y - o0.Y) * (pb.Y - pa.Y) +
                                             (o1.Z - o0.Z) * (pb.Z - pa.Z);
                                if (dot < 0)
                                {
                                    q0 = pb; q1 = pa;
                                }
                            }
                            catch (Exception) { }
                            try
                            {
                                ((LocationCurve)cand.Location).Curve = Line.CreateBound(q0, q1);
                                SetSegment(cand, segmentId);
                                ConnectFixtures.SetDia(cand, diaFt);
                                pipe = cand;
                                updated += 1;
                                reusedElements.Add(cand);
                                break;
                            }
                            catch (Exception ex)
                            {
                                notes.Add(Py.Fmt("line {}: an existing pipe would not " +
                                                 "take the new geometry ({}) - replaced " +
                                                 "with a fresh one", r.Line, ex.Message));
                            }
                        }
                        if (pipe == null)
                        {
                            try
                            {
                                pipe = Pipe.Create(doc, sysId, typeId, lvlId, pa, pb);
                                SetSegment(pipe, segmentId);
                                ConnectFixtures.SetDia(pipe, diaFt);
                            }
                            catch (Exception ex)
                            {
                                failed += 1;
                                Say(Py.Fmt("  ! line {}: pipe not created ({})", r.Line, ex.Message));
                                continue;
                            }
                            made += 1;
                            created.Add(pipe);
                        }
                        Py.SetDefault(pipesByLine, r.Line, new List<(Run r, Element pipe)>()).Add((r, pipe));
                        Py.SetDefault(piecesByLine, r.Line, new List<Element>()).Add(pipe);
                    }

                    // The current piece of line whose curve passes the node
                    // (hosts get broken as tees land).
                    Element PieceAt(int line, int node)
                    {
                        XYZ p = Xyz(node, sol.Depths[node]);
                        Element best = null;
                        double bestD = 0.0;
                        List<Element> pieces;
                        if (!piecesByLine.TryGetValue(line, out pieces)) return null;
                        foreach (Element piece in pieces)
                        {
                            double d;
                            try
                            {
                                Curve crv = ((LocationCurve)piece.Location).Curve;
                                d = crv.Distance(p);
                            }
                            catch (Exception)
                            {
                                continue;
                            }
                            if (best == null || d < bestD)
                            {
                                best = piece; bestD = d;
                            }
                        }
                        return best;
                    }

                    Element RunPipeEnding(int line, int node)
                    {
                        List<(Run r, Element pipe)> lst;
                        if (!pipesByLine.TryGetValue(line, out lst)) return null;
                        foreach (var (r, pipe) in lst)
                        {
                            if (node == r.A || node == r.B)
                                return pipe;
                        }
                        return null;
                    }

                    foreach (Tee tee in sol.Tees)
                    {
                        Element host = PieceAt(tee.HostLine, tee.Node);
                        Element branch = RunPipeEnding(tee.BranchLine, tee.Node);
                        if (host == null || branch == null)
                        {
                            failed += 1;
                            Say(Py.Fmt("  ! tee at node {}: host or branch pipe missing", tee.Node));
                            continue;
                        }
                        XYZ p = Xyz(tee.Node, sol.Depths[tee.Node]);
                        Connector cEnd = ConnectFixtures.ConnNear(branch, p);
                        if (cEnd == null)
                        {
                            failed += 1;
                            Say(Py.Fmt("  ! tee at node {}: branch has no free connector", tee.Node));
                            continue;
                        }
                        var (other, fit) = ConnectFixtures.TeeIntoMain(doc, cEnd, host, p, notes);
                        if (other != null)
                        {
                            piecesByLine[tee.HostLine].Add(other);
                            created.Add(other);
                        }
                        if (fit != null)
                        {
                            fitted += 1;
                            created.Add(fit);
                            fittingElements.Add(fit);
                            fittingLines.Add((fit, new List<int> { tee.HostLine, tee.BranchLine }));
                        }
                    }

                    foreach (Elbow el in sol.Elbows)
                    {
                        XYZ p = Xyz(el.Node, sol.Depths[el.Node]);
                        Element pa = RunPipeEnding(el.La, el.Node);
                        Element pb = RunPipeEnding(el.Lb, el.Node);
                        if (pa == null || pb == null)
                            continue;
                        Connector c1 = ConnectFixtures.ConnNear(pa, p);
                        Connector c2 = ConnectFixtures.ConnNear(pb, p);
                        if (c1 == null || c2 == null)
                        {
                            notes.Add(Py.Fmt("elbow at node {}: connectors not free", el.Node));
                            continue;
                        }
                        try
                        {
                            FamilyInstance fit = doc.Create.NewElbowFitting(c1, c2);
                            created.Add(fit);
                            fittingElements.Add(fit);
                            fittingLines.Add((fit, new List<int> { el.La, el.Lb }));
                            fitted += 1;
                        }
                        catch (Exception ex)
                        {
                            notes.Add(Py.Fmt("elbow at node {} not placed ({})", el.Node, ex.Message));
                        }
                    }

                    // 3-way MERGES: three run ends joined by one tee fitting (two
                    // head feeds meeting the outfall run) - the solver ordered the
                    // straight-through pair first
                    var runPipeById = new Dictionary<Run, Element>();   // keyed by the run object, as id(run)
                    foreach (var kv in pipesByLine)
                    {
                        foreach (var (r2, p2) in kv.Value)
                            runPipeById[r2] = p2;
                    }
                    foreach (Join jn in sol.Joins)
                    {
                        XYZ p = Xyz(jn.Node, sol.Depths[jn.Node]);
                        var ps = new List<Element>();
                        foreach (Run r2 in jn.Runs)
                            ps.Add(Py.Get(runPipeById, r2, null));
                        if (ps.Exists(pp => pp == null))
                        {
                            notes.Add(Py.Fmt("3-way join at node {}: a pipe is missing", jn.Node));
                            continue;
                        }
                        var cs = ps.ConvertAll(pp => ConnectFixtures.ConnNear(pp, p));
                        if (cs.Exists(c => c == null))
                        {
                            notes.Add(Py.Fmt("3-way join at node {}: connectors not free", jn.Node));
                            continue;
                        }
                        try
                        {
                            FamilyInstance fit = doc.Create.NewTeeFitting(cs[0], cs[1], cs[2]);
                            created.Add(fit);
                            fittingElements.Add(fit);
                            fittingLines.Add((fit, jn.Runs.ConvertAll(r2 => r2.Line)));
                            fitted += 1;
                        }
                        catch (Exception ex)
                        {
                            notes.Add(Py.Fmt("3-way join at node {} not placed ({})", jn.Node, ex.Message));
                        }
                    }

                    t.Commit();
                }
                catch (Exception)
                {
                    if (t.HasStarted() && !t.HasEnded())
                        t.RollBack();
                    throw;
                }
            }

            return new BuildResult
            {
                Pipes = made,
                Updated = updated,
                Left = left,
                Fittings = fitted,
                Failed = failed,
                Notes = notes,
                Elements = created,
                PiecesByLine = IpyOrdered(piecesByLine),     // a {} filled per run: IronPython order
                FittingElements = fittingElements,
                FittingLines = fittingLines,
                ReusedElements = reusedElements,
            };
        }
    }
}
