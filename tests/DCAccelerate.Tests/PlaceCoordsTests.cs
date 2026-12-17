using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Unit tests for PlaceCoords - the typed points, units and coordinate
    /// systems, and the family search (port of tests/test_place_coords.py,
    /// test for test, in the same order).
    /// </summary>
    public class PlaceCoordsTests
    {
        /// <summary>unittest's assertAlmostEqual: the difference rounds to zero at <paramref name="places"/> decimals.</summary>
        internal static void AlmostEqual(double expected, double actual, int places = 7)
        {
            Assert.True(Math.Round(Math.Abs(actual - expected), places) == 0.0,
                Py.Fmt("{0!r} != {1!r} within {2} places", expected, actual, places));
        }

        // ---- Parsing ------------------------------------------------------

        [Fact]
        public void Parsing_test_xy_and_xyz()
        {
            var (pts, errs) = PlaceCoords.ParsePoints("10, 20\n30, 40, 1.5\n");
            Assert.Empty(errs);
            Assert.Equal(new[] { (10.0, 20.0, 0.0, false), (30.0, 40.0, 1.5, true) },
                         pts.Select(p => (p.X, p.Y, p.Z, p.HasZ)).ToArray());
            Assert.Equal(new[] { 1, 2 }, pts.Select(p => p.Line).ToArray());
        }

        [Fact]
        public void Parsing_test_separators_and_labels()
        {
            var (pts, errs) = PlaceCoords.ParsePoints("1;2;3\n4\t5\n6 7 8\nx=9, y=10, z=11\nE: 12  N: 13");
            Assert.Empty(errs);
            Assert.Equal(new[] { (1.0, 2.0, 3.0), (4.0, 5.0, 0.0), (6.0, 7.0, 8.0), (9.0, 10.0, 11.0), (12.0, 13.0, 0.0) },
                         pts.Select(p => (p.X, p.Y, p.Z)).ToArray());
        }

        [Fact]
        public void Parsing_test_autocad_id_lines()
        {
            // AutoCAD's ID command: a label, spaces, '=', spaces, the value, and
            // runs of spaces between them - pasted as it is, several lines at once
            string text = "X = 47289.0     Y = 47289.0     Z = 47289.0\n" +
                          "  X = -12.5000     Y = 7.2500     Z = 0.0000\n" +
                          "P1605 X = 523100.25     Y = 181200.50     Z = 1.2\n" +
                          "X = 1.5     Y = 2.5\n" +
                          "X =3   Y= 4   Z :5";
            var (pts, errs) = PlaceCoords.ParsePoints(text);
            Assert.Empty(errs);
            Assert.Equal(new[]
                         {
                             (47289.0, 47289.0, 47289.0, true), (-12.5, 7.25, 0.0, true),
                             (523100.25, 181200.5, 1.2, true), (1.5, 2.5, 0.0, false),
                             (3.0, 4.0, 5.0, true),
                         },
                         pts.Select(p => (p.X, p.Y, p.Z, p.HasZ)).ToArray());
            Assert.Equal(new[] { "", "", "P1605", "", "" }, pts.Select(p => p.Name).ToArray());
            // Z is the offset above the level, the same as a typed third number
            var (same, _) = PlaceCoords.ParsePoints("47289.0, 47289.0, 47289.0");
            Assert.Equal((pts[0].X, pts[0].Y, pts[0].Z), (same[0].X, same[0].Y, same[0].Z));
            PlaceCoords.PreparedPoint t = PlaceCoords.Prepare(Py.Slice(pts, null, 1), "mm", 10.0, "internal")[0];
            AlmostEqual(10.0 + 47289.0 / 304.8, t.Z);
            // a Mark followed by a colon reads as before - only letters-only
            // labels are joined to their value
            var (mark, markErrs) = PlaceCoords.ParsePoints("P1605: 12.5 8.0");
            Assert.Empty(markErrs);
            Assert.Equal((12.5, 8.0, "P1605:"), (mark[0].X, mark[0].Y, mark[0].Name));
        }

        [Fact]
        public void Parsing_test_names_blank_lines_and_comments()
        {
            var (pts, errs) = PlaceCoords.ParsePoints("# piles\n\nP1605, 10, 20\n30, 40, 2, P1606\n  \n");
            Assert.Empty(errs);
            Assert.Equal(new[] { "P1605", "P1606" }, pts.Select(p => p.Name).ToArray());
            Assert.Equal(2.0, pts[1].Z);
        }

        [Fact]
        public void Parsing_test_default_z()
        {
            var (pts, _) = PlaceCoords.ParsePoints("1, 2", defaultZ: 0.5);
            Assert.Equal(0.5, pts[0].Z);
            Assert.False(pts[0].HasZ);
        }

        [Fact]
        public void Parsing_test_errors()
        {
            var (pts, errs) = PlaceCoords.ParsePoints("1\n1, 2, 3, 4, 5, 6\na b 1 2\n5, 6");
            Assert.Single(pts);
            Assert.Equal(new[]
                         {
                             (1, "needs at least x and y"), (2, "more than five numbers"),
                             (3, "more than one word on the line"),
                         },
                         errs.Select(e => (e.line, e.why)).ToArray());
        }

        [Fact]
        public void Parsing_test_lines_with_an_end_point()
        {
            var (pts, errs) = PlaceCoords.ParsePoints("1, 2, 3, 4\nB1, 1, 2, 3, 4, 0.5\n7, 8, 9");
            Assert.Empty(errs);
            Assert.Equal(((double?)3.0, (double?)4.0, true, 0.0), (pts[0].X2, pts[0].Y2, pts[0].HasEnd, pts[0].Z));
            Assert.Equal(("B1", 0.5, true), (pts[1].Name, pts[1].Z, pts[1].HasZ));
            Assert.Equal((false, 9.0), (pts[2].HasEnd, pts[2].Z));
            Assert.Contains("2 with an end point", PlaceCoords.SummaryText(pts, errs, "m"));
            List<PlaceCoords.PreparedPoint> prepared = PlaceCoords.Prepare(pts, "m", 0.0);
            AlmostEqual(3 / 0.3048, prepared[0].X2.Value);
            Assert.Null(prepared[2].X2);
            Assert.Equal((prepared[0].X2.Value, prepared[0].Y2.Value), PlaceCoords.LineEnd(prepared[0]));
            var (ex, ey) = PlaceCoords.LineEnd(prepared[2]);
            AlmostEqual(1 / 0.3048, ex - prepared[2].X);
            AlmostEqual(prepared[2].Y, ey);
        }

        [Fact]
        public void Parsing_test_adaptive_points_spread()
        {
            var pt = new PlaceCoords.PreparedPoint { X = 0.0, Y = 0.0, HasEnd = false };
            Assert.Equal(new[] { (0.0, 0.0) }, PlaceCoords.SpreadPoints(pt, 1).ToArray());
            List<(double x, double y)> three = PlaceCoords.SpreadPoints(pt, 3);
            AlmostEqual(2 / 0.3048, three[2].x);
            var pt2 = new PlaceCoords.PreparedPoint { X = 0.0, Y = 0.0, X2 = 0.0, Y2 = 10.0, HasEnd = true };
            List<(double x, double y)> four = PlaceCoords.SpreadPoints(pt2, 4);
            Assert.Equal(new[] { (0.0, 0.0), (0.0, 10.0) }, Py.Slice(four, null, 2).ToArray());
            AlmostEqual(30.0, four[3].y);
        }

        [Fact]
        public void Parsing_test_summary()
        {
            var (pts, errs) = PlaceCoords.ParsePoints("1, 2\n3, 4, 5\nbad");
            string s = PlaceCoords.SummaryText(pts, errs, "m");
            Assert.Contains("2 point(s) read in metres", s);
            Assert.Contains("1 with an offset, the rest at the level", s);
            Assert.Contains("line 3 skipped - needs at least x and y: 'bad'", s);
            Assert.Equal("Type one point per line: x, y  or  x, y, z.",
                         PlaceCoords.SummaryText(new List<PlaceCoords.TypedPoint>(),
                                                 new List<(int line, string text, string why)>(), "m"));
            (pts, _) = PlaceCoords.ParsePoints("P1, 1, 2");
            var none = new List<(int line, string text, string why)>();
            Assert.Contains("1 named (goes to Mark)", PlaceCoords.SummaryText(pts, none, "mm"));
            Assert.Contains("all at the level (no z typed)", PlaceCoords.SummaryText(pts, none, "mm"));
        }

        // ---- Maths --------------------------------------------------------

        [Fact]
        public void Maths_test_units()
        {
            AlmostEqual(1.0, PlaceCoords.ToFeet(1, "ft"));
            AlmostEqual(1.0, PlaceCoords.ToFeet(0.3048, "m"));
            AlmostEqual(1.0, PlaceCoords.ToFeet(304.8, "mm"));
            Assert.Throws<ValueError>(() => PlaceCoords.ToFeet(1, "yd"));
        }

        [Fact]
        public void Maths_test_internal_and_pbp()
        {
            Assert.Equal((1.0, 2.0), PlaceCoords.InternalXy(1, 2));
            Assert.Equal((11.0, 22.0), PlaceCoords.InternalXy(1, 2, "pbp", pbpX: 10, pbpY: 20));
            Assert.Throws<ValueError>(() => PlaceCoords.InternalXy(1, 2, "elsewhere"));
        }

        [Fact]
        public void Maths_test_shared_round_trip()
        {
            double east = 523000.0, north = 181000.0, angle = Py.Radians(30.0);
            foreach (var (ix, iy) in new[] { (0.0, 0.0), (100.0, 0.0), (0.0, 100.0), (-37.5, 12.25) })
            {
                var (sx, sy) = PlaceCoords.SharedXy(ix, iy, east, north, angle);
                var (bx, by) = PlaceCoords.InternalXy(sx, sy, "shared", east: east, north: north, angle: angle);
                AlmostEqual(ix, bx, places: 6);
                AlmostEqual(iy, by, places: 6);
            }
            // the internal origin reads as (east, north) in shared coordinates
            Assert.Equal((0.0, 0.0), PlaceCoords.InternalXy(east, north, "shared", east: east, north: north,
                                                            angle: angle));
            // a point 100 ft along project north, model rotated 90 deg anticlockwise:
            // shared = (east - 100, north)
            var (x, y) = PlaceCoords.InternalXy(east - 100, north, "shared", east: east, north: north,
                                                angle: Py.Radians(90));
            AlmostEqual(0.0, x, places: 6);
            AlmostEqual(100.0, y, places: 6);
        }

        [Fact]
        public void Maths_test_prepare()
        {
            var (pts, _) = PlaceCoords.ParsePoints("P1, 1000, 2000\n3000, 4000, 500");
            List<PlaceCoords.PreparedPoint> prepared = PlaceCoords.Prepare(pts, "mm", levelElevationFt: 10.0);
            AlmostEqual(1000 / 304.8, prepared[0].X);
            AlmostEqual(10.0, prepared[0].Z);
            Assert.Equal("P1", prepared[0].Name);
            AlmostEqual(10.0 + 500 / 304.8, prepared[1].Z);
            AlmostEqual(500 / 304.8, prepared[1].Offset);
            Assert.Equal(500.0, prepared[1].TypedZ);
            List<PlaceCoords.PreparedPoint> prepared2 = PlaceCoords.Prepare(
                pts, "m", 0.0, system: "pbp", position: new PlaceCoords.Position { PbpX = 1.0, PbpY = 2.0 });
            AlmostEqual(1000 / 0.3048 + 1.0, prepared2[0].X);
        }

        // ---- Reading ------------------------------------------------------
        // Element Coordinates: internal feet out to the three systems.

        private static PlaceCoords.Position POS()
        {
            return new PlaceCoords.Position
            {
                East = 1000.0, North = 2000.0, Elev = 50.0, Angle = Py.Radians(30.0),
                PbpX = 10.0, PbpY = 20.0, PbpZ = 5.0,
            };
        }

        private static List<PlaceCoords.Row> ROWS()
        {
            return new List<PlaceCoords.Row>
            {
                new PlaceCoords.Row
                {
                    Name = "P1605", Point = "location", X = 100.0, Y = 200.0, Z = 30.0,
                    Level = "L1", Label = "Pile Cap : 600 dia", Id = 1234,
                },
                new PlaceCoords.Row
                {
                    Name = "", Point = "start", X = 0.0, Y = 0.0, Z = 0.0,
                    Level = "", Label = "Pipe", Id = 99,
                },
            };
        }

        [Fact]
        public void Reading_test_from_feet()
        {
            AlmostEqual(0.3048, PlaceCoords.FromFeet(1.0, "m"));
            AlmostEqual(304.8, PlaceCoords.FromFeet(1.0, "mm"));
            AlmostEqual(2.0, PlaceCoords.FromFeet(2.0, "ft"));
        }

        [Fact]
        public void Reading_test_systems()
        {
            Assert.Equal((1.0, 2.0, 3.0), PlaceCoords.CoordsIn("internal", 1, 2, 3, POS()));
            Assert.Equal((1.0, 2.0, 3.0), PlaceCoords.CoordsIn("pbp", 11, 22, 8, POS()));
            var (X, Y, Z) = PlaceCoords.CoordsIn("shared", 0, 0, 0, POS());
            AlmostEqual(1000.0, X);
            AlmostEqual(2000.0, Y);
            AlmostEqual(50.0, Z);
            // back through internal_xy
            var shared = PlaceCoords.CoordsIn("shared", 100, 200, 30, POS());
            var (x, y) = PlaceCoords.InternalXy(shared.x, shared.y, system: "shared", east: 1000.0, north: 2000.0,
                                                angle: Py.Radians(30.0));
            AlmostEqual(100.0, x, places: 6);
            AlmostEqual(200.0, y, places: 6);
            Assert.Throws<ValueError>(() => PlaceCoords.CoordsIn("nope", 0, 0, 0));
        }

        [Fact]
        public void Reading_test_table()
        {
            string text = PlaceCoords.CoordsTable(ROWS(), "shared", "m", position: POS());
            List<string> lines = Py.Split(text, "\n");
            Assert.Equal(new[] { "Name", "Point", "Easting (metres)", "Northing (metres)", "Elevation (metres)" },
                         Py.Slice(Py.Split(lines[0], "\t"), null, 5).ToArray());
            List<string> cells = Py.Split(lines[1], "\t");
            Assert.Equal("P1605", cells[0]);
            Assert.Equal("1234", Py.At(cells, -1));
            Assert.Equal("L1", cells[5]);
            var (X, Y, Z) = PlaceCoords.CoordsIn("shared", 100.0, 200.0, 30.0, POS());
            Assert.Equal(Py.Fmt("{0:.3f}", X * 0.3048), cells[2]);
            Assert.Equal(Py.Fmt("{0:.3f}", 80.0 * 0.3048), cells[4]);
            string mm = PlaceCoords.CoordsTable(ROWS(), "internal", "mm");
            Assert.Equal("30480", Py.Split(Py.Split(mm, "\n")[1], "\t")[2]);      // 100 ft
            Assert.Contains("X (millimetres)", mm);
        }

        [Fact]
        public void Reading_test_place_lines()
        {
            string text = PlaceCoords.PlaceLines(ROWS(), "internal", "m");
            Assert.Equal(new[] { "P1605, 30.480, 60.960", "0.000, 0.000" }, Py.Split(text, "\n").ToArray());
            var (pts, errs) = PlaceCoords.ParsePoints(text);
            Assert.Empty(errs);
            Assert.Equal("P1605", pts[0].Name);
            AlmostEqual(30.48, pts[0].X);
        }

        // ---- Moves --------------------------------------------------------
        // Move to Coordinates: pairing elements with typed points.

        private static List<PlaceCoords.Movable> Elems()
        {
            return new List<PlaceCoords.Movable>
            {
                new PlaceCoords.Movable { Id = 1, Name = "P1", X = 10.0, Y = 10.0, Z = 5.0, LevelZ = 0.0, Flat = false },
                new PlaceCoords.Movable { Id = 2, Name = "P2", X = 20.0, Y = 10.0, Z = 5.0, LevelZ = 0.0, Flat = false },
                new PlaceCoords.Movable
                {
                    Id = 3, Name = "", Label = "Filled Region", X = 30.0, Y = 10.0, Z = 0.0,
                    LevelZ = null, Flat = true,
                },
            };
        }

        private static List<PlaceCoords.PreparedPoint> Targets(string text)
        {
            var (pts, errs) = PlaceCoords.ParsePoints(text);
            Assert.Empty(errs);
            return PlaceCoords.Prepare(pts, "ft", 0.0);
        }

        [Fact]
        public void Moves_test_group_move_keeps_offsets()
        {
            PlaceCoords.MovePlan plan = PlaceCoords.PlanMoves(Elems(), Targets("100, 50"), reference: 1);
            Assert.Equal("group", plan.Mode);
            Assert.Equal(new[] { (90.0, 50.0), (100.0, 50.0), (110.0, 50.0) },
                         plan.Moves.Select(m => (m.To.x, m.To.y)).ToArray());
            Assert.Equal(new[] { 0.0, 0.0, 0.0 }, plan.Moves.Select(m => m.Dz).ToArray());
            PlaceCoords.MovePlan planZ = PlaceCoords.PlanMoves(Elems(), Targets("100, 50, 2"), reference: 0);
            Assert.Equal(new[] { -3.0, -3.0, 0.0 }, planZ.Moves.Select(m => m.Dz).ToArray());   // flat one stays level
        }

        [Fact]
        public void Moves_test_named()
        {
            PlaceCoords.MovePlan plan = PlaceCoords.PlanMoves(Elems(), Targets("p2, 0, 0\nP9, 1, 1"));
            Assert.Equal("named", plan.Mode);
            Assert.Equal(new long[] { 2 }, plan.Moves.Select(m => m.Id).ToArray());
            Assert.Equal((0.0, 0.0), (plan.Moves[0].To.x, plan.Moves[0].To.y));
            Assert.Equal(new long[] { 1, 3 }, plan.Stay.Select(e => e.Id).ToArray());
            Assert.Contains("no selected element has the Mark 'P9'", plan.Warnings[0]);
        }

        [Fact]
        public void Moves_test_ordered_and_z()
        {
            PlaceCoords.MovePlan plan = PlaceCoords.PlanMoves(Elems(), Targets("1, 1\n2, 2, 7\n3, 3, 7"));
            Assert.Equal("ordered", plan.Mode);
            Assert.Equal(new[] { 0.0, 2.0, 0.0 }, plan.Moves.Select(m => m.Dz).ToArray());
            AlmostEqual(Math.Sqrt(18 * 18 + 8 * 8 + 2 * 2), plan.Moves[1].Dist);
        }

        [Fact]
        public void Moves_test_refusals()
        {
            Assert.Throws<ValueError>(() => PlaceCoords.PlanMoves(Elems(), Targets("1, 1\n2, 2")));
            Assert.Throws<ValueError>(() => PlaceCoords.PlanMoves(Elems(), Targets("P1, 1, 1\n2, 2\n3, 3")));
            Assert.Throws<ValueError>(() => PlaceCoords.PlanMoves(new List<PlaceCoords.Movable>(), Targets("1, 1")));
            Assert.Throws<ValueError>(() => PlaceCoords.PlanMoves(Elems(), new List<PlaceCoords.PreparedPoint>()));
        }

        [Fact]
        public void Moves_test_text()
        {
            PlaceCoords.MovePlan plan = PlaceCoords.PlanMoves(Elems(), Targets("100, 50"), reference: 0);
            string text = PlaceCoords.MovesText(plan, "internal", "ft");
            Assert.Contains("3 element(s) move (moved together", text);
            Assert.Contains("P1: 10.000, 10.000  ->  100.000, 50.000   (98.489 ft)", text);
            Assert.Contains("Filled Region: 30.000, 10.000  ->  120.000, 50.000", text);
        }

        // ---- Search -------------------------------------------------------

        private static List<PlaceCoords.Entry> ENTRIES()
        {
            return new List<PlaceCoords.Entry>
            {
                new PlaceCoords.Entry { Label = "Pile Cap : 600 dia", Category = "Structural Foundations" },
                new PlaceCoords.Entry { Label = "Pile Cap : 900 dia", Category = "Structural Foundations" },
                new PlaceCoords.Entry { Label = "Pad Footing : 1200 x 1200", Category = "Structural Foundations" },
                new PlaceCoords.Entry { Label = "Concrete Column : 600 dia", Category = "Structural Columns" },
            };
        }

        [Fact]
        public void Search_test_words_and_case()
        {
            Assert.Equal(4, PlaceCoords.Search(ENTRIES(), "").Count);
            Assert.Equal(new[] { "Pile Cap : 600 dia", "Concrete Column : 600 dia" },
                         PlaceCoords.Search(ENTRIES(), "600 DIA").Select(e => e.Label).ToArray());
            Assert.Equal(new[] { "Pile Cap : 900 dia" },
                         PlaceCoords.Search(ENTRIES(), "cap 900").Select(e => e.Label).ToArray());
            Assert.Empty(PlaceCoords.Search(ENTRIES(), "steel"));
        }

        [Fact]
        public void Search_test_category_filter()
        {
            List<PlaceCoords.Entry> got = PlaceCoords.Search(ENTRIES(), "600", category: "Structural Columns");
            Assert.Equal(new[] { "Concrete Column : 600 dia" }, got.Select(e => e.Label).ToArray());
            Assert.Equal(3, PlaceCoords.Search(ENTRIES(), "", category: "Structural Foundations").Count);
        }

        [Fact]
        public void Search_test_label()
        {
            Assert.Equal("Pile Cap : 600 dia", PlaceCoords.TypeLabel("Pile Cap", "600 dia"));
        }
    }
}
