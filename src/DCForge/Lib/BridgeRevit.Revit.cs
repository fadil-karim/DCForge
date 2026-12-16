using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DCForge.Core;
using DCForge.Framework;

namespace DCForge.Lib
{
    // Revit half of lib/pymep_bridge_revit.py: reading the four posts, the
    // model's types and levels, and making, moving and re-curving the deck
    // floor, the framing members, the deck stiffeners and the railings. The
    // measuring and the record bookkeeping live in src/DCForge.Core/Lib/BridgeRevit.cs.
    public static partial class BridgeRevit
    {
        // =================================================================
        // Revit's geometry seen through the Core half's interfaces
        // =================================================================

        private sealed class SolidGeo : IGeoSolid
        {
            private readonly Solid _s;

            public SolidGeo(Solid s)
            {
                _s = s;
            }

            public double Volume
            {
                get { return _s.Volume; }
            }

            public IEnumerable<IGeoEdge> Edges
            {
                get
                {
                    foreach (Edge e in _s.Edges)
                        yield return new EdgeGeo(e);
                }
            }
        }

        private sealed class EdgeGeo : IGeoEdge
        {
            private readonly Edge _e;

            public EdgeGeo(Edge e)
            {
                _e = e;
            }

            public IEnumerable<Pt> Tessellate()
            {
                foreach (XYZ p in _e.Tessellate())
                    yield return new Pt(p.X, p.Y, p.Z);
            }
        }

        private sealed class InstanceGeo : IGeoInstance
        {
            private readonly GeometryInstance _gi;

            public InstanceGeo(GeometryInstance gi)
            {
                _gi = gi;
            }

            public IEnumerable<object> GetInstanceGeometry()
            {
                return Wrap(_gi.GetInstanceGeometry());
            }
        }

        /// <summary>A GeometryElement as the Core half walks it (null stays null).</summary>
        private static IEnumerable<object> Wrap(GeometryElement ge)
        {
            if (ge == null) return null;
            return WrapItems(ge);
        }

        private static IEnumerable<object> WrapItems(GeometryElement ge)
        {
            foreach (GeometryObject obj in ge)
            {
                var solid = obj as Solid;
                if (solid != null)
                {
                    yield return new SolidGeo(solid);
                    continue;
                }
                var gi = obj as GeometryInstance;
                if (gi != null)
                {
                    yield return new InstanceGeo(gi);
                    continue;
                }
                yield return obj;
            }
        }

        /// <summary>el.get_Geometry(opt) at the Fine detail level (framing is only lines at coarse).</summary>
        private static Func<IEnumerable<object>> GeometryOf(Element el)
        {
            return () =>
            {
                var opt = new Options();
                try
                {
                    opt.DetailLevel = ViewDetailLevel.Fine;
                }
                catch (Exception)
                {
                }
                return Wrap(el.get_Geometry(opt));
            };
        }

        /// <summary>doc.GetElement(make_id(i)), for the Core half.</summary>
        private static Func<long, object> Getter(Document doc)
        {
            return i => doc.GetElement(RevitUtil.MakeId(i));
        }

        private static JObj PostInfoOf(object el)
        {
            return PostInfo((Element)el);
        }

        private static string MarkOfObj(object el)
        {
            return MarkOf((Element)el);
        }

        // =================================================================
        // the record against the model
        // =================================================================

        /// <summary>
        /// The bridge's posts as they are now: start, end (post_info lists, or
        /// null), missing (ids no longer in the model), error (why a post that
        /// is there cannot be read, else "").
        /// </summary>
        public static PostsState ReadPosts(Document doc, JObj rec)
        {
            return ReadPosts(rec, Getter(doc), PostInfoOf);
        }

        /// <summary>
        /// "" when all four posts can be read, else one line saying which are
        /// gone (or why one cannot be read).
        /// </summary>
        public static string PostsProblem(Document doc, JObj rec)
        {
            return PostsProblem(ReadPosts(doc, rec));
        }

        /// <summary>The bridge name a member carries in Comments, or "".</summary>
        public static string MarkOf(Element el)
        {
            try
            {
                Parameter p = el.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                return p != null ? Py.Fmt("{0}", p.AsString() ?? "") : "";
            }
            catch (Exception)
            {
                return "";
            }
        }

        /// <summary>{recorded id: "ours" | "gone" | "other"} - see the Core Classify.</summary>
        public static Dictionary<long, string> Classify(Document doc, JObj rec, object name, IEnumerable others = null)
        {
            return Classify(rec, name, others, Getter(doc), MarkOfObj);
        }

        /// <summary>
        /// (ours, gone, other): the recorded element ids that are this
        /// bridge's, how many are no longer in the model, and those that are
        /// there but are not this bridge's (see Classify) - never to be
        /// touched.
        /// </summary>
        public static (List<long> ours, int gone, List<long> other) BridgeElements(
            Document doc, JObj rec, object name, IEnumerable others = null)
        {
            return BridgeElements(rec, name, others, Getter(doc), MarkOfObj);
        }

        /// <summary>What DeleteBridge returns.</summary>
        public sealed class DeleteResult
        {
            /// <summary>"deleted": how many elements were deleted.</summary>
            public int Deleted;
            /// <summary>"gone": recorded ids no longer in the model.</summary>
            public int Gone;
            /// <summary>"kept": recorded ids that are other elements now, left alone.</summary>
            public List<long> Kept;
        }

