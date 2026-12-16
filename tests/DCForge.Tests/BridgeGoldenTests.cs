using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DCForge.Core;
using DCForge.Lib;
using Xunit;

namespace DCForge.Tests
{
    /// <summary>
    /// Differential checks of the bridge model against the Python original:
    /// BridgeGoldenData holds a spread of posts and designs (every truss, panel
    /// mode, bracing, chord end, piece list, level and railing variant, posts
    /// with and without measured sections, turned anywhere in plan) and what
    /// pymep_bridge made of them under IronPython 2.7 (gen/bridge_golden.py).
    /// Every number must come out to the last bit - the operations run in the
    /// Python's order - and whole numbers must stay whole numbers; every
    /// refusal must carry the Python's message.
    /// </summary>
    public class BridgeGoldenTests
    {
        private static readonly JObj Gold = Json.ParseObj(BridgeGoldenData.Json);

        // ---------------------------------------------------------------
        // exact comparison
        // ---------------------------------------------------------------

        private static void Same(object expected, object actual, string path)
        {
            if (expected == null)
            {
                Assert.True(actual == null, path + ": expected None, got " + Py.Repr(actual));
                return;
            }
            if (expected is bool)
            {
                Assert.True(actual is bool && (bool)actual == (bool)expected, path + ": expected " + Py.Repr(expected) + ", got " + Py.Repr(actual));
                return;
            }
            if (expected is string)
            {
                Assert.True(actual is string && (string)actual == (string)expected,
                            path + ": expected " + Py.Repr(expected) + ", got " + Py.Repr(actual));
                return;
            }
            if (expected is long)
            {
                bool whole = actual is long || actual is int;
                Assert.True(whole && Convert.ToInt64(actual) == (long)expected,
                            path + ": expected the whole number " + Py.Repr(expected) + ", got " + Py.Repr(actual));
                return;
            }
            if (expected is double)
            {
                double e = (double)expected;
                Assert.True(actual is double, path + ": expected the float " + Py.Repr(e) + ", got " + Py.Repr(actual));
                double a = (double)actual;
                Assert.True(BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(e),
                            path + ": expected " + Py.Repr(e) + ", got " + Py.Repr(a));
                return;
            }
            var eo = expected as JObj;
            if (eo != null)
            {
                var ao = actual as IDictionary<string, object>;
                Assert.True(ao != null, path + ": expected a dict, got " + Py.Repr(actual));
                Assert.Equal(eo.Keys.OrderBy(k => k, StringComparer.Ordinal), ao.Keys.OrderBy(k => k, StringComparer.Ordinal));
                foreach (var kv in eo)
                    Same(kv.Value, ao[kv.Key], path + "." + kv.Key);
                return;
            }
            var ea = (JArr)expected;
            var aa = actual as IList;
            Assert.True(aa != null && !(actual is string), path + ": expected a list, got " + Py.Repr(actual));
            Assert.True(ea.Count == aa.Count, path + ": expected " + ea.Count + " items, got " + aa.Count);
            for (int i = 0; i < ea.Count; i++)
                Same(ea[i], aa[i], path + "[" + i + "]");
        }

        /// <summary>{"ok": value} or {"error": message}: the value, or a ValueError with that message.</summary>
        private static void Check(JObj expected, Func<object> compute, string path)
        {
            object error;
            if (expected.TryGetValue("error", out error))
            {
                var ex = Assert.Throws<ValueError>(() => compute());
                Assert.True((string)error == ex.Message, path + ": expected the refusal " + Py.Repr(error) + ", got " + Py.Repr(ex.Message));
                return;
            }
            Same(expected["ok"], compute(), path);
        }

        // ---------------------------------------------------------------
        // the Python dicts the port keeps in classes, as the Python has them
        // ---------------------------------------------------------------

        private static JArr L(params object[] items) { return new JArr(items); }
        private static JArr P((double, double) p) { return L(p.Item1, p.Item2); }
        private static JArr P((double, double, double) p) { return L(p.Item1, p.Item2, p.Item3); }

        private static JObj FrameDict(Bridge.Frame f, bool fromRecord = false)
        {
            var o = new JObj { { "origin", P(f.Origin) }, { "u", P(f.U) }, { "v", P(f.V) } };
            foreach (string k in Bridge.FRAME_KEYS) o[k] = f[k];
            o["gradient"] = f.Gradient;
            if (!fromRecord) o["post_from"] = f.PostFrom;
            return o;
        }

        private static JObj LayoutDict(Bridge.SpanLayout l)
        {
            return new JObj
            {
                { "s0", l.S0 }, { "s1", l.S1 }, { "n", (long)l.N }, { "L", l.L }, { "total", l.Total },
                { "points", new JArr(l.Points.Cast<object>()) }, { "r0", l.R0 }, { "r1", l.R1 }, { "run", l.Run },
                { "d0", l.D0 }, { "d1", l.D1 }, { "bays", (long)l.Bays }, { "B", l.B },
                { "stations", new JArr(l.Stations.Cast<object>()) },
            };
        }

