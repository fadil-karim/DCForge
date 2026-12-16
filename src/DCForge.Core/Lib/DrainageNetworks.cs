using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using DCForge.Core;

using P3 = (double x, double y, double z);
using LineKeyT = ((double x, double y, double z) a, (double x, double y, double z) b);

namespace DCForge.Lib
{
    /// <summary>
    /// Drainage Networks - a 3D dashboard over the model's node families and
    /// the branch pipework Inflow Drop Pipe to Collector built from them, with
    /// EDITS flowing back into Revit. (Port of lib/pymep_drainage_networks.py.)
    ///
    /// The scan takes every placed family instance whose FAMILY name contains
    /// a filter word (default "node") and groups the instances by their TYPE
    /// name - 'STORMWATER - IN - N1' reads as system STORMWATER, flow IN,
    /// network N1. Each group joins up with the branch tracker's registry
    /// (node_branches.json): the branches Inflow Drop Pipe to Collector built
    /// for those nodes, and the main runs they tee into, come out as live
    /// geometry. The whole picture is written as one JSON and preloaded into
    /// the drainage 3D viewer - so RUNNING NODES TO MAIN POPULATES THE
    /// DASHBOARD (it is rebuilt from the model + registry on every launch).
    ///
    /// Edits made in the dashboard (branch/main sizes, gradients, worksets, a
    /// main end's invert) download as pymep_network_edits.json; Apply
    /// Dashboard Edits picks the newest one out of Downloads and adapts the
    /// model with the same delete-heal-rebuild machinery Update Nodes uses.
    ///
    /// This half holds the pure helpers (unit-tested by
    /// DrainageNetworksTests); the Revit API access lives in
    /// src/DCForge/Lib/DrainageNetworks.Revit.cs.
    /// </summary>
    public static partial class DrainageNetworks
    {
        public const string NETWORKS_JSON = "drainage_networks.json";
        public const string EDITS_PREFIX = "pymep_network_edits";
        public const string EDITS_KIND = "pymep-drainage-edits";
        public const string DATA_KIND = "pymep-drainage";
        public const string FILTER_DEFAULT = "node";

        public const double FT_TO_M = 304.8 / 1000.0;

        /// <summary>What apply_edits did (its summary dict).</summary>
        public sealed class ApplySummary
        {
            public int Networks { get; set; }
            public int Mains { get; set; }
            public int Branches { get; set; }
            public int Worksets { get; set; }
            public int Failed { get; set; }
            public List<string> Notes { get; set; } = new List<string>();
        }

        // ---------------------------------------------------------------------------
        // pure (unit-tested without Revit)
        // ---------------------------------------------------------------------------

        /// <summary>
        /// The Networks buttons' shared settings with defaults applied:
        /// (filter_word, edits_folder_or_empty, confirm_before_apply). Pure -
        /// Network Settings writes the keys, Networks / Apply Edits read them
        /// through this.
        /// </summary>
        public static (string filt, string folder, bool confirm) NetworksSettings(IDictionary<string, object> settings)
        {
            object fv = Py.Get(settings, "networks_filter");
            string filt = Py.Strip(Py.Truthy(fv) ? Py.Str(fv) : "");
            if (filt.Length == 0)
                filt = FILTER_DEFAULT;
            object dv = Py.Get(settings, "networks_edits_folder");
            string folder = Py.Strip(Py.Truthy(dv) ? Py.Str(dv) : "");
            // settings.get("networks_confirm_apply", True): a stored null is None (false)
            object confirm;
            if (!settings.TryGetValue("networks_confirm_apply", out confirm))
                confirm = true;
            return (filt, folder, Py.Truthy(confirm));
        }

        /// <summary>
        /// 'STORMWATER - IN - N1' -> {name, system, flow, label}: the parts of
        /// the type name split on '-'. Fewer parts degrade gracefully - the
        /// full type name is always the network's identity.
        /// </summary>
        public static JObj ParseNetwork(string typeName)
        {
            var parts = new List<string>();
            foreach (string p in Py.Split(typeName ?? "", "-"))
            {
                string s = Py.Strip(p);
                if (s.Length > 0)
                    parts.Add(s);
            }
            string name = Py.Strip(typeName ?? "");
            return new JObj
            {
                { "name", name.Length > 0 ? name : "(unnamed)" },
                { "system", parts.Count > 0 ? parts[0] : "(unnamed)" },
                { "flow", parts.Count > 1 ? parts[1] : "" },
                { "label", parts.Count > 2 ? parts[2] : "" },
            };
        }

        /// <summary>
        /// A stable key for a stored main line: endpoints rounded to 3 dp
        /// (feet), lower-sorted so direction doesn't matter. <paramref name="line"/>
        /// is the stored [[x, y, z], [x, y, z]] (only the first three
        /// coordinates of each end count - see the report).
        /// </summary>
        public static LineKeyT LineKey(object line)
        {
            return LineKey(KeyPoint(Item(line, 0)), KeyPoint(Item(line, 1)));
        }

