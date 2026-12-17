using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The bridge model. Ports tests/test_bridge.py one to one - the design
    /// defaults, the frame from four posts, the layouts, the members, what an
    /// update changes, the design file and the registry. The test names are
    /// the Python ones behind their test class (Design, Frame, Layout,
    /// Members, Updates, Files); the expected values are the Python ones.
    /// </summary>
    public class BridgeTests
    {
        // ---------------------------------------------------------------
        // the helpers of the Python test file
        // ---------------------------------------------------------------

        private static JObj Post(double x, double y, double zb, double zt, double size = 0.2)
        {
            return new JObj { { "x", x }, { "y", y }, { "z_bottom", zb }, { "z_top", zt }, { "size_m", size } };
        }

        /// <summary>Two pairs along +x: start at x0, end at x0 + span; left is +y.</summary>
        private static (List<JObj> s, List<JObj> e) Posts(double span = 20.0, double width = 3.0, double z0 = 10.0,
                                                          double z1 = 12.0, double h = 2.3, double size = 0.2,
                                                          double x0 = 0.0, double y0 = 0.0)
        {
            return (new List<JObj> { Post(x0, y0 + width / 2, z0, z0 + h, size), Post(x0, y0 - width / 2, z0, z0 + h, size) },
                    new List<JObj> { Post(x0 + span, y0 + width / 2, z1, z1 + h, size), Post(x0 + span, y0 - width / 2, z1, z1 + h, size) });
        }

        /// <summary>BR.frame_from_posts(*posts(...))</summary>
        private static Bridge.Frame FrameOf((List<JObj> s, List<JObj> e) pairs)
        {
            return Bridge.FrameFromPosts(pairs.s, pairs.e);
        }

        /// <summary>dict(base, **kw): a copy with some keys set (whole numbers as JSON keeps them).</summary>
        private static JObj With(JObj basis, params (string key, object value)[] kw)
        {
            var d = new JObj(basis);
            foreach (var item in kw)
                d[item.key] = item.value is int ? (long)(int)item.value : item.value;
            return d;
        }

        /// <summary>
        /// design(**kw): the geometry tests run the chords to the posts' outer
        /// faces (as the drawing measures); the trusses are always on the post
        /// centres.
        /// </summary>
        private static JObj Design(params (string key, object value)[] kw)
        {
            var d = new JObj
            {
                { "panel_mode", "count" }, { "panels", 4L }, { "truss", "warren_verticals" }, { "chord_extension_m", 0.1 },
                { "brace_end_offset_m", 0.0 }, { "bottom_chord_offset_m", 0.0 }, { "bottom_chord_cutback_m", 0.0 },
                { "top_chord_cutback_m", 0.0 },
            };
            return Bridge.NormalizeDesign(With(d, kw));
        }

        private static int Count(IEnumerable<Bridge.Member> mems, string role, string side = null)
        {
            return mems.Count(m => m.Role == role && (side == null || m.Side == side));
        }

        private static Bridge.Member ByKey(IEnumerable<Bridge.Member> mems, string key)
        {
            return mems.Where(m => m.Key == key).ToList()[0];
        }

        private static readonly Bridge.Frame FRAME = FrameOf(Posts());

        /// <summary>assertAlmostEqual(first, second, places=7): equal, or the difference rounds to 0.</summary>
        private static void Almost(double first, double second, int places = 7)
        {
            if (first == second) return;
            double diff = Math.Abs(first - second);
            Assert.True(Py.Round(diff, places) == 0.0,
                        Py.Fmt("{0!r} != {1!r} within {2} places", first, second, places));
        }

        private static JArr Arr(params object[] items)
        {
            var a = new JArr();
            foreach (object x in items) a.Add(x is int ? (long)(int)x : x);
            return a;
        }

        /// <summary>{"start_ids": [a, b], "end_ids": [c, d]}</summary>
        private static JObj Source(object a, object b, object c, object d)
        {
            return new JObj { { "start_ids", Arr(a, b) }, { "end_ids", Arr(c, d) } };
        }

        // ---------------------------------------------------------------
        // class Design
        // ---------------------------------------------------------------

        [Fact]
        public void Design_defaults()
        {
            JObj d = Bridge.NormalizeDesign(new JObj());
            Assert.Equal("warren", d["truss"]);
            Assert.Equal(2.5, d["panel_length_m"]);
            Assert.Null(d["level_start_m"]);
            Assert.Null(d["height_m"]);
            Assert.Equal("centre", d["truss_plane"]);
            Assert.Equal("zigzag", d["bracing"]);
            Assert.False((bool)d["end_posts"]);
            Assert.Equal(1L, d["stiffeners_across"]);
            JObj d2 = Bridge.NormalizeDesign(new JObj
            {
                { "height_m", "2.5" }, { "plan_bays", "6" }, { "split_x", 1L }, { "top_chord_split_m", "6" },
            });
            Assert.Equal(2.5, d2["height_m"]);
            Assert.Equal(6L, d2["plan_bays"]);
            Assert.Equal(true, d2["split_x"]);
            Assert.Equal(6.0, d2["top_chord_split_m"]);
        }

        [Fact]
        public void Design_refusals()
        {
            var bads = new[]
            {
                new JObj { { "truss", "bowstring" } }, new JObj { { "bracing", "k" } },
                new JObj { { "brace_end_offset_m", -1L } },
                new JObj { { "panel_length_m", 0L } }, new JObj { { "height_m", 0L } }, new JObj { { "panels", "many" } },
                new JObj { { "floor_thickness_m", -1L } }, new JObj { { "bottom_chord_split_m", -2L } },
            };
            foreach (JObj bad in bads)
                Assert.Throws<ValueError>(() => Bridge.NormalizeDesign(bad));
        }

        // ---------------------------------------------------------------
        // class Frame
        // ---------------------------------------------------------------

        [Fact]
        public void Frame_from_posts()
        {
            Bridge.Frame f = FRAME;
            Almost(f.Span, 20.0);
            Almost(f.TL, 1.5);
            Almost(f.TR, -1.5);
            Almost(f.PostSize, 0.2);
            Almost(f.PostHeight, 2.3);
            Assert.Equal((10.0, 12.0), (f.Z0, f.Z1));
            Almost(f.Gradient, 0.1);
            Assert.Equal((0.0, 0.0), f.Origin);
            Almost(f.Angle, 0.0);
        }

        /// <summary>
        /// The pair midpoints are the deck centreline; posts need not be
        /// symmetric about anything else.
        /// </summary>
        [Fact]
        public void Frame_midpoints_give_centreline_and_direction()
        {
            var s = new List<JObj> { Post(-1.0, 0.0, 10.0, 12.0), Post(2.0, 0.0, 10.0, 12.0) };       // midpoint x = 0.5
            var e = new List<JObj> { Post(-1.0, 20.0, 10.0, 12.0), Post(2.0, 20.0, 10.0, 12.0) };     // midpoint x = 0.5
            Bridge.Frame f = Bridge.FrameFromPosts(s, e);
            Assert.Equal((0.5, 0.0), f.Origin);
            Almost(f.Span, 20.0);
            Almost(f.Angle, Math.PI / 2);        // runs north
            Almost(f.TL, 1.5);
            Almost(f.TR, -1.5);
            var w = Bridge.ToWorld(f, 10.0, 1.5, 0.0);
            Almost(w.x, -1.0);                         // left of north is west
            Almost(w.y, 10.0);
            Almost(w.z, 10.0);
            Almost(Bridge.ToWorld(f, 20.0, 0.0, 0.0).z, 10.0);
            var corners = Bridge.DeckProfile(Design(), f);
            List<double> ts = corners.Select(c => Py.Round(c.t, 6)).Distinct().OrderBy(t => t).ToList();
            Almost(ts[0], -ts[1]);                   // deck centred on the midpoints
        }

        [Fact]
        public void Frame_refusals()
        {
            Assert.Throws<ValueError>(() => Bridge.FrameFromPosts(
                new List<JObj> { Post(0, 1, 0, 2) }, new List<JObj> { Post(5, 1, 0, 2), Post(5, -1, 0, 2) }));
            Assert.Throws<ValueError>(() => Bridge.FrameFromPosts(
                new List<JObj> { Post(0, 1, 0, 2), Post(0, 1, 0, 2) }, new List<JObj> { Post(5, 1, 0, 2), Post(5, -1, 0, 2) }));
            Assert.Throws<ValueError>(() => FrameOf(Posts(span: 0.0)));
        }

        [Fact]
        public void Frame_planes_and_height()
        {
            JObj d = Design();
            Assert.Equal((1.5, -1.5), Bridge.Planes(d, FRAME));                        // always the post centres
            Assert.Equal((1.5, -1.5), Bridge.Planes(Design(("truss_plane", "inside")), FRAME));
            Assert.Equal((1.5, -1.5), Bridge.Planes(Design(("truss_plane", "outside")), FRAME));
            Assert.Equal("centre", Bridge.NormalizeDesign(new JObj { { "truss_plane", "outside" } })["truss_plane"]);
            Almost(Bridge.Height(d, FRAME), 2.3);
            Almost(Bridge.Height(Design(("height_m", 1.8)), FRAME), 1.8);
            // a typed height is the truss height from the bottom chord line, so the
            // frame moves with the chords; blank keeps the top chord at the post top
            Almost(Bridge.Height(Design(("height_m", 1.8), ("bottom_chord_offset_m", -0.1)), FRAME), 1.7);
            Almost(Bridge.TrussHeight(Design(("height_m", 1.8), ("bottom_chord_offset_m", -0.1)), FRAME), 1.8);
            Almost(Bridge.Height(Design(("bottom_chord_offset_m", -0.1)), FRAME), 2.3);
            Almost(Bridge.TrussHeight(Design(("bottom_chord_offset_m", -0.1)), FRAME), 2.4);
        }

        [Fact]
        public void Frame_from_points_helper()
        {
            Bridge.Frame f = Bridge.FrameFromPoints((0.0, 0.0, 5.0), (0.0, 10.0, 6.0), width: 4.0);
            Almost(f.Span, 10.0);
            Almost(f.TL, 2.0);
            Almost(f.Angle, Math.PI / 2);
        }

        // ---------------------------------------------------------------
        // class Layout
        // ---------------------------------------------------------------

        [Fact]
        public void Layout_chords_and_deck_extents()
        {
            Bridge.SpanLayout lay = Bridge.Layout(Design(), FRAME);
            Almost(lay.S0, -0.1);              // outer face of the posts
            Almost(lay.S1, 20.1);
            Assert.Equal(4, lay.N);
            Almost(lay.D0, 0.0);               // bays between the side frames' end nodes,
            Almost(lay.D1, 20.0);              // on the post centrelines
            Assert.Equal((0.0, 20.0, 20.0), (lay.R0, lay.R1, lay.Run));
            Assert.Equal(4, lay.Bays);
            Assert.Equal(5, lay.Stations.Count);
            Bridge.SpanLayout lay2 = Bridge.Layout(
                Design(("chord_extension_m", 0.0), ("plan_bays", 10), ("deck_clearance_m", 0.0)), FRAME);
            Almost(lay2.S0, 0.0);
            Assert.Equal(10, lay2.Bays);
            Almost(lay2.D0, 0.0);                 // bays always start at the post centreline
            Bridge.SpanLayout lay3 = Bridge.Layout(Design(("panel_mode", "length"), ("panel_length_m", 1.92)), FRAME);
            Assert.Equal(10, lay3.N);                      // 20.0 / 1.92 = 10.4 -> 10
        }

        [Fact]
        public void Layout_pieces()
        {
            Assert.Equal(new List<(double, double)> { (0.0, 20.0) }, Bridge.Pieces(0.0, 20.0, 0.0));
            Assert.Equal(new List<(double, double)> { (0.0, 20.0) }, Bridge.Pieces(0.0, 20.0, 25.0));
            var ps = Bridge.Pieces(0.0, 20.0, 6.0);
            Assert.Equal(4, ps.Count);
            Almost(ps[0].b, 5.0);
            Almost(ps[ps.Count - 1].b, 20.0);
            Assert.Equal(2, Bridge.Pieces(0.0, 12.0, 6.0).Count);
        }

        // ---------------------------------------------------------------
        // class Members
        // ---------------------------------------------------------------

        [Fact]
        public void Members_trusses_sit_on_the_planes()
        {
            List<Bridge.Member> mems = Bridge.Members(Design(("truss", "pratt")), FRAME);
            Assert.Equal(2, Count(mems, "top_chord"));
            Assert.Equal(2, Count(mems, "bottom_chord"));
            Assert.Equal(0, Count(mems, "end_post"));           // the posts are there already
            Assert.Equal(6, Count(mems, "vertical"));
            Assert.Equal(8, Count(mems, "diagonal"));
            Bridge.Member top = ByKey(mems, "top_chord:L:0:0");
            Almost(top.P1.Item2, 1.5);                // on the post centre
            Almost(top.P1.Item3, 2.3);                // post height
            Almost(top.P1.Item1, -0.1);
            Bridge.Member bot = ByKey(mems, "bottom_chord:R:0:0");
            Almost(bot.P1.Item2, -1.5);
            Almost(bot.P1.Item3, 0.0);
            Assert.Equal("top", top.Zjust);                    // the truss height is to the top of steel
            List<Bridge.Member> withPosts = Bridge.Members(Design(("end_posts", true), ("truss", "warren")), FRAME);
            Assert.Equal(4, Count(withPosts, "end_post"));
            Assert.Equal(0, Count(withPosts, "vertical"));
        }

        /// <summary>
        /// 22500 span, 2500 panels, top nodes at 1250 + k * 2500, 1800 high,
        /// diagonals at 55 degrees - the drawing.
        /// </summary>
        [Fact]
        public void Members_warren_as_drawn()
        {
            Bridge.Frame f = FrameOf(Posts(span: 22.5, h: 1.8, size: 0.0, z0: 10.0, z1: 10.0));   // level, as drawn
            JObj d = Design(("truss", "warren"), ("panel_mode", "length"), ("panel_length_m", 2.5),
                            ("chord_extension_m", 0.0), ("deck_clearance_m", 0.0));
            List<Bridge.Member> mems = Bridge.Members(d, f);
            Bridge.SpanLayout lay = Bridge.Layout(d, f);
            Assert.Equal(9, lay.N);
            Assert.Equal(0, Count(mems, "vertical"));
            List<Bridge.Member> diags = mems.Where(m => m.Role == "diagonal" && m.Side == "L").ToList();
            Assert.Equal(18, diags.Count);
            Assert.Equal((0.0, 0.0), (diags[0].P1.Item1, diags[0].P1.Item3));
            Almost(diags[0].P2.Item1, 1.25);
            Almost(diags[0].P2.Item3, 1.8);
            Almost(diags[1].P2.Item1, 2.5);
            Almost(diags[1].P2.Item3, 0.0);
            double angle = Py.Degrees(Math.Atan2(1.8, 1.25));
            Almost(angle, 55.2, places: 1);
            List<double> tops = diags.Where(m => m.P2.Item3 > 1.0).Select(m => Py.Round(m.P2.Item1, 6))
                                     .Distinct().OrderBy(t => t).ToList();
            Assert.Equal(new[] { 1.25, 3.75, 6.25 }, tops.Take(3));
            List<Bridge.Member> withv = Bridge.Members(
                Design(("truss", "warren_verticals"), ("panel_mode", "length"), ("panel_length_m", 2.5),
                       ("chord_extension_m", 0.0)), f);
            Assert.Equal(8 + 9, Count(withv, "vertical", "L"));        // bottom nodes + top nodes
        }

        [Fact]
        public void Members_piece_list()
        {
            // typed lengths from the start; the None piece takes the rest
            Assert.Equal(new List<(double, double)> { (0.0, 6.0), (6.0, 20.0) },
                         Bridge.PieceSpans(0.0, 20.0, new double?[] { 6.0, null }));
            var sp = Bridge.PieceSpans(0.0, 20.0, new double?[] { 6.0, null, 4.0 });
            Assert.Equal(3, sp.Count);
            Almost(sp[1].a, 6.0);
            Almost(sp[1].b, 16.0);
            Almost(sp[2].b, 20.0);
            Assert.Equal(new List<(double, double)> { (0.0, 15.0), (15.0, 20.0) },
                         Bridge.PieceSpans(0.0, 20.0, new double?[] { null, 5.0 }));
            Assert.Equal(Bridge.Pieces(0.0, 20.0, 6.0),
                         Bridge.PieceSpans(0.0, 20.0, new double?[0], 6.0));   // legacy equal pieces
            Assert.Throws<ValueError>(() => Bridge.PieceSpans(0.0, 20.0, new double?[] { 12.0, 8.0, null }));
            // normalising: the last piece is the variable one unless another is marked
            JObj d = Bridge.NormalizeDesign(new JObj
            {
                { "top_chord_pieces", Arr(6, 6) }, { "bottom_chord_pieces", Arr(null, 5.0) },
            });
            Assert.Equal(new object[] { 6.0, 6.0, null }, (JArr)d["top_chord_pieces"]);
            Assert.Equal(new object[] { null, 5.0 }, (JArr)d["bottom_chord_pieces"]);
            Assert.Empty((JArr)Bridge.NormalizeDesign(new JObj { { "top_chord_pieces", Arr(new object[] { null }) } })["top_chord_pieces"]);
            Assert.Throws<ValueError>(() => Bridge.NormalizeDesign(new JObj { { "top_chord_pieces", Arr(null, null, 3.0) } }));
            Assert.Throws<ValueError>(() => Bridge.NormalizeDesign(new JObj { { "top_chord_pieces", Arr(0, 3.0) } }));
        }

        /// <summary>The plan braces as undirected segments, so a mirrored piece compares equal to the original.</summary>
        private static List<((double, double), (double, double))> Braces(params (string key, object value)[] kw)
        {
            var res = new List<((double, double), (double, double))>();
            foreach (Bridge.Member m in Bridge.Members(Design(kw), FRAME))
            {
                if (m.Role != "bracing") continue;
                (double, double) a = (Py.Round(m.P1.Item1, 6), Py.Round(m.P1.Item2, 6));
                (double, double) b = (Py.Round(m.P2.Item1, 6), Py.Round(m.P2.Item2, 6));
                res.Add(a.CompareTo(b) <= 0 ? (a, b) : (b, a));
            }
            res.Sort();
            return res;
        }

        [Fact]
        public void Members_mirror_plan_bracing()
        {
            List<Bridge.Member> basis = Bridge.Members(Design(("plan_bays", 5)), FRAME);            // odd: a single-bay diagonal at the end
            List<double> st = Bridge.Layout(Design(("plan_bays", 5)), FRAME).Stations;
            Bridge.Member first = ByKey(basis, "bracing:C:0:0");
            Almost(first.P1.Item1, st[0]);
            Almost(first.P1.Item2, 1.5);              // starts on the left side beam
            // across: the same stations, the sides swapped
            Bridge.Member across = ByKey(Bridge.Members(Design(("plan_bays", 5), ("brace_mirror_across", true)), FRAME),
                                         "bracing:C:0:0");
            Almost(across.P1.Item1, st[0]);
            Almost(across.P1.Item2, -1.5);
            // along: end for end - the first diagonal now starts at the far end and
            // the single-bay piece moves to the start
            List<Bridge.Member> along = Bridge.Members(Design(("plan_bays", 5), ("brace_mirror_span", true)), FRAME);
            Almost(ByKey(along, "bracing:C:0:0").P1.Item1, st[st.Count - 1]);
            Bridge.Member single = ByKey(along, "bracing:C:2:0");
            Assert.Equal(new[] { Py.Round(st[0], 6), Py.Round(st[1], 6) },
                         new[] { Py.Round(single.P1.Item1, 6), Py.Round(single.P2.Item1, 6) }.OrderBy(x => x));
            // every brace still runs cross beam to cross beam
            foreach (Bridge.Member m in along)
            {
                if (m.Role == "bracing")
                {
                    Assert.Contains(st, s => Math.Abs(m.P1.Item1 - s) < 1e-9);
                    Assert.Contains(st, s => Math.Abs(m.P2.Item1 - s) < 1e-9);
                }
            }
            // both = a half turn; twice the same mirror = the original
            var both = Braces(("plan_bays", 5), ("brace_mirror_span", true), ("brace_mirror_across", true));
            Assert.NotEqual(Braces(("plan_bays", 5)), both);
            Assert.Equal(Braces(("plan_bays", 5)).Count, both.Count);
            JObj d = Bridge.NormalizeDesign(new JObj());
            Assert.False((bool)d["brace_mirror_span"]);
            Assert.False((bool)d["brace_mirror_across"]);
            // the X is symmetric both ways: mirroring leaves it as it was
            Assert.Equal(Braces(("bracing", "x")),
                         Braces(("bracing", "x"), ("brace_mirror_span", true), ("brace_mirror_across", true)));
        }

        [Fact]
        public void Members_bottom_chord_cutback()
        {
            // the bottom chords stop the cutback short of the post faces at each
            // end; the top chords, the diagonals and the cross beams do not move
            JObj d = Design(("bottom_chord_cutback_m", 0.01));
            Assert.Equal((-0.1 + 0.01, 20.1 - 0.01), Bridge.ChordExtent(d, FRAME, "bottom_chord"));
            Assert.Equal((-0.1, 20.1), Bridge.ChordExtent(d, FRAME, "top_chord"));
            List<Bridge.Member> mems = Bridge.Members(d, FRAME);
            Bridge.Member bc = ByKey(mems, "bottom_chord:L:0:0");
            Almost(bc.P1.Item1, -0.09);
            Almost(bc.P2.Item1, 20.09);
            Almost(ByKey(mems, "top_chord:L:0:0").P1.Item1, -0.1);
            Almost(ByKey(mems, "crossbeam:C:0:0").P1.Item1, 0.0);
            // typed pieces are measured within the cut-back chord: the variable piece takes the rest
            List<Bridge.Member> p = Bridge.Members(
                Design(("bottom_chord_cutback_m", 0.01), ("bottom_chord_pieces", Arr(6.0, null))), FRAME);
            Almost(ByKey(p, "bottom_chord:L:0:0").P2.Item1, -0.09 + 6.0);
            Almost(ByKey(p, "bottom_chord:L:1:0").P2.Item1, 20.09);
            Almost((double)Bridge.NormalizeDesign(new JObj())["bottom_chord_cutback_m"], 0.01);   // 10 mm by default
            Assert.Throws<ValueError>(() => Bridge.NormalizeDesign(new JObj { { "bottom_chord_cutback_m", -0.01 } }));
        }

        [Fact]
        public void Members_top_chord_cutback_and_free_ends()
        {
            JObj d = Design(("top_chord_cutback_m", 0.02), ("bottom_chord_cutback_m", 0.01));
            Assert.Equal((-0.1 + 0.02, 20.1 - 0.02), Bridge.ChordExtent(d, FRAME, "top_chord"));
            List<Bridge.Member> mems = Bridge.Members(d, FRAME);
            Bridge.Member tc = ByKey(mems, "top_chord:L:0:0");
            Almost(tc.P1.Item1, -0.08);
            Almost(tc.P2.Item1, 20.08);
            Almost(ByKey(mems, "bottom_chord:L:0:0").P1.Item1, -0.09);
            Almost((double)Bridge.NormalizeDesign(new JObj())["top_chord_cutback_m"], 0.01);
            // Revit is told not to join the chords' outer ends (at the posts); splices keep their joins
            Assert.Equal(new[] { 0, 1 }, tc.FreeEnds);                 // one piece: both ends at posts
            List<Bridge.Member> split = Bridge.Members(Design(("top_chord_pieces", Arr(6.0, null, 6.0))), FRAME);
            Assert.Equal(new[] { 0 }, ByKey(split, "top_chord:L:0:0").FreeEnds);
            Assert.Equal(new int[0], ByKey(split, "top_chord:L:1:0").FreeEnds);
            Assert.Equal(new[] { 1 }, ByKey(split, "top_chord:R:2:0").FreeEnds);
            Assert.Null(ByKey(split, "crossbeam:C:1:0").FreeEnds);
            Assert.Throws<ValueError>(() => Bridge.NormalizeDesign(new JObj { { "top_chord_cutback_m", -0.01 } }));
        }

        [Fact]
        public void Members_end_diagonals_end_on_their_nodes()
        {
            // the diagonal ends at the two end nodes - on the post centrelines - are
            // marked so Revit does not join them to the posts, and cut back; no
            // other end is
            foreach (var (truss, nEnds) in new[] { ("warren", 4), ("pratt", 4), ("howe", 4), ("x", 8) })
            {
                JObj d = Design(("truss", truss), ("brace_end_offset_m", 0.15));
                List<Bridge.Member> mems = Bridge.Members(d, FRAME);
                var flagged = new List<(string, int)>();
                foreach (Bridge.Member m in mems)
                {
                    if (m.Role != "diagonal" || m.FreeEnds == null) continue;
                    foreach (int k in m.FreeEnds)
                    {
                        var p = k == 0 ? m.P1 : m.P2;
                        Assert.Contains(p.Item1, new[] { 0.0, 20.0 });
                        Assert.Contains(k, m.EndCuts.Select(cut => cut.end));
                        flagged.Add((m.Key, k));
                    }
                }
                Assert.True(nEnds == flagged.Count, truss);               // both end nodes, both sides
            }
            List<Bridge.Member> warren = Bridge.Members(Design(("truss", "warren")), FRAME);
            Assert.Equal(new[] { 0 }, ByKey(warren, "diagonal:L:0:0").FreeEnds);
            Assert.Equal(new[] { 1 }, ByKey(warren, "diagonal:L:3:1").FreeEnds);
            Assert.Null(ByKey(warren, "diagonal:L:1:0").FreeEnds);
        }

        [Fact]
        public void Members_resize_variable_piece()
        {
            // the change is taken equally from the pieces either side
            Assert.Equal(new double?[] { 5.5, null, 3.5 }, Bridge.ResizeVariable(new double?[] { 6.0, null, 4.0 }, 20.0, 11.0));
            // a longer variable gives back equally
            Assert.Equal(new double?[] { 7.0, null, 5.0 }, Bridge.ResizeVariable(new double?[] { 6.0, null, 4.0 }, 20.0, 8.0));
            // one side short: cut to 500, the other side takes the rest
            List<double?> r = Bridge.ResizeVariable(new double?[] { 6.0, null, 0.8 }, 20.0, 14.2);       // variable 13.2 -> 14.2
            Almost(r[2].Value, 0.5);
            Almost(r[0].Value, 6.0 - 0.7);
            Assert.Null(r[1]);
            // at a chord end there is one neighbour, which takes it all
            Assert.Equal(new double?[] { null, 3.0, 5.0 }, Bridge.ResizeVariable(new double?[] { null, 5.0, 5.0 }, 20.0, 12.0));
            Assert.Equal(new double?[] { 5.0, 6.0, null }, Bridge.ResizeVariable(new double?[] { 5.0, 5.0, null }, 20.0, 9.0));
            // the variable comes out at exactly the typed length
            var sp = Bridge.PieceSpans(0.0, 20.0, Bridge.ResizeVariable(new double?[] { 3.0, 2.0, null, 4.0, 1.5 }, 20.0, 10.0));
            Almost(sp[2].b - sp[2].a, 10.0);
            Almost(sp[0].b - sp[0].a, 3.0);           // pieces not next to it are left alone
            Almost(sp[4].b - sp[4].a, 1.5);
            Assert.Throws<ValueError>(() => Bridge.ResizeVariable(new double?[] { 1.0, null, 1.0 }, 10.0, 9.5));   // neighbours can give 1.0 at most
            Assert.Throws<ValueError>(() => Bridge.ResizeVariable(new double?[] { 6.0, null, 4.0 }, 20.0, 0.3));   // below the minimum
            Assert.Throws<ValueError>(() => Bridge.ResizeVariable(new double?[] { 6.0, 4.0 }, 10.0, 5.0));         // no variable piece
        }

        [Fact]
        public void Members_variable_piece_stretches()
        {
            List<Bridge.Member> mems = Bridge.Members(
                Design(("top_chord_pieces", Arr(6.0, null)), ("bottom_chord_pieces", Arr(null, 4.0, 4.0))), FRAME);
            Assert.Equal(2, Count(mems, "top_chord", "L"));
            Bridge.Member t0 = ByKey(mems, "top_chord:L:0:0"), t1 = ByKey(mems, "top_chord:L:1:0");
            Almost(t0.P1.Item1, -0.1);
            Almost(t0.P2.Item1, 5.9);
            Almost(t1.P2.Item1, 20.1);
            Assert.Equal(3, Count(mems, "bottom_chord", "L"));
            Bridge.Member b0 = ByKey(mems, "bottom_chord:L:0:0");
            Almost(b0.P2.Item1, 20.1 - 8.0);             // the first piece is the variable one here
            // the posts move apart: the typed pieces keep their lengths, the variable piece stretches
            var far = Bridge.Members(
                Design(("top_chord_pieces", Arr(6.0, null)), ("bottom_chord_pieces", Arr(null, 4.0, 4.0))),
                FrameOf(Posts(span: 25.0)));
            Almost(ByKey(far, "top_chord:L:0:0").P2.Item1, 5.9);
            Almost(ByKey(far, "top_chord:L:1:0").P2.Item1, 25.1);
            Almost(ByKey(far, "bottom_chord:L:0:0").P2.Item1, 25.1 - 8.0);
            Almost(ByKey(far, "bottom_chord:L:2:0").P1.Item1, 25.1 - 4.0);
            Assert.Throws<ValueError>(() => Bridge.Members(Design(("top_chord_pieces", Arr(15.0, 10.0, null))), FRAME));
        }

        [Fact]
        public void Members_split_chords()
        {
            List<Bridge.Member> mems = Bridge.Members(Design(("top_chord_split_m", 6.0), ("bottom_chord_split_m", 12.0)), FRAME);
            Assert.Equal(4, Count(mems, "top_chord", "L"));       // 20.2 / 6 -> 4 pieces of 5.05
            Assert.Equal(2, Count(mems, "bottom_chord", "L"));
            Bridge.Member t1 = ByKey(mems, "top_chord:L:1:0");
            Almost(t1.P1.Item1, -0.1 + 5.05);
            Almost(t1.P2.Item1, -0.1 + 10.1);
            Bridge.Member b1 = ByKey(mems, "bottom_chord:L:1:0");
            Almost(b1.P1.Item1, -0.1 + 10.1);
            Almost(b1.P2.Item1, 20.1);
        }

        [Fact]
        public void Members_plan_members_sit_under_the_floor()
        {
            List<Bridge.Member> mems = Bridge.Members(Design(("floor_thickness_m", 0.15), ("deck_top_offset_m", 0.0)), FRAME);
            Bridge.Member cb = ByKey(mems, "crossbeam:C:0:0");
            Almost(cb.P1.Item1, 0.0);                 // on the first frame node (the post centreline)
            Almost(cb.P1.Item2, 1.4);                 // within the post footprint: between the inner faces
            Almost(cb.P2.Item2, -1.4);
            Bridge.Member cb1 = ByKey(mems, "crossbeam:C:1:0");
            Almost(cb1.P1.Item2, 1.5);                // the rest between the truss planes (post centres)
            Almost(cb1.P2.Item2, -1.5);
            Almost(cb.P1.Item3, -0.15);
            Assert.Equal("top", cb.Zjust);
            Assert.Equal("beam", cb.Stype);
            Assert.Equal(5, Count(mems, "crossbeam"));
            // the default: one diagonal at a time over two bays, side beam to side
            // beam, alternating - the drawing - always cut at the cross beam it
            // crosses, the two pieces meeting on it mid-width
            Assert.Equal(4, Count(mems, "bracing"));
            Bridge.Member br = ByKey(mems, "bracing:C:0:0");
            Almost(br.P1.Item1, 0.0);
            Almost(br.P1.Item2, 1.5);
            Almost(br.P2.Item1, 20.0 / 4.0);           // on the first cross beam
            Almost(br.P2.Item2, 0.0);
            Bridge.Member brb = ByKey(mems, "bracing:C:0:1");
            Almost(brb.P2.Item1, 20.0 / 2.0);          // two bays on
            Almost(brb.P2.Item2, -1.5);
            Bridge.Member br2 = ByKey(mems, "bracing:C:1:0");
            Almost(br2.P1.Item2, -1.5);                // alternates
            Almost(ByKey(mems, "bracing:C:1:1").P2.Item2, 1.5);
            Almost(br.P1.Item3, 0.0);                 // at the bottom chords' centre (no depth known here)
            Assert.Equal(("centre", "brace"), (br.Zjust, br.Stype));
            Assert.Equal(4, Count(Bridge.Members(Design(("split_x", false)), FRAME), "bracing"));   // the flag is for the X only
            // an odd number of bays: the last diagonal takes the bay that is left
            List<Bridge.Member> odd = Bridge.Members(Design(("plan_bays", 5)), FRAME);
            Assert.Equal(5, Count(odd, "bracing"));                // 2 + 2 + 1 pieces
            Almost(ByKey(odd, "bracing:C:2:0").P2.Item1, 20.0);
            List<Bridge.Member> one = Bridge.Members(Design(("brace_bays", 1)), FRAME);
            Assert.Equal(4, Count(one, "bracing"));
            Almost(ByKey(one, "bracing:C:1:0").P1.Item2, -1.5);
            List<Bridge.Member> x = Bridge.Members(Design(("bracing", "x"), ("split_x", false)), FRAME);
            Assert.Equal(8, Count(x, "bracing"));                  // X in 4 bays
            List<Bridge.Member> split = Bridge.Members(Design(("bracing", "x"), ("split_x", true)), FRAME);
            Assert.Equal(16, Count(split, "bracing"));
            var mid = ByKey(split, "bracing:C:0:0").P2;
            Almost(mid.Item1, 20.0 / 8.0);              // the X centre of the first bay
            Almost(mid.Item2, 0.0);
            Assert.Equal(0, Count(Bridge.Members(Design(("bracing", "none")), FRAME), "bracing"));
            Assert.Equal(1L, Bridge.NormalizeDesign(new JObj { { "brace_bays", 0L } })["brace_bays"]);
            List<Bridge.Member> more = Bridge.Members(Design(("plan_bays", 8)), FRAME);
            Assert.Equal(9, Count(more, "crossbeam"));
        }

        [Fact]
        public void Members_stiffeners_and_railings()
        {
            JObj d = Design(("stiffener_mode", "count"), ("stiffeners_across", 2), ("stiffener_gap_m", 0.1),
                            ("types", new JObj { { "railing", "77" } }), ("railing_inset_m", 0.1), ("floor_thickness_m", 0.15));
            List<Bridge.Member> mems = Bridge.Members(d, FRAME);
            List<Bridge.Member> st = mems.Where(m => m.Role == "stiffener").ToList();
            Assert.Equal(8, st.Count);                               // 2 per bay x 4 bays
            Almost(st[0].P1.Item1, 0.1);                // gap from the first cross beam at 0
            Almost(st[0].P1.Item3, -0.15);
            var deck = Bridge.DeckExtent(d, FRAME);
            double tR = deck.tRight, tL = deck.tLeft;
            Almost(tL, 1.39);                          // inner face of the post less clearance
            Almost(tR, -1.39);
            Almost(st[0].P1.Item2, tL - (tL - tR) / 3.0);   // count mode: spread across the deck
            Assert.Equal("stiffener", st[0].Stype);
            List<Bridge.Member> rails = mems.Where(m => m.Role == "railing").ToList();
            Assert.Equal(2, rails.Count);
            Almost(rails[0].P1.Item2, 1.29);
            Almost(rails[0].P1.Item3, 0.0);
            Assert.Equal(0, Count(Bridge.Members(Design(("stiffener_mode", "count"), ("stiffeners_across", 0)), FRAME), "stiffener"));
            Assert.Equal(0, Count(Bridge.Members(Design(), FRAME), "railing"));      // no railing type
        }

        [Fact]
        public void Members_stiffener_spacing()
        {
            // 3.3 m between post centres: a 3.08 m deck inside them -> at 500 six
            // lines exactly 0.5 m apart, centred on the floor, so 0.5 m in from the
            // side beam centres when those are on the outside faces (the drawing)
            Bridge.Frame fr = FrameOf(Posts(width: 3.3));
            List<double> lines = Bridge.StiffenerPositions(Design(("stiffener_spacing_m", 0.5)), fr);
            Assert.Equal(6, lines.Count);
            Almost(lines[0], 1.25);
            Almost(lines[lines.Count - 1], -1.25);
            for (int i = 0; i + 1 < lines.Count; i++)
                Almost(lines[i] - lines[i + 1], 0.5);
            Almost(lines.Sum(), 0.0);                                   // centred
            // the 2.78 m deck of FRAME: five lines fit at 500 with at least half a
            // spacing to each edge, centred
            lines = Bridge.StiffenerPositions(Design(("stiffener_spacing_m", 0.5)), FRAME);
            Assert.Equal(5, lines.Count);
            Assert.Equal(new[] { 1.0, 0.5, 0.0, -0.5, -1.0 }, lines.Select(t => Py.Round(t, 6)));
            List<double> six = Bridge.StiffenerPositions(Design(("stiffener_spacing_m", 0.45)), FRAME);    // 6.17 -> six
            Assert.Equal(6, six.Count);
            Almost(six[0], 2.5 * 0.45);
            Almost(six[0] - six[1], 0.45);
            List<double> one = Bridge.StiffenerPositions(Design(("stiffener_spacing_m", 2.0)), FRAME);     // one line, on the centreline
            Assert.Equal(new[] { 0.0 }, one.Select(t => Py.Round(t, 6)));
            Assert.Empty(Bridge.StiffenerPositions(Design(("stiffener_spacing_m", 5.0)), FRAME));
            Assert.Empty(Bridge.StiffenerPositions(Design(("stiffener_spacing_m", 0.0)), FRAME));
            List<Bridge.Member> mems = Bridge.Members(Design(("stiffener_spacing_m", 0.5)), fr);
            Assert.Equal(6 * 4, Count(mems, "stiffener"));
            Assert.Equal("spacing", Bridge.NormalizeDesign(new JObj())["stiffener_mode"]);
            Assert.Throws<ValueError>(() => Bridge.NormalizeDesign(new JObj { { "stiffener_mode", "random" } }));
        }

        [Fact]
        public void Members_deck_to_the_post_faces()
        {
            // along the span the deck reaches the outer faces of the posts;
            // across it sits inside them less the clearance
            var corners = Bridge.DeckProfile(Design(), FRAME);
            Almost(corners[0].s, -0.1);
            Almost(corners[0].t, 1.39);
            Almost(corners[2].s, 20.1);
            Almost(corners[2].t, -1.39);
            var inside = Bridge.DeckProfile(Design(("truss_plane", "inside")), FRAME);
            Almost(inside[0].t, 1.4 - 0.01);          // inside the inner truss plane too
            var typed = Bridge.DeckProfile(Design(("deck_end_m", -0.11)), FRAME);  // typed: inside the posts
            Almost(typed[0].s, 0.11);
            Almost(typed[2].s, 19.89);
            Almost(Bridge.DeckProfile(Design(("deck_end_m", 0.0)), FRAME)[0].s, 0.0);
            Almost((double)Bridge.NormalizeDesign(new JObj())["floor_thickness_m"], 0.006);   // a plate deck by default
            Bridge.Deck deck = Bridge.WorldDeck(Design(("deck_top_offset_m", -0.05), ("floor_thickness_m", 0.15)), FRAME);
            Almost(deck.TailTopZ, 10.0 - 0.1 * 0.1 - 0.05);
            Almost(deck.Slope, 0.1);
            Almost(deck.ThicknessM, 0.15);
            Almost(deck.Tail.x, -0.1);
            Almost(deck.Head.x, 20.1);
            // the end cross beams sit on the side frames' end nodes
            List<Bridge.Member> mems = Bridge.Members(Design(), FRAME);
            Almost(ByKey(mems, "crossbeam:C:0:0").P1.Item1, 0.0);
            Almost(ByKey(mems, "crossbeam:C:4:0").P1.Item1, 20.0);
        }

        [Fact]
        public void Members_side_frames_on_the_post_centres()
        {
            // the built-in default: the trusses on the posts' centre points, the
            // chords butting against the posts' inner faces, the end cross beams
            // between the posts' inner faces, stiffeners set out from the centres
            JObj d = Bridge.NormalizeDesign(new JObj { { "panel_mode", "count" }, { "panels", 4L } });
            Assert.Equal("centre", d["truss_plane"]);
            Assert.Equal((1.5, -1.5), Bridge.Planes(d, FRAME));
            Bridge.SpanLayout lay = Bridge.Layout(d, FRAME);
            Almost(lay.S0, 0.1);                   // inner face of the start posts
            Almost(lay.S1, 19.9);
            List<Bridge.Member> mems = Bridge.Members(d, FRAME);
            Almost(ByKey(mems, "top_chord:L:0:0").P1.Item2, 1.5);
            Almost(ByKey(mems, "top_chord:L:0:0").P1.Item1, 0.1 + 0.01);   // the inner face less the 10 mm cutback
            Bridge.Member cb0 = ByKey(mems, "crossbeam:C:0:0");
            Almost(cb0.P1.Item1, 0.0);                // the first node: on the post centreline
            Almost(cb0.P1.Item2, 1.4);                // in the posts' footprint: between their inner faces
            Almost(ByKey(mems, "crossbeam:C:1:0").P1.Item2, 1.5);
            List<double> lines = Bridge.StiffenerPositions(d, FRAME);                 // the 2.78 m deck at 0.5: five lines, centred
            Assert.Equal(5, lines.Count);
            Almost(lines[0], 1.0);
            // typed: alongside the posts the chord runs to the outer face
            Bridge.SpanLayout outside = Bridge.Layout(Bridge.NormalizeDesign(new JObj { { "truss_plane", "outside" } }), FRAME);
            Almost(outside.S0, 0.1);                    // an old "outside" design reads as the centres
            // the plane does not carry over from the last bridge; the default rules
            var reg = new JObj
            {
                { "bridges", new JObj { { "B", new JObj
                    {
                        { "design", new JObj { { "truss_plane", "outside" }, { "truss", "pratt" } } }, { "updated", "x" },
                    } } } },
            };
            Assert.False(Bridge.LatestDesign(reg).ContainsKey("truss_plane"));
        }

        [Fact]
        public void Members_braces_cut_at_every_cross_beam()
        {
            // whatever split_x says, a diagonal over several bays is one piece per
            // bay, the pieces meeting on the cross beams it crosses
            foreach (bool flag in new[] { true, false })
            {
                List<Bridge.Member> mems = Bridge.Members(Design(("split_x", flag), ("brace_bays", 3), ("plan_bays", 6)), FRAME);
                Assert.Equal(6, Count(mems, "bracing"));          // two diagonals x three bays
                Bridge.Member a = ByKey(mems, Py.Fmt("bracing:C:0:{0}", 0));
                Bridge.Member b = ByKey(mems, Py.Fmt("bracing:C:0:{0}", 1));
                Bridge.Member c = ByKey(mems, Py.Fmt("bracing:C:0:{0}", 2));
                Almost(a.P2.Item1, b.P1.Item1);
                Almost(b.P2.Item1, c.P1.Item1);
                Almost(a.P2.Item1, 20.0 / 6.0);        // on the first cross beam
                Almost(a.P2.Item2, 1.5 - 3.0 / 3.0);   // a third of the way across
                Almost(c.P2.Item2, -1.5);
            }
            List<Bridge.Member> x = Bridge.Members(Design(("bracing", "x"), ("split_x", false)), FRAME);
            Assert.Equal(8, Count(x, "bracing"));                  // the X keeps its flag
        }

        [Fact]
        public void Members_diagonal_angle()
        {
            // angle mode: the panel length follows the typed angle and the height,
            // rounded to whole panels; the laid-out angle is reported
            JObj d = Design(("truss", "warren"), ("panel_mode", "angle"), ("brace_angle_deg", 55.0));
            Bridge.SpanLayout lay = Bridge.Layout(d, FRAME);                                 // 20 m post to post, 2.3 m high
            Assert.Equal(6, lay.N);                             // 2 x 2.3 / tan 55 = 3.22 -> 6.21 panels
            Almost(Bridge.BraceAngle(d, FRAME), Py.Degrees(Math.Atan2(2.3, 20.0 / 6.0 / 2.0)));
            Almost(Bridge.Summary(d, FRAME).BraceAngleDeg, Bridge.BraceAngle(d, FRAME));
            JObj steep = Design(("truss", "warren"), ("panel_mode", "angle"), ("brace_angle_deg", 70.0));
            Assert.Equal(12, Bridge.Layout(steep, FRAME).N);        // 2 x 2.3 / tan 70 = 1.67 -> 11.95
            JObj pratt = Design(("truss", "pratt"), ("panel_mode", "angle"), ("brace_angle_deg", 55.0));
            Assert.Equal(12, Bridge.Layout(pratt, FRAME).N);        // 2.3 / tan 55 = 1.61 -> 12.4 -> 12
            Almost(Bridge.BraceAngle(Design(("truss", "warren")), FRAME),
                   Py.Degrees(Math.Atan2(2.3, 20.0 / 4.0 / 2.0)));   // as drawn: from the panels
            Assert.Equal(0.0, Bridge.BraceAngle(Design(("truss", "vierendeel")), FRAME));
            foreach (double bad in new[] { 4.0, 86.0 })
                Assert.Throws<ValueError>(() => Bridge.NormalizeDesign(new JObj { { "brace_angle_deg", bad } }));
        }

        [Fact]
        public void Members_railing_width()
        {
            JObj d = Design(("types", new JObj { { "railing", "77" } }), ("railing_inset_m", 0.1));
            Assert.Equal((1.39 - 0.1, -1.39 + 0.1), Bridge.RailingPositions(d, FRAME));   // deck edges less the inset
            JObj w = Design(("types", new JObj { { "railing", "77" } }), ("railing_width_m", 2.0));
            Assert.Equal((1.0, -1.0), Bridge.RailingPositions(w, FRAME));                 // centred on the centreline
            List<Bridge.Member> rails = Bridge.Members(w, FRAME).Where(m => m.Role == "railing").ToList();
            Assert.Equal(new[] { -1.0, 1.0 }, rails.Select(r => r.P1.Item2).OrderBy(t => t));
            Almost(rails[0].P1.Item1, -0.1);                                // the deck ends
            Almost(rails[0].P2.Item1, 20.1);
            Assert.Null(Bridge.NormalizeDesign(new JObj())["railing_width_m"]);
            Assert.Throws<ValueError>(() => Bridge.NormalizeDesign(new JObj { { "railing_width_m", 0L } }));
        }

        [Fact]
        public void Members_top_nodes_perpendicular_to_the_slope()
        {
            // FRAME rises 2 m over 20 m: each top node is where the perpendicular to
            // the chords from its bottom node meets the top chord, so it sits
            // -(zt - zb) * g / (1 + g^2) along the span from plumb, and the Warren
            // triangles are isosceles to the chord
            double g = 0.1;
            JObj d = Design(("truss", "warren"));
            List<Bridge.Member> mems = Bridge.Members(d, FRAME);
            Bridge.SpanLayout lay = Bridge.Layout(d, FRAME);
            double dtop = -2.3 * g / (1 + g * g);
            Bridge.Member a = ByKey(mems, "diagonal:L:0:0");
            Bridge.Member b = ByKey(mems, "diagonal:L:0:1");
            double mid = (lay.Points[0] + lay.Points[1]) / 2.0;
            Almost(a.P2.Item1, mid + dtop);
            Almost(b.P1.Item1, mid + dtop);
            // in the plane of the slope the two legs are equal
            Func<Bridge.Member, double> leg = m =>
            {
                double ds = m.P2.Item1 - m.P1.Item1;
                double dz = (m.P2.Item3 + g * m.P2.Item1) - (m.P1.Item3 + g * m.P1.Item1);
                return Py.Hypot(ds, dz);
            };
            Almost(leg(a), leg(b));
            // the apex is on the perpendicular from the bottom chord's mid-panel point
            double bx = mid, bz = g * mid;
            double ax = a.P2.Item1, az = a.P2.Item3 + g * a.P2.Item1;
            Almost((ax - bx) * 1.0 + (az - bz) * g, 0.0);              // at right angles to the chord direction (1, g)
            // verticals lean with it; the chords and their ends at the posts do not move
            List<Bridge.Member> p = Bridge.Members(Design(("truss", "pratt")), FRAME);
            Bridge.Member v = ByKey(p, "vertical:L:1:0");
            Almost(v.P2.Item1 - v.P1.Item1, dtop);
            Almost(ByKey(p, "top_chord:L:0:0").P1.Item1, -0.1);
            // level: nothing moves
            var se = Posts(z0: 10.0, z1: 10.0);
            List<Bridge.Member> flat = Bridge.Members(Design(("truss", "warren")), FrameOf(se));
            Bridge.Member fa = ByKey(flat, "diagonal:L:0:0");
            Almost(fa.P2.Item1, (Bridge.Layout(Design(("truss", "warren")), FrameOf(se)).Points[0] +
                                 Bridge.Layout(Design(("truss", "warren")), FrameOf(se)).Points[1]) / 2.0);
        }

        [Fact]
        public void Members_chord_ends_at_the_posts()
        {
            // each chord has its own end at the posts: the face (less its
            // cutback), the post centre, or the far face - the end of the post
            var basis = new JObj
            {
                { "panel_mode", "count" }, { "panels", 4L }, { "bottom_chord_offset_m", 0.0 },
                { "top_chord_cutback_m", 0.01 }, { "bottom_chord_cutback_m", 0.02 },
            };
            JObj d = Bridge.NormalizeDesign(basis);
            Assert.Equal(("face", "face"), ((string)d["top_chord_end"], (string)d["bottom_chord_end"]));
            Assert.Equal((0.1 + 0.01, 20.0 - 0.1 - 0.01), Bridge.ChordExtent(d, FRAME, "top_chord"));
            Assert.Equal((0.1 + 0.02, 20.0 - 0.1 - 0.02), Bridge.ChordExtent(d, FRAME, "bottom_chord"));
            JObj mix = Bridge.NormalizeDesign(With(basis, ("top_chord_end", "outer"), ("bottom_chord_end", "centre")));
            Assert.Equal((-0.1, 20.1), Bridge.ChordExtent(mix, FRAME, "top_chord"));          // to the end of the post
            Assert.Equal((0.0, 20.0), Bridge.ChordExtent(mix, FRAME, "bottom_chord"));        // to the middle
            List<Bridge.Member> mems = Bridge.Members(mix, FRAME);
            Almost(ByKey(mems, "top_chord:L:0:0").P1.Item1, -0.1);
            Almost(ByKey(mems, "bottom_chord:R:0:0").P2.Item1, 20.0);
            Assert.Equal(new[] { 0, 1 }, ByKey(mems, "top_chord:L:0:0").FreeEnds);         // still no Revit joins there
            // typed pieces follow the chord's own ends: the variable piece takes the rest
            List<Bridge.Member> pc = Bridge.Members(
                Bridge.NormalizeDesign(With(basis, ("top_chord_end", "outer"), ("top_chord_pieces", Arr(6.0, null)))), FRAME);
            Almost(ByKey(pc, "top_chord:L:0:0").P2.Item1, -0.1 + 6.0);
            Almost(ByKey(pc, "top_chord:L:1:0").P2.Item1, 20.1);
            // the diagonals, cross beams and deck do not move with the chord ends
            foreach (string k in new[] { "diagonal:L:0:0", "crossbeam:C:0:0" })
                Assert.Equal(ByKey(Bridge.Members(d, FRAME), k).P1, ByKey(mems, k).P1);
            // an older design's typed extension still sets both
            JObj old = Bridge.NormalizeDesign(With(basis, ("chord_extension_m", 0.05), ("top_chord_end", "outer")));
            Assert.Equal((-0.05 + 0.01, 20.05 - 0.01), Bridge.ChordExtent(old, FRAME, "top_chord"));
            Assert.Throws<ValueError>(() => Bridge.NormalizeDesign(With(basis, ("top_chord_end", "middle"))));
        }

        /// <summary>sec(x, y, a, b): a along x (the span here), b along y.</summary>
        private static JArr Sec(double x, double y, double a, double b)
        {
            return Arr(Arr(x - a / 2, y - b / 2), Arr(x + a / 2, y - b / 2), Arr(x + a / 2, y + b / 2), Arr(x - a / 2, y + b / 2));
        }

        [Fact]
        public void Members_post_sizes_from_measured_sections()
        {
            // posts whose geometry gives a section: the chords stop at the real
            // faces along the span, the deck and end cross beams at the real
            // faces across - a 300 x 200 post (300 along the span) whose type
            // parameters only say 200
            var se = Posts();
            foreach (JObj p in se.s.Concat(se.e))
                p["section"] = Sec((double)p["x"], (double)p["y"], 0.3, 0.2);
            Bridge.Frame fr = Bridge.FrameFromPosts(se.s, se.e);
            Almost(fr.PostSize, 0.3);
            Almost(fr.PostSizeT, 0.2);
            Almost(Bridge.PostHalfT(fr), 0.1);
            JObj d = Bridge.NormalizeDesign(new JObj { { "panel_mode", "count" }, { "panels", 4L }, { "bottom_chord_offset_m", 0.0 } });
            Almost(Bridge.ChordExtent(d, fr, "bottom_chord").a, 0.15 + 0.01);   // real face + cutback
            Almost(Bridge.ChordExtent(d, fr, "top_chord").b, 20.0 - 0.15 - 0.01);
            List<Bridge.Member> mems = Bridge.Members(d, fr);
            Bridge.Member cb0 = ByKey(mems, "crossbeam:C:0:0");
            Almost(cb0.P1.Item2, 1.5 - 0.1);                                 // inner face across
            var deck = Bridge.DeckExtent(d, fr);
            Almost(deck.tLeft, 1.5 - 0.1 - 0.01);
            Almost(deck.d0, -0.15);                                               // deck to the outer face along
            Bridge.Member dg = ByKey(mems, "diagonal:L:0:0");
            Almost(Bridge.CutPoints(dg).a.Item1, 0.15 + 0.15);                    // clearance from the real face
            // an off-centre section: the reach to the inner face counts, not the half size
            var se2 = Posts();
            foreach (JObj p in se2.s)
            {
                var shifted = new JArr();
                foreach (JArr xy in Sec((double)p["x"], (double)p["y"], 0.3, 0.2))
                    shifted.Add(Arr((double)xy[0] + 0.05, xy[1]));   // shifted towards the span
                p["section"] = shifted;
            }
            foreach (JObj p in se2.e)
                p["section"] = Sec((double)p["x"], (double)p["y"], 0.3, 0.2);
            Almost(Bridge.FrameFromPosts(se2.s, se2.e).PostSize, (0.4 + 0.3) / 2.0);
            // one post without a section: the type's sizes, both ways alike
            var se3 = Posts();
            foreach (JObj p in se3.s)
                p["section"] = Sec((double)p["x"], (double)p["y"], 0.3, 0.2);
            Bridge.Frame fr3 = Bridge.FrameFromPosts(se3.s, se3.e);
            Almost(fr3.PostSize, 0.2);
            Almost(fr3.PostSizeT, 0.2);
            Assert.Equal("geometry", fr.PostFrom);
            Assert.Equal("parameters", fr3.PostFrom);
            // a typed chord extension running the chords into the posts is seen from the design alone
            Assert.Equal(0.0, Bridge.ChordIntoPosts(d, fr));                                // stops at the faces
            JObj d0 = Bridge.NormalizeDesign(new JObj { { "panel_mode", "count" }, { "panels", 4L }, { "chord_extension_m", 0.0 } });
            Almost(Bridge.ChordIntoPosts(d0, fr), 0.15 - 0.01);                 // to the centre, less the cutback
            JObj dneg = Bridge.NormalizeDesign(new JObj { { "panel_mode", "count" }, { "panels", 4L }, { "chord_extension_m", -0.2 } });
            Assert.Equal(0.0, Bridge.ChordIntoPosts(dneg, fr));                             // short of the faces
            // a record from before keeps working: the across size is the along size
            JObj rec = Bridge.Record("B", d, new JObj(), FRAME, new JObj(), null, "now");
            ((JObj)rec["frame"]).Remove("post_size_t");
            Almost(Bridge.FrameFromRecord(rec).PostSizeT, FRAME.PostSize);
            Almost(Bridge.FrameFromRecord(Bridge.Record("B", d, new JObj(), fr, new JObj(), null, "now")).PostSizeT, 0.2);
        }

        [Fact]
        public void Members_end_cross_beams_take_their_own_type()
        {
            // the two cross beams on the post centrelines are placed with the
            // "end_crossbeam" type (the cross beam type when unset); their keys
            // are the cross beams' own, so a type change re-types them in place
            List<Bridge.Member> mems = Bridge.Members(Design(("plan_bays", 5)), FRAME);
            List<Bridge.Member> cbs = mems.Where(m => m.Role == "crossbeam").ToList();
            Assert.Equal(6, cbs.Count);
            List<Bridge.Member> ends = cbs.Where(m => m.TypeRole == "end_crossbeam").ToList();
            Assert.Equal(new[] { "crossbeam:C:0:0", "crossbeam:C:5:0" }, Py.Sorted(ends.Select(m => m.Key)));
            Assert.Equal(new[] { 0.0, 20.0 }, Py.Sorted(ends, m => m.I).Select(m => Py.Round(m.P1.Item1, 9)));
            Assert.Equal("end_crossbeam", Bridge.TypeRole(ends[0]));
            Assert.Equal("crossbeam", Bridge.TypeRole(ByKey(mems, "crossbeam:C:1:0")));
            Assert.Equal("crossbeam", Bridge.TYPE_ROLES["end_crossbeam"]);
            Bridge.SummaryInfo s = Bridge.Summary(Design(("plan_bays", 5)), FRAME, mems);
            Assert.Equal(6, s.ByRole["crossbeam"].Count);          // by role: all six
            Assert.Equal(4, s.ByType["crossbeam"].Count);          // by type: four plus
            Assert.Equal(2, s.ByType["end_crossbeam"].Count);      // the two end ones
            Assert.Contains("end_crossbeam", Bridge.TABLE_ROLES);
            List<Bridge.Member> w = Bridge.WorldMembers(Design(("plan_bays", 5)), FRAME)
                                          .Where(m => m.TypeRole == "end_crossbeam").ToList();
            Assert.All(w, m => Assert.NotNull(m.Roll));                     // still rolled to the slope
        }

        [Fact]
        public void Members_end_diagonal_clearance()
        {
            // the end nodes are where the chords meet the posts (the post
            // centrelines), so the end panels are the same as the rest and every
            // triangle has the same angles; the end clearance cuts the end
            // diagonals back from the post faces, their lines still on the node
            JObj d = Design(("truss", "warren"), ("brace_end_offset_m", 0.15));
            Bridge.Frame level = FrameOf(Posts(z0: 10.0, z1: 10.0));      // level: the top nodes are plumb over mid-panel
            Bridge.SpanLayout lay = Bridge.Layout(d, level);
            Assert.Equal((0.0, 20.0), (lay.R0, lay.R1));
            Almost(lay.L, 20.0 / 4.0);
            List<Bridge.Member> mems = Bridge.Members(d, level);
            Bridge.Member first = ByKey(mems, "diagonal:L:0:0");
            Assert.Equal((0.0, 1.5, 0.0), first.P1);              // on the bottom chord / post intersection
            Almost(first.P2.Item1, 2.5);
            Assert.Equal(new[] { 0 }, first.FreeEnds);
            Assert.Single(first.EndCuts);
            Assert.Equal(0, first.EndCuts[0].end);
            Almost(first.EndCuts[0].f, (0.1 + 0.15) / 2.5);   // to 150 clear of the post face
            var ab = Bridge.CutPoints(first);
            Almost(ab.a.Item1, 0.1 + 0.15);
            Almost(ab.a.Item3, 2.3 * 0.1);                     // along its own line: same angle
            Assert.Equal(first.P2, ab.b);
            Bridge.Member last = ByKey(mems, "diagonal:L:3:1");
            Assert.Equal(20.0, last.P2.Item1);
            Assert.Equal(new[] { 1 }, last.EndCuts.Select(cut => cut.end));
            Almost(Bridge.CutPoints(last).b.Item1, 20.0 - 0.25);
            Bridge.Member inner = ByKey(mems, "diagonal:L:1:0");
            Almost(inner.P1.Item1, lay.L);
            Assert.Null(inner.EndCuts);
            Assert.Null(inner.FreeEnds);
            List<double> runs = mems.Where(m => m.Role == "diagonal").Select(m => Math.Abs(m.P2.Item1 - m.P1.Item1)).ToList();
            Assert.All(runs, r => Assert.True(Math.Abs(r - runs[0]) < 1e-9));            // all alike, the end ones too
            Almost(ByKey(mems, "top_chord:L:0:0").P1.Item1, -0.1);   // chords unchanged
            Almost(ByKey(mems, "top_chord:L:0:0").P2.Item1, 20.1);
            // 0: the end diagonals stop at the post faces
            Bridge.Member flush = ByKey(Bridge.Members(Design(("truss", "warren"), ("brace_end_offset_m", 0.0)), level),
                                        "diagonal:L:0:0");
            Almost(Bridge.CutPoints(flush).a.Item1, 0.1);
            // Pratt: the end diagonals' top ends are on the top chord / post
            // intersection (no slope shift there) and cut back the same way
            List<Bridge.Member> pratt = Bridge.Members(Design(("truss", "pratt"), ("brace_end_offset_m", 0.2)), FRAME);
            List<Bridge.Member> ends = pratt.Where(m => m.Role == "diagonal" && m.EndCuts != null && m.EndCuts.Count > 0).ToList();
            Assert.Equal(4, ends.Count);
            foreach (Bridge.Member m in ends)
            {
                foreach (var cut in m.EndCuts)
                {
                    var p = cut.end == 0 ? m.P1 : m.P2;
                    Assert.Contains(p.Item1, new[] { 0.0, 20.0 });
                    Almost(p.Item3, 2.3);
                    var cp = Bridge.CutPoints(m);
                    var c = cut.end == 0 ? cp.a : cp.b;
                    Almost(Math.Abs(c.Item1 - p.Item1), 0.1 + 0.2);
                }
            }
            // the plan bracing at the end cross beams is cut back from the posts too
            Bridge.Member br = ByKey(Bridge.Members(d, level), "bracing:C:0:0");
            Assert.Equal((0.0, 1.5), (br.P1.Item1, br.P1.Item2));
            Assert.Equal(new[] { 0 }, br.FreeEnds);
            var a = Bridge.CutPoints(br).a;
            Almost(a.Item1, 0.25);                           // leaves the post 150 clear of its face
            Almost((double)Bridge.NormalizeDesign(new JObj())["brace_end_offset_m"], 0.15);
            Assert.Throws<ValueError>(() => Bridge.NormalizeDesign(new JObj { { "brace_end_offset_m", -0.1 } }));
        }

        [Fact]
        public void Members_side_beams_follow_the_cross_beams()
        {
            // the default: the bottom chords sit so their centre is at the cross
            // beams' centre (underside - cross beam depth / 2 + chord depth / 2); the
            // floor and the cross beams stay where they are
            JObj d = Design(("bottom_chord_offset_m", null), ("floor_thickness_m", 0.006), ("crossbeam_depth_m", 0.15),
                            ("bottom_chord_depth_m", 0.1));
            Almost(Bridge.BottomChordLevel(d), -0.006 - 0.075 + 0.05);
            List<Bridge.Member> mems = Bridge.Members(d, FRAME);
            Bridge.Member bc = ByKey(mems, "bottom_chord:L:0:0");
            Almost(bc.P1.Item3, -0.031);
            Bridge.Member cb = ByKey(mems, "crossbeam:C:1:0");
            Almost(cb.P1.Item3 - 0.075, bc.P1.Item3 - 0.05);          // the two centres coincide
            Bridge.Member br = mems.Where(m => m.Role == "bracing").ToList()[0];
            Almost(br.P1.Item3, -0.081);                                // the braces too
            Almost(Bridge.BottomChordLevel(Design(("bottom_chord_offset_m", 0.2))), 0.2);   // typed wins
            Assert.Null(Bridge.NormalizeDesign(new JObj())["bottom_chord_offset_m"]);         // the default: centred on the cross beams
            // the whole frame builds up from the chords: a typed truss height keeps
            // its value and the top chord moves with the bottom chord
            JObj full = Design(("bottom_chord_offset_m", null), ("floor_thickness_m", 0.006), ("crossbeam_depth_m", 0.15),
                               ("bottom_chord_depth_m", 0.1), ("height_m", 1.8));
            List<Bridge.Member> fm = Bridge.Members(full, FRAME);
            Almost(ByKey(fm, "top_chord:L:0:0").P1.Item3, -0.031 + 1.8);
            Almost(ByKey(fm, "crossbeam:C:1:0").P1.Item3, -0.006);       // the cross beams do not move
            Almost(Bridge.Summary(full, FRAME).TrussHeightM, 1.8);
        }

        [Fact]
        public void Members_cross_beams_on_the_frame_nodes()
        {
            // the cross beams sit on the side frames' bottom nodes, so the end
            // clearance moves them too; one within a post's footprint still runs
            // between the posts' inner faces
            JObj d = Design(("truss", "warren"), ("brace_end_offset_m", 0.25));
            Bridge.SpanLayout lay = Bridge.Layout(d, FRAME);
            Almost(lay.Stations[0], 0.0);           // the end nodes on the post centrelines,
            Almost(lay.Stations[lay.Stations.Count - 1], 20.0);         // whatever the end clearance
            Assert.Equal(lay.Points.Select(p => Py.Round(p, 6)), lay.Stations.Select(s => Py.Round(s, 6)));
            List<Bridge.Member> mems = Bridge.Members(d, FRAME);
            Bridge.Member cb0 = ByKey(mems, "crossbeam:C:0:0");
            Almost(cb0.P1.Item1, 0.0);
            Almost(cb0.P1.Item2, 1.4);                 // in the posts' footprint: between the inner faces
            Almost(ByKey(mems, "crossbeam:C:1:0").P1.Item2, 1.5);   // the rest between the planes
            List<double> feet = mems.Where(m => m.Role == "diagonal" && Math.Abs(m.P1.Item3) < 1e-9)
                                    .Select(m => Py.Round(m.P1.Item1, 6)).Distinct().OrderBy(f => f).ToList();
            Assert.All(feet, f => Assert.Contains(lay.Stations, s => Math.Abs(f - s) < 1e-6));   // every brace foot on a cross beam
            Bridge.SpanLayout counted = Bridge.Layout(Design(("brace_end_offset_m", 0.25), ("plan_bays", 6)), FRAME);
            Almost(counted.Stations[0], 0.0);
            Almost(counted.B, 20.0 / 6.0);
        }

        [Fact]
        public void Members_plan_braces_centre_on_the_bottom_chords()
        {
            // the plan braces' centreline sits at the bottom chords' centre: the
            // chord line (its top of steel) less half the chord depth; the cross
            // beams stay top justified under the floor
            JObj d = Design(("bottom_chord_depth_m", 0.2), ("floor_thickness_m", 0.15));
            List<Bridge.Member> mems = Bridge.Members(d, FRAME);
            List<Bridge.Member> br = mems.Where(m => m.Role == "bracing").ToList();
            Assert.NotEmpty(br);
            foreach (Bridge.Member m in br)
            {
                Almost(m.P1.Item3, -0.1);
                Almost(m.P2.Item3, -0.1);
                Assert.Equal("centre", m.Zjust);
            }
            Bridge.Member cb = ByKey(mems, "crossbeam:C:1:0");
            Almost(cb.P1.Item3, -0.15);
            Assert.Equal("top", cb.Zjust);
            Assert.Equal("top", ByKey(mems, "bottom_chord:L:0:0").Zjust);
            List<Bridge.Member> unknown = Bridge.Members(Design(("bottom_chord_depth_m", 0.0)), FRAME);
            Almost(unknown.Where(m => m.Role == "bracing").ToList()[0].P1.Item3, 0.0);
            List<Bridge.Member> x = Bridge.Members(Design(("bracing", "x"), ("bottom_chord_depth_m", 0.15)), FRAME)
                                          .Where(m => m.Role == "bracing").ToList();
            Assert.All(x, m => Assert.True(Math.Abs(m.P1.Item3 + 0.075) < 1e-9));
        }

        [Fact]
        public void Members_beams_between_cross_beams()
        {
            Assert.Equal(0, Count(Bridge.Members(Design(), FRAME), "stringer"));
            List<Bridge.Member> mems = Bridge.Members(Design(("stringers_across", 2), ("floor_thickness_m", 0.15)), FRAME);
            Assert.Equal(8, Count(mems, "stringer"));              // 2 in each of 4 bays
            Bridge.Member a = ByKey(mems, "stringer:C:0:0");
            Bridge.Member b = ByKey(mems, "stringer:C:0:1");
            Bridge.Member cb0 = ByKey(mems, "crossbeam:C:0:0");
            Bridge.Member cb1 = ByKey(mems, "crossbeam:C:1:0");
            Almost(a.P1.Item1, cb0.P1.Item1);         // from one cross beam
            Almost(a.P2.Item1, cb1.P1.Item1);         // to the next
            double tl = cb1.P1.Item2, tr = cb1.P2.Item2;                       // spread between the truss planes
            Almost(a.P1.Item2, tr + (tl - tr) / 3.0);  // spread between the truss planes
            Almost(b.P1.Item2, tr + (tl - tr) * 2 / 3.0);
            Almost(a.P1.Item3, -0.15);                 // top on the floor underside
            Assert.Equal(("top", "beam"), (a.Zjust, a.Stype));
            Assert.Contains("stringer", Bridge.FRAMING_ROLES);
            JObj d = Bridge.NormalizeDesign(new JObj { { "stringers_across", -2L } });
            Assert.Equal(0L, d["stringers_across"]);
        }

        /// <summary>
        /// A typed level is the floor top at that end of the deck - its end
        /// edge at the post faces, where a level is taken - as a survey level;
        /// the shared elevation offset is taken off.
        /// </summary>
        [Fact]
        public void Members_typed_end_levels()
        {
            JObj d = Design(("level_start_m", 14.0), ("level_end_m", 16.5));          // the deck runs -0.1 .. 20.1
            Bridge.Frame ef = Bridge.EffectiveFrame(d, FRAME, sharedElevM: 4.0);
            double g = 2.5 / 20.2;
            Almost(ef.Gradient, g);
            Almost(ef.Z0 + g * -0.1, 10.0);        // floor top at the deck start = typed
            Almost(ef.Z1 + g * 0.1, 12.5);          // and at the deck end
            Bridge.Deck deck = Bridge.WorldDeck(d, FRAME, sharedElevM: 4.0);
            Almost(deck.Slope, g);
            Almost(deck.TailTopZ, 10.0);         // exactly the typed figures at the floor ends
            Almost(deck.TailTopZ + deck.Slope * 20.2, 12.5);
            Bridge.Frame onlyEnd = Bridge.EffectiveFrame(Design(("level_end_m", 16.5)), FRAME, sharedElevM: 4.0);
            Assert.Equal(10.0, onlyEnd.Z0);                    // the start keeps the post base
            Almost(onlyEnd.Z1 + onlyEnd.Gradient * 0.1, 12.5);
            Bridge.Frame onlyStart = Bridge.EffectiveFrame(Design(("level_start_m", 14.0)), FRAME, sharedElevM: 4.0);
            Assert.Equal(12.0, onlyStart.Z1);
            Almost(onlyStart.Z0 - onlyStart.Gradient * 0.1, 10.0);
            Bridge.Frame off = Bridge.EffectiveFrame(
                Design(("level_start_m", 14.0), ("level_end_m", 16.5), ("deck_top_offset_m", 0.05)), FRAME, sharedElevM: 4.0);
            Almost(off.Z0 + off.Gradient * -0.1 + 0.05, 10.0);   // a deck top offset: still the floor top
            // the model case: 5.105 and 4.920 typed at the floor ends come out as typed
            Bridge.Frame fr = FrameOf(Posts(span: 27.3, z0: 5.1, z1: 4.9));
            Bridge.Deck dk = Bridge.WorldDeck(Design(("level_start_m", 5.105), ("level_end_m", 4.920)), fr);
            Almost(dk.TailTopZ, 5.105);
            Almost(dk.TailTopZ + dk.Slope * 27.5, 4.920);
        }

        [Fact]
        public void Members_cross_beams_roll_with_the_fall()
        {
            // 2 m rise over 20 m: the cross beams' sections roll by the slope so
            // their tops lie on the floor underside; nothing else rolls
            List<Bridge.Member> w = Bridge.WorldMembers(Design(), FRAME);
            List<Bridge.Member> cbs = w.Where(m => m.Role == "crossbeam").ToList();
            Assert.NotEmpty(cbs);
            foreach (Bridge.Member cb in cbs)
            {
                Almost(cb.Roll.Value, Math.Atan(0.1));
                var (ux, uy, uz) = cb.Up.Value;
                Almost(ux * ux + uy * uy + uz * uz, 1.0);
                Almost(ux, -0.1 / Math.Sqrt(1.01));     // leans back against the rise (+x)
                Almost(uz, 1.0 / Math.Sqrt(1.01));
            }
            Assert.All(w.Where(m => m.Role != "crossbeam"), m => Assert.Null(m.Roll));
            List<Bridge.Member> flat = Bridge.WorldMembers(Design(), FrameOf(Posts(z0: 10.0, z1: 10.0)));
            Almost(flat.Where(m => m.Role == "crossbeam").ToList()[0].Roll.Value, 0.0);
        }

        [Fact]
        public void Members_world_follows_the_fall()
        {
            List<Bridge.Member> wm = Bridge.WorldMembers(Design(("floor_thickness_m", 0.15)), FRAME);
            Bridge.Member top = ByKey(wm, "top_chord:L:0:0");
            Almost(top.P1.Item3, 10.0 - 0.01 + 2.3);
            Almost(top.P2.Item3, 12.0 + 0.01 + 2.3);
            Bridge.Member cb = ByKey(wm, "crossbeam:C:2:0");
            Almost(cb.P1.Item1, 10.0);
            Almost(cb.P1.Item3, 11.0 - 0.15);
        }

        [Fact]
        public void Members_summary()
        {
            Bridge.SummaryInfo s = Bridge.Summary(Design(("truss", "pratt")), FRAME);
            Assert.Equal(4, s.Panels);
            Assert.Equal(4, s.Bays);
            Almost(s.HeightM, 2.3);
            Almost(s.DeckWidthM, 2.78);
            Almost(s.ByRole["top_chord"].LengthM, 40.4);
            Assert.Equal(2 + 2 + 6 + 8 + 5 + 4 + 5 * 4, s.Members);   // two long diagonals in two pieces each; five stiffener lines at 500 per bay
            Bridge.SummaryInfo w = Bridge.Summary(Design(("truss", "warren")), FRAME);
            Assert.Equal(16, w.ByRole["diagonal"].Count);
            Assert.False(w.ByRole.ContainsKey("vertical"));
        }

        // ---------------------------------------------------------------
        // class Updates
        // ---------------------------------------------------------------

        [Fact]
        public void Updates_diff()
        {
            List<string> old = Bridge.Members(Design(("truss", "pratt")), FRAME).Select(m => m.Key).ToList();
            List<Bridge.Member> fresh = Bridge.Members(Design(("truss", "pratt"), ("panels", 5)), FRAME);
            Bridge.MemberDiff diff = Bridge.DiffMembers(old, fresh);
            Assert.Contains(diff.Create, m => m.Key == "vertical:L:4:0");
            Assert.Contains("crossbeam:C:4:0", diff.Update.Select(u => u.key));
            Bridge.MemberDiff same = Bridge.DiffMembers(old, Bridge.Members(Design(("truss", "pratt")), FrameOf(Posts(span: 25.0))));
            Assert.Equal((0, 0), (same.Create.Count, same.Delete.Count));
        }

        [Fact]
        public void Updates_rigid_motion()
        {
            Bridge.Frame a = FRAME;
            Bridge.Frame b = FrameOf(Posts(x0: 5.0, y0: 5.0, z0: 11.0, z1: 13.0));
            Assert.Equal((5.0, 5.0, 1.0, 0.0), Bridge.RigidMotion(a, b));
            Assert.Null(Bridge.RigidMotion(a, FrameOf(Posts(span: 21.0))));
            Assert.Null(Bridge.RigidMotion(a, FrameOf(Posts(width: 3.5))));
            Assert.Null(Bridge.RigidMotion(a, FrameOf(Posts(z1: 12.5))));
            // a post height change leaves the deck alone (the posts are set to the
            // truss top on every build), so it is a rigid motion of nothing
            Assert.Equal((0.0, 0.0, 0.0, 0.0), Bridge.RigidMotion(a, FrameOf(Posts(h: 2.0))));
            Assert.True(Bridge.FrameChanged(a, FrameOf(Posts(h: 2.0))));
            Assert.False(Bridge.FrameChanged(a, FrameOf(Posts())));
            Assert.True(Bridge.FrameChanged(a, b));
            Assert.True(Bridge.FrameChanged(a, FrameOf(Posts(h: 2.0))));
        }

        // ---------------------------------------------------------------
        // class Files
        // ---------------------------------------------------------------

        [Fact]
        public void Files_design_file_round_trip()
        {
            JObj d = Design(("truss", "pratt"));
            JObj src = Source(11, 12, 13, 14);
            JObj back = Bridge.ParseDesignFile(Bridge.DesignFileText("Bridge 1", d, src));
            Assert.Equal("Bridge 1", back["name"]);
            Assert.Equal("pratt", ((JObj)back["design"])["truss"]);
            Assert.Equal(new object[] { 13L, 14L }, (JArr)((JObj)back["source"])["end_ids"]);
            Assert.Throws<ValueError>(() => Bridge.ParseDesignFile("{not json"));
            Assert.Throws<ValueError>(() => Bridge.ParseDesignFile(Json.Dumps(new JObj
            {
                { "kind", "pymep-bridge" }, { "name", "x" }, { "design", new JObj() },
                { "source", new JObj { { "start_ids", Arr(1) } } },
            })));
        }

        [Fact]
        public void Files_bridges_on_posts()
        {
            var reg = new JObj
            {
                { "bridges", new JObj
                    {
                        { "Bridge 1", new JObj { { "source", Source(1, 2, 3, 4) } } },
                        { "Bridge 2", new JObj { { "source", Source(11, 12, 13, 14) } } },
                    } },
            };
            Assert.Equal(("Bridge 2", 13L), Bridge.BridgeOnPosts(reg, Arr(20, 13, 21, 22)));   // one shared post is enough
            Assert.Equal(("Bridge 1", 2L), Bridge.BridgeOnPosts(reg, Arr("2", 30)));
            Assert.Null(Bridge.BridgeOnPosts(reg, Arr(20, 21, 22, 23)));
            Assert.Null(Bridge.BridgeOnPosts(new JObj { { "bridges", new JObj() } }, Arr(1)));
            Assert.Equal("Bridge 1", Bridge.BridgeWithSource(reg, Source(4, 3, 2, 1)));   // either way round
            Assert.Equal("Bridge 1", Bridge.BridgeWithSource(reg, Source(2, 1, 3, 4)));
            Assert.Null(Bridge.BridgeWithSource(reg, Source(1, 2, 3, 5)));
        }

        [Fact]
        public void Files_design_differs()
        {
            var a = new JObj
            {
                { "truss", "warren" }, { "types", new JObj { { "top_chord", "1" } } }, { "floor_thickness_m", 0.15 },
            };
            Assert.False(Bridge.DesignDiffers(a, With(a, ("floor_thickness_m", 0.006))));   // read from the type: ignored
            Assert.False(Bridge.DesignDiffers(a, With(a, ("bottom_chord_depth_m", 0.2))));
            Assert.True(Bridge.DesignDiffers(a, With(a, ("truss", "pratt"))));
            Assert.True(Bridge.DesignDiffers(a, With(a, ("types", new JObj { { "top_chord", "2" } }))));
            Assert.False(Bridge.DesignDiffers(a, Bridge.NormalizeDesign(a)));           // defaults filled in: the same
        }

        [Fact]
        public void Files_pick_design_file()
        {
            JObj src = Source(1, 2, 3, 4);
            var cands = new List<(string path, double mtime, JObj parsed)>
            {
                ("a.json", 100.0, new JObj { { "source", Source(2, 1, 4, 3) } }),
                ("b.json", 200.0, new JObj { { "source", Source(3, 4, 1, 2) } }),   // the pairs the other way
                ("c.json", 300.0, new JObj { { "source", Source(7, 8, 3, 4) } }),   // another bridge
            };
            Assert.Equal("b.json", Bridge.PickDesignFile(cands, src).Value.path);             // the newest for these posts
            Assert.Equal("b.json", Bridge.PickDesignFile(cands, src, afterMtime: 150.0).Value.path);
            Assert.Null(Bridge.PickDesignFile(cands, src, afterMtime: 200.0));       // nothing saved since
        }

        [Fact]
        public void Files_deck_motion()
        {
            JObj d = Design();
            Bridge.Deck old = Bridge.WorldDeck(d, FRAME);
            Assert.True(Bridge.DeckMotion(old, Bridge.WorldDeck(d, FRAME)).Same);
            var se = Posts(x0: 5.0, y0: 2.0, z0: 10.5, z1: 12.5);                             // slid and risen, same fall
            Bridge.DeckMove mv = Bridge.DeckMotion(old, Bridge.WorldDeck(d, FrameOf(se)));
            Assert.False(mv.Same);
            Almost(mv.Dx, 5.0);
            Almost(mv.Dy, 2.0);
            Almost(mv.Dz, 0.5);
            Almost(mv.Da, 0.0);
            se = Posts(z1: 12.5);                                                       // the fall changed
            Assert.Null(Bridge.DeckMotion(old, Bridge.WorldDeck(d, FrameOf(se))));
            Assert.Null(Bridge.DeckMotion(old, Bridge.WorldDeck(Design(("deck_end_m", 0.0)), FRAME)));   // the outline changed
            Assert.True(Bridge.DeckMotion(old, Bridge.WorldDeck(Design(("floor_thickness_m", 0.3)), FRAME)).Same);   // thickness: the type's job
            JObj rec = Bridge.Record("B", d, new JObj(), FRAME, new JObj(), 9, "now",
                                     extra: new JObj { { "design_file", "x.json" }, { "design_mtime", 5.0 } });
            Assert.Equal(("x.json", 5.0), ((string)rec["design_file"], (double)rec["design_mtime"]));
            // a record carries the layout it was built by; one from before (no
            // layout) or an older one is offered for an update
            Assert.Equal((long)Bridge.LAYOUT_VERSION, rec["layout"]);
            Assert.False(Bridge.LayoutOutdated(rec));
            Assert.True(Bridge.LayoutOutdated(new JObj()));
            Assert.True(Bridge.LayoutOutdated(new JObj { { "layout", (long)(Bridge.LAYOUT_VERSION - 1) } }));
            Assert.True(Bridge.LayoutOutdated(new JObj { { "layout", "junk" } }));
        }

        [Fact]
        public void Files_forget_and_deleted_bridges()
        {
            // deleting or forgetting a bridge keeps its record under "deleted",
            // so an older design file for it is not built again unasked; a
            // design saved after that is a fresh start
            var reg = new JObj
            {
                { "bridges", new JObj { { "B", new JObj
                    {
                        { "source", Source(1, 2, 3, 4) }, { "members", new JObj { { "x", 9L } } },
                    } } } },
            };
            var rec = (JObj)Bridge.ForgetBridge(reg, "B", "2026-11-17 10:00", 1000.0, true);
            Assert.Equal("{\"x\": 9}", Json.Dumps(rec["members"]));
            Assert.False(((JObj)reg["bridges"]).ContainsKey("B"));
            JObj entry = (JObj)((JObj)reg["deleted"])["B"];
            Assert.Equal(true, entry["elements_deleted"]);
            Assert.Same(rec, entry["record"]);
            Assert.NotNull(Bridge.DeletedBridge(reg, "B", 999.0));       // a design from before
            Assert.Null(Bridge.DeletedBridge(reg, "B", 1001.0));         // saved since
            Assert.Null(Bridge.DeletedBridge(reg, "C", 1.0));
            Assert.Null(Bridge.ForgetBridge(reg, "B", "x", 1.0, false));  // gone already
            Assert.Null(Bridge.BridgeOnPosts(reg, Arr(1, 2, 3, 4)));       // its posts are free again
            // a bridge deleted to build another in its place still lends its design
            var reg2 = new JObj
            {
                { "bridges", new JObj() },
                { "deleted", new JObj { { "B", new JObj
                    {
                        { "record", new JObj
                            {
                                { "design", new JObj { { "truss", "howe" }, { "level_start_m", 4.0 } } },
                                { "updated", "2026-11-17 10:00" },
                            } },
                        { "ts", 5.0 },
                    } } } },
            };
            JObj d = Bridge.LatestDesign(reg2);
            Assert.Equal("howe", d["truss"]);
            Assert.False(d.ContainsKey("level_start_m"));
            ((JObj)reg2["bridges"])["C"] = new JObj
            {
                { "design", new JObj { { "truss", "pratt" } } }, { "updated", "2026-11-17 11:00" },
            };
            Assert.Equal("pratt", Bridge.LatestDesign(reg2)["truss"]);        // the newest wins
        }

        [Fact]
        public void Files_posts_of_a_bridge()
        {
            var reg = new JObj
            {
                { "bridges", new JObj
                    {
                        { "A", new JObj { { "source", Source(1, 2, 3, 4) } } },
                        { "B", new JObj { { "source", Source(5, 6, "7", 8) } } },
                    } },
            };
            Assert.Equal(new[] { 5L, 6L, 7L, 8L }, Bridge.PostIds((JObj)((JObj)reg["bridges"])["B"]));
            Assert.Equal(new[] { 1L, 2L, 3L, 4L }, Bridge.PostIds(Source(1, 2, 3, 4)));
            Assert.Equal(("A", 3L), Bridge.BridgeOnPosts(reg, Arr(9, 3)));
            Assert.Null(Bridge.BridgeOnPosts(reg, Arr(9, 3), skip: "A"));   // the bridge being edited
            Assert.Equal(("B", 7L), Bridge.BridgeOnPosts(reg, Arr(7), skip: "A"));
        }

        [Fact]
        public void Files_latest_design()
        {
            Assert.Null(Bridge.LatestDesign(new JObj { { "bridges", new JObj() } }));
            var reg = new JObj
            {
                { "bridges", new JObj
                    {
                        { "Bridge 1", new JObj
                            {
                                { "design", new JObj { { "truss", "pratt" }, { "level_end_m", 5.0 }, { "types", new JObj { { "floor", "1" } } } } },
                                { "stamp", "2026-01-01T10:00:00" },
                            } },
                        { "Bridge 2", new JObj
                            {
                                { "design", new JObj { { "truss", "howe" }, { "level_start_m", 4.0 }, { "types", new JObj { { "floor", "2" } } } } },
                                { "stamp", "2026-02-01T10:00:00" },
                            } },
                    } },
            };
            JObj d = Bridge.LatestDesign(reg);
            Assert.Equal("howe", d["truss"]);                     // the newest
            Assert.Equal("2", ((JObj)d["types"])["floor"]);
            Assert.False(d.ContainsKey("level_start_m"));                      // survey levels stay with their bridge
        }

        [Fact]
        public void Files_registry()
        {
            string folder = Path.Combine(Path.GetTempPath(), "dcaccelerate_bridge_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                string path = Path.Combine(folder, "sub", "bridges.json");
                JObj reg = Bridge.LoadRegistry(path);
                Assert.Equal("Bridge 1", Bridge.NextName(reg));
                JObj rec = Bridge.Record("Bridge 1", Design(), Source(1, 2, 3, 4),
                                         FRAME, new Dictionary<string, long> { { "top_chord:L:0:0", 501 } }, 600, "2026-11-09 10:00");
                ((JObj)reg["bridges"])["Bridge 1"] = rec;
                Bridge.SaveRegistry(path, reg);
                JObj back = Bridge.LoadRegistry(path);
                Bridge.Frame f2 = Bridge.FrameFromRecord((JObj)((JObj)back["bridges"])["Bridge 1"]);
                foreach (string k in Bridge.FRAME_KEYS)
                    Almost(f2[k], FRAME[k]);
                Assert.False(Bridge.FrameChanged(FRAME, f2));
                Assert.Equal("Bridge 2", Bridge.NextName(back));
            }
            finally
            {
                try { Directory.Delete(folder, true); } catch (Exception) { }
            }
        }

        [Fact]
        public void Files_registry_with_a_byte_order_mark()
        {
            // io.open(path, "r", encoding="utf-8") drops a mark at the very start under
            // IronPython 2.7 (checked there: json.load gives the dict), so a registry an
            // editor saved "with signature" still loads - an empty answer would be what
            // the next save writes over the file. Bytes that are not UTF-8 read as none.
            string folder = Path.Combine(Path.GetTempPath(), "dcaccelerate_bridge_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                byte[] json = System.Text.Encoding.UTF8.GetBytes("{\"bridges\": {\"Bridge 7\": {\"stamp\": \"x\"}}}");
                var mark = new byte[] { 0xEF, 0xBB, 0xBF };

                string marked = Path.Combine(folder, "marked.json");
                File.WriteAllBytes(marked, mark.Concat(json).ToArray());
                Assert.True(((JObj)Bridge.LoadRegistry(marked)["bridges"]).ContainsKey("Bridge 7"));

                string twice = Path.Combine(folder, "twice.json");
                File.WriteAllBytes(twice, mark.Concat(mark).Concat(json).ToArray());
                Assert.Empty((JObj)Bridge.LoadRegistry(twice)["bridges"]);

                string latin = Path.Combine(folder, "latin.json");
                File.WriteAllBytes(latin, json.Concat(new byte[] { 0xE9 }).ToArray());
                Assert.Empty((JObj)Bridge.LoadRegistry(latin)["bridges"]);
            }
            finally
            {
                try { Directory.Delete(folder, true); } catch (Exception) { }
            }
        }

        [Fact]
        public void Files_fill_page()
        {
            string page = Bridge.FillPage("<script>var D = /*__BRIDGE_DATA__*/null;</script>", new JObj { { "a", "</script>" } });
            Assert.Contains("<\\/script>", page);
            Assert.Throws<ValueError>(() => Bridge.FillPage("<html></html>", new JObj()));
        }
    }
}
