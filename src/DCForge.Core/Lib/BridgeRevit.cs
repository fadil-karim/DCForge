using System;
using System.Collections;
using System.Collections.Generic;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// Bridge Builder - the Revit side shared by the Bridges buttons (port of
    /// lib/pymep_bridge_revit.py). This is the pure half: the measuring of a
    /// post's shaft and of a member's steel against the posts, the record
    /// bookkeeping (which recorded ids are still the bridge's, the posts'
    /// state, the Bridges dialog rows) and the small helpers. Everything that
    /// needs the model reaches it through delegates or the geometry
    /// interfaces below; the Revit half (src/DCForge/Lib/BridgeRevit.Revit.cs)
    /// supplies them.
    /// </summary>
    public static partial class BridgeRevit
    {
        public const double FT = 0.3048;

        public static double MToFt(double x)
        {
            return x / FT;
        }

        public static double FtToM(double x)
        {
            return x * FT;
        }

        /// <summary>_ids_text: the ids joined with ", ".</summary>
        public static string IdsText(IEnumerable ids)
        {
            var parts = new List<string>();
            foreach (object i in ids) parts.Add(Py.Fmt("{0}", i));
            return string.Join(", ", parts);
        }

        // =================================================================
        // geometry, as the measuring sees it (Revit's Solid / Edge /
        // GeometryInstance on the Revit side, stand-ins in the tests)
        // =================================================================

        /// <summary>A model point in feet.</summary>
        public struct Pt
        {
            public double X, Y, Z;

            public Pt(double x, double y, double z)
            {
                X = x;
                Y = y;
                Z = z;
            }
        }

        /// <summary>A solid: its volume and its edges.</summary>
        public interface IGeoSolid
        {
            double Volume { get; }
            IEnumerable<IGeoEdge> Edges { get; }
        }

        /// <summary>An edge of a solid: its tessellated points.</summary>
        public interface IGeoEdge
        {
            IEnumerable<Pt> Tessellate();
        }

        /// <summary>A family instance's nested geometry.</summary>
        public interface IGeoInstance
        {
            IEnumerable<object> GetInstanceGeometry();
        }

        /// <summary>
        /// _solid_points: every point of the element's solid geometry edges,
        /// in model feet - [] when there is none. geometry is the element's
        /// geometry (el.get_Geometry(opt)): null for none; it may throw.
        /// </summary>
        public static List<Pt> SolidPoints(Func<IEnumerable<object>> geometry)
        {
            var output = new List<Pt>();
            IEnumerable<object> geo;
            try
            {
                geo = geometry();
            }
            catch (Exception)
            {
                geo = null;
            }
            if (geo == null)
                return output;
            try
            {
                Walk(geo, 0, output);
            }
            catch (Exception)
            {
            }
            return output;
        }

        private static void Walk(IEnumerable<object> g, int depth, List<Pt> output)
        {
            foreach (object obj in g)
            {
                var solid = obj as IGeoSolid;
                if (solid != null)
                {
                    try
                    {
                        if (solid.Volume <= 1e-9)
                            continue;
                        foreach (IGeoEdge edge in solid.Edges)
                        {
                            foreach (Pt p in edge.Tessellate())
                                output.Add(p);
                        }
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
                else
                {
                    var inst = obj as IGeoInstance;
                    if (inst != null && depth < 3)
                    {
                        try
                        {
                            Walk(inst.GetInstanceGeometry(), depth + 1, output);
                        }
                        catch (Exception)
                        {
                            continue;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// The post's shaft in plan: [x, y] metres of the edges of its solid
        /// geometry that pass through its middle half (so a base plate, a cap
        /// or a bracket at the ends does not count), or null when that is not
        /// a section with some size both ways (a round post's seams, no
        /// geometry). A JArr of [x, y] JArrs, as the Python list of tuples
        /// writes to JSON.
        /// </summary>
        public static JArr PostSection(Func<IEnumerable<object>> geometry, double zLoFt, double zHiFt)
        {
            List<Pt> pts = SolidPoints(geometry);
            if (pts.Count == 0)
                return null;
            double h = zHiFt - zLoFt;
            double bandLo = zLoFt + 0.25 * h, bandHi = zHiFt - 0.25 * h;
            // a plan position the shaft runs through has geometry both below and
            // above the middle half (a vertical edge's two ends, a round post's
            // bottom and top rims); a plate or bracket at one height does not
            var byXy = new Dictionary<(double, double), (double lo, double hi, double x, double y)>();
            foreach (Pt p in pts)
            {
                // grouping only; the point keeps its own x, y. "+ 0.0" makes -0.0 the
                // same key as 0.0, as it is in a Python dict
                var key = (Py.Round(p.X, 4) + 0.0, Py.Round(p.Y, 4) + 0.0);
                (double lo, double hi, double x, double y) cur;
                if (!byXy.TryGetValue(key, out cur))
                    cur = (p.Z, p.Z, p.X, p.Y);
                byXy[key] = (Min(cur.lo, p.Z), Max(cur.hi, p.Z), cur.x, cur.y);
            }
            var sec = new List<(double x, double y)>();
            foreach (var v in byXy.Values)
            {
                if (v.lo <= bandLo && v.hi >= bandHi)
                    sec.Add((FtToM(v.x), FtToM(v.y)));
            }
            if (sec.Count < 3)
                return null;
            double minX = sec[0].x, maxX = sec[0].x, minY = sec[0].y, maxY = sec[0].y;
            foreach (var p in sec)
            {
                minX = Min(minX, p.x);
                maxX = Max(maxX, p.x);
                minY = Min(minY, p.y);
                maxY = Max(maxY, p.y);
            }
            if (maxX - minX < 0.02 || maxY - minY < 0.02)
                return null;
            var res = new JArr();
            foreach (var p in sec)
                res.Add(new JArr { p.x, p.y });
            return res;
        }

        /// <summary>
        /// How far (metres) the element's steel reaches into any of the four
        /// posts past their inner faces along the span, judged from the extent
        /// of its solid geometry in the bridge's plan frame (so a member as wide
        /// as the post, or one running right through it, counts too): 0 when it
        /// stays clear, null when there is no geometry to measure.
        /// </summary>
        public static double? IntoPosts(Func<IEnumerable<object>> geometry, Bridge.Frame frame, double tolM = 0.005)
        {
            List<Pt> pts = SolidPoints(geometry);
            if (pts.Count == 0)
                return null;
            double ox = frame.Origin.x, oy = frame.Origin.y;
            double ux = frame.U.x, uy = frame.U.y;
            double vx = frame.V.x, vy = frame.V.y;
            double half = frame.PostSize / 2.0;
            double halfT = Bridge.PostHalfT(frame);
            double span = frame.Span;
            double smin = 0.0, smax = 0.0, tmin = 0.0, tmax = 0.0;
            bool first = true;
            foreach (Pt p in pts)
            {
                double x = FtToM(p.X) - ox, y = FtToM(p.Y) - oy;
                double s = x * ux + y * uy;
                double t = x * vx + y * vy;
                if (first)
                {
                    smin = smax = s;
                    tmin = tmax = t;
                    first = false;
                    continue;
                }
                smin = Min(smin, s);
                smax = Max(smax, s);
                tmin = Min(tmin, t);
                tmax = Max(tmax, t);
            }
            double worst = 0.0;
            foreach (double tc in new[] { frame.TL, frame.TR })
            {
                if (tmax <= tc - halfT + tolM || tmin >= tc + halfT - tolM)
                    continue;                                   // beside this post across
                if (smin < half - tolM && smax > -half + tolM)
                    worst = Max(worst, Min(half - smin, 2.0 * half));                 // a start post
                if (smax > span - half + tolM && smin < span + half - tolM)
                    worst = Max(worst, Min(smax - (span - half), 2.0 * half));        // an end post
            }
            return worst > tolM ? worst : 0.0;
        }

        // =================================================================
        // the members
        // =================================================================

        /// <summary>The roles whose ends stop short of a post (apply_end_cuts).</summary>
        public static readonly string[] CUT_ROLES = { "diagonal", "bracing" };

        /// <summary>(BuiltInParameter name, parameter label) of the start and end extensions.</summary>
        public static readonly (string bip, string label)[] EXTENSION_PARAMS =
        {
            ("START_EXTENSION", "Start Extension"), ("END_EXTENSION", "End Extension"),
        };

        /// <summary>
        /// m with its line pulled back by its end cuts (only the ends listed,
        /// when given) - the line Revit gets when it has no extension to set.
        /// </summary>
        public static Bridge.Member CutMember(Bridge.Member m, IEnumerable<int> ends = null)
        {
            var endSet = ends == null ? null : new List<int>(ends);
            var cuts = new List<(int end, double f)>();
            if (m.EndCuts != null)
            {
                foreach (var c0 in m.EndCuts)
                {
                    if (endSet == null || endSet.Contains(c0.end))
                        cuts.Add(c0);
                }
            }
            if (cuts.Count == 0)
                return m;
            Bridge.Member c = m.Copy();
            c.EndCuts = cuts;
            var ab = Bridge.CutPoints(c);
            c.P1 = ab.a;
            c.P2 = ab.b;
            c.EndCuts = null;       // del c["end_cuts"]
            return c;
        }

        /// <summary>The length of the member's line (metres).</summary>
        internal static double LineLength(Bridge.Member m)
        {
            double a = m.P1.Item1 - m.P2.Item1, b = m.P1.Item2 - m.P2.Item2, c = m.P1.Item3 - m.P2.Item3;
            return Math.Sqrt(0.0 + a * a + b * b + c * c);
        }

        /// <summary>dict((int(e), f) for e, f in m.get("end_cuts") or []): a later cut of the same end wins.</summary>
        internal static Dictionary<int, double> CutsByEnd(Bridge.Member m)
        {
            var cuts = new Dictionary<int, double>();
            if (m.EndCuts != null)
            {
                foreach (var c in m.EndCuts)
                    cuts[c.end] = c.f;
            }
            return cuts;
        }

        // =================================================================
        // the record: posts, recorded ids, which are still the bridge's
        // =================================================================

        /// <summary>What ReadPosts returns: the bridge's posts as they are now.</summary>
        public sealed class PostsState
        {
            /// <summary>"start": the start pair's post_info dicts, null unless every post was read.</summary>
            public List<JObj> Start;
            /// <summary>"end": the end pair's post_info dicts, null unless every post was read.</summary>
            public List<JObj> End;
            /// <summary>"missing": recorded post ids no longer in the model.</summary>
            public List<long> Missing = new List<long>();
            /// <summary>"error": why a post that is there cannot be read, else "".</summary>
            public string Error = "";
        }

        /// <summary>
        /// The bridge's posts as they are now. getElement is doc.GetElement of
        /// an id (null when gone; it may throw), postInfo is post_info.
        /// </summary>
        public static PostsState ReadPosts(JObj rec, Func<long, object> getElement, Func<object, JObj> postInfo)
        {
            JObj src = SourceOf(rec);
            var res = new PostsState();
            var pairs = new List<List<JObj>>();
            foreach (string key in new[] { "start_ids", "end_ids" })
            {
                var pair = new List<JObj>();
                foreach (object i in ItemsOf(OrEmpty(src.Get(key))))
                {
                    object el;
                    try
                    {
                        el = getElement(IntOf(i));
                    }
                    catch (Exception)
                    {
                        el = null;
                    }
                    if (el == null)
                    {
                        res.Missing.Add(IntOf(i));      // as the Python: an id int() refuses raises here
                        continue;
                    }
                    try
                    {
                        pair.Add(postInfo(el));
                    }
                    catch (Exception ex)
                    {
                        if (res.Error.Length == 0)
                            res.Error = Py.Fmt("post {0}: {1}", i, ex.Message);
                    }
                }
                pairs.Add(pair);
            }
            if (res.Missing.Count == 0 && res.Error.Length == 0 && pairs.Count == 2)
            {
                res.Start = pairs[0];
                res.End = pairs[1];
            }
            return res;
        }

        /// <summary>
        /// "" when all four posts can be read, else one line saying which are
        /// gone (or why one cannot be read).
        /// </summary>
        public static string PostsProblem(PostsState p)
        {
            if (p.Missing.Count > 0)
            {
                bool many = p.Missing.Count > 1;
                return Py.Fmt("post{0} {1} {2} no longer in the model",
                              many ? "s" : "", IdsText(p.Missing), many ? "are" : "is");
            }
            if (p.Error.Length > 0)
                return p.Error;
            if (p.Start == null)
                return "the bridge does not say which four posts it is on";
            return "";
        }

        /// <summary>The four post ids of a record, start pair first; ids int() refuses are skipped.</summary>
        public static List<long> PostIdsOf(JObj rec)
        {
            JObj src = SourceOf(rec);
            var items = ItemsOf(OrEmpty(src.Get("start_ids", new JArr())));
            items.AddRange(ItemsOf(OrEmpty(src.Get("end_ids", new JArr()))));
            var output = new List<long>();
            foreach (object i in items)
            {
                try
                {
                    output.Add(IntOf(i));
                }
                catch (InvalidCastException)
                {
                }
                catch (ValueError)
                {
                }
            }
            return output;
        }

        /// <summary>_recorded_ids: the member ids and the deck's, those int() takes.</summary>
        public static List<long> RecordedIds(JObj rec)
        {
            object mv = rec.Get("members");
            var values = new List<object>();
            if (Py.Truthy(mv))
                values.AddRange(AsDict(mv, "values").Values);
            values.Add(rec.Get("floor"));
            var ids = new List<long>();
            foreach (object v in values)
            {
                try
                {
                    ids.Add(IntOf(v));
                }
                catch (InvalidCastException)
                {
                    continue;
                }
                catch (ValueError)
                {
                    continue;
                }
            }
            return ids;
        }

        /// <summary>
        /// {recorded id: "ours" | "gone" | "other"} for a bridge's members and
        /// deck. "ours": still in the model and marked with the bridge's name in
        /// Comments - its name now, the record's name, the names it was renamed
        /// from, or (for a bridge renamed before those were kept) the one mark
        /// most of its elements carry, unless that is another tracked bridge's
        /// name (others). "other": in the model but not this bridge's - a post,
        /// or unmarked / marked otherwise - so never moved, re-marked or
        /// deleted. "gone": no longer in the model. getElement is
        /// doc.GetElement of an id (null when gone), markOf is mark_of.
        /// </summary>
        public static Dictionary<long, string> Classify(JObj rec, object name, IEnumerable others,
                                                        Func<long, object> getElement, Func<object, string> markOf)
        {
            var posts = new HashSet<long>(PostIdsOf(rec));
            var marks = new HashSet<string>();
            marks.Add(Py.Fmt("{0}", name));
            object recName = rec.Get("name");
            marks.Add(Py.Fmt("{0}", Py.Truthy(recName) ? recName : name));
            foreach (object a in ItemsOf(OrEmpty(rec.Get("aliases"))))
                marks.Add(Py.Fmt("{0}", a));
            var otherNames = new HashSet<string>();
            if (others != null)
            {
                foreach (object o in others)
                    otherNames.Add(Py.Fmt("{0}", o));
            }
            otherNames.ExceptWith(marks);
            var found = new Dictionary<long, string>();
            var output = new Dictionary<long, string>();
            foreach (long i in RecordedIds(rec))
            {
                object el = getElement(i);
                if (el == null)
                    output[i] = "gone";
                else if (posts.Contains(i))
                    output[i] = "other";
                else
                    found[i] = markOf(el);
            }
            var counts = new Dictionary<string, int>();
            foreach (string m in found.Values)
            {
                if (!string.IsNullOrEmpty(m) && !marks.Contains(m) && !otherNames.Contains(m))
                {
                    int n;
                    counts.TryGetValue(m, out n);
                    counts[m] = n + 1;
                }
            }
            if (counts.Count > 0)
            {
                var top = Py.MaxBy(counts, kv => kv.Value);
                if (top.Value * 2 > found.Count)
                    marks.Add(top.Key);
            }
            foreach (var kv in found)
                output[kv.Key] = marks.Contains(kv.Value) ? "ours" : "other";
            return output;
        }

        /// <summary>
        /// (ours, gone, other): the recorded element ids that are this
        /// bridge's, how many are no longer in the model, and those that are
        /// there but are not this bridge's (see Classify) - never to be
        /// touched.
        /// </summary>
        public static (List<long> ours, int gone, List<long> other) BridgeElements(
            JObj rec, object name, IEnumerable others, Func<long, object> getElement, Func<object, string> markOf)
        {
            Dictionary<long, string> cls = Classify(rec, name, others, getElement, markOf);
            var ours = new List<long>();
            var other = new List<long>();
            int gone = 0;
            foreach (var kv in cls)
            {
                if (kv.Value == "ours") ours.Add(kv.Key);
                if (kv.Value == "other") other.Add(kv.Key);
            }
            foreach (var kv in cls)
            {
                if (kv.Value == "gone") gone++;
            }
            return (ours, gone, other);
        }

        /// <summary>One row of the Bridges dialog (bridge_rows).</summary>
        public sealed class BridgeRow
        {
            /// <summary>"name"</summary>
            public string Name;
            /// <summary>"posts": the post ids as text.</summary>
            public string Posts;
            /// <summary>"members": how many members the record lists.</summary>
            public int Members;
            /// <summary>"updated": the record's "updated" value as stored ("" when it has none).</summary>
            public object Updated;
            /// <summary>"status"</summary>
            public string Status;
            /// <summary>"missing": post ids no longer in the model.</summary>
            public List<long> Missing;
            /// <summary>"checked": ticked in the dialog (no post missing).</summary>
            public bool Checked;
        }

        /// <summary>
        /// One row per tracked bridge for the Bridges dialog: name, post ids,
        /// member count, last build and a status against the posts as they are
        /// now - unchanged, posts moved (a rigid move), posts moved / levels
        /// changed, layout updated in pyMEP, or which posts are gone and how
        /// much of the bridge is left (the real reason when a post cannot be
        /// read).
        /// </summary>
        public static List<BridgeRow> BridgeRows(JObj registry, Func<long, object> getElement,
                                                 Func<object, JObj> postInfo, Func<object, string> markOf)
        {
            var rows = new List<BridgeRow>();
            object bv = registry.Get("bridges");
            var names = new List<string>();
            if (registry.ContainsKey("bridges"))
            {
                foreach (object n in ItemsOf(bv))
                    names.Add((string)n);
            }
            foreach (string name in Py.Sorted(names))
            {
                JObj bridges = AsDict(bv);
                JObj rec = AsDict(bridges[name]);
                List<long> ids = PostIdsOf(rec);
                var missing = new List<long>();
                string status;
                try
                {
                    PostsState p = ReadPosts(rec, getElement, postInfo);
                    missing = p.Missing;
                    if (missing.Count > 0 || p.Error.Length > 0 || p.Start == null)
                    {
                        var others = new List<object>();
                        foreach (string n in bridges.Keys)
                        {
                            if (n != name) others.Add(n);
                        }
                        var el = BridgeElements(rec, name, others, getElement, markOf);
                        string left = Py.Fmt("{0} of {1} elements still this bridge's", el.ours.Count,
                                             el.ours.Count + el.gone + el.other.Count);
                        if (el.gone != 0)
                            left += Py.Fmt(", {0} gone", el.gone);
                        if (el.other.Count > 0)
                            left += Py.Fmt(", {0} recorded ids now other elements", el.other.Count);
                        if (missing.Count > 0)
                            status = Py.Fmt("post{0} {1} gone; {2}", missing.Count > 1 ? "s" : "", IdsText(missing), left);
                        else
                            status = Py.Fmt("{0}; {1}", p.Error.Length > 0 ? p.Error : "posts not recorded", left);
                    }
                    else
                    {
                        Bridge.Frame newFrame = Bridge.FrameFromPosts(p.Start, p.End);
                        Bridge.Frame oldFrame = Bridge.FrameFromRecord(rec);
                        if (!Bridge.FrameChanged(oldFrame, newFrame))
                            status = Bridge.LayoutOutdated(rec) ? "layout updated in pyMEP" : "unchanged";
                        else if (Bridge.RigidMotion(oldFrame, newFrame) != null)
                            status = "posts moved";
                        else
                            status = "posts moved / levels changed";
                    }
                }
                catch (Exception ex)
                {
                    status = Py.Fmt("cannot read: {0}", ex.Message);
                }
                rows.Add(new BridgeRow
                {
                    Name = name,
                    Posts = IdsText(ids),
                    Members = Len(rec.Get("members", new JObj())),
                    Updated = rec.Get("updated", ""),
                    Status = status,
                    Missing = missing,
                    Checked = missing.Count == 0,
                });
            }
            return rows;
        }

        // =================================================================
        // picking the four posts
        // =================================================================

        public static readonly string[] POST_CATEGORIES = { "Structural Framing", "Structural Columns", "Columns" };

        /// <summary>
        /// Four elements as (start pair, end pair): the two nearest each other
        /// first. ValueError (from postInfo) when one does not stand up.
        /// </summary>
        public static (List<T> a, List<T> b) PairPosts<T>(IList<T> els, Func<T, JObj> postInfo)
        {
            var infos = new List<JObj>();
            foreach (T e in els) infos.Add(postInfo(e));
            (double d, int i, int j)? best = null;
            for (int i = 0; i < 4; i++)
            {
                for (int j = i + 1; j < 4; j++)
                {
                    double dx = Num(infos[i]["x"]) - Num(infos[j]["x"]);
                    double dy = Num(infos[i]["y"]) - Num(infos[j]["y"]);
                    double d = dx * dx + dy * dy;
                    if (best == null || d < best.Value.d)
                        best = (d, i, j);
                }
            }
            var a = new List<T> { els[best.Value.i], els[best.Value.j] };
            var b = new List<T>();
            for (int k = 0; k < 4; k++)
            {
                if (k != best.Value.i && k != best.Value.j)
                    b.Add(els[k]);
            }
            return (a, b);
        }

        /// <summary>
        /// (start, end) post pairs turned to run the way the recorded bridge
        /// runs: when the new end pair is behind the new start pair along the
        /// bridge's recorded direction they swap, so the design's start and end
        /// (typed levels, chord pieces, member keys) stay at the same ends.
        /// </summary>
        public static (IList<T> start, IList<T> end) OrientLike<T>(JObj rec, IList<T> start, IList<T> end,
                                                                     Func<T, JObj> postInfo)
        {
            if (rec == null || rec.Count == 0 || !Py.Truthy(rec.Get("frame")))
                return (start, end);
            try
            {
                Bridge.Frame old = Bridge.FrameFromRecord(rec);
                var a = new List<JObj>();
                foreach (T e in start) a.Add(postInfo(e));
                var b = new List<JObj>();
                foreach (T e in end) b.Add(postInfo(e));
                double ax = (Num(a[0]["x"]) + Num(a[1]["x"])) / 2.0, ay = (Num(a[0]["y"]) + Num(a[1]["y"])) / 2.0;
                double bx = (Num(b[0]["x"]) + Num(b[1]["x"])) / 2.0, by = (Num(b[0]["y"]) + Num(b[1]["y"])) / 2.0;
                if ((bx - ax) * old.U.x + (by - ay) * old.U.y < 0)
                    return (end, start);
            }
            catch (Exception)
            {
            }
            return (start, end);
        }

        // =================================================================
        // what the builder page can choose from
        // =================================================================

        /// <summary>out.sort(key=lambda t: t["name"].lower())</summary>
        public static void SortByName(List<JObj> items)
        {
            Py.Sort(items, t => Py.Str(t["name"]).ToLowerInvariant());
        }

        /// <summary>
        /// first_of without the model: the id to look up - wantedId when it is
        /// one of the items' ids, else the first item's, else null.
        /// </summary>
        public static string FirstId(IList<JObj> items, string wantedId)
        {
            var ids = new List<string>();
            foreach (JObj it in items) ids.Add((string)it["id"]);
            if (wantedId != null && ids.Contains(wantedId))
                return wantedId;
            return ids.Count > 0 ? ids[0] : null;
        }

        // =================================================================
        // Python semantics the port leans on
        // =================================================================

        /// <summary>Python's name of a value's type, for the error texts.</summary>
        private static string TypeNameOf(object v)
        {
            if (v == null) return "NoneType";
            if (v is string) return "str";
            if (v is bool) return "bool";
            if (v is double || v is float) return "float";
            if (v is long || v is int) return "int";
            if (v is IEnumerable<KeyValuePair<string, object>>) return "dict";
            if (v is IEnumerable) return "list";
            return v.GetType().Name;
        }

        /// <summary>
        /// int(x): whole numbers and bools as they are, floats truncated, text
        /// parsed (ValueError when it is not a whole number), TypeError
        /// (InvalidCastException) for anything else.
        /// </summary>
        internal static long IntOf(object v)
        {
            if (v is long) return (long)v;
            if (v is int) return (int)v;
            if (v is bool) return (bool)v ? 1L : 0L;
            if (v is double || v is float)
            {
                double x = Convert.ToDouble(v);
                if (double.IsNaN(x)) throw new ValueError("cannot convert float NaN to integer");
                if (double.IsInfinity(x)) throw new OverflowException("cannot convert float infinity to integer");
                double t = Math.Truncate(x);
                if (t >= 9223372036854775808.0 || t < -9223372036854775808.0)
                    throw new OverflowException("the whole number is beyond the 64-bit range");
                return (long)t;
            }
            var s = v as string;
            if (s != null)
            {
                long l;
                if (Py.TryInt(s, out l)) return l;
                throw new ValueError("invalid literal for int() with base 10: " + Py.Repr(s));
            }
            throw new InvalidCastException("int() argument must be a string or a number, not '" + TypeNameOf(v) + "'");
        }

        /// <summary>A stored number used in arithmetic.</summary>
        private static double Num(object v)
        {
            double d;
            if (v != null && !(v is string) && Py.TryFloat(v, out d)) return d;
            throw new InvalidCastException("unsupported operand type(s): '" + TypeNameOf(v) + "' is not a number");
        }

        /// <summary>x or []: a falsy value walks as an empty list.</summary>
        private static object OrEmpty(object v)
        {
            return Py.Truthy(v) ? v : new JArr();
        }

        /// <summary>rec.get("source", {}) or {} - AttributeError (InvalidCastException) when it is not a dict.</summary>
        private static JObj SourceOf(JObj rec)
        {
            object sv = rec.Get("source");
            return Py.Truthy(sv) ? AsDict(sv) : new JObj();
        }

        /// <summary>A stored value used as a dict: Python's AttributeError (InvalidCastException) when it is not one.</summary>
        private static JObj AsDict(object value, string attribute = "get")
        {
            var o = value as JObj;
            if (o == null)
                throw new InvalidCastException("'" + TypeNameOf(value) + "' object has no attribute '" + attribute + "'");
            return o;
        }

        /// <summary>
        /// list(x) / "for i in x": the items of a list, the letters of a text,
        /// the keys of a dict; TypeError (InvalidCastException) for anything
        /// that cannot be walked through.
        /// </summary>
        private static List<object> ItemsOf(object value)
        {
            var items = new List<object>();
            var text = value as string;
            if (text != null)
            {
                foreach (char c in text) items.Add(c.ToString());
                return items;
            }
            var map = value as IEnumerable<KeyValuePair<string, object>>;
            if (map != null)
            {
                foreach (var kv in map) items.Add(kv.Key);
                return items;
            }
            var seq = value as IEnumerable;
            if (seq == null) throw new InvalidCastException("'" + TypeNameOf(value) + "' object is not iterable");
            foreach (object x in seq) items.Add(x);
            return items;
        }

        /// <summary>len(x): TypeError (InvalidCastException) for a value that has none.</summary>
        private static int Len(object value)
        {
            var text = value as string;
            if (text != null) return text.Length;
            var coll = value as ICollection;
            if (coll != null) return coll.Count;
            var map = value as ICollection<KeyValuePair<string, object>>;
            if (map != null) return map.Count;
            throw new InvalidCastException("object of type '" + TypeNameOf(value) + "' has no len()");
        }

        /// <summary>max(a, b): the FIRST of the largest, like Python.</summary>
        private static double Max(double a, double b)
        {
            return b > a ? b : a;
        }

        /// <summary>min(a, b): the FIRST of the smallest, like Python.</summary>
        private static double Min(double a, double b)
        {
            return b < a ? b : a;
        }
    }
}
