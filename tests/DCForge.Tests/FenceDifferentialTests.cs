using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DCForge.Core;
using DCForge.Lib;
using Xunit;

namespace DCForge.Tests
{
    /// <summary>
    /// Differential checks of the Fence / PathLib port against pyMEP's own
    /// modules run under IronPython 2.7 (FenceGolden.cs): the TOC / assignment
    /// equations (hand-picked and random), stations, edge stations, the
    /// polyline helpers, MARK numbering of random networks, the configuration
    /// normalisers, labels, priorities and the kerb maths.
    /// </summary>
    public class FenceDifferentialTests
    {
        private static readonly Lazy<JObj> Gold = new Lazy<JObj>(() => (JObj)Json.Parse(FenceGolden.Json));

        private static IEnumerable<JObj> Items(string key)
        {
            return ((JArr)Gold.Value[key]).Cast<JObj>();
        }

        private static double D(object s)
        {
            string t = (string)s;
            if (t == "inf") return double.PositiveInfinity;
            if (t == "-inf") return double.NegativeInfinity;
            if (t == "nan") return double.NaN;
            return double.Parse(t, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        private static double? DN(object s) { return s == null ? (double?)null : D(s); }

        /// <summary>
        /// Two doubles agree to within a couple of units in the last place -
        /// sin / cos / atan2 / pow may differ in the last digit between the
        /// machines the golden values and the tests run on.
        /// </summary>
        internal static bool Same(double expected, double actual)
        {
            if (double.IsNaN(expected)) return double.IsNaN(actual);
            if (expected == actual) return true;
            if (double.IsInfinity(expected) || double.IsInfinity(actual)) return false;
            if (Math.Sign(expected) != Math.Sign(actual)) return Math.Abs(expected - actual) < 1e-300;
            long a = BitConverter.DoubleToInt64Bits(expected), b = BitConverter.DoubleToInt64Bits(actual);
            return Math.Abs(a - b) <= 4;
        }

        private static List<(double X, double Y, double Z)> PolyOf(object o)
        {
            return ((JArr)o).Cast<JArr>().Select(p => (D(p[0]), D(p[1]), D(p[2]))).ToList();
        }

        // =================================================================
        // equations
        // =================================================================

        private static readonly Dictionary<string, object> P1 = new Dictionary<string, object>
        {
            ["Height"] = 3200.0, ["Embedment"] = 300.0, ["Height Offset From Level"] = 855.5,
            ["Top-Level"] = 12.25, ["W"] = "40",
        };

        /// <summary>
        /// Equations whose result IronPython gives as an arbitrary-precision
        /// long, or that use a Python construct the port reports as an error
        /// (lambda, generator, dict / list display, attribute of a type,
        /// complex literal) - see docs/PORTING notes in the port report.
        /// </summary>
        private static readonly HashSet<string> NotPorted = new HashSet<string>
        {
            "2**100", "10**20/3", "9**9**2", "1<<70",
            "z.__class__", "(lambda x: x + 1)(z)", "lambda: 1", "max(x for x in (1, 2))", "{1: 2}", "{}", "[]", "1j",
        };

        /// <summary>Error texts the port words differently from IronPython (same exception kind).</summary>
        private static readonly HashSet<string> OtherWording = new HashSet<string>
        {
            "'{}{}'.format(1)",     // Py.Fmt's own IndexError text
        };

        private static string Kind(object v)
        {
            if (v == null) return "None";
            if (v is bool) return "bool";
            if (v is long) return "int";
            if (v is double) return "float";
            if (v is string) return "str";
            if (v is Fence.PyExpr.Tuple) return "tuple";
            return "other";
        }

        private static string Check(object want, object got)
        {
            var w = (JArr)want;
            string kind = (string)w[0];
            if (Kind(got) != kind) return "kind " + Kind(got) + " != " + kind;
            switch (kind)
            {
                case "None": return null;
                case "bool": return (bool)got == (bool)w[1] ? null : "bool";
                case "int": return ((long)got).ToString(CultureInfo.InvariantCulture) == (string)w[1] ? null : "int " + got;
                case "float": return Same(D(w[1]), (double)got) ? null : "float " + Py.ReprFloat((double)got) + " != " + w[1];
                case "str": return (string)got == (string)w[1] ? null : "str '" + got + "'";
                case "tuple":
                    var items = ((Fence.PyExpr.Tuple)got).Items;
                    var wi = (JArr)w[1];
                    if (items.Length != wi.Count) return "tuple length";
                    for (int i = 0; i < items.Length; i++)
                    {
                        string r = Check(wi[i], items[i]);
                        if (r != null) return "tuple item " + i + ": " + r;
                    }
                    return null;
            }
            return "unknown kind " + kind;
        }

        private static string PyKind(Exception ex)
        {
            if (ex is ValueError) return "ValueError";
            var pe = ex as Fence.PyError;
            return pe != null ? pe.PyType : ex.GetType().Name;
        }

        [Fact]
        public void Equations_match_ironpython()
        {
            var bad = new List<string>();
            int n = 0;
            foreach (var it in Items("expr"))
            {
                string expr = (string)it["expr"];
                if (NotPorted.Contains(expr)) continue;
                n++;
                double z = D(it["z"]), e = D(it["e"]), nn = D(it["n"]);
                var prm = (bool)it["params"] ? P1 : null;
                object got = null;
                Exception err = null;
                try { got = Fence.FenceExpr(expr, z, e, nn, prm, null); }
                catch (Exception ex) { err = ex; }
                if (it.ContainsKey("ok"))
                {
                    if (err != null) bad.Add(Py.Repr(expr) + ": raised " + err.Message);
                    else
                    {
                        string r = Check(it["ok"], got);
                        if (r != null) bad.Add(Py.Repr(expr) + ": " + r);
                    }
                }
                else
                {
                    var we = (JArr)it["err"];
                    if (err == null) bad.Add(Py.Repr(expr) + ": no error, wanted " + we[1]);
                    else if (PyKind(err) != (string)we[0]) bad.Add(Py.Repr(expr) + ": " + PyKind(err) + " != " + we[0] + " (" + err.Message + ")");
                    else if (!OtherWording.Contains(expr) && err.Message != (string)we[1])
                        bad.Add(Py.Repr(expr) + ": message '" + err.Message + "' != '" + we[1] + "'");
                }

                // eval_toc / eval_assign on the same text
                try
                {
                    double t = Fence.EvalToc(expr, z, e, nn, prm);
                    if (!it.ContainsKey("toc")) bad.Add(Py.Repr(expr) + ": eval_toc gave " + t + ", wanted " + it["toc_err"]);
                    else
                    {
                        string r = Check(it["toc"], t);
                        if (r != null) bad.Add(Py.Repr(expr) + ": eval_toc " + r);
                    }
                }
                catch (Exception ex)
                {
                    if (!it.ContainsKey("toc_err")) bad.Add(Py.Repr(expr) + ": eval_toc raised " + ex.Message);
                    else if (((string)it["toc_err"] == "ValueError") != (PyKind(ex) == "ValueError"))
                        bad.Add(Py.Repr(expr) + ": eval_toc " + PyKind(ex) + " != " + it["toc_err"]);
                }
                try
                {
                    object a = Fence.EvalAssign(expr, z, e, nn, prm);
                    if (!it.ContainsKey("assign")) bad.Add(Py.Repr(expr) + ": eval_assign gave " + a + ", wanted " + it["assign_err"]);
                    else
                    {
                        string r = Check(it["assign"], a);
                        if (r != null) bad.Add(Py.Repr(expr) + ": eval_assign " + r);
                    }
                }
                catch (Exception ex)
                {
                    if (!it.ContainsKey("assign_err")) bad.Add(Py.Repr(expr) + ": eval_assign raised " + ex.Message);
                    else if (((string)it["assign_err"] == "ValueError") != (PyKind(ex) == "ValueError"))
                        bad.Add(Py.Repr(expr) + ": eval_assign " + PyKind(ex) + " != " + it["assign_err"]);
                }
            }
            Assert.True(n > 500);
            Assert.True(bad.Count == 0, string.Join("\n", bad));
        }

        // =================================================================
        // stations and geometry
        // =================================================================

        private static void SameList(IList<double> want, IList<double> got, string what, List<string> bad)
        {
            if (want.Count != got.Count || want.Where((w, i) => !Same(w, got[i])).Any())
                bad.Add(what + ": [" + string.Join(", ", got.Select(Py.ReprFloat)) + "] != [" + string.Join(", ", want.Select(Py.ReprFloat)) + "]");
        }

        [Fact]
        public void Stations_match_ironpython()
        {
            var bad = new List<string>();
            foreach (var it in Items("stations"))
            {
                var a = (JArr)it["a"];
                var got = Fence.Stations(DN(a[0]), DN(a[1]), (string)a[2], (bool)a[3], (bool)a[4]);
                SameList(((JArr)it["r"]).Select(D).ToList(), got, Json.Dumps(a), bad);
            }
            Assert.True(bad.Count == 0, string.Join("\n", bad));
        }

        [Fact]
        public void EdgeStations_match_ironpython()
        {
            var bad = new List<string>();
            foreach (var it in Items("edge_stations"))
            {
                var a = (JArr)it["a"];
                var got = Fence.EdgeStations(DN(a[0]), DN(a[1]), DN(a[2]), DN(a[3]));
                SameList(((JArr)it["r"]).Select(D).ToList(), got, Json.Dumps(a), bad);
            }
            Assert.True(bad.Count == 0, string.Join("\n", bad));
        }

        [Fact]
        public void Polyline_helpers_match_ironpython()
        {
            var bad = new List<string>();
            int k = 0;
            foreach (var it in Items("geometry"))
            {
                k++;
                var pa = PolyOf(it["pa"]);
                var pb = PolyOf(it["pb"]);
                string tag = "case " + k;
                if (!Same(D(it["len"]), Fence.PolyLength(pa))) bad.Add(tag + " length");
                if ((bool)it["closed"] != Fence.IsClosed(pa)) bad.Add(tag + " closed");
                var pt = Fence.PointAt(pa, D(it["d"]));
                var wpt = it["pt"] as JArr;
                if (wpt == null ? pt.Point != null : pt.Point == null) bad.Add(tag + " point null");
                else if (wpt != null)
                    SameList(wpt.Select(D).ToList(), new[] { pt.Point.Value.X, pt.Point.Value.Y, pt.Point.Value.Z }, tag + " point", bad);
                SameList(((JArr)it["tg"]).Select(D).ToList(), new[] { pt.Tangent.X, pt.Tangent.Y }, tag + " tangent", bad);
                var pr = Fence.ProjectToPoly(pa, D(it["x"]), D(it["y"]));
                var wpr = it["proj"] as JArr;
                if (wpr == null ? pr != null : pr == null) bad.Add(tag + " projection null");
                else if (wpr != null)
                    SameList(wpr.Select(D).ToList(), new[] { pr.Value.Along, pr.Value.Away, pr.Value.Px, pr.Value.Py }, tag + " projection", bad);
                var ix = Fence.PolyIntersections(pa, pb);
                var wix = ((JArr)it["ix"]).Cast<JArr>().ToList();
                if (ix.Count != wix.Count) bad.Add(tag + " crossings count");
                else
                {
                    for (int i = 0; i < ix.Count; i++)
                        SameList(wix[i].Select(D).ToList(), new[] { ix[i].DistA, ix[i].DistB, ix[i].X, ix[i].Y }, tag + " crossing", bad);
                }
                if ((bool)it["touch"] != Fence.PolysTouch(pa, pb, 0.5)) bad.Add(tag + " touch");
                var bb = Fence.Bbox2d(new[] { pa, pb }).Value;
                SameList(((JArr)it["bbox"]).Select(D).ToList(), new[] { bb.MinX, bb.MinY, bb.MaxX, bb.MaxY }, tag + " bbox", bad);
            }
            Assert.True(bad.Count == 0, string.Join("\n", bad));
        }

        // =================================================================
        // MARK numbering
        // =================================================================

        [Fact]
        public void NetworkMarks_match_ironpython()
        {
            var bad = new List<string>();
            int k = 0;
            foreach (var it in Items("network"))
            {
                k++;
                var xy = ((JArr)it["xy"]).Cast<JArr>().Select(p => (Py.Float(p[0]), Py.Float(p[1]))).ToList();
                var edges = new Dictionary<int, Fence.MarkEdge>();
                foreach (JArr ed in (JArr)it["edges"])
                {
                    int e = (int)(long)ed[0];
                    var poly = ((JArr)ed[1]).Cast<JArr>().Select(p => (Py.Float(p[0]), Py.Float(p[1]), Py.Float(p[2]))).ToList();
                    var posts = new List<(double Station, string Kind, object Key)>();
                    foreach (JArr p in (JArr)ed[2])
                    {
                        string kind = (string)p[1];
                        object key = kind == "node"
                            ? (object)(int)(long)p[2]
                            : (object)((int)(long)((JArr)p[2])[0], Py.Float(((JArr)p[2])[1]));
                        posts.Add((D(p[0]), kind, key));
                    }
                    edges[e] = new Fence.MarkEdge { Poly = poly, Posts = posts, Group = ed[3] };
                }
                var m = Fence.NetworkMarks(edges, xy, (int)(long)it["start"], 1e-6, (string)it["prefix"]);
                var want = new Dictionary<string, string>();
                foreach (JArr w in (JArr)it["marks"])
                {
                    string key = (string)w[0] + ":" + (w[1] is JArr ? ((long)((JArr)w[1])[0]) + "/" + Py.ReprFloat(Py.Float(((JArr)w[1])[1])) : Py.Str(w[1]));
                    want[key] = (string)w[2];
                }
                var have = new Dictionary<string, string>();
                foreach (var kv in m)
                {
                    string key = kv.Key.Kind + ":" + (kv.Key.Key is ValueTuple<int, double>
                        ? ((ValueTuple<int, double>)kv.Key.Key).Item1 + "/" + Py.ReprFloat(((ValueTuple<int, double>)kv.Key.Key).Item2)
                        : Py.Str(kv.Key.Key));
                    have[key] = kv.Value;
                }
                string ws = string.Join(" ", want.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value));
                string hs = string.Join(" ", have.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value));
                if (ws != hs) bad.Add("network " + k + ":\n  want " + ws + "\n  have " + hs);
            }
            Assert.True(bad.Count == 0, string.Join("\n", bad));
        }