        private static JArr MemberList(Bridge.Member m)
        {
            // role, side and i are the parts of the key
            string[] parts = m.Key.Split(':');
            Assert.Equal(m.Role, parts[0]);
            Assert.Equal(m.Side, parts[1]);
            Assert.Equal(Py.Str(m.I), parts[2]);
            object free = m.FreeEnds == null ? null : new JArr(m.FreeEnds.Cast<object>());
            object cuts = m.EndCuts == null ? null : new JArr(m.EndCuts.Select(c => (object)L((long)c.end, c.f)));
            return L(m.Key, P(m.P1), P(m.P2), m.Stype, m.Zjust, free, cuts, m.TypeRole);
        }

        private static JObj Totals(Dictionary<string, Bridge.RoleTotal> totals)
        {
            var o = new JObj();
            foreach (var kv in totals)
                o[kv.Key] = new JObj { { "count", (long)kv.Value.Count }, { "length_m", kv.Value.LengthM } };
            return o;
        }

        private static JObj SummaryDict(Bridge.SummaryInfo s)
        {
            return new JObj
            {
                { "span_m", s.SpanM }, { "panels", (long)s.Panels }, { "panel_length_m", s.PanelLengthM },
                { "brace_angle_deg", s.BraceAngleDeg }, { "truss_length_m", s.TrussLengthM }, { "bays", (long)s.Bays },
                { "bay_length_m", s.BayLengthM }, { "members", (long)s.Members }, { "steel_length_m", s.SteelLengthM },
                { "by_role", Totals(s.ByRole) }, { "by_type", Totals(s.ByType) }, { "deck_length_m", s.DeckLengthM },
                { "deck_width_m", s.DeckWidthM }, { "deck_area_m2", s.DeckAreaM2 }, { "height_m", s.HeightM },
                { "truss_height_m", s.TrussHeightM },
            };
        }

        private static JObj DeckDict(Bridge.Deck d)
        {
            return new JObj
            {
                { "corners", new JArr(d.Corners.Select(c => (object)P(c))) }, { "tail", P(d.Tail) }, { "head", P(d.Head) },
                { "tail_top_z", d.TailTopZ }, { "slope", d.Slope }, { "thickness_m", d.ThicknessM }, { "length_m", d.LengthM },
            };
        }

        private static object MoveOf(Bridge.DeckMove m)
        {
            if (m == null) return null;
            if (m.Same) return "same";
            return L(m.Dx, m.Dy, m.Dz, m.Da, P(m.About));
        }

        private static List<JObj> Pair(object v)
        {
            return ((JArr)v).Cast<JObj>().ToList();
        }

        // ---------------------------------------------------------------
        // the checks
        // ---------------------------------------------------------------

        [Fact]
        public void Every_case_matches_the_python()
        {
            int n = 0;
            foreach (JObj c in Gold.GetArr("cases").Cast<JObj>())
            {
                string at = "case " + n++;
                List<JObj> s = Pair(c["start"]), e = Pair(c["end"]);
                var raw = (JObj)c["design"];
                double shared = (double)c["shared"];
                Check((JObj)c["norm"], () => Bridge.NormalizeDesign(raw), at + " normalize_design");
                Check((JObj)c["frame"], () => FrameDict(Bridge.FrameFromPosts(s, e)), at + " frame_from_posts");
                if (!c.ContainsKey("layout")) continue;
                JObj d = Bridge.NormalizeDesign(raw);
                Bridge.Frame f = Bridge.FrameFromPosts(s, e);
                Check((JObj)c["layout"], () => LayoutDict(Bridge.Layout(d, f)), at + " layout");
                Check((JObj)c["members"], () => new JArr(Bridge.Members(d, f).Select(m => (object)MemberList(m))), at + " members");
                Check((JObj)c["summary"], () => SummaryDict(Bridge.Summary(d, f)), at + " summary");
                Check((JObj)c["eff"], () => FrameDict(Bridge.EffectiveFrame(d, f, shared)), at + " effective_frame");
                if (c.ContainsKey("world"))
                {
                    Check((JObj)c["world"], () => new JArr(Bridge.WorldMembers(d, f, shared).Select(m => (object)L(
                        m.Key, P(m.P1), P(m.P2), m.Roll, m.Up == null ? null : P(m.Up.Value)))), at + " world_members");
                }
                Check((JObj)c["deck"], () => DeckDict(Bridge.WorldDeck(d, f, shared)), at + " world_deck");
                Check((JObj)c["extras"], () =>
                {
                    var ext = Bridge.DeckExtent(d, f);
                    var top = Bridge.ChordExtent(d, f, "top_chord");
                    var bottom = Bridge.ChordExtent(d, f, "bottom_chord");
                    var other = Bridge.ChordExtent(d, f, "diagonal");
                    var cuts = new JArr();
                    foreach (Bridge.Member m in Bridge.Members(d, f))
                    {
                        if (m.EndCuts == null || m.EndCuts.Count == 0) continue;
                        var ab = Bridge.CutPoints(m);
                        cuts.Add(L(m.Key, L(P(ab.a), P(ab.b))));
                    }
                    return new JObj
                    {
                        { "stiff", new JArr(Bridge.StiffenerPositions(d, f).Cast<object>()) },
                        { "rails", P(Bridge.RailingPositions(d, f)) },
                        { "deck_extent", L(ext.d0, ext.d1, ext.tRight, ext.tLeft) },
                        { "profile", new JArr(Bridge.DeckProfile(d, f).Select(p => (object)P(p))) },
                        { "chord_top", P(top) }, { "chord_bottom", P(bottom) }, { "chord_other", P(other) },
                        { "into", Bridge.ChordIntoPosts(d, f) }, { "angle", Bridge.BraceAngle(d, f) },
                        { "height", Bridge.Height(d, f) }, { "truss_height", Bridge.TrussHeight(d, f) },
                        { "bcl", Bridge.BottomChordLevel(d) }, { "half_t", Bridge.PostHalfT(f) },
                        { "base_z", Bridge.BaseZ(f, 3.7) }, { "to_world", P(Bridge.ToWorld(f, 3.7, -0.4, 1.1)) },
                        { "cuts", cuts },
                    };
                }, at + " extras");
                Check((JObj)c["record_frame"], () => FrameDict(Bridge.FrameFromRecord(Json.ParseObj(Json.Dumps(
                    Bridge.Record("B", d, new JObj(), f, new Dictionary<string, long> { { "k", 1 } }, 7L, "now")))), true),
                    at + " frame_from_record");
            }
            Assert.Equal(12, n);
        }

