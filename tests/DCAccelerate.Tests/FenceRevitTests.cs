using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The pure halves of FenceRevit and KerbRun against pyMEP's own code run
    /// under IronPython 2.7 (FenceRevitGolden.cs): station_pick, the post /
    /// foundation dimension sets, the whole planning part of model_network
    /// (notes, placement order, positions, angles, marks, panels, errors) and
    /// the kerb unit layout of both kerb buttons.
    /// </summary>
    public class FenceRevitTests
    {
        private static readonly Lazy<JObj> Net = new Lazy<JObj>(() => (JObj)Json.Parse(FenceRevitGolden.Network));
        private static readonly Lazy<JObj> Kerb = new Lazy<JObj>(() => (JObj)Json.Parse(FenceRevitGolden.Kerb));

        private static double B(object bits)
        {
            return BitConverter.Int64BitsToDouble((long)bits);
        }

        private static List<(double X, double Y, double Z)> Poly(object pts)
        {
            return ((JArr)pts).Cast<JArr>().Select(p => (B(p[0]), B(p[1]), B(p[2]))).ToList();
        }

        private static double MmToFt(double mm) { return mm / 304.8; }

        private static double FtToMm(double ft) { return ft * 304.8; }

        // ------------------------------------------------------------------
        // station_pick, post_dims_of, fnd_dims_of
        // ------------------------------------------------------------------

        [Fact]
        public void StationPickMatchesPython()
        {
            var dists = new[] { 0.0, 3.0, 9.9999995, 10.0, 1e-7 };
            var probes = new[] { 0.0, 3.0, 9.9999995, 10.0, 1e-7, 5.0 };
            foreach (JArr c in (JArr)Net.Value["station_pick"])
            {
                bool sameP = (bool)c[0], sameF = (bool)c[1];
                var pick = FenceRevit.StationPick(dists, 10.0, "P", "F", "EP", null, sameP, sameF);
                var want = (JArr)c[2];
                for (int i = 0; i < probes.Length; i++)
                {
                    var w = (JArr)want[i];
                    var got = pick(probes[i]);
                    Assert.Equal((string)w[0], got.Primary);
                    Assert.Equal((string)w[1], got.Secondary);
                }
            }
        }

        [Fact]
        public void DimsMatchPython()
        {
            int n = 0;
            foreach (JArr c in (JArr)Net.Value["dims"])
            {
                var cfg = (JObj)c[0];
                bool useEnds = (bool)c[1];
                var post = FenceRevit.PostDimsOf(cfg, useEnds);
                var fnd = FenceRevit.FndDimsOf(cfg, useEnds);
                foreach (var kv in (JObj)c[2]) Assert.Equal((string)kv.Value, post[kv.Key]);
                foreach (var kv in (JObj)c[3]) Assert.Equal((string)kv.Value, fnd[kv.Key]);
                Assert.Equal(3, post.Count);
                Assert.Equal(3, fnd.Count);
                n++;
            }
            Assert.Equal(8, n);
        }

        [Fact]
        public void AssignmentsSkipEmptyFields()
        {
            var post = FenceRevit.PostAssignments(new Dictionary<string, string>
                { { "col_size", " SHS : 100 " }, { "fnd_depth", "  " }, { "height", "z-1200" } });
            Assert.Equal(new[] { ("Height", "z-1200") }, post);
            Assert.Equal("SHS : 100", FenceRevit.ColSizeLabel(new Dictionary<string, string> { { "col_size", " SHS : 100 " } }));
            var fnd = FenceRevit.FndAssignments(new Dictionary<string, string>
                { { "embedment", "900" }, { "diameter", "" }, { "depth", "[Embedment] + 100" } });
            Assert.Equal(new[] { ("Embedment", "900"), ("Depth", "[Embedment] + 100") }, fnd);
            Assert.Empty(FenceRevit.FndAssignments(new Dictionary<string, string>()));
        }

        [Fact]
        public void NoteProblemKeepsFiveDistinct()
        {
            var problems = new List<string>();
            foreach (string m in new[] { "a", "b", "a", "c", "d", "e", "f", "g" }) FenceRevit.NoteProblem(problems, m);
            Assert.Equal(new[] { "a", "b", "c", "d", "e" }, problems);
            FenceRevit.NoteProblem(null, "x");      // no list: nothing happens
        }

        [Fact]
        public void WantedNamesKeepFirstPositionLastText()
        {
            var want = FenceRevit.WantedNames(new object[] { "Topo A", " ", "topo b", "TOPO A ", 7L });
            Assert.Equal(new[] { "topo a", "topo b", "7" }, want.Keys);
            Assert.Equal("TOPO A ", want["topo a"]);
            Assert.Equal(30000.0, FenceRevit.RayStartZFromTops(new List<double>()));
            Assert.Equal(22.5, FenceRevit.RayStartZFromTops(new List<double> { 3.0, 12.5, -4.0 }));
        }

        // ------------------------------------------------------------------
        // model_network planning
        // ------------------------------------------------------------------

        private static readonly Dictionary<string, double> Dias = new Dictionary<string, double>
        {
            { "Fnd : Std", 400.0 / 304.8 },
            { "Fnd : Big", 900.0 / 304.8 },
        };

        private static string StubSymbol(string label)
        {
            return string.IsNullOrEmpty(label) || label.StartsWith("Missing", StringComparison.Ordinal) ? null : label;
        }

        [Fact]
        public void PlanNetworkMatchesPython()
        {
            int scenarios = 0;
            foreach (JObj sc in ((JArr)Net.Value["scen"]).Cast<JObj>())
            {
                string name = (string)sc["name"];
                var settings = new JObj { [Fence.SETTINGS_CONFIGS] = sc["raw"] };
                JObj cfgs = Fence.GetConfigs(settings);
                var lines = ((JArr)sc["lines"]).Cast<JArr>().Select(l => new FenceRevit.NetLine
                {
                    Id = (long)l[0], Style = (string)l[1], Poly = Poly(l[2]),
                }).ToList();
                (bool, string)? markOpts = null;
                if (sc["marks"] is JArr mo) markOpts = ((bool)mo[0], (string)mo[1]);
                var notes = new List<string>();
                FenceRevit.NetworkPlan plan = null;
                string err = null;
                try
                {
                    plan = FenceRevit.PlanNetwork(lines, cfgs, markOpts, MmToFt, FtToMm,
                                                  lbl => StubSymbol(lbl) != null && Dias.ContainsKey(lbl) ? Dias[lbl] : (double?)null,
                                                  notes.Add);
                }
                catch (ValueError ex)
                {
                    err = ex.Message;
                }
                Assert.Equal((string)sc["err"], err);
                var log = new List<JArr>();
                if (plan != null) Simulate(plan, notes, log);
                Assert.Equal(((JArr)sc["notes"]).Cast<string>().ToList(), notes);
                var want = ((JArr)sc["log"]).Cast<JArr>().ToList();
                Assert.True(want.Count == log.Count, name + ": " + want.Count + " logged in Python, " + log.Count + " here");
                for (int i = 0; i < want.Count; i++)
                {
                    string what = name + " #" + i;
                    var w = want[i];
                    var g = log[i];
                    Assert.Equal((string)w[0], (string)g[0]);
                    switch ((string)w[0])
                    {
                        case "place":
                            Assert.Equal((string)w[1], (string)g[1]);
                            Ulp.Same((long)w[2], (double)g[2], what + " x");
                            Ulp.Same((long)w[3], (double)g[3], what + " y");
                            Ulp.Same((long)w[4], (double)g[4], what + " angle");
                            break;
                        case "mark":
                            Assert.Equal((string)w[1], (string)g[1]);
                            Assert.Equal((string)w[2], (string)g[2]);
                            break;
                        case "panels":
                            Assert.Equal((string)w[1], (string)g[1]);
                            var ws = (JArr)w[2];
                            var gs = (List<double>)g[2];
                            Assert.Equal(ws.Count, gs.Count);
                            for (int k = 0; k < ws.Count; k++) Ulp.Same((long)ws[k], gs[k], what + " station");
                            Assert.Equal((string)w[3], (string)g[3]);
                            break;
                    }
                }
                scenarios++;
            }
            Assert.Equal(6, scenarios);
        }

        /// <summary>
        /// What ModelNetwork does with a plan, with the Revit calls replaced
        /// the way the golden generator stubbed them (every ray hits, every
        /// label but 'Missing ...' resolves to itself).
        /// </summary>
        private static void Simulate(FenceRevit.NetworkPlan plan, List<string> notes, List<JArr> log)
        {
            var cache = new Dictionary<(string, string), string>();
            int count = 0;

            string Sym(string label, string what)
            {
                string s;
                if (cache.TryGetValue((label, what), out s)) return s;
                s = string.IsNullOrEmpty(label) ? null : StubSymbol(label);
                if (!string.IsNullOrEmpty(label) && s == null)
                    notes.Add(Py.Fmt("! {} family '{}' is NOT in this model - skipped", what, label));
                cache[(label, what)] = s;
                return s;
            }

            foreach (FenceRevit.NetPut put in plan.Puts)
            {
                var labels = FenceRevit.PutFamilies(put.Cfg, put.UseEnds);
                string post = Sym(labels.Post, "post");
                string fnd = Sym(labels.Foundation, "foundation");
                string primary = post, secondary = fnd;
                if (primary == null)
                {
                    primary = fnd;
                    secondary = null;
                }
                if (primary == null) continue;
                object rot = put.Cfg["rotation_deg"];
                double ang = Math.Atan2(put.Tangent.Y, put.Tangent.X) +
                             Py.Float(Py.Truthy(rot) ? rot : (object)0.0) * (Math.PI / 180.0);
                count++;
                log.Add(new JArr { "place", primary, put.X, put.Y, ang });
                string uid = "u" + count;
                if (plan.MarkOn) log.Add(new JArr { "mark", uid, put.Mark });
                if (secondary != null)
                {
                    count++;
                    log.Add(new JArr { "place", secondary, put.X, put.Y, ang });
                    if (plan.MarkOn) log.Add(new JArr { "mark", "u" + count, put.Mark });
                }
            }
            foreach (FenceRevit.NetEdge e in plan.Edges)
            {
                string lbl = Py.Truthy(e.Cfg["panel"]) ? Py.Str(e.Cfg["panel"]) : "";
                if (lbl.Length == 0) continue;
                string sym = Sym(lbl, "panel");
                if (sym == null) continue;
                object wp = e.Cfg["panel_width_param"];
                log.Add(new JArr { "panels", sym, e.PostStations, Py.Truthy(wp) ? Py.Str(wp) : null });
            }
        }

        [Fact]
        public void FndRadiusPrefersTheConfigDiameter()
        {
            var cfg = new JObj
            {
                ["foundation"] = "Fnd : Std", ["same_ends"] = false, ["end_foundation"] = "Fnd : Big",
                ["fnd_diameter"] = " 600 ", ["end_fnd_diameter"] = "abc",
            };
            Func<string, double?> dia = lbl => Dias.ContainsKey(lbl) ? Dias[lbl] : (double?)null;
            Assert.Equal(MmToFt(600.0) / 2.0, FenceRevit.FndRadius(cfg, false, MmToFt, dia));
            Assert.Equal(Dias["Fnd : Big"] / 2.0, FenceRevit.FndRadius(cfg, true, MmToFt, dia));
            cfg["fnd_diameter"] = "-5";
            cfg["foundation"] = "Unknown";
            Assert.Null(FenceRevit.FndRadius(cfg, false, MmToFt, dia));
            cfg["foundation"] = "";
            Assert.Null(FenceRevit.FndRadius(cfg, false, MmToFt, dia));
        }

        // ------------------------------------------------------------------
        // kerb unit layout
        // ------------------------------------------------------------------

        private static double? Terrain(long kind, double x, double y)
        {
            switch (kind)
            {
                case 0: return 0.0;
                case 1: return 0.05 * x - 0.03 * y + 0.001 * x * y;
                case 2:
                    if (10.0 < x && x < 14.0) return null;
                    return 0.2 * x;
                case 3: return 1.5 * x;
                case 4: return -0.4 * x + 0.02 * y * y;
            }
            throw new ArgumentOutOfRangeException("kind");
        }

        [Fact]
        public void KerbEntriesMatchPython()
        {
            var polys = ((JArr)Kerb.Value["polys"]).Select(Poly).ToList();
            int units = 0;
            foreach (JArr c in (JArr)Kerb.Value["cases"])
            {
                var poly = polys[(int)(long)c[0]];
                long kind = (long)c[1];
                bool angled = (bool)c[2], slopeFit = (bool)c[3];
                double unitMm = Convert.ToDouble(c[4]);
                string what = Py.Fmt("poly {} terrain {} angled {} fit {} unit {}", c[0], kind, angled, slopeFit, unitMm);
                double length = Fence.PolyLength(poly);
                var got = KerbRun.PlanEntries(poly, length, Fence.IsClosed(poly), angled, slopeFit,
                                              MmToFt(unitMm), MmToFt(PathLib.KERB_MIN_MM), MmToFt(1.0), MmToFt(500.0),
                                              st =>
                                              {
                                                  var p = Fence.PointAt(poly, st).Point.Value;
                                                  return Terrain(kind, p.X, p.Y);
                                              });
                var want = (JArr)c[5];
                Assert.True(want.Count == got.Count, what + ": " + want.Count + " units in Python, " + got.Count + " here");
                for (int i = 0; i < want.Count; i++)
                {
                    var w = (JArr)want[i];
                    Ulp.Same((long)w[0], got[i].Mid, what + " mid #" + i);
                    Ulp.Same((long)w[1], got[i].Width, what + " width #" + i);
                    Ulp.Same((long)w[2], got[i].AngDeg, what + " angle #" + i);
                }
                units += want.Count;
            }
            Assert.True(units > 2000);
        }

        [Fact]
        public void KerbMessages()
        {
            Assert.Equal("**12** unit(s) along the line (slope fit: units touch on the slope).", KerbRun.UnitsLine(12, true, true));
            Assert.Equal("**3** unit(s) along the line - laid LEVEL, stepping with the ground.", KerbRun.UnitsLine(3, false, false));
            Assert.Equal("**3** unit(s) along the line.", KerbRun.UnitsLine(3, false, true));
            Assert.Equal("Angled Kerb done: 12 unit(s) placed, 2 missed the terrain.", KerbRun.DoneMessage("Angled Kerb", 12, 2));
            Assert.Equal("Flat Kerb done: 0 unit(s) placed.", KerbRun.DoneMessage("Flat Kerb", 0, 0));
        }
    }
}