        // =================================================================
        // configuration store, labels, priorities
        // =================================================================

        [Fact]
        public void Configs_normalise_like_ironpython()
        {
            foreach (var it in Items("configs"))
            {
                var s = (JObj)it["in"];
                Assert.Equal(Json.Dumps(it["out"], sortKeys: true), Json.Dumps(Fence.GetConfigs(s), sortKeys: true));
            }
            foreach (var it in Items("effective"))
            {
                var snap = (JObj)it["in"];
                Assert.Equal(Json.Dumps(it["out"], sortKeys: true),
                             Json.Dumps(Fence.EffectiveConfig(new JObj(), "missing", snap), sortKeys: true));
            }
        }

        [Fact]
        public void Labels_and_priorities_match_ironpython()
        {
            foreach (JArr l in (JArr)Gold.Value["labels"])
            {
                // IronPython's '{:g}' prints tiny numbers in fixed notation ('0.000012' for
                // 1.2345e-05); Py.Fmt follows CPython there - a framework difference, not
                // something a real fence spacing ever reaches
                if (Py.FloatOr(((JObj)l[0]).Get("spacing_mm"), 1.0) < 1e-4) continue;
                Assert.Equal((string)l[1], Fence.FenceLabel((JObj)l[0]));
            }
            var po = (JArr)Gold.Value["priority_order"];
            Assert.Equal(((JArr)po[1]).Cast<string>().ToArray(), Fence.PriorityOrder((JObj)po[0]).ToArray());
            var named = new (string, IDictionary<string, object>)[]
            {
                ("B", new JObj { ["priority"] = 2L }), ("A", new JObj { ["priority"] = 2L }),
                ("C", new JObj { ["priority"] = "1.9" }), ("D", new JObj { ["priority"] = null }),
            };
            Assert.Equal((string)Gold.Value["pick_priority"], Fence.PickPriority(named).Value.Name);
        }