        [Fact]
        public void Moved_posts_match_the_python()
        {
            int n = 0;
            JObj d = Bridge.NormalizeDesign(new JObj { { "panel_mode", "count" }, { "panels", 5L } });
            foreach (JObj c in Gold.GetArr("motions").Cast<JObj>())
            {
                string at = "motion " + n++;
                var a = (JArr)c["a"];
                var b = (JArr)c["b"];
                Bridge.Frame fa = Bridge.FrameFromPosts(Pair(a[0]), Pair(a[1]));
                Bridge.Frame fb = Bridge.FrameFromPosts(Pair(b[0]), Pair(b[1]));
                var rigid = Bridge.RigidMotion(fa, fb);
                Same(c["rigid"], rigid == null ? null : L(rigid.Value.dx, rigid.Value.dy, rigid.Value.dz, rigid.Value.da), at + " rigid_motion");
                Same(c["changed"], Bridge.FrameChanged(fa, fb), at + " frame_changed");
                Same(c["deck"], MoveOf(Bridge.DeckMotion(Bridge.WorldDeck(d, fa), Bridge.WorldDeck(d, fb))), at + " deck_motion");
            }
            Assert.Equal(10, n);
        }

        private static List<double?> Pieces(object v)
        {
            return ((JArr)v).Select(x => x == null ? (double?)null : (double)x).ToList();
        }

        [Fact]
        public void Chord_pieces_match_the_python()
        {
            int n = 0;
            foreach (JObj c in Gold.GetArr("pieces").Cast<JObj>())
            {
                string at = "pieces " + n++;
                if (c.ContainsKey("out"))
                {
                    List<double?> lst = Pieces(c["pieces"]);
                    Check((JObj)c["out"], () => new JArr(Bridge.ResizeVariable(lst, (double)c["total"], (double)c["new"])
                                                         .Select(x => (object)x)), at + " resize_variable");
                    continue;
                }
                double s0 = (double)c["s0"], s1 = (double)c["s1"], mx = Py.Float(c["max"]);
                List<double?> pl = Pieces(c["pl"]);
                Check((JObj)c["spans"], () => new JArr(Bridge.PieceSpans(s0, s1, pl, mx, "top chord").Select(p => (object)P(p))),
                      at + " piece_spans");
                Check((JObj)c["pieces"], () => new JArr(Bridge.Pieces(s0, s1, mx).Select(p => (object)P(p))), at + " pieces");
            }
            Assert.Equal(45, n);
        }

        [Fact]
        public void Odd_designs_normalise_as_in_python()
        {
            int n = 0;
            foreach (JObj c in Gold.GetArr("norm").Cast<JObj>())
            {
                var raw = (JObj)c["in"];
                Check((JObj)c["out"], () => Bridge.NormalizeDesign(raw), "norm " + n++ + " " + Json.Dumps(raw));
            }
            Assert.Equal(29, n);
        }
    }
}