        /// <summary>line_key((a, b)) of two points.</summary>
        public static LineKeyT LineKey(P3 a, P3 b)
        {
            P3 ra = (Py.Round(a.x, 3), Py.Round(a.y, 3), Py.Round(a.z, 3));
            P3 rb = (Py.Round(b.x, 3), Py.Round(b.y, 3), Py.Round(b.z, 3));
            return CmpPoint(rb, ra) < 0 ? (rb, ra) : (ra, rb);
        }

        private static int CmpPoint(P3 p, P3 q)
        {
            int c = Py.Cmp(p.x, q.x);
            if (c != 0) return c;
            c = Py.Cmp(p.y, q.y);
            if (c != 0) return c;
            return Py.Cmp(p.z, q.z);
        }

        // tuple(round(float(v), 3) for v in end)
        private static P3 KeyPoint(object end)
        {
            return (Py.Round(Py.Float(Item(end, 0)), 3), Py.Round(Py.Float(Item(end, 1)), 3),
                    Py.Round(Py.Float(Item(end, 2)), 3));
        }

        // seq[i] of a stored list (a JSON array, or any list)
        private static object Item(object seq, int i)
        {
            var list = seq as IList;
            if (list == null)
                throw new InvalidCastException(Py.Fmt("{} is not a list", Py.Repr(seq)));
            if (i >= list.Count)
                throw new IndexOutOfRangeException("index out of range");
            return list[i];
        }

        /// <summary>
        /// '&lt;type name&gt; - C&lt;n&gt;' with the first FREE n given the
        /// collector names already in play - how each collector run gets its
        /// own stable identity now that node type names carry no network number
        /// ('STORMWATER - IN' is the whole convention). Pure.
        /// </summary>
        public static string NextCollectorName(IEnumerable<string> existing, string typeName)
        {
            int n = 0;
            string pref = Py.Strip(Py.Truthy(typeName) ? typeName : "NETWORK") + " - C";
            foreach (string name in existing)
            {
                if (!string.IsNullOrEmpty(name) && Py.StartsWith(name, pref))
                {
                    try
                    {
                        n = Math.Max(n, Py.Int(Py.Strip(name.Substring(pref.Length))));
                    }
                    catch (Exception) { continue; }
                }
            }
            return Py.Fmt("{}{}", pref, n + 1);
        }

        /// <summary>
        /// The farthest-apart pair among a run's piece endpoints - the overall
        /// (a, b) of a main that tees have split. Plan distance decides;
        /// returns (a, b) as given ((null, null) for no ends).
        /// </summary>
        public static (P3? a, P3? b) RunExtremes(IList<P3> ends)
        {
            if (ends == null || ends.Count == 0)
                return (null, null);
            if (ends.Count == 1)
                return (ends[0], ends[0]);
            (P3 a, P3 b) best = (ends[0], ends[1]);
            double bestd = -1.0;
            for (int i = 0; i < ends.Count; i++)
            {
                for (int j = i + 1; j < ends.Count; j++)
                {
                    double dx = ends[i].x - ends[j].x;
                    double dy = ends[i].y - ends[j].y;
                    double d = dx * dx + dy * dy;
                    if (d > bestd)
                    {
                        bestd = d;
                        best = (ends[i], ends[j]);
                    }
                }
            }
            return (best.a, best.b);
        }

        /// <summary>
        /// The main run's new endpoints (feet), from the dashboard's edit:
        ///
        /// - <paramref name="invertM"/> + <paramref name="invertEnd"/>
        ///   ("upper"/"lower"): that end's CENTRELINE becomes invert + dia/2
        ///   and the other end derives from <paramref name="slopeN"/> when
        ///   given, else the run's current fall is preserved;
        /// - <paramref name="slopeN"/> alone: re-graded at 1:n keeping the
        ///   <paramref name="keep"/> end ("upper"/"lower") where it is;
        /// - neither: unchanged.
        ///
        /// Ends level -> b counts as the lower end (same convention as
        /// RegradeMainEnds). Pure.
        /// </summary>
        public static (P3 a, P3 b) NewMainEnds(P3 a, P3 b, double diaFt, double? slopeN = null, string keep = "lower",
                                               string invertEnd = null, double? invertM = null)
        {
            double dx = b.x - a.x, dy = b.y - a.y;
            double run = Math.Sqrt(dx * dx + dy * dy);
            bool aLow = a.z < b.z;
            // "if slope_n and slope_n > 0"
            bool haveSlope = slopeN.HasValue && slopeN.Value != 0.0 && slopeN.Value > 0;

            if (invertM.HasValue && (invertEnd == "upper" || invertEnd == "lower"))
            {
                double fall = haveSlope ? run / slopeN.Value : Math.Abs(b.z - a.z);
                double zSet = invertM.Value / FT_TO_M + diaFt / 2.0;
                double lo, hi;
                if (invertEnd == "lower")
                {
                    lo = zSet;
                    hi = zSet + fall;
                }
                else
                {
                    hi = zSet;
                    lo = zSet - fall;
                }
                if (aLow)
                    return ((a.x, a.y, lo), (b.x, b.y, hi));
                return ((a.x, a.y, hi), (b.x, b.y, lo));
            }

            if (haveSlope)
                return ConnectFixtures.RegradeMainEnds(a, b, slopeN, keep == "upper" ? "high" : "low");
            return (a, b);
        }