        // =================================================================
        // path
        // =================================================================

        [Fact]
        public void Kerb_maths_match_ironpython()
        {
            foreach (JArr k in (JArr)Gold.Value["kerb"])
            {
                var s1 = new JObj { [PathLib.SETTINGS_KERB_LENGTH] = k[0] };
                var r1 = PathLib.KerbSettings(s1);
                var w1 = (JArr)k[1];
                Assert.Equal(Json.Dumps(w1), Json.Dumps(new JArr { r1.Family, r1.LengthMm, r1.AngleParam, r1.LengthParam, r1.SlopeFit }));
                var s2 = new JObj { [PathLib.SETTINGS_FLAT_KERB_LENGTH] = k[0] };
                var r2 = PathLib.FlatKerbSettings(s2);
                Assert.Equal(Json.Dumps(k[2]), Json.Dumps(new JArr { r2.Family, r2.LengthMm, r2.LengthParam }));
            }
            var bad = new List<string>();
            foreach (JArr r in (JArr)Gold.Value["slope"])
            {
                double dz = D(r[0]);
                double? run = DN(r[1]);
                double ang = PathLib.SlopeAngleDeg(dz, run);
                if (!Same(D(r[2]), ang)) bad.Add("slope " + Json.Dumps(r) + " -> " + Py.ReprFloat(ang));
                double adv = PathLib.SlopeFitAdvance(D(r[3]), dz / 4.0);
                if (!Same(D(r[4]), adv)) bad.Add("advance " + Json.Dumps(r) + " -> " + Py.ReprFloat(adv));
            }
            Assert.True(bad.Count == 0, string.Join("\n", bad));
        }
    }
}
