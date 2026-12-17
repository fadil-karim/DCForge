using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    using Pt = System.ValueTuple<double, double, double>;

    /// <summary>
    /// Copy CAD Lines (CAD Coordination panel): the layer list, the line
    /// styles, the layer search, laying lines flat, and the script's
    /// flat_curves run against Revit stand-ins. Ports tests/test_cad_lines.py
    /// one to one, then adds checks whose expected values were produced by
    /// running the Python originals.
    /// </summary>
    public class CadLinesTests
    {
        private static Dictionary<string, int> Counts(params object[] pairs)
        {
            var d = new Dictionary<string, int>();
            for (int i = 0; i < pairs.Length; i += 2) d[(string)pairs[i]] = (int)pairs[i + 1];
            return d;
        }

        // ---------------------------------------------------------------
        // class Layers
        // ---------------------------------------------------------------

        [Fact]
        public void Rows_sorted_and_ticked_from_last_time()
        {
            List<CadLines.LayerRow> rows = CadLines.LayerRows(
                Counts("WALLS", 12, "a-door", 3, CadLines.NO_LAYER, 1), new[] { "walls" });
            Assert.Equal(new[] { CadLines.NO_LAYER, "a-door", "WALLS" }, rows.Select(r => r.Name));
            Assert.Equal(new[] { false, false, true }, rows.Select(r => r.Pick));
            Assert.Equal(12, CadLines.Total(rows));
        }

        [Fact]
        public void Search()
        {
            Assert.True(CadLines.Matches("C-ROAD-KERB", "road kerb"));
            Assert.False(CadLines.Matches("C-ROAD-KERB", "road edge"));
            Assert.True(CadLines.Matches("anything", ""));
            Assert.Equal("", CadLines.RowFilter(""));
            Assert.Equal("Layer LIKE '%road%' AND Layer LIKE '%kerb%'", CadLines.RowFilter("road kerb"));
            Assert.Equal("Layer LIKE '%o''clock%' AND Layer LIKE '%50[%]%' AND Layer LIKE '%[[]x[]][*]%'",
                         CadLines.RowFilter("o'clock 50% [x]*"));
        }

        // ---------------------------------------------------------------
        // class Styles
        // ---------------------------------------------------------------

        [Fact]
        public void Usable_and_default()
        {
            List<string> names = CadLines.UsableStyles(
                new[] { "Kerb", "<Thin Lines>", "<Room Separation>", "<Sketch>", "<Hidden>", "Boundary" });
            Assert.Equal(new[] { "<Hidden>", "<Thin Lines>", "Boundary", "Kerb" }, names);
            Assert.Equal("Kerb", CadLines.DefaultStyle(names, "Kerb"));
            Assert.Equal("<Thin Lines>", CadLines.DefaultStyle(names, "Gone"));
            Assert.Equal("Kerb", CadLines.DefaultStyle(new[] { "Kerb" }, null));
            Assert.Null(CadLines.DefaultStyle(new string[0], null));
        }

        // ---------------------------------------------------------------
        // class Flat
        // ---------------------------------------------------------------

        [Fact]
        public void Segments_on_the_plane()
        {
            var segs = CadLines.Segments(new Pt[] { (0, 0, 5), (0.001, 0, 5), (1, 0, 6), (1, 1, 7) }, 2.0, 0.01);
            Assert.Equal(new[] { ((0.0, 0.0, 2.0), (1.0, 0.0, 2.0)), ((1.0, 0.0, 2.0), (1.0, 1.0, 2.0)) }, segs);
            Assert.Empty(CadLines.Segments(new Pt[] { (0, 0, 0), (0, 0, 9) }, 0.0, 0.01));   // vertical: nothing in plan
            Assert.True(CadLines.IsFlat(new[] { 3.0, 3.0, 3.0000001 }));
            Assert.False(CadLines.IsFlat(new[] { 3.0, 3.1 }));
        }

        [Fact]
        public void Report()
        {
            List<object[]> rows = CadLines.ReportRows(Counts("B", 3, "a", 2), Counts("B", 1), Counts("c", 4));
            Assert.Equal(4, rows.Count);
            Assert.Equal(new object[] { "a", 2, 0, 0 }, rows[0]);
            Assert.Equal(new object[] { "B", 3, 1, 0 }, rows[1]);
            Assert.Equal(new object[] { "c", 0, 0, 4 }, rows[2]);
            Assert.Equal(new object[] { "Total", 5, 1, 4 }, rows[3]);
        }

        // ---------------------------------------------------------------
        // the script's flat_curves against stand-ins
        // ---------------------------------------------------------------

        private const double MinLen = 0.01;

        private class Geo { }

        private class Curve : Geo
        {
            public bool IsBound = true;
            public List<Pt> Pts;

            public Curve(IEnumerable<Pt> pts) { Pts = pts.ToList(); }

            public virtual double Length
            {
                get
                {
                    double sum = 0.0;
                    for (int i = 0; i + 1 < Pts.Count; i++)
                        sum += Py.Hypot(Pts[i + 1].Item1 - Pts[i].Item1, Pts[i + 1].Item2 - Pts[i].Item2);
                    return sum;
                }
            }

            protected List<Pt> Moved(double dz)
            {
                return Pts.Select(p => (p.Item1, p.Item2, p.Item3 + dz)).ToList();
            }

            /// <summary>type(self)(moved points)</summary>
            public virtual Curve CreateTransformed(double dz) { return new Curve(Moved(dz)); }
        }

        private sealed class Line : Curve
        {
            public Line(IEnumerable<Pt> pts) : base(pts) { }
            public override Curve CreateTransformed(double dz) { return new Line(Moved(dz)); }
        }

        private sealed class Arc : Curve
        {
            public Pt Center;
            public double Radius;
            public (double A0, double A1)? Full;

            public Arc(IEnumerable<Pt> pts = null, Pt center = default(Pt), double radius = 0.0, bool bound = true)
                : base(pts ?? new Pt[0])
            {
                Center = center;
                Radius = radius;
                IsBound = bound;
            }

            public override Curve CreateTransformed(double dz) { return new Arc(Moved(dz), Center, Radius); }
        }

        private sealed class Spline : Curve
        {
            public Spline(IEnumerable<Pt> pts) : base(pts) { }
            public override Curve CreateTransformed(double dz) { return new Spline(Moved(dz)); }
        }

        private sealed class PolyLine : Geo
        {
            public List<Pt> Pts;
            public PolyLine(IEnumerable<Pt> pts) { Pts = pts.ToList(); }
        }

        /// <summary>A bound curve that reports a length but tessellates to nothing.</summary>
        private sealed class Hollow : Curve
        {
            public Hollow() : base(new Pt[0]) { }
            public override double Length { get { return 1.0; } }
        }

        private sealed class StandIns : CopyCADLinesLogic.IGeometry<Geo>
        {
            public bool IsPolyLine(Geo geo) { return geo is PolyLine; }
            public IList<Pt> GetCoordinates(Geo polyLine) { return ((PolyLine)polyLine).Pts; }
            public bool IsBound(Geo curve) { return ((Curve)curve).IsBound; }
            public bool IsArc(Geo curve) { return curve is Arc; }
            public Pt Center(Geo arc) { return ((Arc)arc).Center; }
            public double Radius(Geo arc) { return ((Arc)arc).Radius; }
            public IList<Pt> Tessellate(Geo curve) { return ((Curve)curve).Pts; }
            public double Length(Geo curve) { return ((Curve)curve).Length; }
            public Geo CreateTranslated(Geo curve, double dz) { return ((Curve)curve).CreateTransformed(dz); }
            public Geo LineCreateBound(Pt a, Pt b) { return new Line(new[] { a, b }); }

            public Geo ArcCreate(double x, double y, double z, double radius, double startAngle, double endAngle)
            {
                return new Arc(center: (x, y, z), radius: radius) { Full = (startAngle, endAngle) };
            }
        }

        private static List<Geo> FlatCurves(Geo geo, double z)
        {
            return CopyCADLinesLogic.FlatCurves(new StandIns(), geo, z, MinLen);
        }

        private static List<Pt> PtsOf(Geo c) { return ((Curve)c).Pts; }

        [Fact]
        public void Flat_line_moved_to_the_plane()
        {
            List<Geo> res = FlatCurves(new Line(new Pt[] { (0, 0, 5), (3, 4, 5) }), 2.0);
            Assert.Single(res);
            Assert.Equal(new Pt[] { (0, 0, 2), (3, 4, 2) }, PtsOf(res[0]));
        }

        [Fact]
        public void Flat_arc_and_spline_keep_their_kind()
        {
            var arc = new Arc(new Pt[] { (1, 0, 0), (0.7, 0.7, 0), (0, 1, 0) }, (0, 0, 0), 1.0);
            List<Geo> res = FlatCurves(arc, 3.0);
            Assert.IsType<Arc>(res[0]);
            Assert.All(PtsOf(res[0]), p => Assert.Equal(3.0, p.Item3));
            var sp = new Spline(new Pt[] { (0, 0, 1), (1, 1, 1), (2, 0, 1) });
            Assert.IsType<Spline>(FlatCurves(sp, 0.0)[0]);
        }

        [Fact]
        public void Full_circle()
        {
            var circle = new Arc(new Pt[0], (5, 6, 9), 2.5, bound: false);
            List<Geo> res = FlatCurves(circle, 1.0);
            Assert.Single(res);
            var made = (Arc)res[0];
            Assert.Equal(((5.0, 6.0, 1.0), 2.5), (made.Center, made.Radius));
            Assert.Equal(2 * Math.PI, made.Full.Value.A1, 7);
        }

        [Fact]
        public void Polyline_and_3d_curve_become_segments()
        {
            var pl = new PolyLine(new Pt[] { (0, 0, 0), (1, 0, 0), (1, 1, 0) });
            List<Geo> res = FlatCurves(pl, 2.0);
            Assert.Equal(2, res.Count);
            Assert.All(res, c => Assert.IsType<Line>(c));
            var sloped = new Spline(new Pt[] { (0, 0, 0), (1, 0, 1), (2, 0, 2) });
            res = FlatCurves(sloped, 0.5);
            Assert.Equal(2, res.Count);
            Assert.All(res.SelectMany(c => PtsOf(c)), p => Assert.Equal(0.5, p.Item3));
        }

        [Fact]
        public void Too_short()
        {
            Assert.Empty(FlatCurves(new Line(new Pt[] { (0, 0, 0), (0.001, 0, 0) }), 0.0));
        }

        // ---------------------------------------------------------------
        // beyond the Python tests: flat_curves, values from the Python script
        // run on the same stand-ins
        // ---------------------------------------------------------------

        [Fact]
        public void A_flat_curve_already_on_the_plane_is_used_as_it_is()
        {
            var line = new Line(new Pt[] { (0, 0, 2), (3, 4, 2) });
            List<Geo> res = FlatCurves(line, 2.0);
            Assert.Single(res);
            Assert.Same(line, res[0]);

            // within a billionth of a foot of the plane still counts as on it
            var near = new Line(new Pt[] { (0, 0, 2.0000000005), (3, 4, 2.0000000005) });
            Assert.Same(near, FlatCurves(near, 2.0)[0]);

            var off = new Line(new Pt[] { (0, 0, 2.000000002), (3, 4, 2.000000002) });
            res = FlatCurves(off, 2.0);
            Assert.NotSame(off, res[0]);
            Assert.IsType<Line>(res[0]);
            Assert.Equal(new Pt[] { (0, 0, 2), (3, 4, 2) }, PtsOf(res[0]));
        }

        [Fact]
        public void An_unbound_curve_that_is_no_arc_becomes_segments()
        {
            var open = new Spline(new Pt[] { (0, 0, 0), (1, 0, 3), (1, 2, 3) }) { IsBound = false };
            List<Geo> res = FlatCurves(open, 4.0);
            Assert.Equal(2, res.Count);
            Assert.All(res, c => Assert.IsType<Line>(c));
            Assert.Equal(new Pt[] { (0, 0, 4), (1, 0, 4) }, PtsOf(res[0]));
            Assert.Equal(new Pt[] { (1, 0, 4), (1, 2, 4) }, PtsOf(res[1]));
        }

        [Fact]
        public void A_polyline_skips_the_pieces_that_are_too_short_in_plan()
        {
            var pl = new PolyLine(new Pt[] { (0, 0, 0), (0.005, 0, 0), (0.02, 0, 1), (0.02, 0.004, 5), (5, 0.004, 5) });
            List<Geo> res = FlatCurves(pl, 1.0);
            Assert.Equal(2, res.Count);
            Assert.Equal(new Pt[] { (0, 0, 1), (0.02, 0, 1) }, PtsOf(res[0]));
            Assert.Equal(new Pt[] { (0.02, 0, 1), (5, 0.004, 1) }, PtsOf(res[1]));
            Assert.Empty(FlatCurves(new PolyLine(new Pt[0]), 1.0));
        }

        [Fact]
        public void Flatness_decides_between_moving_the_curve_and_cutting_it_up()
        {
            // a flat arc shorter than the minimum: nothing
            var tiny = new Arc(new Pt[] { (0, 0, 1), (0.002, 0.002, 1), (0.004, 0, 1) }, (0.002, 0, 1), 0.002);
            Assert.Empty(FlatCurves(tiny, 0.0));

            // heights within a millionth of a foot: still flat, moved as one curve
            var nearly = new Spline(new Pt[] { (0, 0, 1), (1, 1, 1.0000005), (2, 0, 1) });
            List<Geo> res = FlatCurves(nearly, 0.0);
            Assert.Single(res);
            Assert.IsType<Spline>(res[0]);
            Assert.Equal(new Pt[] { (0, 0, 0), (1, 1, 5.00000000069889e-07), (2, 0, 0) }, PtsOf(res[0]));

            // beyond it: straight segments in plan
            var bumpy = new Spline(new Pt[] { (0, 0, 1), (1, 1, 1.000002), (2, 0, 1) });
            res = FlatCurves(bumpy, 0.0);
            Assert.Equal(2, res.Count);
            Assert.All(res, c => Assert.IsType<Line>(c));
            Assert.Equal(new Pt[] { (0, 0, 0), (1, 1, 0) }, PtsOf(res[0]));
            Assert.Equal(new Pt[] { (1, 1, 0), (2, 0, 0) }, PtsOf(res[1]));

            // a line with heights: one segment in plan; a vertical one: nothing
            res = FlatCurves(new Line(new Pt[] { (0, 0, 0), (3, 4, 12) }), -1.0);
            Assert.Single(res);
            Assert.Equal(new Pt[] { (0, 0, -1), (3, 4, -1) }, PtsOf(res[0]));
            Assert.Empty(FlatCurves(new Line(new Pt[] { (1, 1, 0), (1, 1, 5) }), 0.0));
            Assert.Empty(FlatCurves(new Curve(new Pt[0]), 0.0));
        }

        [Fact]
        public void A_full_circle_is_redrawn_about_its_centre_at_the_new_height()
        {
            var circle = new Arc(new Pt[0], (-1.5, 2.25, 100.0), 0.75, bound: false);
            List<Geo> res = FlatCurves(circle, -3.0);
            Assert.Single(res);
            var made = (Arc)res[0];
            Assert.NotSame(circle, made);
            Assert.Equal((-1.5, 2.25, -3.0), made.Center);
            Assert.Equal(0.75, made.Radius);
            Assert.Equal((0.0, 6.283185307179586), made.Full.Value);
            Assert.Empty(made.Pts);
        }

        [Fact]
        public void A_bound_curve_without_points_fails_like_the_python_index_error()
        {
            // pts[0] on an empty tessellation: the Python raises IndexError there
            // (the command counts the line as failed and reports the reason)
            Assert.Throws<IndexOutOfRangeException>(() => FlatCurves(new Hollow(), 0.0));
        }

        // ---------------------------------------------------------------
        // beyond the Python tests: the pure module, values from pymep_cad_lines.py
        // ---------------------------------------------------------------

        private static string RowText(IEnumerable<CadLines.LayerRow> rows)
        {
            return string.Join(" | ", rows.Select(r => Py.Fmt("{0}:{1}:{2}", r.Name, r.Count, r.Pick)));
        }

        [Fact]
        public void Layer_rows_match_python()
        {
            Dictionary<string, int> counts = Counts("WALLS", 12, "a-door", 3, CadLines.NO_LAYER, 1, "Z-top", 7,
                                                    "0", 44, "\u00c4rger", 2, "B_b", 5);
            List<CadLines.LayerRow> rows = CadLines.LayerRows(counts, new[] { "walls", "Z-TOP", "nope" });
            Assert.Equal("(no layer):1:False | 0:44:False | a-door:3:False | B_b:5:False | WALLS:12:True | " +
                         "Z-top:7:True | \u00c4rger:2:False", RowText(rows));
            Assert.Equal(19, CadLines.Total(rows));

            const string none = "(no layer):1:False | 0:44:False | a-door:3:False | B_b:5:False | WALLS:12:False | " +
                                "Z-top:7:False | \u00c4rger:2:False";
            Assert.Equal(none, RowText(CadLines.LayerRows(counts)));
            Assert.Equal(none, RowText(CadLines.LayerRows(counts, null)));
            Assert.Equal(none, RowText(CadLines.LayerRows(counts, new JArr())));
            Assert.Equal(0, CadLines.Total(CadLines.LayerRows(counts)));
            Assert.Empty(CadLines.LayerRows(new Dictionary<string, int>(), new[] { "x" }));

            // what a hand-edited settings file can hold: a string gives its characters,
            // a mapping its keys, and a number is compared as its text
            Assert.Equal("a:1:True | b:2:True", RowText(CadLines.LayerRows(Counts("a", 1, "b", 2), "ab")));
            Assert.Equal("a:1:False | b:2:True",
                         RowText(CadLines.LayerRows(Counts("a", 1, "b", 2), new JObj { { "B", 1L } })));
            Assert.Equal("12:1:True | b:2:False",
                         RowText(CadLines.LayerRows(Counts("12", 1, "b", 2), new JArr { 12L })));
        }

        [Fact]
        public void Matches_match_python()
        {
            Assert.True(CadLines.Matches("anything", null));
            Assert.True(CadLines.Matches("C-ROAD-KERB", "  KERB   c-  "));
            Assert.False(CadLines.Matches("C-ROAD-KERB", "kerbs"));
            Assert.False(CadLines.Matches("", "x"));
            Assert.True(CadLines.Matches("", ""));
            Assert.True(CadLines.Matches("Road  Kerb", "road kerb"));
            Assert.True(CadLines.Matches("\u00c4rger", "\u00e4r"));
        }

        [Fact]
        public void Row_filters_match_python()
        {
            Assert.Equal("", CadLines.RowFilter(null));
            Assert.Equal("Layer LIKE '%a%'", CadLines.RowFilter("  a  "));
            Assert.Equal("Layer LIKE '%a''b''''c%'", CadLines.RowFilter("a'b''c"));
            Assert.Equal("Layer LIKE '%[[]%'", CadLines.RowFilter("["));
            Assert.Equal("Layer LIKE '%[]]%'", CadLines.RowFilter("]"));
            Assert.Equal("Layer LIKE '%[*][%]%'", CadLines.RowFilter("*%"));
            Assert.Equal("Layer LIKE '%A%' AND Layer LIKE '%B%' AND Layer LIKE '%C%'", CadLines.RowFilter("\tA\nB  C "));
            Assert.Equal("Layer LIKE '%100[%]%'", CadLines.RowFilter("100%"));
            Assert.Equal("Layer LIKE '%''''%'", CadLines.RowFilter("''"));
            Assert.Equal("Layer LIKE '%x[[]y[]]z%'", CadLines.RowFilter("x[y]z"));
        }

        [Fact]
        public void Usable_styles_match_python()
        {
            Assert.Empty(CadLines.UsableStyles(new string[0]));
            Assert.Equal(new[] { "<A>", "<z>", "a", "b", "B2" },
                         CadLines.UsableStyles(new[] { "b", "a", "B2", "<z>", "<A>", "a", "<Sketch>" }));
            Assert.Equal(new[] { "Lines" }, CadLines.UsableStyles(CadLines.NOT_DRAWABLE.Concat(new[] { "Lines" })));
            Assert.Equal(
                new[]
                {
                    "<Beyond>", "<Centerline>", "<Demolished>", "<Hidden>", "<Lines>", "<Medium Lines>", "<Overhead>",
                    "<Thin Lines>", "<Wide Lines>", "1 first", "_x", "Lines", "Lines 10", "lines2", "Zed",
                },
                CadLines.UsableStyles(new[]
                {
                    "<Lines>", "Lines", "lines2", "Lines 10", "<Wide Lines>", "<Medium Lines>", "<Thin Lines>", "<Hidden>",
                    "<Centerline>", "<Overhead>", "<Demolished>", "<Beyond>", "<Area Boundary>", "_x", "1 first", "Zed",
                }));
        }

        [Fact]
        public void Default_styles_match_python()
        {
            Assert.Equal("Lines", CadLines.DefaultStyle(new[] { "Kerb", "Lines" }, ""));
            Assert.Equal("<Lines>", CadLines.DefaultStyle(new[] { "Kerb", "<Lines>" }));
            Assert.Equal("Thin Lines", CadLines.DefaultStyle(new[] { "Kerb", "Thin Lines", "<Lines>", "Lines" }));
            Assert.Equal("Lines", CadLines.DefaultStyle(new[] { "Kerb", "<Lines>", "Lines" }, "kerb"));
            Assert.Equal("B", CadLines.DefaultStyle(new[] { "A", "B" }, "B"));
        }

        [Fact]
        public void Is_flat_matches_python()
        {
            Assert.True(CadLines.IsFlat(new double[0]));
            Assert.True(CadLines.IsFlat(new[] { 5.0 }));
            Assert.True(CadLines.IsFlat(new[] { 0.0, 1e-6 }));
            Assert.False(CadLines.IsFlat(new[] { 0.0, 1.0000001e-6 }));
            Assert.False(CadLines.IsFlat(new[] { 1.0, 1.0 + 2e-6, 1.0 }));
            Assert.True(CadLines.IsFlat(new[] { -1e-7, 1e-7 }));
            Assert.True(CadLines.IsFlat(new[] { 2.0, 2.0000009 }));
            Assert.True(CadLines.IsFlat(new[] { 0.0, 0.5 }, 0.5));
            Assert.False(CadLines.IsFlat(new[] { 0.0, 0.5 }, 0.49));
        }

        [Fact]
        public void Segments_match_python()
        {
            Assert.Empty(CadLines.Segments(new Pt[0], 1.0, 0.01));
            Assert.Empty(CadLines.Segments(new Pt[] { (1, 2, 3) }, 1.0, 0.01));
            Assert.Equal(
                new[]
                {
                    ((0.0, 0.0, -1.5), (3.0, 4.0, -1.5)), ((3.0, 4.0, -1.5), (3.02, 4.0, -1.5)),
                    ((3.02, 4.0, -1.5), (0.0, 0.0, -1.5)),
                },
                CadLines.Segments(new Pt[] { (0, 0, 0), (3, 4, 0), (3, 4, 1), (3.005, 4, 2), (3.02, 4, 3), (0, 0, 4) }, -1.5, 0.01));
            // a piece exactly as long as the minimum is kept
            Assert.Equal(
                new[] { ((0.0, 0.0, 0.0), (0.01, 0.0, 0.0)), ((0.01, 0.0, 0.0), (0.02, 0.0, 0.0)) },
                CadLines.Segments(new Pt[] { (0, 0, 0), (0.01, 0, 0), (0.02, 0, 0) }, 0.0, 0.01));
            // a repeated point is dropped
            Assert.Equal(
                new[] { ((1.5, -2.5, 7.25), (4.5, 1.5, 7.25)) },
                CadLines.Segments(new Pt[] { (1.5, -2.5, 0), (1.5, -2.5, 0), (4.5, 1.5, 0) }, 7.25, 0.0026));
        }

        [Fact]
        public void Report_rows_match_python()
        {
            List<object[]> rows = CadLines.ReportRows(Counts(), Counts(), Counts());
            Assert.Single(rows);
            Assert.Equal(new object[] { "Total", 0, 0, 0 }, rows[0]);

            rows = CadLines.ReportRows(Counts("x", 1), Counts("Y", 2, "x", 5), Counts("0", 9, "Y", 1));
            Assert.Equal(4, rows.Count);
            Assert.Equal(new object[] { "0", 0, 0, 9 }, rows[0]);
            Assert.Equal(new object[] { "x", 1, 5, 0 }, rows[1]);
            Assert.Equal(new object[] { "Y", 0, 2, 1 }, rows[2]);
            Assert.Equal(new object[] { "Total", 1, 7, 10 }, rows[3]);
        }

        [Fact]
        public void Settings_keys_and_fixed_names()
        {
            Assert.Equal("cad_lines_layers", CadLines.SETTINGS_LAYERS);
            Assert.Equal("cad_lines_style", CadLines.SETTINGS_STYLE);
            Assert.Equal("cad_lines_mode", CadLines.SETTINGS_MODE);
            Assert.Equal("cad_lines_level", CadLines.SETTINGS_LEVEL);
            Assert.Equal("(no layer)", CadLines.NO_LAYER);
            Assert.Equal(new[]
            {
                "<Sketch>", "<Area Boundary>", "<Room Separation>", "<Space Separation>", "<Beam Systems>",
                "<Insulation Batting Lines>", "<Path of Travel Lines>", "<Zone Boundary>", "<MEP Space Separation>",
            }, CadLines.NOT_DRAWABLE);
            Assert.Equal(new[] { "<Thin Lines>", "Thin Lines", "Lines", "<Lines>" }, CadLines.DEFAULT_STYLES);
        }
    }
}
