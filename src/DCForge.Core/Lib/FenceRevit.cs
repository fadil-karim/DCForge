using System;
using System.Collections.Generic;
using System.Linq;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// Fence - the Revit-bound half shared by the Fence and Update Fence
    /// buttons (port of lib/pymep_fence_revit.py). This file holds the parts
    /// that touch no Revit type: constants, the per-station family chooser,
    /// the dimension field sets and small helpers. The Revit calls live in
    /// src/DCForge/Lib/FenceRevit*.Revit.cs; the network planning in
    /// FenceRevit.Network.cs.
    /// </summary>
    public static partial class FenceRevit
    {
        public const double MIN_HIT_PROXIMITY = 1e-9;

        // everything a fence may drape onto; AUTO terrain only considers the
        // actual topo categories - floors and roofs everywhere would
        // false-positive, they stay pick/named-only
        public static readonly string[] TERRAIN_CAT_NAMES = { "OST_Toposolid", "OST_Topography", "OST_Floors", "OST_Roofs" };
        public static readonly string[] AUTO_TERRAIN_CAT_NAMES = { "OST_Toposolid", "OST_Topography" };

        // AUTO matches a topo whose plan footprint comes this close to the
        // lines' footprint
        public const double AUTO_TERRAIN_MARGIN_MM = 500.0;

        // fence NETWORK: endpoints this close share a corner node
        public const double NODE_TOL_MM = 50.0;

        // -----------------------------------------------------------------
        // small Python helpers
        // -----------------------------------------------------------------

        private static object Get(IDictionary<string, object> d, string key, object dflt = null)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : dflt;
        }

        /// <summary>str(v or "").</summary>
        private static string S(object v)
        {
            return Py.Truthy(v) ? Py.Str(v) : "";
        }

        /// <summary>int(v or 99) - the priority idiom.</summary>
        internal static long Priority(IDictionary<string, object> cfg)
        {
            object v = Get(cfg, "priority");
            if (!Py.Truthy(v)) return 99;
            switch (v)
            {
                case long l: return l;
                case int i: return i;
                case double d: return (long)Math.Truncate(d);
                case float f: return (long)Math.Truncate(f);
                case bool b: return b ? 1 : 0;
                case string s: return Py.Int(s);
            }
            return Convert.ToInt64(v, Py.Inv);
        }

        /// <summary>IronPython's math.radians: x * (pi / 180) - not quite Py.Radians' x * pi / 180.</summary>
        internal static double Radians(double degrees)
        {
            return degrees * (Math.PI / 180.0);
        }

        // -----------------------------------------------------------------
        // per-station family choice and the dimension field sets
        // -----------------------------------------------------------------

        /// <summary>
        /// The per-station family chooser for PlaceInstances: endpoint
        /// stations (0 / length) swap in the END post and/or the END
        /// foundation - each behind its OWN 'keep the same' tick, so the ends
        /// can mix a different foundation under the same post and vice versa.
        /// Either slot may be null ('none' in the config).
        /// </summary>
        public static Func<double, (T Primary, T Secondary)> StationPick<T>(
            IEnumerable<double> dists, double length, T primary, T secondary,
            T endPrimary = default(T), T endSecondary = default(T),
            bool samePosts = true, bool sameFnds = true, double tol = 1e-6)
        {
            if (samePosts && sameFnds) return d => (primary, secondary);
            var ends = new List<double>();
            foreach (double d in dists)
            {
                if ((d <= tol || d >= length - tol) && !ends.Contains(d)) ends.Add(d);
            }
            return d =>
            {
                // d in ends (a Python set of floats: == equality)
                if (ends.Any(x => x == d))
                    return (samePosts ? primary : endPrimary, sameFnds ? secondary : endSecondary);
                return (primary, secondary);
            };
        }

        /// <summary>
        /// The post dimension fields for a station: the end_* set when the
        /// station is an END and the posts' own 'keep the same' tick is OFF.
        /// Keys: col_size, fnd_depth, height.
        /// </summary>
        public static Dictionary<string, string> PostDimsOf(IDictionary<string, object> cfg, bool useEnds)
        {
            object legacy = Get(cfg, "same_ends", true);
            bool ends = useEnds && !Py.Truthy(Get(cfg, "same_end_posts", legacy));
            string pre = ends ? "end_post_" : "post_";
            return new Dictionary<string, string>
            {
                { "col_size", S(Get(cfg, pre + "col_size")) },
                { "fnd_depth", S(Get(cfg, pre + "fnd_depth")) },
                { "height", S(Get(cfg, pre + "height")) },
            };
        }

        /// <summary>The foundation dimension fields for a station. Keys: embedment, diameter, depth.</summary>
        public static Dictionary<string, string> FndDimsOf(IDictionary<string, object> cfg, bool useEnds)
        {
            object legacy = Get(cfg, "same_ends", true);
            bool ends = useEnds && !Py.Truthy(Get(cfg, "same_end_foundations", legacy));
            string pre = ends ? "end_fnd_" : "fnd_";
            return new Dictionary<string, string>
            {
                { "embedment", S(Get(cfg, pre + "embedment")) },
                { "diameter", S(Get(cfg, pre + "diameter")) },
                { "depth", S(Get(cfg, pre + "depth")) },
            };
        }

        private static string DimGet(IDictionary<string, string> dims, string key)
        {
            string v;
            return dims != null && dims.TryGetValue(key, out v) ? v : null;
        }

        /// <summary>
        /// The 'Parameter = equation' pairs apply_post_dims writes (Column Size
        /// excluded - it is a family TYPE parameter): Foundation Depth,
        /// Height, skipping empty fields.
        /// </summary>
        public static List<(string Name, string Expr)> PostAssignments(IDictionary<string, string> dims)
        {
            var outList = new List<(string Name, string Expr)>();
            foreach (var nv in new[] { ("Foundation Depth", DimGet(dims, "fnd_depth")), ("Height", DimGet(dims, "height")) })
            {
                if (Py.Strip(nv.Item2 ?? "").Length > 0) outList.Add((nv.Item1, nv.Item2));
            }
            return outList;
        }

        /// <summary>The pairs apply_fnd_dims writes: Embedment, Diameter, Depth, skipping empty fields.</summary>
        public static List<(string Name, string Expr)> FndAssignments(IDictionary<string, string> dims)
        {
            var outList = new List<(string Name, string Expr)>();
            foreach (var nv in new[]
                     {
                         ("Embedment", DimGet(dims, "embedment")), ("Diameter", DimGet(dims, "diameter")),
                         ("Depth", DimGet(dims, "depth"))
                     })
            {
                if (Py.Strip(nv.Item2 ?? "").Length > 0) outList.Add((nv.Item1, nv.Item2));
            }
            return outList;
        }

        /// <summary>The Column Size label apply_post_dims sets ("" = leave alone).</summary>
        public static string ColSizeLabel(IDictionary<string, string> dims)
        {
            return Py.Strip(DimGet(dims, "col_size") ?? "");
        }

        /// <summary>Collect a problem once, at most five of them.</summary>
        public static void NoteProblem(List<string> problems, string msg)
        {
            if (problems != null && !problems.Contains(msg) && problems.Count < 5) problems.Add(msg);
        }

        /// <summary>
        /// The (post, foundation) family labels a network post uses: the END
        /// families at corners and double posts, the config's own otherwise.
        /// </summary>
        public static (string Post, string Foundation) PutFamilies(IDictionary<string, object> cfg, bool useEnds)
        {
            if (useEnds) return Fence.EndFamilies(cfg);
            return (S(Get(cfg, "post")), S(Get(cfg, "foundation")));
        }

        /// <summary>
        /// The terrain-name matching of terrains_by_name: {lowered name: name}
        /// from the stored config names (blank ones dropped; a later duplicate
        /// replaces the text but keeps the first position).
        /// </summary>
        public static Dictionary<string, string> WantedNames(IEnumerable<object> names)
        {
            var want = new Dictionary<string, string>();
            foreach (object n in names ?? Enumerable.Empty<object>())
            {
                string s = Py.Str(n);
                if (Py.Strip(s).Length == 0) continue;
                want[Py.Strip(s).ToLowerInvariant()] = s;
            }
            return want;
        }

        /// <summary>The max() + 10 ft of ray_start_z over the elements' box tops; 30000 ft when there are none.</summary>
        public static double RayStartZFromTops(IList<double> tops)
        {
            return tops.Count > 0 ? tops.Max() + 10.0 : 30000.0;
        }
    }
}