        /// <summary>
        /// Inside an open transaction, delete the bridge's elements - only
        /// those that are still there and carry its name; never its posts.
        /// The deck goes first (its stiffeners and railings go with it).
        /// </summary>
        public static DeleteResult DeleteBridge(Document doc, JObj rec, object name, IEnumerable others = null)
        {
            var be = BridgeElements(doc, rec, name, others);
            object floor = rec.Get("floor");
            var first = new List<long>();
            foreach (long i in be.ours)
            {
                if (floor != null && i == IntOf(floor))
                    first.Add(i);
            }
            int done = first.Count > 0 ? DeleteQuiet(doc, first) : 0;
            done += DeleteQuiet(doc, be.ours.Where(i => !first.Contains(i)).ToList());
            return new DeleteResult { Deleted = done, Gone = be.gone, Kept = be.other };
        }

        /// <summary>One row per tracked bridge for the Bridges dialog - see the Core BridgeRows.</summary>
        public static List<BridgeRow> BridgeRows(Document doc, JObj registry)
        {
            return BridgeRows(registry, Getter(doc), PostInfoOf, MarkOfObj);
        }

        // =================================================================
        // picking the four posts
        // =================================================================

        public static bool IsPostCandidate(Element el)
        {
            try
            {
                return POST_CATEGORIES.Contains(Py.Fmt("{0}", el.Category.Name));
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Four elements as (start pair, end pair): the two nearest each other
        /// first. ValueError when one does not stand up.
        /// </summary>
        public static (List<Element> a, List<Element> b) PairPosts(IList<Element> els)
        {
            return PairPosts(els, PostInfo);
        }

        /// <summary>(start pair, end pair) from four posts selected before the click, else null.</summary>
        public static (List<Element> start, List<Element> end)? PreselectedPosts(Document doc, UIDocument uidoc)
        {
            try
            {
                var sel = new List<Element>();
                foreach (ElementId i in uidoc.Selection.GetElementIds())
                {
                    Element e = doc.GetElement(i);
                    if (e != null && IsPostCandidate(e))
                        sel.Add(e);
                }
                if (sel.Count == 4)
                    return PairPosts(sel);
            }
            catch (Exception)
            {
            }
            return null;
        }

        /// <summary>
        /// Two posts picked in the model for the start or end, or null when
        /// cancelled. alert shows a message (forms.alert).
        /// </summary>
        public static List<Element> PickPair(Document doc, UIDocument uidoc, string which, Action<string> alert)
        {
            while (true)
            {
                IList<Reference> refs;
                try
                {
                    refs = uidoc.Selection.PickObjects(
                        ObjectType.Element, new PickFilter(IsPostCandidate),
                        Py.Fmt("Pick the TWO posts at the {0} (one each side), then Finish", which));
                }
                catch (Exception)
                {
                    return null;
                }
                var els = new List<Element>();
                foreach (Reference r in refs)
                    els.Add(doc.GetElement(r.ElementId));
                if (els.Count == 2)
                    return els;
                alert(Py.Fmt("Pick exactly two posts for the {0} - you picked {1}.", which, els.Count));
            }
        }

        /// <summary>
        /// (start, end) post pairs turned to run the way the recorded bridge
        /// runs (see the Core OrientLike).
        /// </summary>
        public static (IList<Element> start, IList<Element> end) OrientLike(JObj rec, IList<Element> start, IList<Element> end)
        {
            return OrientLike(rec, start, end, PostInfo);
        }

        /// <summary>
        /// (start pair, end pair) of post elements: four selected before the
        /// click, else picked pair by pair. null when cancelled; ValueError when
        /// a post is at both ends.
        /// </summary>
        public static (List<Element> start, List<Element> end)? PickPosts(Document doc, UIDocument uidoc,
                                                                           Action<string> alert, bool useSelection = true)
        {
            var pre = useSelection ? PreselectedPosts(doc, uidoc) : null;
            if (pre != null)
                return pre;
            List<Element> start = PickPair(doc, uidoc, "START", alert);
            if (start == null)
                return null;
            List<Element> end = PickPair(doc, uidoc, "END", alert);
            if (end == null)
                return null;
            var startIds = new HashSet<long>(start.Select(e => RevitUtil.IdValue(e.Id)));
            if (end.Any(e => startIds.Contains(RevitUtil.IdValue(e.Id))))
                throw new ValueError("A post was picked at both ends.");
            return (start, end);
        }

        public static string RegistryPath(Document doc)
        {
            return Path.Combine(Config.GetExportFolder(doc.Title), "bridges.json");
        }

        /// <summary>{"elev_m": shared elevation of the internal origin, in metres}.</summary>
        public static JObj ProjectPosition(Document doc)
        {
            try
            {
                ProjectPosition pos = doc.ActiveProjectLocation.GetProjectPosition(XYZ.Zero);
                return new JObj { { "elev_m", FtToM(pos.Elevation) } };
            }
            catch (Exception)
            {
                return new JObj { { "elev_m", 0.0 } };
            }
        }

        // =================================================================
        // 1. The posts: vertical framing or columns picked in the model
        // =================================================================

        public static string ElementLabel(Element el)
        {
            try
            {
                var fi = el as FamilyInstance;          // getattr(el, "Symbol", None)
                FamilySymbol sym = fi != null ? fi.Symbol : null;
                if (sym != null)
                    return Py.Fmt("{0} : {1}", sym.FamilyName, RevitUtil.TypeName(sym));
            }
            catch (Exception)
            {
            }
            try
            {
                var fs = el as FamilySymbol;
                if (fs != null)
                    return Py.Fmt("{0} : {1}", fs.FamilyName, RevitUtil.TypeName(fs));
            }
            catch (Exception)
            {
            }
            string n = RevitUtil.TypeName(el);
            return string.IsNullOrEmpty(n) ? "element" : n;
        }

        private static readonly string[] _SIZE_PARAMS = { "b", "B", "d", "D", "h", "H", "Width", "Depth", "Height", "Size", "bf" };

        private static readonly string[] _DEPTH_PARAMS = { "d", "D", "h", "H", "Depth", "Height", "Section Depth", "Nominal Depth", "ht" };

        /// <summary>
        /// A framing type's section depth in metres from its type parameters
        /// (d, D, h, Height, Depth ...), 0 when none is found.
        /// </summary>
        public static double SectionDepthM(Element symbol)
        {
            if (symbol == null)
                return 0.0;
            foreach (string name in _DEPTH_PARAMS)
            {
                try
                {
                    Parameter prm = symbol.LookupParameter(name);
                    if (prm != null && prm.HasValue && prm.StorageType == StorageType.Double)
                    {
                        double v = FtToM(prm.AsDouble());
                        if (0.02 < v && v < 2.0)
                            return v;
                    }
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return 0.0;
        }

        /// <summary>
        /// The post's plan size in metres: the largest of its type's section
        /// parameters (b, d, h, Width, Depth ...), else its bounding box's
        /// smaller plan extent, else 0.2.
        /// </summary>
        public static double PostSizeM(Element el)
        {
            double best = 0.0;
            Element typ;
            try
            {
                typ = el.Document.GetElement(el.GetTypeId());
            }
            catch (Exception)
            {
                typ = null;
            }
            foreach (string name in _SIZE_PARAMS)
            {
                foreach (Element holder in new[] { typ, el })
                {
                    if (holder == null)
                        continue;
                    try
                    {
                        Parameter prm = holder.LookupParameter(name);
                        if (prm != null && prm.HasValue && prm.StorageType == StorageType.Double)
                        {
                            double v = FtToM(prm.AsDouble());
                            if (0.02 < v && v < 2.0)
                                best = Max(best, v);
                        }
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
            }
            if (best > 0)
                return best;
            try
            {
                BoundingBoxXYZ bb = el.get_BoundingBox(null);
                if (bb != null)
                {
                    double v = Min(bb.Max.X - bb.Min.X, bb.Max.Y - bb.Min.Y);
                    if (v > 0)
                        return FtToM(v);
                }
            }
            catch (Exception)
            {
            }
            return 0.2;
        }

        /// <summary>
        /// _solid_points: every point of the element's solid geometry edges, in
        /// model feet - [] when Revit gives none.
        /// </summary>
        public static List<Pt> SolidPoints(Element el)
        {
            return SolidPoints(GeometryOf(el));
        }

        /// <summary>
        /// The post's shaft in plan (see the Core PostSection): [x, y] metres,
        /// or null.
        /// </summary>
        public static JArr PostSection(Element el, double zLoFt, double zHiFt)
        {
            return PostSection(GeometryOf(el), zLoFt, zHiFt);
        }

        /// <summary>
        /// {"id", "x", "y", "z_bottom", "z_top", "size_m", "label", "section"}
        /// for a vertical framing member or column. x, y is the centre of its
        /// measured shaft section when its geometry gives one (a framing post's
        /// location line can sit off the steel with its justification), else
        /// its location; "section" is that section's plan points (null when not
        /// measured). ValueError when the element does not stand up.
        /// </summary>
        public static JObj PostInfo(Element el)
        {
            XYZ a = null, b = null;
            bool got = false;
            try
            {
                Curve crv = ((LocationCurve)el.Location).Curve;
                XYZ p0 = crv.GetEndPoint(0), p1 = crv.GetEndPoint(1);
                a = p0;
                b = p1;
                got = true;
            }
            catch (Exception)
            {
                got = false;
            }
            if (!got)
            {
                BoundingBoxXYZ bb = el.get_BoundingBox(null);
                if (bb == null)
                    throw new ValueError(Py.Fmt("{0} has no position", ElementLabel(el)));
                double cx = (bb.Min.X + bb.Max.X) * 0.5, cy = (bb.Min.Y + bb.Max.Y) * 0.5;
                a = new XYZ(cx, cy, bb.Min.Z);
                b = new XYZ(cx, cy, bb.Max.Z);
            }
            if (Math.Abs(a.Z - b.Z) < 1e-6)
                throw new ValueError(Py.Fmt("{0} is not vertical - pick the posts, not a beam", ElementLabel(el)));
            XYZ lo = a.Z < b.Z ? a : b;
            XYZ hi = a.Z < b.Z ? b : a;
            if (Py.Hypot(hi.X - lo.X, hi.Y - lo.Y) > Math.Abs(hi.Z - lo.Z) * 0.3)
                throw new ValueError(Py.Fmt("{0} leans too far to be a post", ElementLabel(el)));
            double x = FtToM(lo.X), y = FtToM(lo.Y);
            JArr sec = PostSection(el, lo.Z, hi.Z);
            if (sec != null && sec.Count > 0)
            {
                double minX = 0, maxX = 0, minY = 0, maxY = 0;
                bool firstPt = true;
                foreach (object o in sec)
                {
                    var p = (JArr)o;
                    double px = (double)p[0], py = (double)p[1];
                    if (firstPt)
                    {
                        minX = maxX = px;
                        minY = maxY = py;
                        firstPt = false;
                        continue;
                    }
                    minX = Min(minX, px);
                    maxX = Max(maxX, px);
                    minY = Min(minY, py);
                    maxY = Max(maxY, py);
                }
                x = (minX + maxX) / 2.0;
                y = (minY + maxY) / 2.0;
            }
            return new JObj
            {
                { "id", RevitUtil.IdValue(el.Id) }, { "x", x }, { "y", y },
                { "z_bottom", FtToM(lo.Z) }, { "z_top", FtToM(hi.Z) }, { "size_m", PostSizeM(el) },
                { "label", ElementLabel(el) }, { "section", sec },
            };
        }

        /// <summary>
        /// How far (metres) the element's steel reaches into any of the four
        /// posts past their inner faces along the span (see the Core
        /// IntoPosts): 0 when it stays clear, null when Revit gives no geometry
        /// to measure.
        /// </summary>
        public static double? IntoPosts(Element el, Bridge.Frame frame, double tolM = 0.005)
        {
            return IntoPosts(GeometryOf(el), frame, tolM);
        }

        /// <summary>post_info of each id; ValueError when one is no longer in the model.</summary>
        public static List<JObj> PostsFromIds(Document doc, IEnumerable ids)
        {
            var output = new List<JObj>();
            foreach (object i in ids)
            {
                Element el = doc.GetElement(RevitUtil.MakeId(IntOf(i)));
                if (el == null)
                    throw new ValueError(Py.Fmt("post {0} is no longer in the model", i));
                output.Add(PostInfo(el));
            }
            return output;
        }

        // =================================================================
        // 2. What the builder page can choose from
        // =================================================================

        /// <summary>[{"id", "name", "depth_m"}] of the structural framing types, by name.</summary>
        public static List<JObj> FramingTypes(Document doc)
        {
            var output = new List<JObj>();
            foreach (Element e in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming)
                         .OfClass(typeof(FamilySymbol)))
            {
                try
                {
                    var sym = (FamilySymbol)e;
                    output.Add(new JObj
                    {
                        { "id", Py.Fmt("{0}", RevitUtil.IdValue(sym.Id)) },
                        { "name", Py.Fmt("{0} : {1}", sym.FamilyName, RevitUtil.TypeName(sym)) },
                        { "depth_m", SectionDepthM(sym) },
                    });
                }
                catch (Exception)
                {
                    continue;
                }
            }
            SortByName(output);
            return output;
        }

        /// <summary>[{"id", "name", "thickness_m"}] of the floor types (no foundation slabs), by name.</summary>
        public static List<JObj> FloorTypes(Document doc)
        {
            var output = new List<JObj>();
            foreach (Element e in new FilteredElementCollector(doc).OfClass(typeof(FloorType)))
            {
                var ft = (FloorType)e;
                try
                {
                    if (ft.IsFoundationSlab)
                        continue;
                }
                catch (Exception)
                {
                }
                try
                {
                    output.Add(new JObj
                    {
                        { "id", Py.Fmt("{0}", RevitUtil.IdValue(ft.Id)) }, { "name", RevitUtil.TypeName(ft) },
                        { "thickness_m", FloorThicknessM(ft) },
                    });
                }
                catch (Exception)
                {
                    continue;
                }
            }
            SortByName(output);
            return output;
        }

        /// <summary>
        /// Structural stiffener family types, by name ({"id", "name"}).
        /// </summary>
        public static List<JObj> StiffenerTypes(Document doc)
        {
            var output = new List<JObj>();
            foreach (BuiltInCategory bic in new[] { BuiltInCategory.OST_StructuralStiffener })
            {
                try
                {
                    foreach (Element e in new FilteredElementCollector(doc).OfCategory(bic).OfClass(typeof(FamilySymbol)))
                    {
                        var sym = (FamilySymbol)e;
                        output.Add(new JObj
                        {
                            { "id", Py.Fmt("{0}", RevitUtil.IdValue(sym.Id)) },
                            { "name", Py.Fmt("{0} : {1}", sym.FamilyName, RevitUtil.TypeName(sym)) },
                        });
                    }
                }
                catch (Exception)
                {
                    continue;
                }
            }
            SortByName(output);
            return output;
        }

        /// <summary>The railing types, by name ({"id", "name"}).</summary>
        public static List<JObj> RailingTypes(Document doc)
        {
            var output = new List<JObj>();
            try
            {
                foreach (Element rt in new FilteredElementCollector(doc).OfClass(typeof(RailingType)))
                    output.Add(new JObj { { "id", Py.Fmt("{0}", RevitUtil.IdValue(rt.Id)) }, { "name", RevitUtil.TypeName(rt) } });
            }
            catch (Exception)
            {
            }
            SortByName(output);
            return output;
        }

        /// <summary>The floor type's total thickness in metres (0 when unknown).</summary>
        public static double FloorThicknessM(Element floorType)
        {
            try
            {
                CompoundStructure cs = ((HostObjAttributes)floorType).GetCompoundStructure();
                if (cs != null)
                    return FtToM(cs.GetWidth());
            }
            catch (Exception)
            {
            }
            try
            {
                Parameter p = floorType.get_Parameter(BuiltInParameter.FLOOR_ATTR_DEFAULT_THICKNESS_PARAM);
                if (p != null && p.HasValue)
                    return FtToM(p.AsDouble());
            }
            catch (Exception)
            {
            }
            return 0.0;
        }

        /// <summary>[{"id", "name", "elevation_m"}] of the levels, lowest first.</summary>
        public static List<JObj> Levels(Document doc)
        {
            var output = new List<JObj>();
            foreach (Element e in new FilteredElementCollector(doc).OfClass(typeof(Level)))
            {
                try
                {
                    var lv = (Level)e;
                    string n = RevitUtil.TypeName(lv);
                    output.Add(new JObj
                    {
                        { "id", Py.Fmt("{0}", RevitUtil.IdValue(lv.Id)) },
                        { "name", string.IsNullOrEmpty(n) ? Py.Fmt("{0}", lv.Name) : n },
                        { "elevation_m", FtToM(lv.ProjectElevation) },
                    });
                }
                catch (Exception)
                {
                    continue;
                }
            }
            Py.Sort(output, l => (double)l["elevation_m"]);
            return output;
        }

        /// <summary>The element of a text id, or null.</summary>
        public static Element ById(Document doc, object textId)
        {
            try
            {
                return doc.GetElement(RevitUtil.MakeId(IntOf(textId)));
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// The element for wantedId when it is in items (list of dicts with
        /// id), else the first item's element, else null.
        /// </summary>
        public static Element FirstOf(IList<JObj> items, string wantedId, Document doc)
        {
            string pick = FirstId(items, wantedId);
            return pick != null ? ById(doc, pick) : null;
        }

        // =================================================================
        // 3. Making and moving the elements
        // =================================================================

        public static void Activate(Element symbol, Document doc)
        {
            try
            {
                var sym = (FamilySymbol)symbol;
                if (!sym.IsActive)
                {
                    sym.Activate();
                    doc.Regenerate();
                }
            }
            catch (Exception)
            {
            }
        }

        private static XYZ Xyz((double, double, double) p)
        {
            return new XYZ(MToFt(p.Item1), MToFt(p.Item2), MToFt(p.Item3));
        }

        public static Line MemberLine(Bridge.Member m)
        {
            return Line.CreateBound(Xyz(m.P1), Xyz(m.P2));
        }

        /// <summary>
        /// A structural framing instance along the member's line; cross beams
        /// and bracing get their TOP on the line (z justification Top) so they
        /// sit under the floor.
        /// </summary>
        public static FamilyInstance CreateMember(Document doc, Bridge.Member m, Element symbol, Level level)
        {
            StructuralType stype = m.Stype == "brace" ? StructuralType.Brace : StructuralType.Beam;
            FamilyInstance el = doc.Create.NewFamilyInstance(MemberLine(m), (FamilySymbol)symbol, level, stype);
            if (m.Zjust == "top")
                SetTopJustified(el);
            if (m.Roll != null && m.Roll.Value != 0.0)
                SetRoll(doc, el, m.Roll.Value, m.Up);
            if (m.FreeEnds != null && m.FreeEnds.Count > 0)
            {
                // Revit may already have joined the end to a post on placing it:
                // unjoin it, then put the line back on its node
                FreeEnds(el, m);
                try
                {
                    ((LocationCurve)el.Location).Curve = MemberLine(m);
                }
                catch (Exception)
                {
                }
            }
            ApplyEndCuts(el, m);
            return el;
        }

        private static Parameter ExtensionParam(Element el, int end)
        {
            var ep = EXTENSION_PARAMS[end];
            Parameter p = null;
            BuiltInParameter bip;
            // getattr(BuiltInParameter, name, None): looked up by name, as the Python did
            if (Enum.TryParse(ep.bip, out bip))
            {
                try
                {
                    p = el.get_Parameter(bip);
                }
                catch (Exception)
                {
                    p = null;
                }
            }
            if (p == null)
            {
                try
                {
                    p = el.LookupParameter(ep.label);
                }
                catch (Exception)
                {
                    p = null;
                }
            }
            return p;
        }

        /// <summary>
        /// An end diagonal or plan brace on a post keeps its line on the node
        /// and stops short of the post: a negative start / end extension of the
        /// cut length (other ends of these members go back to 0, so a diagonal
        /// that is no longer at the end loses its cut). When Revit has no
        /// extension to set, the line itself is pulled back instead (the angle
        /// is the same). Returns the member whose line the element now has.
        /// </summary>
        public static Bridge.Member ApplyEndCuts(Element el, Bridge.Member m)
        {
            if (!CUT_ROLES.Contains(m.Role))
                return m;
            Dictionary<int, double> cuts = CutsByEnd(m);
            double lengthM = LineLength(m);
            var fallback = new List<int>();
            foreach (int end in new[] { 0, 1 })
            {
                double f;
                double cutM = (cuts.TryGetValue(end, out f) ? f : 0.0) * lengthM;
                double want = -MToFt(cutM);
                Parameter p = ExtensionParam(el, end);
                bool done = false;
                if (p != null && !p.IsReadOnly)
                {
                    try
                    {
                        done = Math.Abs(p.AsDouble() - want) <= 1e-6 || p.Set(want);
                    }
                    catch (Exception)
                    {
                        done = false;
                    }
                }
                if (!done && cutM > 0.0)
                    fallback.Add(end);
            }
            if (fallback.Count > 0)
            {
                Bridge.Member c = CutMember(m, fallback);
                try
                {
                    ((LocationCurve)el.Location).Curve = MemberLine(c);
                    return c;
                }
                catch (Exception)
                {
                }
            }
            return m;
        }

        /// <summary>
        /// True when the member's location line runs between m's two points
        /// (either way round), within tolM metres.
        /// </summary>
        public static bool LineMatches(Element el, Bridge.Member m, double tolM = 0.001)
        {
            XYZ a, b;
            try
            {
                Curve crv = ((LocationCurve)el.Location).Curve;
                a = crv.GetEndPoint(0);
                b = crv.GetEndPoint(1);
            }
            catch (Exception)
            {
                return true;
            }
            double tol = MToFt(tolM);
            Func<XYZ, XYZ, bool> near = (p, q) =>
                Math.Abs(p.X - q.X) <= tol && Math.Abs(p.Y - q.Y) <= tol && Math.Abs(p.Z - q.Z) <= tol;
            // the full line, or - where Revit had no extension to set - the line
            // pulled back by the end cuts
            foreach (Bridge.Member c in new[] { m, CutMember(m, new[] { 0 }), CutMember(m, new[] { 1 }), CutMember(m) })
            {
                XYZ w0 = Xyz(c.P1), w1 = Xyz(c.P2);
                if ((near(a, w0) && near(b, w1)) || (near(a, w1) && near(b, w0)))
                    return true;
            }
            return false;
        }

        /// <summary>Change the element's type in place (its id stays); True when it changed.</summary>
        public static bool Retype(Element el, Element typ)
        {
            try
            {
                if (typ != null && RevitUtil.IdValue(el.GetTypeId()) != RevitUtil.IdValue(typ.Id))
                {
                    el.ChangeTypeId(typ.Id);
                    return true;
                }
            }
            catch (Exception)
            {
            }
            return false;
        }

        /// <summary>
        /// Keep a deck stiffener or railing, putting it on its new line and
        /// re-typing it in place; False when Revit will not (the caller then
        /// makes it again).
        /// </summary>
        public static bool UpdateHosted(Document doc, Element el, Bridge.Member m, Element stiffenerSym,
                                        Element railingType, Level level)
        {
            try
            {
                if (m.Role == "stiffener")
                {
                    if (stiffenerSym == null)
                        return false;
                    ((LocationCurve)el.Location).Curve = MemberLine(m);
                    Retype(el, stiffenerSym);
                    SettleUnder(doc, el, m);
                    return true;
                }
                if (m.Role == "railing")
                {
                    if (railingType == null)
                        return false;
                    double lz = level.Elevation;
                    var loop = new CurveLoop();
                    loop.Append(Line.CreateBound(new XYZ(MToFt(m.P1.Item1), MToFt(m.P1.Item2), lz),
                                                 new XYZ(MToFt(m.P2.Item1), MToFt(m.P2.Item2), lz)));
                    ((Railing)el).SetPath(loop);
                    Retype(el, railingType);
                    return true;
                }
            }
            catch (Exception)
            {
                return false;
            }
            return false;
        }

        /// <summary>
        /// Allow or disallow Revit's automatic join at the given member ends
        /// (0 start, 1 end). Returns how many ends changed.
        /// </summary>
        public static int SetJoins(Element el, IEnumerable<int> ends, bool allowed)
        {
            int n = 0;
            foreach (int e in ends)
            {
                try
                {
                    var fi = (FamilyInstance)el;
                    bool now = StructuralFramingUtils.IsJoinAllowedAtEnd(fi, e);
                    if (allowed && !now)
                    {
                        StructuralFramingUtils.AllowJoinAtEnd(fi, e);
                        n += 1;
                    }
                    else if (!allowed && now)
                    {
                        StructuralFramingUtils.DisallowJoinAtEnd(fi, e);
                        n += 1;
                    }
                }
                catch (Exception)
                {
                }
            }
            return n;
        }

        /// <summary>
        /// Disallow Revit's automatic join at the member ends listed in
        /// m.FreeEnds (0 start, 1 end) - the chord ends at the posts - so a
        /// join does not extend the member into the post past its cutback.
        /// </summary>
        public static void FreeEnds(Element el, Bridge.Member m)
        {
            List<int> ends = m.FreeEnds;
            if (ends == null || ends.Count == 0)
                return;
            foreach (int e in ends)
            {
                try
                {
                    var fi = (FamilyInstance)el;
                    if (StructuralFramingUtils.IsJoinAllowedAtEnd(fi, e))
                        StructuralFramingUtils.DisallowJoinAtEnd(fi, e);
                }
                catch (Exception)
                {
                }
            }
        }

        /// <summary>
        /// Cross-Section Rotation about the member's own axis (radians) so a
        /// cross beam's top lies on the sloping floor underside. The angle is
        /// worked out with the right-hand rule about the member's start-to-end
        /// axis; the instance transform is read back and the sign flipped when
        /// the section came out tilted the wrong way (farther from the floor
        /// normal than an unrotated section would be).
        /// </summary>
        public static bool SetRoll(Document doc, Element el, double angle, (double, double, double)? up = null)
        {
            try
            {
                Parameter p = el.get_Parameter(BuiltInParameter.STRUCTURAL_BEND_DIR_ANGLE);
                if (p == null || p.IsReadOnly)
                    return false;
                p.Set(angle);
                if (up != null && Math.Abs(angle) > 1e-9)
                {
                    try
                    {
                        doc.Regenerate();
                        XYZ bz = ((FamilyInstance)el).GetTransform().BasisZ;
                        XYZ want = new XYZ(up.Value.Item1, up.Value.Item2, up.Value.Item3).Normalize();
                        if (bz.DotProduct(want) < Math.Cos(angle) - 1e-6)
                            p.Set(-angle);
                    }
                    catch (Exception)
                    {
                    }
                }
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// How far the member's top of steel sits above its line (metres): 0
        /// for a top justified beam, half the depth for one on its centre.
        /// </summary>
        public static double RiseAboveLine(Document doc, Element el, Bridge.Member m)
        {
            try
            {
                doc.Regenerate();
                BoundingBoxXYZ bb = el.get_BoundingBox(null);
                if (bb == null)
                    return 0.0;
                double top = Max(MToFt(m.P1.Item3), MToFt(m.P2.Item3));
                double r = FtToM(bb.Max.Z - top);
                return 0.0 <= r && r < 0.6 ? r : 0.0;
            }
            catch (Exception)
            {
                return 0.0;
            }
        }

        /// <summary>
        /// Lengthen or shorten vertical posts so their tops are at zTopM
        /// (model metres): framing by its location curve, columns by their top
        /// offset. Returns how many were set.
        /// </summary>
        public static int SetPostTops(Document doc, IEnumerable ids, double zTopM)
        {
            int done = 0;
            double z = MToFt(zTopM);
            foreach (object i in ids)
            {
                Element el = doc.GetElement(RevitUtil.MakeId(IntOf(i)));
                if (el == null)
                    continue;
                try
                {
                    var loc = (LocationCurve)el.Location;
                    Curve crv = loc.Curve;
                    XYZ a = crv.GetEndPoint(0), b = crv.GetEndPoint(1);
                    if (a.Z >= b.Z)
                        loc.Curve = Line.CreateBound(new XYZ(a.X, a.Y, z), b);
                    else
                        loc.Curve = Line.CreateBound(a, new XYZ(b.X, b.Y, z));
                    done += 1;
                    continue;
                }
                catch (Exception)
                {
                }
                try
                {
                    Parameter pLvl = el.get_Parameter(BuiltInParameter.SCHEDULE_TOP_LEVEL_PARAM);
                    Parameter pOff = el.get_Parameter(BuiltInParameter.SCHEDULE_TOP_LEVEL_OFFSET_PARAM);
                    var lvl = (Level)doc.GetElement(pLvl.AsElementId());
                    pOff.Set(z - lvl.Elevation);
                    done += 1;
                }
                catch (Exception)
                {
                }
            }
            return done;
        }

        public static void SetTopJustified(Element el)
        {
            try
            {
                Parameter p = el.get_Parameter(BuiltInParameter.Z_JUSTIFICATION);
                if (p != null && !p.IsReadOnly)
                    p.Set(0);                // 0 Top, 1 Center, 2 Origin, 3 Bottom
            }
            catch (Exception)
            {
            }
        }

        /// <summary>A reference to the floor's underside, or null.</summary>
        public static Reference BottomFace(Document doc, Element floor)
        {
            try
            {
                foreach (Reference r in HostObjectUtils.GetBottomFaces((HostObject)floor))
                    return r;
            }
            catch (Exception)
            {
            }
            return null;
        }

        /// <summary>
        /// A deck stiffener along the member's line under the floor: hosted on
        /// the floor's underside when the family is face based (line based or
        /// point based), else a small beam with its top on the line.
        /// </summary>
        public static FamilyInstance CreateStiffener(Document doc, Bridge.Member m, Element symbol, Element floor, Level level)
        {
            Line line = MemberLine(m);
            Reference face = floor != null ? BottomFace(doc, floor) : null;
            var attempts = new List<Func<FamilyInstance>>();
            if (face != null)
            {
                attempts.Add(() => doc.Create.NewFamilyInstance(face, line, (FamilySymbol)symbol));
                var mid = new XYZ((line.GetEndPoint(0).X + line.GetEndPoint(1).X) / 2.0,
                                  (line.GetEndPoint(0).Y + line.GetEndPoint(1).Y) / 2.0,
                                  (line.GetEndPoint(0).Z + line.GetEndPoint(1).Z) / 2.0);
                XYZ direction = (line.GetEndPoint(1) - line.GetEndPoint(0)).Normalize();
                attempts.Add(() => doc.Create.NewFamilyInstance(face, mid, direction, (FamilySymbol)symbol));
            }
            attempts.Add(() =>
            {
                FamilyInstance beam = doc.Create.NewFamilyInstance(line, (FamilySymbol)symbol, level, StructuralType.NonStructural);
                SetTopJustified(beam);
                return beam;
            });
            Exception last = null;
            foreach (Func<FamilyInstance> make in attempts)
            {
                try
                {
                    FamilyInstance el = make();
                    if (el != null)
                    {
                        SettleUnder(doc, el, m);
                        return el;
                    }
                }
                catch (Exception ex)
                {
                    last = ex;
                }
            }
            throw new RuntimeError(last != null ? Py.Fmt("{0}", last.Message) : "no stiffener made");
        }

        /// <summary>
        /// Make sure a stiffener's geometry hangs below its line (the floor
        /// underside). A family modelled on the wrong side of its reference
        /// comes out above the line - through a thin plate deck; a work-plane
        /// based instance is flipped to the other side of its face, anything
        /// else is moved down so its top sits on the line. Returns a note when
        /// it could not be settled.
        /// </summary>
        public static string SettleUnder(Document doc, Element el, Bridge.Member m)
        {
            BoundingBoxXYZ bb;
            try
            {
                doc.Regenerate();
                bb = el.get_BoundingBox(null);
            }
            catch (Exception)
            {
                return "";
            }
            if (bb == null)
                return "";
            double topLine = Max(MToFt(m.P1.Item3), MToFt(m.P2.Item3));
            double loLine = Min(MToFt(m.P1.Item3), MToFt(m.P2.Item3));
            double tol = MToFt(0.003);

            Func<(bool above, BoundingBoxXYZ bb)?> above = () =>
            {
                BoundingBoxXYZ b = el.get_BoundingBox(null);
                if (b == null) return null;
                return ((b.Min.Z + b.Max.Z) / 2.0 > (topLine + loLine) / 2.0 + tol, b);
            };
            var state = above();
            if (state == null || !state.Value.above)
                return "";
            try
            {
                var fi = (FamilyInstance)el;
                if (fi.CanFlipWorkPlane)
                {
                    fi.IsWorkPlaneFlipped = !fi.IsWorkPlaneFlipped;
                    doc.Regenerate();
                    state = above();
                    if (state == null || !state.Value.above)
                        return "";
                }
            }
            catch (Exception)
            {
            }
            try
            {
                double dz = topLine - state.Value.bb.Max.Z;
                ElementTransformUtils.MoveElement(doc, el.Id, new XYZ(0, 0, dz));
                doc.Regenerate();
                state = above();
                if (state == null || !state.Value.above)
                    return "";
            }
            catch (Exception)
            {
            }
            return "stiffener family sits above its line - model it below its reference plane or use a face based family";
        }

        /// <summary>True when the railing reports host as its host.</summary>
        public static bool IsHostedOn(Element el, Element host)
        {
            try
            {
                return host != null && RevitUtil.IdValue(((Railing)el).HostId) == RevitUtil.IdValue(host.Id);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// A railing along the member's line hosted on the deck floor: made at
        /// the level, then given the floor as host and checked; if Revit will
        /// not take it, once more with the path the other way round, and failing
        /// that left on the level with its base at the deck top.
        /// </summary>
        public static Railing CreateRailing(Document doc, Bridge.Member m, Element railingType, Element floor, Level level)
        {
            double lz = level.Elevation;
            var a = new XYZ(MToFt(m.P1.Item1), MToFt(m.P1.Item2), lz);
            var b = new XYZ(MToFt(m.P2.Item1), MToFt(m.P2.Item2), lz);
            Railing rail = null;
            bool hosted = false;
            foreach (var pq in new[] { (a, b), (b, a) })
            {
                var loop = new CurveLoop();
                loop.Append(Line.CreateBound(pq.Item1, pq.Item2));
                if (rail != null)
                {
                    try
                    {
                        doc.Delete(rail.Id);
                    }
                    catch (Exception)
                    {
                    }
                }
                rail = Railing.Create(doc, loop, railingType.Id, level.Id);
                if (floor == null)
                    break;
                try
                {
                    rail.HostId = floor.Id;
                    doc.Regenerate();
                }
                catch (Exception)
                {
                }
                hosted = IsHostedOn(rail, floor);
                if (hosted)
                    break;
            }
            if (!hosted)
            {
                try
                {
                    // read and left unused, as in the Python
                    rail.get_Parameter(BuiltInParameter.STAIRS_RAILING_BASE_LEVEL_PARAM);
                }
                catch (Exception)
                {
                }
                try
                {
                    Parameter off = rail.get_Parameter(BuiltInParameter.STAIRS_RAILING_HEIGHT_OFFSET);
                    if (off != null && !off.IsReadOnly)
                        off.Set(MToFt(m.P1.Item3) - lz);
                }
                catch (Exception)
                {
                }
            }
            return rail;
        }

        /// <summary>
        /// Move an existing member onto the member's new line; False when the
        /// element has no location curve.
        /// </summary>
        public static bool SetMemberCurve(Element el, Bridge.Member m)
        {
            FreeEnds(el, m);              // unjoined first, so the line lands on its node
            try
            {
                var loc = (LocationCurve)el.Location;
                loc.Curve = MemberLine(m);
            }
            catch (Exception)
            {
                return false;
            }
            if (m.Roll != null)
            {
                try
                {
                    SetRoll(el.Document, el, m.Roll.Value, m.Up);
                }
                catch (Exception)
                {
                }
            }
            FreeEnds(el, m);
            ApplyEndCuts(el, m);
            return true;
        }

        /// <summary>
        /// The sloped deck floor: a rectangle at the level with a slope arrow
        /// from the start station to the end station, then lifted so its top at
        /// the tail sits at the deck top. Floor.Create (Revit 2022+; the
        /// Python's NewSlopedFloor fallback is for older builds).
        /// </summary>
        public static Floor CreateDeck(Document doc, Bridge.Deck deck, Element floorType, Level level)
        {
            double lz = level.Elevation;
            var pts = deck.Corners.Select(c => new XYZ(MToFt(c.x), MToFt(c.y), lz)).ToList();
            var tail = new XYZ(MToFt(deck.Tail.x), MToFt(deck.Tail.y), lz);
            var head = new XYZ(MToFt(deck.Head.x), MToFt(deck.Head.y), lz);
            Line arrow = Line.CreateBound(tail, head);
            double slope = deck.Slope;
            Floor floor = null;
            try
            {
                var loop = new CurveLoop();
                for (int i = 0; i < 4; i++)
                    loop.Append(Line.CreateBound(pts[i], pts[(i + 1) % 4]));
                var loops = new List<CurveLoop> { loop };
                floor = Floor.Create(doc, loops, floorType.Id, level.Id, true, arrow, slope);
            }
            catch (Exception)
            {
                floor = null;
            }
            if (floor == null)
            {
                // the Python's fallback for builds before 2022, doc.Create.NewSlopedFloor,
                // is in none of the Revit versions DCForge builds for (2022+): on them
                // the Python fails with this AttributeError too
                throw new MissingMemberException("'Document' object has no attribute 'NewSlopedFloor'");
            }
            // the sketch sits at the level; lift the floor so its top at the tail
            // is the deck top there
            try
            {
                Parameter p = floor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM);
                if (p != null && !p.IsReadOnly)
                    p.Set(MToFt(deck.TailTopZ) - lz);
            }
            catch (Exception)
            {
            }
            return floor;
        }

        /// <summary>
        /// Translate and rotate (about a vertical axis through aboutM) the
        /// elements with these ids.
        /// </summary>
        public static void MoveElements(Document doc, IEnumerable<long> ids, double dxM, double dyM, double dzM,
                                        double dangle, (double x, double y) aboutM)
        {
            var col = new List<ElementId>();
            foreach (long i in ids)
                col.Add(RevitUtil.MakeId(i));
            if (col.Count == 0)
                return;
            if (Math.Abs(dangle) > 1e-9)
            {
                Line axis = Line.CreateBound(new XYZ(MToFt(aboutM.x), MToFt(aboutM.y), 0),
                                             new XYZ(MToFt(aboutM.x), MToFt(aboutM.y), 10));
                ElementTransformUtils.RotateElements(doc, col, axis, dangle);
            }
            if (Math.Abs(dxM) > 1e-9 || Math.Abs(dyM) > 1e-9 || Math.Abs(dzM) > 1e-9)
                ElementTransformUtils.MoveElements(doc, col, new XYZ(MToFt(dxM), MToFt(dyM), MToFt(dzM)));
        }

        /// <summary>Delete the elements with these ids that are still there; how many went.</summary>
        public static int DeleteQuiet(Document doc, IEnumerable<long> ids)
        {
            int done = 0;
            foreach (long i in ids)
            {
                try
                {
                    if (doc.GetElement(RevitUtil.MakeId(i)) != null)
                    {
                        doc.Delete(RevitUtil.MakeId(i));
                        done += 1;
                    }
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return done;
        }

        /// <summary>
        /// Tag a bridge member with the bridge name in Comments, so the model
        /// shows which bridge it belongs to.
        /// </summary>
        public static void SetMarkComments(Element el, object text)
        {
            try
            {
                Parameter p = el.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                if (p != null && !p.IsReadOnly)
                    p.Set(Py.Fmt("{0}", text));
            }
            catch (Exception)
            {
            }
        }
    }
}