        // Python's two-argument min / max: the FIRST argument wins a tie (and any comparison with NaN)
        private static double Min2(double a, double b) { return b < a ? b : a; }
        private static double Max2(double a, double b) { return b > a ? b : a; }

        /// <summary>
        /// Z on the line a-b at <paramref name="p"/>'s plan position (param
        /// clamped to the segment). Pure - how every piece of a split main
        /// lands on the run's new gradient.
        /// </summary>
        public static double ProjectZ(P3 p, P3 a, P3 b)
        {
            double dx = b.x - a.x, dy = b.y - a.y;
            double dd = dx * dx + dy * dy;
            double t;
            if (dd < 1e-12)
            {
                t = 0.0;
            }
            else
            {
                t = ((p.x - a.x) * dx + (p.y - a.y) * dy) / dd;
                t = Max2(0.0, Min2(1.0, t));
            }
            return a.z + t * (b.z - a.z);
        }

        /// <summary>
        /// Validate a dashboard edits file. Returns the parsed object; raises
        /// ValueError with a human reason when it isn't one.
        /// </summary>
        public static JObj ParseEdits(string text)
        {
            object data;
            try
            {
                data = Json.Parse(text);
            }
            catch (Exception)
            {
                throw new ValueError("the file isn't valid JSON");
            }
            var obj = data as JObj;
            if (obj == null || !string.Equals(obj.Get("kind") as string, EDITS_KIND, StringComparison.Ordinal))
                throw new ValueError("not a pyMEP drainage-edits file " +
                                     Py.Fmt("(kind != {})", EDITS_KIND));
            var edits = obj.Get("edits") as JArr;
            if (edits == null || edits.Count == 0)
                throw new ValueError("the file contains no edits");
            return obj;
        }

        // os.path.getmtime(path): whole seconds since the epoch, as IronPython gives it;
        // raises when the path does not exist
        private static long GetMTime(string path)
        {
            return PyFile.GetMtime(path);
        }

        // os.path.exists
        private static bool Exists(string path)
        {
            return File.Exists(path) || Directory.Exists(path);
        }

        /// <summary>
        /// The NEWEST pymep_network_edits*.json in <paramref name="folder"/>
        /// (browsers number repeat downloads), skipping ones already marked
        /// applied. null when there is none.
        /// </summary>
        public static string FindEditsFile(string folder)
        {
            string[] names;
            try
            {
                names = Directory.GetFileSystemEntries(folder);
            }
            catch (Exception) { return null; }
            var cands = new List<(long mtime, string path)>();
            foreach (string entry in names)
            {
                string n = Path.GetFileName(entry);
                string low = n.ToLowerInvariant();
                if (Py.StartsWith(low, EDITS_PREFIX) && Py.EndsWith(low, ".json")
                        && !Py.In(".applied", low))
                {
                    string p = Path.Combine(folder, n);
                    try
                    {
                        cands.Add((GetMTime(p), p));
                    }
                    catch (Exception) { continue; }
                }
            }
            if (cands.Count == 0)
                return null;
            Py.Sort(cands, c => c);
            return cands[cands.Count - 1].path;
        }

        /// <summary>
        /// The identity of one dashboard save: the payload's own "saved"
        /// timestamp (written by the dashboard on every save), else "" (the
        /// file-time fallback never worked in pyMEP, see below). Apply Edits remembers the last stamp it applied, so
        /// the SAME save never applies twice while the edits file itself
        /// stays in place for the dashboard to keep writing to. Pure.
        /// </summary>
        public static string EditsStamp(IDictionary<string, object> data, string path)
        {
            object saved = data != null ? Py.Get(data, "saved") : null;
            string stamp = Py.Strip(Py.Truthy(saved) ? Py.Str(saved) : "");
            if (stamp.Length > 0)
                return stamp;
            // pyMEP's fallback, "mtime:{:.0f}".format(os.path.getmtime(path)), never gave
            // a stamp inside Revit: IronPython's getmtime is an int, "{:.0f}" refuses an int
            // ("Precision not allowed in integer format specifier") and the except around it
            // returned "". Kept as pyMEP behaved: a save without "saved" has no stamp, so
            // Apply Edits never takes it for one it applied before (docs/PORTING.md 13.3).
            return "";
        }

        /// <summary>
        /// Rename an applied edits file to *.applied.json so it can't be
        /// picked up twice. Returns the new path (or the old one when the
        /// rename fails).
        /// </summary>
        public static string MarkApplied(string path)
        {
            string @base = Py.EndsWith(path.ToLowerInvariant(), ".json") ? path.Substring(0, path.Length - 5) : path;
            string target = @base + ".applied.json";
            int n = 1;
            while (Exists(target))
            {
                n += 1;
                target = Py.Fmt("{}.applied{}.json", @base, n);
            }
            try
            {
                if (Directory.Exists(path))
                    Directory.Move(path, target);
                else
                    File.Move(path, target);
                return target;
            }
            catch (Exception) { return path; }
        }
    }
}
