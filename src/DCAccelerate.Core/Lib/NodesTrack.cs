using System;
using System.Collections.Generic;
using System.IO;
using DCAccelerate.Core;

using P3 = (double x, double y, double z);

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Track the branches Inflow Drop Pipe to Collector builds, so moving a
    /// node and hitting UPDATE adapts the pipework. (Port of
    /// lib/pymep_nodes_track.py.)
    ///
    /// Every built branch is recorded in the project's file store
    /// (&lt;exports&gt;/&lt;model&gt;/project_files/node_branches.json): the node's
    /// UniqueId, the created pipes/fittings' UniqueIds, the settings used
    /// (gradient, diameter, invert, pipe/system type names) and the main's
    /// line. Update Nodes walks the records:
    ///
    ///   - node unmoved and branch intact  -> left alone;
    ///   - node MOVED                      -> the old branch (drop, sloped run,
    ///     elbow, tee) is deleted, the main is HEALED (the tee's two open ends
    ///     stretched back into one pipe), and the branch is REBUILT with the
    ///     stored settings against the main as it now lies;
    ///   - node DELETED                    -> the branch is removed and the
    ///     main healed; the record is dropped.
    ///
    /// This half holds the pure record/registry + geometry helpers; the Revit
    /// API access lives in src/DCAccelerate/Lib/NodesTrack.Revit.cs. A record is a
    /// JObj exactly as it sits in the file (keys node_uid, node_label, outlet,
    /// down_uid, sloped_uid, stub_uid, elbow_uid, elbow2_uid, tee_uid, end,
    /// mode, pose, slope, dia_mm, invert_m, pipe_type, sys_type, main_line and
    /// - added by the callers - collector).
    /// </summary>
    public static partial class NodesTrack
    {
        public const string REGISTRY = "node_branches.json";

        /// <summary>closer than this = "didn't move"</summary>
        public static readonly double MOVE_TOL_FT = RevitUtil.Mm2Ft(5.0);
        /// <summary>a pipe this close to the stored main line counts as a piece of the main</summary>
        public static readonly double LINE_TOL_FT = RevitUtil.Mm2Ft(75.0);
        /// <summary>open ends this close to the old tee heal</summary>
        public static readonly double HEAL_TOL_FT = RevitUtil.Mm2Ft(500.0);

        // ---------------------------------------------------------------------------
        // pure: registry + geometry decisions
        // ---------------------------------------------------------------------------

        /// <summary>{"branches": [...]} - missing/corrupt -> fresh empty.</summary>
        public static JObj LoadBranches(string @base)
        {
            try
            {
                var data = Json.Load(Path.Combine(@base, REGISTRY)) as JObj;
                if (data != null && data.Get("branches") is JArr)
                    return data;
            }
            catch (Exception) { }
            return new JObj { { "branches", new JArr() } };
        }

        public static void SaveBranches(string @base, JObj data)
        {
            if (!Directory.Exists(@base))
                Directory.CreateDirectory(@base);
            Json.Dump(data, Path.Combine(@base, REGISTRY), 2, true);
        }

        public static int AddBranch(string @base, JObj record)
        {
            JObj data = LoadBranches(@base);
            // one record per node: a rebuild replaces the node's old record
            var kept = new JArr();
            foreach (object item in (JArr)data["branches"])
            {
                var r = (JObj)item;
                if (!PyEq(r.Get("node_uid"), record.Get("node_uid")))
                    kept.Add(r);
            }
            data["branches"] = kept;
            kept.Add(record);
            SaveBranches(@base, data);
            return kept.Count;
        }

        /// <summary>True when the outlet strayed farther than <paramref name="tolFt"/>.</summary>
        public static bool OutletMoved(P3 storedXyz, P3 currentXyz, double tolFt)
        {
            double dx = currentXyz.x - storedXyz.x;
            double dy = currentXyz.y - storedXyz.y;
            double dz = currentXyz.z - storedXyz.z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz) > tolFt;
        }

        /// <summary>
        /// True when BOTH endpoints of a pipe sit within <paramref name="tolFt"/>
        /// of the stored main line (3D distance to the infinite line) - how the
        /// update finds the main's current pieces after tees split it.
        /// </summary>
        public static bool OnMainLine(P3 p0, P3 p1, P3 lineA, P3 lineB, double tolFt)
        {
            double ax = lineA.x, ay = lineA.y, az = lineA.z;
            double dx = lineB.x - ax;
            double dy = lineB.y - ay;
            double dz = lineB.z - az;
            double dd = dx * dx + dy * dy + dz * dz;
            if (dd < 1e-12)
                return false;

            double Dist(P3 p)
            {
                double wx = p.x - ax, wy = p.y - ay, wz = p.z - az;
                double cx = wy * dz - wz * dy;
                double cy = wz * dx - wx * dz;
                double cz = wx * dy - wy * dx;
                return Math.Sqrt((cx * cx + cy * cy + cz * cz) / dd);
            }

            return Dist(p0) <= tolFt && Dist(p1) <= tolFt;
        }

        /// <summary>What the UPDATE pass did (the summary dict of update_branches).</summary>
        public sealed class UpdateSummary
        {
            public int Unchanged { get; set; }
            public int Rebuilt { get; set; }
            public int Removed { get; set; }
            public int Failed { get; set; }
            /// <summary>True when the registry holds no branch at all: nothing was looked at.</summary>
            public bool None { get; set; }
        }

        // ---------------------------------------------------------------------------
        // a record's stored values, read the way the Python reads them
        // (the registry is JSON: a number is a long, a double or a bool)
        // ---------------------------------------------------------------------------

        /// <summary>
        /// tuple(stored) of a stored [x, y, z] list (a record's "outlet", "end"
        /// or one end of its "main_line"), as a point. Raises when the value is
        /// not a list of at least three numbers.
        /// </summary>
        public static P3 Point(object stored)
        {
            return (Num(Item(stored, 0)), Num(Item(stored, 1)), Num(Item(stored, 2)));
        }

        /// <summary>
        /// line_a, line_b = [tuple(x) for x in rec["main_line"]] - the two ends
        /// of the main line a record was built against. KeyError when the record
        /// has none, an error when it is not two points.
        /// </summary>
        public static (P3 a, P3 b) MainLine(JObj rec)
        {
            (object a, object b) = MainLineEnds(rec);
            return (Point(a), Point(b));
        }

        /// <summary>list(p): a point as it is stored in a record.</summary>
        public static JArr PointList(P3 p)
        {
            return new JArr { p.x, p.y, p.z };
        }

        /// <summary>
        /// list(stored) != list(pose_now): has the stored pose signature of a
        /// record (its "pose" value, not null) stopped matching the node's pose
        /// of today?
        /// </summary>
        public static bool PoseChanged(object stored, JArr poseNow)
        {
            return !PyEq(Listed(stored), poseNow);
        }

        // the two entries of rec["main_line"], still as stored (the Python only looks inside them where it uses them)
        private static (object a, object b) MainLineEnds(JObj rec)
        {
            JArr ends = Listed(rec["main_line"]);
            foreach (object end in ends) Listed(end);
            if (ends.Count == 0)
                throw new ValueError("need more than 0 values to unpack");
            if (ends.Count == 1)
                throw new ValueError("need more than 1 value to unpack");
            if (ends.Count > 2)
                throw new ValueError("too many values to unpack");
            return (ends[0], ends[1]);
        }

        // list(v) / tuple(v): a list as it is, a text as its characters, an object as its keys; nothing else can be walked
        private static JArr Listed(object v)
        {
            var list = v as JArr;
            if (list != null) return list;
            var res = new JArr();
            var text = v as string;
            if (text != null)
            {
                foreach (char c in text) res.Add(c.ToString());
                return res;
            }
            var obj = v as JObj;
            if (obj != null)
            {
                foreach (string key in obj.Keys) res.Add(key);
                return res;
            }
            throw new InvalidCastException(Py.Fmt("{} is not iterable", Py.Repr(v)));
        }

        // seq[i] of a stored list
        private static object Item(object seq, int i)
        {
            JArr list = Listed(seq);
            if (i >= list.Count)
                throw new IndexOutOfRangeException("list index out of range");
            return list[i];
        }

        // a stored value in arithmetic: an int, a float or a bool counts - text, null, a list or an object is a type error
        private static double Num(object v)
        {
            if (v is double) return (double)v;
            if (v is long) return (long)v;
            if (v is int) return (int)v;
            if (v is bool) return (bool)v ? 1.0 : 0.0;
            throw new InvalidCastException(Py.Fmt("{} is not a number", Py.Repr(v)));
        }

        // Python's a == b for two JSON values (1 == 1.0 == True, lists item by item, objects key by key)
        private static bool PyEq(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            bool na = a is double || a is long || a is int || a is bool;
            bool nb = b is double || b is long || b is int || b is bool;
            if (na || nb) return na && nb && Num(a) == Num(b);
            var sa = a as string;
            var sb = b as string;
            if (sa != null || sb != null) return sa != null && sb != null && string.Equals(sa, sb, StringComparison.Ordinal);
            var la = a as JArr;
            var lb = b as JArr;
            if (la != null || lb != null)
            {
                if (la == null || lb == null || la.Count != lb.Count) return false;
                for (int i = 0; i < la.Count; i++)
                    if (!PyEq(la[i], lb[i])) return false;
                return true;
            }
            var da = a as JObj;
            var db = b as JObj;
            if (da != null && db != null)
            {
                if (da.Count != db.Count) return false;
                foreach (KeyValuePair<string, object> kv in da)
                {
                    object other;
                    if (!db.TryGetValue(kv.Key, out other) || !PyEq(kv.Value, other)) return false;
                }
                return true;
            }
            return false;
        }
    }
}
