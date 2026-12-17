using System;
using System.Collections.Generic;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    using V3 = System.ValueTuple<double, double, double>;

    /// <summary>
    /// The pure parts of the Export Manholes button (plane name filter,
    /// records, sorting, file naming). Ports tests/test_manhole_export.py one
    /// to one, then adds checks whose expected values were produced by
    /// running the Python originals under IronPython 2.7.12 (floats in JSON
    /// are 17 significant digits there).
    /// </summary>
    public class ManholeExportTests
    {
        private static double ToMm(double v)
        {
            return Py.Round(v * 304.8, 2);
        }

        private static JObj Obj(params object[] kv)
        {
            var o = new JObj();
            for (int i = 0; i < kv.Length; i += 2) o[(string)kv[i]] = kv[i + 1];
            return o;
        }

        private static string D(object v)
        {
            return Json.Dumps(v);
        }

        // keys sorted: IronPython's dict order is its hash order, DCAccelerate keeps
        // insertion order (docs/PORTING.md 7.1), so records compare sorted
        private static string DS(object v)
        {
            return Json.Dumps(v, sortKeys: true);
        }

        private static readonly string AllNull =
            "{\"obstacle_around\": null, \"obstacle_under\": null, \"obstacle_over\": null}";

        // ---------------------------------------------------------------
        // class PlaneNames
        // ---------------------------------------------------------------

        [Fact]
        public void Wanted_names()
        {
            foreach (string n in new[] { "a1", "A7", "b3", "z6", "a_conduit_boundary_1",
                                         "Z_CONDUIT_BOUNDARY_2", " b_conduit_boundary_2 " })
                Assert.True(ManholeExport.PlaneWanted(n), n);
        }

        [Fact]
        public void Unwanted_names()
        {
            foreach (string n in new[] { "", null, "Center (Left/Right)", "a", "ab1", "c1",
                                         "a1x", "x1", "a_conduit_boundary", "conduit_boundary_1" })
                Assert.False(ManholeExport.PlaneWanted(n), n ?? "None");
        }

        [Fact]
        public void Axis()
        {
            Assert.Equal("a", ManholeExport.PlaneAxis("A3"));
            Assert.Equal("z", ManholeExport.PlaneAxis("z_conduit_boundary_1"));
        }

        // ---------------------------------------------------------------
        // class Records
        // ---------------------------------------------------------------

        [Fact]
        public void Plane_record_offset_and_units()
        {
            // plane through (2 ft, 0, 0) with normal +X -> offset 2 ft
            JObj r = ManholeExport.PlaneRecord("a1", (2.0, 0.0, 0.0), (1.0, 0.0, 0.0), ToMm);
            Assert.Equal(D(Obj("name", "a1", "axis", "a",
                               "normal", new JArr { 1.0, 0.0, 0.0 }, "offset_mm", 609.6,
                               "origin_mm", new JArr { 609.6, 0.0, 0.0 })), D(r));
            // a normal pointing the other way gives a negative offset
            r = ManholeExport.PlaneRecord("b7", (0.0, 3.0, 0.0), (0.0, -1.0, 0.0), ToMm);
            Assert.Equal(-914.4, (double)r["offset_mm"]);
            // the offset is origin . normal, so a point anywhere on the
            // plane gives the same offset
            JObj r1 = ManholeExport.PlaneRecord("z1", (5.0, 7.0, 1.0), (0.0, 0.0, 1.0), ToMm);
            JObj r2 = ManholeExport.PlaneRecord("z1", (-2.0, 0.0, 1.0), (0.0, 0.0, 1.0), ToMm);
            Assert.Equal((double)r1["offset_mm"], (double)r2["offset_mm"]);
        }

        [Fact]
        public void Sort_planes()
        {
            var names = new[] { "z1", "b_conduit_boundary_1", "a7", "a1", "b2",
                                "a_conduit_boundary_2", "z_conduit_boundary_1" };
            var recs = new List<JObj>();
            foreach (string n in names) recs.Add(ManholeExport.PlaneRecord(n, (0, 0, 0), (1, 0, 0), ToMm));
            var got = new List<string>();
            foreach (JObj r in ManholeExport.SortPlanes(recs)) got.Add((string)r["name"]);
            Assert.Equal(new[] { "a1", "a7", "a_conduit_boundary_2", "b2",
                                 "b_conduit_boundary_1", "z1",
                                 "z_conduit_boundary_1" }, got);
        }

        [Fact]
        public void Instance_record()
        {
            double c = Math.Cos(Py.Radians(30)), s = Math.Sin(Py.Radians(30));
            JObj r = ManholeExport.InstanceRecord(1234, "MH01", "1200x1200", (1.0, 2.0, 0.5),
                                                  (c, s, 0.0), (-s, c, 0.0), false, ToMm);
            Assert.Equal(1234L, r["id"]);
            Assert.Equal("MH01", r["mark"]);
            Assert.Equal("1200x1200", r["type"]);
            Assert.Equal(D(new JArr { 304.8, 609.6, 152.4 }), D(r["origin_mm"]));
            Assert.Equal(30.0, (double)r["rotation_deg"]);
            Assert.Equal(D(new JArr { Py.Round(c, 6), Py.Round(s, 6), 0.0 }), D(r["family_x_axis"]));
            Assert.False((bool)r["mirrored"]);
            // blank mark -> null, mirrored flag carried
            r = ManholeExport.InstanceRecord(5, "", "T", (0, 0, 0), (1, 0, 0), (0, 1, 0), true, ToMm);
            Assert.Null(r["mark"]);
            Assert.True((bool)r["mirrored"]);
            Assert.Equal(0.0, (double)r["rotation_deg"]);
            // no parameters given -> every flag present and null
            Assert.Equal(AllNull, D(r["params"]));
            // a 180 degree placement
            r = ManholeExport.InstanceRecord(6, null, "T", (0, 0, 0), (-1, 0, 0), (0, -1, 0), false, ToMm);
            Assert.Equal(180.0, (double)r["rotation_deg"]);
        }

        [Fact]
        public void Obstacle_flags()
        {
            Assert.Equal("obstacle_over", ManholeExport.ParamKey("Obstacle_Over"));
            Assert.Equal("obstacle_around", ManholeExport.ParamKey("obstable_around"));
            Assert.Null(ManholeExport.ParamKey("obstacle_sideways"));
            Assert.Null(ManholeExport.ParamKey("Mark"));
            Assert.Null(ManholeExport.ParamKey(null));
            Assert.True(ManholeExport.AsFlag(1));
            Assert.False(ManholeExport.AsFlag(0));
            Assert.Null(ManholeExport.AsFlag(null));
            Assert.True(ManholeExport.AsFlag(true));
            JObj flags = ManholeExport.ObstacleFlags(Obj("obstable_around", 1, "obstacle_under", 0,
                                                         "Width", 1200, "Mark", "MH01"));
            Assert.Equal("{\"obstacle_around\": true, \"obstacle_under\": false, \"obstacle_over\": null}", D(flags));
            // carried on the instance record and the family defaults
            JObj r = ManholeExport.InstanceRecord(7, "MH02", "T", (0, 0, 0), (1, 0, 0), (0, 1, 0), false, ToMm,
                                                  Obj("obstacle_over", 1));
            Assert.Equal(true, ((JObj)r["params"])["obstacle_over"]);
            Assert.Null(((JObj)r["params"])["obstacle_under"]);
            JObj f = ManholeExport.FamilyRecord("MH", new JObj[0], new JObj[0],
                                                Obj("obstable_around", 1, "obstacle_under", 1, "obstacle_over", 1));
            Assert.Equal("{\"obstacle_around\": true, \"obstacle_under\": true, \"obstacle_over\": true}",
                         D(f["param_defaults"]));
            Assert.Equal(AllNull, D(ManholeExport.FamilyRecord("MH", new JObj[0])["param_defaults"]));
        }

        [Fact]
        public void Export_document_keeps_only_families_with_planes()
        {
            JObj p = ManholeExport.PlaneRecord("a1", (0, 0, 0), (1, 0, 0), ToMm);
            var fams = new List<JObj>
            {
                ManholeExport.FamilyRecord("Manhole", new[] { p }, new[] { Obj("id", 1L) }),
                ManholeExport.FamilyRecord("Door", new JObj[0], new[] { Obj("id", 2L) }),
                null,
            };
            JObj d = ManholeExport.ExportDocument("C:\\proj\\model.rvt", fams);
            Assert.Equal("mm", d["units"]);
            Assert.Equal("C:\\proj\\model.rvt", d["source"]);
            var names = new List<string>();
            foreach (object fo in (JArr)d["families"]) names.Add((string)((JObj)fo)["family"]);
            Assert.Equal(new[] { "Manhole" }, names);
            // the whole thing is JSON serialisable
            Json.Dumps(d);
            Assert.Equal("", ManholeExport.ExportDocument(null, new JObj[0])["source"]);
        }

        // ---------------------------------------------------------------
        // class Naming
        // ---------------------------------------------------------------

        [Fact]
        public void Default_file_name()
        {
            Assert.Equal("Site A-manholes.json", ManholeExport.DefaultFileName("Site A.rvt"));
            Assert.Equal("MH_1200-manholes.json", ManholeExport.DefaultFileName("MH_1200.RFA"));
            Assert.Equal("Project1-manholes.json", ManholeExport.DefaultFileName("Project1"));
            Assert.Equal("model-manholes.json", ManholeExport.DefaultFileName(""));
        }

        [Fact]
        public void Ensure_json_ext()
        {
            Assert.Equal("C:\\x\\out.json", ManholeExport.EnsureJsonExt("C:\\x\\out"));
            Assert.Equal("C:\\x\\out.JSON", ManholeExport.EnsureJsonExt("C:\\x\\out.JSON"));
            Assert.Equal("", ManholeExport.EnsureJsonExt(""));
        }

        [Fact]
        public void Summary()
        {
            string none = ManholeExport.SummaryText(0, 0, "p");
            Assert.Contains("No family", none);
            Assert.Contains("a1-a7", none);
            string some = ManholeExport.SummaryText(2, 5, "C:\\out.json");
            Assert.Contains("2 family", some);
            Assert.Contains("5 placed", some);
            Assert.Contains("C:\\out.json", some);
            Assert.Contains("family document", ManholeExport.SummaryText(1, 0, "p", true));
        }

        // ---------------------------------------------------------------
        // differential checks: expected values from the Python original
        // ---------------------------------------------------------------

        [Theory]
        [InlineData("a12", true)]
        [InlineData("B007", true)]
        [InlineData("z_conduit_boundary_12", true)]
        [InlineData("a_Conduit_Boundary_3", true)]
        [InlineData("a 1", false)]
        [InlineData("a1\n", true)]
        [InlineData("\ta2", true)]
        [InlineData("a_conduit_boundary_", false)]
        [InlineData("A_CONDUIT_BOUNDARY_1", true)]
        [InlineData("b1 b2", false)]
        [InlineData("z0", true)]
        [InlineData("aa", false)]
        [InlineData("1a", false)]
        [InlineData("a-1", false)]
        [InlineData("a_conduit_boundary_1x", false)]
        public void Plane_wanted_matches_python(string name, bool want)
        {
            Assert.Equal(want, ManholeExport.PlaneWanted(name));
        }

        [Theory]
        [InlineData(" B2 ", "b")]
        [InlineData("b_conduit_boundary_9", "b")]
        [InlineData("Z1", "z")]
        public void Plane_axis_matches_python(string name, string want)
        {
            Assert.Equal(want, ManholeExport.PlaneAxis(name));
        }

        [Theory]
        [InlineData("", null)]
        [InlineData(" OBSTACLE_UNDER ", "obstacle_under")]
        [InlineData("Obstable_Over", "obstacle_over")]
        [InlineData("obstacle_around ", "obstacle_around")]
        [InlineData("obstable_obstable_", null)]
        [InlineData("OBSTABLE_UNDER", "obstacle_under")]
        [InlineData("obstacle over", null)]
        public void Param_key_matches_python(string name, string want)
        {
            Assert.Equal(want, ManholeExport.ParamKey(name));
        }

        [Fact]
        public void As_flag_matches_python()
        {
            var cases = new List<(object V, bool? Want)>
            {
                (false, false), (-1, true), (2, true), (0.0, false), (0.4, false), (0.9, false), (1.0, true),
                (-0.5, false), (-1.5, true), (2.5, true), ("1", true), ("0", false), ("abc", true), ("", false),
                (" 7 ", true), ("1.5", true), ("00", false), ("-0", false), ("+3", true),
                (new JArr(), false), (new JArr { 0L }, true), (new JObj(), false), (Obj("a", 1L), true),
                (double.NaN, true), (5L, true), (0L, false),
            };
            foreach (var c in cases)
                Assert.True(c.Want == ManholeExport.AsFlag(c.V), Py.Repr(c.V));
            // int(inf) is an OverflowError, which the Python does not catch
            Assert.Throws<OverflowException>(() => ManholeExport.AsFlag(double.PositiveInfinity));
        }

        [Fact]
        public void Obstacle_flags_match_python()
        {
            Assert.Equal(AllNull, D(ManholeExport.ObstacleFlags(null)));
            Assert.Equal(AllNull, D(ManholeExport.ObstacleFlags(new JObj())));
            Assert.Equal("{\"obstacle_around\": null, \"obstacle_under\": true, \"obstacle_over\": null}",
                         D(ManholeExport.ObstacleFlags(Obj("Obstacle_Over", null, "obstacle_under", true))));
        }

        [Fact]
        public void Vectors_and_units_match_python()
        {
            Assert.Equal("[0.123456, -1.0, 0.0]", D(ManholeExport.RoundVec(0.1234564, -0.9999996, 1e-7)));
            Assert.Equal("[1.0, 0.0, 0.0]", D(ManholeExport.RoundVec(1, 0, 0, 2)));
            Assert.Equal("[0.70710700000000004, -0.70710700000000004, 0.66666700000000001]",
                         D(ManholeExport.RoundVec(0.70710678118654757, -0.70710678118654746, 2.0 / 3.0)));
            Assert.Equal("[304.80000000000001, 152.40000000000001, 1000.0, -647.22900000000004, 0.0, 3763.0]", D(new JArr
            {
                ManholeExport.FeetToMm(1.0), ManholeExport.FeetToMm(0.5), ManholeExport.FeetToMm(3.28084),
                ManholeExport.FeetToMm(-2.123456, 3), ManholeExport.FeetToMm(0.0), ManholeExport.FeetToMm(12.3456789, 0),
            }));
            Assert.Equal("[2.0, -0.90000000000000013, 6.0]", Py.Repr(new List<object>
            {
                ManholeExport.PlaneOffset((2.0, 0.0, 0.0), (1.0, 0.0, 0.0)),
                ManholeExport.PlaneOffset((1.5, -2.25, 3.0), (0.6, 0.8, 0.0)),
                ManholeExport.PlaneOffset((1.0, 2.0, 3.0), (-0.5, 0.25, 2.0)),
            }));
        }

        [Fact]
        public void Plane_records_match_python()
        {
            Assert.Equal("{\"axis\": \"b\", \"name\": \"b7\", \"normal\": [0.0, -1.0, 0.0], \"offset_mm\": -914.39999999999998, \"origin_mm\": [0.0, 914.39999999999998, 0.0]}",
                         DS(ManholeExport.PlaneRecord("b7", (0.0, 3.0, 0.0), (0.0, -1.0, 0.0), ToMm)));
            Assert.Equal("{\"axis\": \"z\", \"name\": \"Z_Conduit_Boundary_2\", \"normal\": [0.0, 0.0, 1.0], \"offset_mm\": 3200.4000000000001, \"origin_mm\": [376.29000000000002, -2333.0400000000000, 3200.4000000000001]}",
                         DS(ManholeExport.PlaneRecord(" Z_Conduit_Boundary_2 ", (1.23456, -7.654321, 10.5), (0.0, 0.0, 1.0), ToMm)));
            Assert.Equal("{\"axis\": \"a\", \"name\": \"A3\", \"normal\": [0.70710700000000004, 0.70710700000000004, 0.0], \"offset_mm\": 1023.75, \"origin_mm\": [1066.8000000000000, 381.0, -228.59999999999999]}",
                         DS(ManholeExport.PlaneRecord("A3", (3.5, 1.25, -0.75), (0.70710678118654757, 0.70710678118654746, 0.0), ToMm)));
        }

        [Fact]
        public void Sorting_matches_python()
        {
            var names = new[] { "z1", "b_conduit_boundary_1", "a7", "a1", "b2", "a_conduit_boundary_2",
                                "z_conduit_boundary_1", "a10", "a2", "B1", "A_conduit_boundary_1", "Z3" };
            var recs = new List<JObj>();
            foreach (string n in names) recs.Add(ManholeExport.PlaneRecord(n, (0, 0, 0), (1, 0, 0), ToMm));
            var got = new List<string>();
            foreach (JObj r in ManholeExport.SortPlanes(recs)) got.Add((string)r["name"]);
            Assert.Equal(new[] { "A_conduit_boundary_1", "a1", "a10", "a2", "a7", "a_conduit_boundary_2", "B1", "b2",
                                 "b_conduit_boundary_1", "Z3", "z1", "z_conduit_boundary_1" }, got);
        }

        [Theory]
        [InlineData(1, 0, 0, 0.0)]
        [InlineData(0, 1, 0, 90.0)]
        [InlineData(-1, 0, 0, 180.0)]
        [InlineData(0, -1, 0, -90.0)]
        [InlineData(0.8660254037844387, 0.49999999999999994, 0.0, 30.0)]
        [InlineData(0.5, 0.5, 0.7, 45.0)]
        [InlineData(-0.3, -0.9, 0.1, -108.435)]
        [InlineData(0.0, 0.0, 1.0, 0.0)]
        [InlineData(0.9396926207859084, -0.3420201433256687, 0.0, -20.0)]
        [InlineData(0.12345, 0.98765, 0.0, 82.875)]
        [InlineData(-0.8, 0.6, 0.0, 143.13)]
        public void Rotation_matches_python(double x, double y, double z, double want)
        {
            Assert.Equal(want, ManholeExport.RotationDeg((x, y, z)));
        }

        [Fact]
        public void Instance_records_match_python()
        {
            double c = Math.Cos(Py.Radians(30)), s = Math.Sin(Py.Radians(30));
            Assert.Equal("{\"family_x_axis\": [0.86602500000000004, 0.5, 0.0], \"family_y_axis\": [-0.5, 0.86602500000000004, 0.0], \"id\": 1234, \"mark\": \"MH01\", \"mirrored\": false, \"origin_mm\": [304.80000000000001, 609.60000000000002, 152.40000000000001], \"params\": {\"obstacle_around\": null, \"obstacle_over\": null, \"obstacle_under\": null}, \"rotation_deg\": 30.0, \"type\": \"1200x1200\"}",
                         DS(ManholeExport.InstanceRecord(1234, "MH01", "1200x1200", (1.0, 2.0, 0.5), (c, s, 0.0), (-s, c, 0.0), false, ToMm)));
            Assert.Equal("{\"family_x_axis\": [1.0, 0.0, 0.0], \"family_y_axis\": [0.0, 1.0, 0.0], \"id\": 7, \"mark\": \"MH02\", \"mirrored\": false, \"origin_mm\": [0.0, 0.0, 0.0], \"params\": {\"obstacle_around\": null, \"obstacle_over\": true, \"obstacle_under\": null}, \"rotation_deg\": 0.0, \"type\": \"T\"}",
                         DS(ManholeExport.InstanceRecord(7, "MH02", "T", (0, 0, 0), (1, 0, 0), (0, 1, 0), false, ToMm, Obj("obstacle_over", 1))));
            Assert.Equal("{\"family_x_axis\": [0.59999999999999998, -0.80000000000000004, 0.0], \"family_y_axis\": [0.80000000000000004, 0.59999999999999998, 0.0], \"id\": 9876543210, \"mark\": \"M\\u00fc\", \"mirrored\": true, \"origin_mm\": [3085.6300000000001, -6295.4399999999996, 1016.0], \"params\": {\"obstacle_around\": false, \"obstacle_over\": null, \"obstacle_under\": true}, \"rotation_deg\": -53.130000000000003, \"type\": \"None\"}",
                         DS(ManholeExport.InstanceRecord(9876543210L, "M\u00fc", null, (10.123456, -20.654321, 3.3333333), (0.6, -0.8, 0.0), (0.8, 0.6, 0.0), true, ToMm,
                                                         Obj("Obstable_Around", 0, "OBSTACLE_UNDER", 1, "x", 5))));
        }

        [Fact]
        public void Documents_match_python()
        {
            JObj p = ManholeExport.PlaneRecord("a1", (0, 0, 0), (1, 0, 0), ToMm);
            JObj p2 = ManholeExport.PlaneRecord("Z2", (0, 0, 1.5), (0, 0, 1), ToMm);
            var fams = new List<JObj>
            {
                ManholeExport.FamilyRecord("Manhole", new[] { p2, p }, new[] { Obj("id", 1L) }),
                ManholeExport.FamilyRecord("Door", new JObj[0], new[] { Obj("id", 2L) }),
                null,
                new JObj(),
            };
            JObj d = ManholeExport.ExportDocument("C:\\proj\\model.rvt", fams);
            Assert.Equal("{\"families\": [{\"family\": \"Manhole\", \"instances\": [{\"id\": 1}], \"param_defaults\": {\"obstacle_around\": null, \"obstacle_over\": null, \"obstacle_under\": null}, \"planes\": [{\"axis\": \"a\", \"name\": \"a1\", \"normal\": [1.0, 0.0, 0.0], \"offset_mm\": 0.0, \"origin_mm\": [0.0, 0.0, 0.0]}, {\"axis\": \"z\", \"name\": \"Z2\", \"normal\": [0.0, 0.0, 1.0], \"offset_mm\": 457.19999999999999, \"origin_mm\": [0.0, 0.0, 457.19999999999999]}]}], \"source\": \"C:\\\\proj\\\\model.rvt\", \"units\": \"mm\"}",
                         DS(d));
            // the file Export Manholes writes: pymep_json.dumps(data, indent=2) - lines end in ", "
            Assert.Equal("{\n  \"families\": [\n    {\n      \"family\": \"Manhole\", \n      \"instances\": [\n        {\n          \"id\": 1\n        }\n      ], \n      \"param_defaults\": {\n        \"obstacle_around\": null, \n        \"obstacle_over\": null, \n        \"obstacle_under\": null\n      }, \n      \"planes\": [\n        {\n          \"axis\": \"a\", \n          \"name\": \"a1\", \n          \"normal\": [\n            1.0, \n            0.0, \n            0.0\n          ], \n          \"offset_mm\": 0.0, \n          \"origin_mm\": [\n            0.0, \n            0.0, \n            0.0\n          ]\n        }, \n        {\n          \"axis\": \"z\", \n          \"name\": \"Z2\", \n          \"normal\": [\n            0.0, \n            0.0, \n            1.0\n          ], \n          \"offset_mm\": 457.19999999999999, \n          \"origin_mm\": [\n            0.0, \n            0.0, \n            457.19999999999999\n          ]\n        }\n      ]\n    }\n  ], \n  \"source\": \"C:\\\\proj\\\\model.rvt\", \n  \"units\": \"mm\"\n}",
                         Json.Dumps(d, indent: 2, sortKeys: true));
            Assert.Equal("{\"families\": [], \"source\": \"\", \"units\": \"mm\"}", DS(ManholeExport.ExportDocument(null, new JObj[0])));
            Assert.Equal("{\"families\": [{\"family\": \"Sch\\u00e4cht\", \"instances\": [], \"param_defaults\": {\"obstacle_around\": null, \"obstacle_over\": null, \"obstacle_under\": null}, \"planes\": [{\"axis\": \"a\", \"name\": \"a1\", \"normal\": [1.0, 0.0, 0.0], \"offset_mm\": 0.0, \"origin_mm\": [0.0, 0.0, 0.0]}]}], \"source\": \"\", \"units\": \"mm\"}",
                         DS(ManholeExport.ExportDocument("", new[] { ManholeExport.FamilyRecord("Sch\u00e4cht", new[] { p }, null, null) })));
        }

        [Theory]
        [InlineData(null, "model-manholes.json")]
        [InlineData("  Tower.Rvt  ", "Tower-manholes.json")]
        [InlineData(".rvt", "model-manholes.json")]
        [InlineData("a.rvt.rfa", "a.rvt-manholes.json")]
        [InlineData("model.rvt.bak", "model.rvt.bak-manholes.json")]
        [InlineData("x.RFA ", "x-manholes.json")]
        [InlineData("   ", "model-manholes.json")]
        [InlineData("A.rVt", "A-manholes.json")]
        public void Default_file_name_matches_python(string title, string want)
        {
            Assert.Equal(want, ManholeExport.DefaultFileName(title));
        }

        [Theory]
        [InlineData(null, "")]
        [InlineData("a.json", "a.json")]
        [InlineData("a.Json ", "a.Json .json")]
        [InlineData("out.json.txt", "out.json.txt.json")]
        [InlineData(".json", ".json")]
        public void Ensure_json_ext_matches_python(string path, string want)
        {
            Assert.Equal(want, ManholeExport.EnsureJsonExt(path));
        }

        [Fact]
        public void Summaries_match_python()
        {
            string none = "No family with the manhole plane convention was found.\n\nExpected reference planes named: a1-a7, b1-b7, z1-z6, a_conduit_boundary_1/2, b_conduit_boundary_1/2, z_conduit_boundary_1/2.\n\nNothing was written.";
            Assert.Equal(none, ManholeExport.SummaryText(0, 0, "p"));
            Assert.Equal("Exported from the project:\n\n  2 family(ies) with the plane convention\n  5 placed instance(s)\n\nC:\\out.json",
                         ManholeExport.SummaryText(2, 5, "C:\\out.json"));
            Assert.Equal("Exported from the family document:\n\n  1 family(ies) with the plane convention\n  0 placed instance(s)\n\np",
                         ManholeExport.SummaryText(1, 0, "p", true));
            Assert.Equal(none, ManholeExport.SummaryText(0, 3, "p", true));
        }

        /// <summary>os.path.dirname as Python 2.7's ntpath works it out - where the save dialog opens.</summary>
        [Theory]
        [InlineData("C:\\proj\\model.rvt", "C:\\proj")]
        [InlineData("C:\\model.rvt", "C:\\")]
        [InlineData("C:model.rvt", "C:")]
        [InlineData("model.rvt", "")]
        [InlineData("C:\\a\\b\\", "C:\\a\\b")]
        [InlineData("C:/a/b/c.rvt", "C:/a/b")]
        [InlineData("\\\\server\\share\\dir\\m.rvt", "\\\\server\\share\\dir")]
        [InlineData("\\\\server\\share\\m.rvt", "\\\\server\\share\\")]
        [InlineData("\\\\server\\share", "\\\\server\\share")]
        [InlineData("Autodesk Docs://Project/Folder/Model.rvt", "Autodesk Docs://Project/Folder")]
        [InlineData("BIM 360://Project/Model.rvt", "BIM 360://Project")]
        [InlineData("D:\\Work\\Site A\\Site A.rvt", "D:\\Work\\Site A")]
        [InlineData("\\m.rvt", "\\")]
        [InlineData("/", "/")]
        [InlineData("\\\\", "\\\\")]
        [InlineData("a\\\\b\\\\c", "a\\\\b")]
        [InlineData("C:\\", "C:\\")]
        [InlineData("C:", "C:")]
        [InlineData("x", "")]
        [InlineData("\\\\\\a\\b", "\\\\\\a")]
        [InlineData("//server/share/a/b.rvt", "//server/share/a")]
        [InlineData("RSN://host/folder/m.rvt", "RSN://host/folder")]
        [InlineData("C:\\a//b\\c", "C:\\a//b")]
        public void Dirname_matches_python27(string path, string want)
        {
            Assert.Equal(want, ExportManholesLogic.DirName(path));
        }
    }
}
