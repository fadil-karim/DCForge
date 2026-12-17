using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The Revit-side post measuring of the bridges. Ports
    /// tests/test_bridge_revit.py one to one (PostSection, IntoPosts) against
    /// the same stand-ins for Revit's geometry; its Report cases test
    /// pymep_bridge_sync (BridgeSync), which is not ported yet. The
    /// BridgeRecord cases are added: the record bookkeeping (which recorded ids
    /// are still the bridge's, the posts' state, the Bridges dialog rows)
    /// against a fake model, with the values the Python functions give
    /// (extracted by AST and run under python3 against the same fakes).
    /// </summary>
    public class BridgeRevitTests
    {
        private const double FT = 0.3048;

        private static double MFt(double v)
        {
            return v / FT;
        }

        // ---------------------------------------------------------------
        // minimal Revit stand-ins
        // ---------------------------------------------------------------

        private sealed class Solid : BridgeRevit.IGeoSolid
        {
            private readonly List<Edge> _edges;
            private readonly double _volume;

            public Solid(List<Edge> edges, double volume = 1.0)
            {
                _edges = edges;
                _volume = volume;
            }

            public double Volume
            {
                get { return _volume; }
            }

            public IEnumerable<BridgeRevit.IGeoEdge> Edges
            {
                get { return _edges; }
            }
        }

        private sealed class GeometryInstance : BridgeRevit.IGeoInstance
        {
            private readonly List<object> _items;

            public GeometryInstance(params object[] items)
            {
                _items = items.ToList();
            }

            public IEnumerable<object> GetInstanceGeometry()
            {
                return _items;
            }
        }

        private sealed class Edge : BridgeRevit.IGeoEdge
        {
            private readonly List<BridgeRevit.Pt> _pts;

            public Edge(List<BridgeRevit.Pt> pts)
            {
                _pts = pts;
            }

            public IEnumerable<BridgeRevit.Pt> Tessellate()
            {
                return _pts;
            }
        }

        private static BridgeRevit.Pt Xyz(double x, double y, double z)
        {
            return new BridgeRevit.Pt(x, y, z);
        }

        /// <summary>The 12 edges of a box in metres, as model-feet edges.</summary>
        private static List<Edge> BoxEdges(double x0, double y0, double x1, double y1, double z0, double z1)
        {
            var c = new[] { (x0, y0), (x1, y0), (x1, y1), (x0, y1) };
            var edges = new List<Edge>();
            foreach (double z in new[] { z0, z1 })
            {
                for (int i = 0; i < 4; i++)
                {
                    var a = c[i];
                    var b = c[(i + 1) % 4];
                    edges.Add(new Edge(new List<BridgeRevit.Pt>
                    {
                        Xyz(MFt(a.Item1), MFt(a.Item2), MFt(z)), Xyz(MFt(b.Item1), MFt(b.Item2), MFt(z)),
                    }));
                }
            }
            foreach (var p in c)
            {
                edges.Add(new Edge(new List<BridgeRevit.Pt>
                {
                    Xyz(MFt(p.Item1), MFt(p.Item2), MFt(z0)), Xyz(MFt(p.Item1), MFt(p.Item2), MFt(z1)),
                }));
            }
            return edges;
        }

        private static List<Edge> RimEdges(double cx, double cy, double r, double z, int n = 24)
        {
            var pts = new List<BridgeRevit.Pt>();
            for (int k = 0; k < n + 1; k++)
            {
                pts.Add(Xyz(MFt(cx + r * Math.Cos(2 * Math.PI * k / n)), MFt(cy + r * Math.Sin(2 * Math.PI * k / n)), MFt(z)));
            }
            return new List<Edge> { new Edge(pts) };
        }

        /// <summary>El(geometry).get_Geometry: the geometry list (null for none).</summary>
        private static Func<IEnumerable<object>> El(params object[] geometry)
        {
            return () => geometry;
        }

        private static Func<IEnumerable<object>> NoGeometry()
        {
            return () => null;
        }

        private static List<Edge> Concat(List<Edge> a, List<Edge> b)
        {
            var r = new List<Edge>(a);
            r.AddRange(b);
            return r;
        }

        private static List<(double x, double y)> Points(JArr sec)
        {
            return sec.Select(o => ((double)((JArr)o)[0], (double)((JArr)o)[1])).ToList();
        }

        private static void AlmostEqual(double expected, double actual, int places = 7)
        {
            Assert.True(Math.Round(Math.Abs(expected - actual), places) == 0.0,
                        Py.Fmt("{0!r} != {1!r} within {2} places", expected, actual, places));
        }

        // ===============================================================
        // PostSection
        // ===============================================================

        [Fact]
        public void PostSection_test_shaft_not_base_plate_or_bracket()
        {
            // a 300 x 200 shaft from 0 to 2.3 m on a 500 x 500 x 20 base plate,
            // with a 600 mm wide fin plate at mid-height on one side
            var shaft = new Solid(BoxEdges(9.85, 4.9, 10.15, 5.1, 0.02, 2.3));
            var plate = new Solid(BoxEdges(9.75, 4.75, 10.25, 5.25, 0.0, 0.02));
            var fin = new Solid(BoxEdges(10.15, 4.7, 10.25, 5.3, 1.0, 1.3));
            var el = El(new GeometryInstance(shaft, plate, fin));
            var sec = Points(BridgeRevit.PostSection(el, MFt(0.0), MFt(2.3)));
            AlmostEqual(9.85, sec.Min(p => p.x), 6);
            AlmostEqual(10.15, sec.Max(p => p.x), 6);
            AlmostEqual(4.9, sec.Min(p => p.y), 6);
            AlmostEqual(5.1, sec.Max(p => p.y), 6);
        }

        [Fact]
        public void PostSection_test_round_post_by_its_rims()
        {
            // a round post: no vertical edges but its bottom and top rims
            var tube = new Solid(Concat(RimEdges(3.0, 4.0, 0.0845, 0.0), RimEdges(3.0, 4.0, 0.0845, 2.0)));
            var sec = Points(BridgeRevit.PostSection(El(tube), MFt(0.0), MFt(2.0)));
            AlmostEqual(0.169, sec.Max(p => p.x) - sec.Min(p => p.x), 4);
            AlmostEqual(0.169, sec.Max(p => p.y) - sec.Min(p => p.y), 3);
        }

        [Fact]
        public void PostSection_test_no_geometry_or_no_shaft()
        {
            Assert.Null(BridgeRevit.PostSection(NoGeometry(), 0.0, MFt(2.0)));
            Assert.Null(BridgeRevit.PostSection(El(), 0.0, MFt(2.0)));
            var onlyPlate = new Solid(BoxEdges(0, 0, 0.5, 0.5, 0.0, 0.02));
            Assert.Null(BridgeRevit.PostSection(El(onlyPlate), 0.0, MFt(2.0)));
            var empty = new Solid(BoxEdges(0, 0, 0.2, 0.2, 0.0, 2.0), volume: 0.0);   // a zero-volume solid is skipped
            Assert.Null(BridgeRevit.PostSection(El(empty), 0.0, MFt(2.0)));
        }

        [Fact]
        public void PostSection_test_section_sizes_the_frame()
        {
            // what post_info hands on: the section, its centre as the post's x, y
            JObj Post(double x, double y, double z0, double z1)
            {
                var sec = BridgeRevit.PostSection(El(new Solid(BoxEdges(x - 0.15, y - 0.1, x + 0.15, y + 0.1, z0, z1))),
                                                  MFt(z0), MFt(z1));
                return new JObj
                {
                    { "x", x }, { "y", y }, { "z_bottom", z0 }, { "z_top", z1 }, { "size_m", 0.2 }, { "section", sec },
                };
            }
            var fr = Bridge.FrameFromPosts(new List<JObj> { Post(0, 1.5, 10, 12.3), Post(0, -1.5, 10, 12.3) },
                                           new List<JObj> { Post(20, 1.5, 12, 14.3), Post(20, -1.5, 12, 14.3) });
            AlmostEqual(0.3, fr.PostSize);
            AlmostEqual(0.2, fr.PostSizeT);
        }

        // ===============================================================
        // IntoPosts
        // ===============================================================

        private static Bridge.Frame Frame()
        {
            return new Bridge.Frame
            {
                Origin = (0.0, 0.0), U = (1.0, 0.0), V = (0.0, 1.0), Span = 20.0,
                TL = 1.5, TR = -1.5, PostSize = 0.3, PostSizeT = 0.2,
            };
        }

        private static Func<IEnumerable<object>> Chord(double s0, double s1, double t = 1.5)
        {
            return El(new Solid(BoxEdges(s0, t - 0.05, s1, t + 0.05, 0.0, 0.2)));
        }

        [Fact]
        public void IntoPosts_test_clear_of_the_faces()
        {
            Assert.Equal(0.0, BridgeRevit.IntoPosts(Chord(0.16, 19.84), Frame()));
        }

        [Fact]
        public void IntoPosts_test_into_a_start_and_an_end_post()
        {
            AlmostEqual(0.15, BridgeRevit.IntoPosts(Chord(0.0, 19.84), Frame()).Value);
            AlmostEqual(0.10, BridgeRevit.IntoPosts(Chord(0.16, 19.95), Frame()).Value);
        }

        [Fact]
        public void IntoPosts_test_turned_bridge()
        {
            // the same bridge turned 90 degrees in plan: measured in its own frame
            var fr = Frame();
            fr.U = (0.0, 1.0);
            fr.V = (-1.0, 0.0);
            var el = El(new Solid(BoxEdges(-1.55, 0.05, -1.45, 19.84, 0.0, 0.2)));   // starts 100 mm into the start post
            AlmostEqual(0.10, BridgeRevit.IntoPosts(el, fr).Value);
        }

        [Fact]
        public void IntoPosts_test_wider_than_the_post_or_right_through_it()
        {
            // a 300 mm wide chord on a 200 mm wide post: no corner of it lies inside the post
            var wide = El(new Solid(BoxEdges(0.05, 1.35, 19.84, 1.65, 0.0, 0.2)));
            AlmostEqual(0.10, BridgeRevit.IntoPosts(wide, Frame()).Value);
            // one piece running through the start post and out the far side
            var through = El(new Solid(BoxEdges(-0.4, 1.45, 19.84, 1.55, 0.0, 0.2)));
            AlmostEqual(0.30, BridgeRevit.IntoPosts(through, Frame()).Value);     // the post's whole depth
        }

        [Fact]
        public void IntoPosts_test_beside_the_posts_or_no_geometry()
        {
            // a member between the posts across (a cross beam between the inner faces) does not count
            var between = El(new Solid(BoxEdges(-0.1, -1.4, 0.1, 1.4, 0.0, 0.2)));
            Assert.Equal(0.0, BridgeRevit.IntoPosts(between, Frame()));
            // no geometry: not measured, which is not the same as clear
            Assert.Null(BridgeRevit.IntoPosts(NoGeometry(), Frame()));
        }

        // ===============================================================
        // added: the record against a fake model (values from the Python)
        // ===============================================================

        private sealed class FakeEl
        {
            public long I;
            public string Mark = "";
            public JObj Info;
            public string Err;
        }

        private static FakeEl Post(long i, double x, double y, double zb, double zt)
        {
            return new FakeEl
            {
                I = i,
                Info = new JObj
                {
                    { "id", i }, { "x", x }, { "y", y }, { "z_bottom", zb }, { "z_top", zt }, { "size_m", 0.2 },
                    { "section", null },
                },
            };
        }

        private static FakeEl Marked(long i, string mark)
        {
            return new FakeEl { I = i, Mark = mark };
        }

        private static readonly Dictionary<long, FakeEl> Model = new List<FakeEl>
        {
            Post(1, 0, 1.5, 10, 12.3), Post(2, 0, -1.5, 10, 12.3), Post(3, 20, 1.5, 12, 14.3), Post(4, 20, -1.5, 12, 14.3),
            Post(21, 1, 1.5, 10, 12.3), Post(22, 1, -1.5, 10, 12.3), Post(23, 21, 1.5, 12, 14.3), Post(24, 21, -1.5, 12, 14.3),
            Post(31, 0, 1.5, 10, 12.3), Post(32, 0, -1.5, 10, 12.3), Post(33, 20, 1.5, 13, 15.3), Post(34, 20, -1.5, 13, 15.3),
            new FakeEl { I = 41, Err = "Beam : W200 is not vertical - pick the posts, not a beam" },
            Marked(10, "Bridge 1"), Marked(11, "Old"), Marked(12, ""), Marked(13, "Other"), Marked(14, "Older"),
            Marked(50, "Renamed"), Marked(51, "Renamed"), Marked(52, "Renamed"), Marked(53, ""), Marked(54, "Third"),
        }.ToDictionary(e => e.I);

        private static object GetElement(long i)
        {
            FakeEl e;
            return Model.TryGetValue(i, out e) ? e : null;
        }

        private static JObj PostInfo(object el)
        {
            var e = (FakeEl)el;
            if (e.Err != null) throw new ValueError(e.Err);
            return e.Info;
        }

        private static string MarkOf(object el)
        {
            return ((FakeEl)el).Mark;
        }

        private static JObj Src(long[] a, long[] b)
        {
            return new JObj { { "start_ids", new JArr(a.Cast<object>()) }, { "end_ids", new JArr(b.Cast<object>()) } };
        }

        private static JObj Members(params object[] kv)
        {
            var o = new JObj();
            for (int i = 0; i < kv.Length; i += 2) o[(string)kv[i]] = kv[i + 1];
            return o;
        }

        private static JObj FrameRec()
        {
            return new JObj
            {
                { "origin", new JArr { 0.0, 0.0 } }, { "angle", 0.0 }, { "span", 20.0 }, { "tL", 1.5 }, { "tR", -1.5 },
                { "post_size", 0.2 }, { "post_size_t", 0.2 }, { "z0", 10.0 }, { "z1", 12.0 }, { "post_height", 2.3 },
            };
        }

        private static JObj Registry()
        {
            var bridges = new JObj
            {
                { "Bridge 1", new JObj
                    {
                        { "name", "Old" }, { "aliases", new JArr { "Older" } }, { "source", Src(new long[] { 1, 2 }, new long[] { 3, 4 }) },
                        { "members", Members("a", 10L, "b", 11L, "c", 12L, "d", 13L, "e", "x", "f", 1L, "g", 15L) }, { "floor", 14L },
                        { "frame", FrameRec() }, { "layout", 5L }, { "updated", "2026-01-02 10:00" },
                    } },
                { "Bridge 2", new JObj
                    {
                        { "source", Src(new long[] { 1, 2 }, new long[] { 3, 4 }) }, { "members", new JObj() },
                        { "frame", FrameRec() }, { "updated", "u2" },
                    } },
                { "Bridge 3", new JObj
                    {
                        { "source", Src(new long[] { 21, 22 }, new long[] { 23, 24 }) }, { "members", Members("k", 10L) },
                        { "frame", FrameRec() }, { "layout", 5L },
                    } },
                { "Bridge 4", new JObj
                    {
                        { "source", Src(new long[] { 31, 32 }, new long[] { 33, 34 }) }, { "members", Members("k", 10L) },
                        { "frame", FrameRec() }, { "layout", 5L },
                    } },
                { "Bridge 5", new JObj
                    {
                        { "source", Src(new long[] { 1, 2 }, new long[] { 98, 99 }) },
                        { "members", Members("a", 50L, "b", 51L, "c", 52L, "d", 53L, "e", 77L) }, { "floor", 54L },
                    } },
                { "Bridge 6", new JObj
                    {
                        { "source", Src(new long[] { 41, 2 }, new long[] { 3, 4 }) }, { "members", Members("a", 10L) },
                    } },
                { "Bridge 7", new JObj { { "members", Members("a", 50L, "b", 51L) } } },
                { "A bridge", new JObj
                    {
                        { "source", Src(new long[] { 1, 2 }, new long[] { 3, 97 }) },
                        { "members", Members("x", 11L, "y", 12L, "z", 13L) }, { "floor", 15L },
                    } },
            };
            return new JObj { { "bridges", bridges } };
        }

        private static JObj Rec(string name)
        {
            return (JObj)((JObj)Registry()["bridges"])[name];
        }

        private static List<(long, string)> Sorted(Dictionary<long, string> d)
        {
            return d.OrderBy(kv => kv.Key).Select(kv => (kv.Key, kv.Value)).ToList();
        }

        [Fact]
        public void BridgeRecord_rows()
        {
            var rows = BridgeRevit.BridgeRows(Registry(), GetElement, PostInfo, MarkOf);
            var expected = new (string name, string posts, int members, string updated, string status, long[] missing, bool check)[]
            {
                ("A bridge", "1, 2, 3, 97", 3, "",
                 "post 97 gone; 0 of 4 elements still this bridge's, 1 gone, 3 recorded ids now other elements", new long[] { 97 }, false),
                ("Bridge 1", "1, 2, 3, 4", 7, "2026-01-02 10:00", "unchanged", new long[0], true),
                ("Bridge 2", "1, 2, 3, 4", 0, "u2", "layout updated in pyMEP", new long[0], true),
                ("Bridge 3", "21, 22, 23, 24", 1, "", "posts moved", new long[0], true),
                ("Bridge 4", "31, 32, 33, 34", 1, "", "posts moved / levels changed", new long[0], true),
                ("Bridge 5", "1, 2, 98, 99", 5, "",
                 "posts 98, 99 gone; 3 of 6 elements still this bridge's, 1 gone, 2 recorded ids now other elements", new long[] { 98, 99 }, false),
                ("Bridge 6", "41, 2, 3, 4", 1, "",
                 "post 41: Beam : W200 is not vertical - pick the posts, not a beam; 0 of 1 elements still this bridge's, 1 recorded ids now other elements",
                 new long[0], true),
                ("Bridge 7", "", 2, "", "cannot read: each end needs exactly two posts", new long[0], true),
            };
            Assert.Equal(expected.Length, rows.Count);
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.Equal(expected[i].name, rows[i].Name);
                Assert.Equal(expected[i].posts, rows[i].Posts);
                Assert.Equal(expected[i].members, rows[i].Members);
                Assert.Equal(expected[i].updated, rows[i].Updated);
                Assert.Equal(expected[i].status, rows[i].Status);
                Assert.Equal(expected[i].missing, rows[i].Missing.ToArray());
                Assert.Equal(expected[i].check, rows[i].Checked);
            }
        }

        [Fact]
        public void BridgeRecord_classify()
        {
            var c1 = BridgeRevit.Classify(Rec("Bridge 1"), "Bridge 1", new[] { "Other", "Bridge 2" }, GetElement, MarkOf);
            Assert.Equal(new List<(long, string)>
            {
                (1, "other"), (10, "ours"), (11, "ours"), (12, "other"), (13, "other"), (14, "ours"), (15, "gone"),
            }, Sorted(c1));
            // a bridge renamed before its names were kept: the one mark most of its elements carry
            var c5 = BridgeRevit.Classify(Rec("Bridge 5"), "Bridge 5", new string[0], GetElement, MarkOf);
            Assert.Equal(new List<(long, string)>
            {
                (50, "ours"), (51, "ours"), (52, "ours"), (53, "other"), (54, "other"), (77, "gone"),
            }, Sorted(c5));
            // ... unless that is another tracked bridge's name
            var c5b = BridgeRevit.Classify(Rec("Bridge 5"), "Bridge 5", new[] { "Renamed" }, GetElement, MarkOf);
            Assert.Equal(new List<(long, string)>
            {
                (50, "other"), (51, "other"), (52, "other"), (53, "other"), (54, "other"), (77, "gone"),
            }, Sorted(c5b));
            var be = BridgeRevit.BridgeElements(Rec("Bridge 5"), "Bridge 5", null, GetElement, MarkOf);
            Assert.Equal(new long[] { 50, 51, 52 }, be.ours.OrderBy(x => x).ToArray());
            Assert.Equal(1, be.gone);
            Assert.Equal(new long[] { 53, 54 }, be.other.OrderBy(x => x).ToArray());
        }

        [Fact]
        public void BridgeRecord_posts_problem()
        {
            var expected = new[]
            {
                ("A bridge", "post 97 is no longer in the model"), ("Bridge 1", ""), ("Bridge 2", ""), ("Bridge 3", ""),
                ("Bridge 4", ""), ("Bridge 5", "posts 98, 99 are no longer in the model"),
                ("Bridge 6", "post 41: Beam : W200 is not vertical - pick the posts, not a beam"),
                ("Bridge 7", ""),     // no source: two empty pairs, which the Python does not call a problem
            };
            foreach (var e in expected)
                Assert.Equal(e.Item2, BridgeRevit.PostsProblem(BridgeRevit.ReadPosts(Rec(e.Item1), GetElement, PostInfo)));
            var p = BridgeRevit.ReadPosts(Rec("Bridge 1"), GetElement, PostInfo);
            Assert.Equal(new long[] { 1, 2 }, p.Start.Select(j => (long)j["id"]).ToArray());
            Assert.Equal(new long[] { 3, 4 }, p.End.Select(j => (long)j["id"]).ToArray());
        }

        [Fact]
        public void BridgeRecord_ids()
        {
            var rec = new JObj
            {
                { "source", new JObj { { "start_ids", new JArr { 1L, "2", "x", null } }, { "end_ids", new JArr { 3.7 } } } },
            };
            Assert.Equal(new long[] { 1, 2, 3 }, BridgeRevit.PostIdsOf(rec).ToArray());
            var rec2 = new JObj { { "members", Members("a", 1L, "b", "2", "c", null, "d", "q", "e", 4.9) }, { "floor", "7" } };
            Assert.Equal(new long[] { 1, 2, 4, 7 }, BridgeRevit.RecordedIds(rec2).ToArray());
            Assert.Equal("1, 2, 97", BridgeRevit.IdsText(new long[] { 1, 2, 97 }));
            Assert.Equal("", BridgeRevit.IdsText(new long[0]));
        }

        [Fact]
        public void BridgeRecord_pair_and_orient()
        {
            // the two nearest each other first: (1, 2) are 3 m apart, (1, 3) 20 m
            var els = new List<FakeEl> { Model[1], Model[3], Model[2], Model[4] };
            var pairs = BridgeRevit.PairPosts(els, e => PostInfo(e));
            Assert.Equal(new long[] { 1, 2 }, pairs.a.Select(e => e.I).ToArray());
            Assert.Equal(new long[] { 3, 4 }, pairs.b.Select(e => e.I).ToArray());
            // picked the other way round: turned back to run as the record runs (+x)
            var start = new List<FakeEl> { Model[3], Model[4] };
            var end = new List<FakeEl> { Model[1], Model[2] };
            var turned = BridgeRevit.OrientLike(Rec("Bridge 1"), start, end, e => PostInfo(e));
            Assert.Same(end, turned.start);
            Assert.Same(start, turned.end);
            var kept = BridgeRevit.OrientLike(Rec("Bridge 1"), end, start, e => PostInfo(e));
            Assert.Same(end, kept.start);
            // no recorded frame: as picked
            var asPicked = BridgeRevit.OrientLike(Rec("Bridge 5"), start, end, e => PostInfo(e));
            Assert.Same(start, asPicked.start);
            Assert.Same(start, BridgeRevit.OrientLike(null, start, end, e => PostInfo(e)).start);
        }

        [Fact]
        public void BridgeRecord_first_id_and_cut_member()
        {
            var items = new List<JObj> { new JObj { { "id", "5" } }, new JObj { { "id", "9" } } };
            Assert.Equal("9", BridgeRevit.FirstId(items, "9"));
            Assert.Equal("5", BridgeRevit.FirstId(items, "none"));
            Assert.Null(BridgeRevit.FirstId(new List<JObj>(), "9"));

            var m = new Bridge.Member
            {
                Key = "d", Role = "diagonal", P1 = (0.0, 0.0, 0.0), P2 = (10.0, 0.0, 2.0),
                EndCuts = new List<(int end, double f)> { (0, 0.1), (1, 0.2) },
            };
            Assert.Same(m, BridgeRevit.CutMember(m, new[] { 5 }));
            var both = BridgeRevit.CutMember(m);
            AlmostEqual(1.0, both.P1.Item1);
            AlmostEqual(0.2, both.P1.Item3);
            AlmostEqual(8.0, both.P2.Item1);
            AlmostEqual(1.6, both.P2.Item3);
            Assert.Null(both.EndCuts);
            Assert.NotNull(m.EndCuts);
            var start = BridgeRevit.CutMember(m, new[] { 0 });
            AlmostEqual(1.0, start.P1.Item1);
            AlmostEqual(10.0, start.P2.Item1);
            var plain = new Bridge.Member { P1 = (0.0, 0.0, 0.0), P2 = (1.0, 0.0, 0.0) };
            Assert.Same(plain, BridgeRevit.CutMember(plain));
        }
    }
}
