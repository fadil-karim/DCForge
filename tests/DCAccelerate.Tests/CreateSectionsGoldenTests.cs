using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;
using CS = DCAccelerate.Lib.ChamberSections;
using Logic = DCAccelerate.Lib.CreateSectionsLogic;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Differential checks of CreateSectionsLogic against the original functions and
    /// report block of 04_Chambers.panel/02_CreateSections.pushbutton/script.py. The
    /// expected values were printed by IronPython 2.7 running the script's own code.
    /// </summary>
    public class CreateSectionsGoldenTests
    {
        public static IEnumerable<object[]> Mm0Cases()
        {
            yield return new object[] { null, null };
            yield return new object[] { "", null };
            yield return new object[] { "   ", null };
            yield return new object[] { "0", (double?)0.0 };
            yield return new object[] { "12", (double?)12.0 };
            yield return new object[] { "12.5mm", (double?)12.5 };
            yield return new object[] { " 7,25 MM ", (double?)7.25 };
            yield return new object[] { "-1", null };
            yield return new object[] { "abc", null };
            yield return new object[] { "nan", null };
            yield return new object[] { "inf", null };
            yield return new object[] { "-inf", null };
            yield return new object[] { "1e3", (double?)1000.0 };
            yield return new object[] { "mm", null };
            yield return new object[] { "3 mm", (double?)3.0 };
            yield return new object[] { "+4", (double?)4.0 };
            yield return new object[] { ".5", (double?)0.5 };
            yield return new object[] { "1,000", (double?)1.0 };
            yield return new object[] { "0.0", (double?)0.0 };
            yield return new object[] { "-0", (double?)-0.0 };
            yield return new object[] { "  500  ", (double?)500.0 };
            yield return new object[] { "5mmmm", null };
            yield return new object[] { "1.5e-2", (double?)0.015 };
            yield return new object[] { "1 2", null };
        }

        [Theory]
        [MemberData(nameof(Mm0Cases))]
        public void Mm0_matches_python(string text, double? expected)
        {
            double? got = Logic.Mm0(text);
            Assert.Equal(expected, got);
            if (expected != null) Assert.Equal(BitConverter.DoubleToInt64Bits(expected.Value), BitConverter.DoubleToInt64Bits(got.Value));
        }

        [Fact]
        public void UniqueName_matches_python()
        {
            Assert.Equal("A", Logic.UniqueName("A", new HashSet<string> {  }));
            Assert.Equal("A_2", Logic.UniqueName("A", new HashSet<string> { "A" }));
            Assert.Equal("A_3", Logic.UniqueName("A", new HashSet<string> { "A", "A_2" }));
            Assert.Equal("A_2", Logic.UniqueName("A", new HashSet<string> { "A", "A_3" }));
            Assert.Equal("K SIDE A_4", Logic.UniqueName("K SIDE A", new HashSet<string> { "K SIDE A", "K SIDE A_2", "K SIDE A_3", "x" }));
            Assert.Equal("_2", Logic.UniqueName("", new HashSet<string> { "" }));
        }

        [Fact]
        public void Sanitize_and_Stem_match_python()
        {
            Assert.Equal("LV1/Z1", Logic.Sanitize("LV1/Z1"));
            Assert.Equal("K1_2", Logic.Sanitize("K1:2"));
            Assert.Equal("a_b_c_d_e_f_g_h_i_j_k_l_m", Logic.Sanitize(" a{b}c[d]e|f;g<h>i?j`k~l\\m "));
            Assert.Equal("plain", Logic.Sanitize("plain"));
            Assert.Equal("", Logic.Sanitize(""));
            Assert.Equal("x", Logic.Sanitize("  x  "));
            Assert.Equal("LV1/Z1", Logic.Stem("LV1/Z1", 5L));
            Assert.Equal("Id12345", Logic.Stem(null, 12345L));
            Assert.Equal("Id7", Logic.Stem("", 7L));
            Assert.Equal("K1_2", Logic.Stem("K1:2", 9L));
            Assert.Equal("MH 3", Logic.Stem("  MH 3 ", 1L));
        }

        [Fact]
        public void PlanHalfspan_matches_python()
        {
            {
                var c = Logic.BoxCentre((0.0, 0.0, 0.0), (2.0, 4.0, 3.0));
                Assert.Equal((1.0, 2.0, 1.5), c);
                var h = Logic.PlanHalfspan((0.0, 0.0, 0.0), (2.0, 4.0, 3.0), c, 0.0);
                Assert.Equal(1.0, h.halfX);
                Assert.Equal(2.0, h.halfY);
            }
            {
                var c = Logic.BoxCentre((-1.5, 2.25, -3.0), (3.75, 6.5, 1.0));
                Assert.Equal((1.125, 4.375, -1.0), c);
                var h = Logic.PlanHalfspan((-1.5, 2.25, -3.0), (3.75, 6.5, 1.0), c, 0.3);
                Assert.Equal(3.1357387231100624, h.halfX);
                Assert.Equal(2.805830581877929, h.halfY);
            }
            {
                var c = Logic.BoxCentre((10.1, -20.2, 5.5), (13.3, -17.7, 9.9));
                Assert.Equal((11.7, -18.95, 7.7), c);
                var h = Logic.PlanHalfspan((10.1, -20.2, 5.5), (13.3, -17.7, 9.9), c, -1.2345);
                Assert.Equal(1.7079682072163478, h.halfX);
                Assert.Equal(1.9228647654094289, h.halfY);
            }
            {
                var c = Logic.BoxCentre((0.0, 0.0, 0.0), (1.0, 1.0, 1.0));
                Assert.Equal((0.5, 0.5, 0.5), c);
                var h = Logic.PlanHalfspan((0.0, 0.0, 0.0), (1.0, 1.0, 1.0), c, 1.5707963267948966);
                Assert.Equal(0.5, h.halfX);
                Assert.Equal(0.5, h.halfY);
            }
            {
                var c = Logic.BoxCentre((5.0, 5.0, 5.0), (5.0, 5.0, 5.0));
                Assert.Equal((5.0, 5.0, 5.0), c);
                var h = Logic.PlanHalfspan((5.0, 5.0, 5.0), (5.0, 5.0, 5.0), c, 2.0);
                Assert.Equal(0.0, h.halfX);
                Assert.Equal(0.0, h.halfY);
            }
            Assert.Equal((1.6404199475065615, 1.6404199475065615), Logic.PlanHalfspan(null, null, (0.0, 0.0, 0.0), 0.7));
        }

        [Fact]
        public void ChamberDims_matches_python()
        {
            Assert.Equal((4.0, 6.0, 3.0, ""), Logic.ChamberDims((double?)4.0, (double?)6.0, (double?)3.0, (double?)2.0, 1.0, 2.0, "Width", "Length", "Height"));
            Assert.Equal((2.5, 5.0, 3.5, "parameter(s) 'Width', 'Length', 'Height' not found - bounding box used"), Logic.ChamberDims(null, null, null, (double?)3.5, 1.25, 2.5, "Width", "Length", "Height"));
            Assert.Equal((4.0, 5.0, 5.0, "parameter(s) 'Length', 'Height' not found - bounding box used"), Logic.ChamberDims((double?)4.0, null, null, null, 1.25, 2.5, "Width", "Length", "Height"));
            Assert.Equal((6.0, 7.5, 6.0, "parameter(s) 'W', 'H' not found - bounding box used"), Logic.ChamberDims(null, (double?)7.5, null, (double?)0.0, 3.0, 0.5, "W", "Length", "H"));
            Assert.Equal((2.0, 2.0, 2.0, "parameter(s) '', '', '' not found - bounding box used"), Logic.ChamberDims(null, null, null, null, 1.0, 1.0, "", "", ""));
        }

        [Fact]
        public void HeadlessTypes_matches_python()
        {
            Assert.Equal(new[] { "Building Section", "Building Section", "Building Section", "Building Section" }, Logic.HeadlessTypes(CS.SectionSettings(new JObj { }), new List<string> { "Building Section", "Detail" }).Select(kv => kv.Value).ToArray());
            Assert.Equal(new[] { "A", "B", "C", "D" }, Logic.HeadlessTypes(CS.SectionSettings(new JObj { }), new List<string> { "Building Section", "Detail" }).Keys.ToArray());
            Assert.Equal(new[] { "Detail", "Detail", "Detail", "Detail" }, Logic.HeadlessTypes(CS.SectionSettings(new JObj { { "chamber_section_type", "Detail" }, { "chamber_section_same_type", true }, }), new List<string> { "Building Section", "Detail" }).Select(kv => kv.Value).ToArray());
            Assert.Equal(new[] { "A", "B", "C", "D" }, Logic.HeadlessTypes(CS.SectionSettings(new JObj { { "chamber_section_type", "Detail" }, { "chamber_section_same_type", true }, }), new List<string> { "Building Section", "Detail" }).Keys.ToArray());
            Assert.Equal(new[] { "Building Section", "Building Section", "Building Section", "Building Section" }, Logic.HeadlessTypes(CS.SectionSettings(new JObj { { "chamber_section_type", "Gone" }, { "chamber_section_same_type", true }, }), new List<string> { "Building Section", "Detail" }).Select(kv => kv.Value).ToArray());
            Assert.Equal(new[] { "A", "B", "C", "D" }, Logic.HeadlessTypes(CS.SectionSettings(new JObj { { "chamber_section_type", "Gone" }, { "chamber_section_same_type", true }, }), new List<string> { "Building Section", "Detail" }).Keys.ToArray());
            Assert.Equal(new[] { "Detail", "Building Section", "Building Section", "Detail" }, Logic.HeadlessTypes(CS.SectionSettings(new JObj { { "chamber_section_side_types", new JObj { { "C", "Gone" }, { "b", "Building Section" }, { "D", "" }, } }, { "chamber_section_type", "Detail" }, { "chamber_section_same_type", false }, }), new List<string> { "Building Section", "Detail", "Wall" }).Select(kv => kv.Value).ToArray());
            Assert.Equal(new[] { "A", "B", "C", "D" }, Logic.HeadlessTypes(CS.SectionSettings(new JObj { { "chamber_section_side_types", new JObj { { "C", "Gone" }, { "b", "Building Section" }, { "D", "" }, } }, { "chamber_section_type", "Detail" }, { "chamber_section_same_type", false }, }), new List<string> { "Building Section", "Detail", "Wall" }).Keys.ToArray());
            Assert.Equal(new[] { "Wall", "Wall", "Wall", "Wall" }, Logic.HeadlessTypes(CS.SectionSettings(new JObj { { "chamber_section_side_types", new JObj { { "A", "Wall" }, } }, { "chamber_section_same_type", false }, }), new List<string> { "Wall", "Detail" }).Select(kv => kv.Value).ToArray());
            Assert.Equal(new[] { "A", "B", "C", "D" }, Logic.HeadlessTypes(CS.SectionSettings(new JObj { { "chamber_section_side_types", new JObj { { "A", "Wall" }, } }, { "chamber_section_same_type", false }, }), new List<string> { "Wall", "Detail" }).Keys.ToArray());
        }

        [Fact]
        public void StoreSettings_matches_python()
        {
            {
                var settings = new JObj { { "keep", 1L } };
                Logic.StoreSettings(settings, (double?)1500.0, (double?)3000.0, (double?)2500.5, "fixed", "", "", "", null, true, false, new Dictionary<string, string> { { "A", "S1" }, { "B", "S1" }, { "C", "S1" }, { "D", "S1" }, });
                Assert.Equal(9, settings.Count);
                Assert.Equal("fixed", settings["chamber_size_mode"]);
                Assert.Equal(1L, settings["keep"]);
                Assert.Equal(true, settings["chamber_section_same_type"]);
                Assert.Equal("{\"A\": \"S1\", \"B\": \"S1\", \"C\": \"S1\", \"D\": \"S1\"}", Json.Dumps(settings["chamber_section_side_types"], sortKeys: true));
                Assert.Equal(false, settings["chamber_section_cut_only"]);
                Assert.Equal((object)1500.0, settings["chamber_section_offset_mm"]);
                Assert.Equal((object)2500.5, settings["chamber_section_depth_mm"]);
                Assert.Equal((object)3000.0, settings["chamber_section_height_mm"]);
                Assert.Equal("S1", settings["chamber_section_type"]);
            }
            {
                var settings = new JObj { { "keep", 1L } };
                Logic.StoreSettings(settings, null, null, null, "params", "W", "L", "H", (double?)250.0, false, true, new Dictionary<string, string> { { "A", "S1" }, { "B", "S2" }, { "C", "S1" }, { "D", "S3" }, });
                Assert.Equal(9, settings.Count);
                Assert.Equal("params", settings["chamber_size_mode"]);
                Assert.Equal(1L, settings["keep"]);
                Assert.Equal("L", settings["chamber_size_param_y"]);
                Assert.Equal(false, settings["chamber_section_same_type"]);
                Assert.Equal("W", settings["chamber_size_param_x"]);
                Assert.Equal("H", settings["chamber_size_param_h"]);
                Assert.Equal("{\"A\": \"S1\", \"B\": \"S2\", \"C\": \"S1\", \"D\": \"S3\"}", Json.Dumps(settings["chamber_section_side_types"], sortKeys: true));
                Assert.Equal(true, settings["chamber_section_cut_only"]);
                Assert.Equal((object)250.0, settings["chamber_size_clear_mm"]);
            }
        }

        [Fact]
        public void CountCuts_and_SideOutward_match_python()
        {
            var runs = new List<(List<(double x, double y, double z)> pts, double radius)>
            {
                (new List<(double x, double y, double z)> { (10.0, 0.0, 0.0), (-10.0, 0.0, 0.0) }, 0.0),
                (new List<(double x, double y, double z)> { (9.0, 2.9, 0.5), (11.0, 2.9, 0.5) }, 0.0),
                (new List<(double x, double y, double z)> { (9.0, 3.2, 0.5), (11.0, 3.2, 0.5) }, 0.25),
                (new List<(double x, double y, double z)> { (9.0, 5.0, 0.5), (11.0, 5.0, 0.5) }, 0.25),
                (new List<(double x, double y, double z)> { (12.0, 0.0, 0.0), (14.0, 0.0, 0.0), (14.0, 1.0, 0.0) }, 0.1),
                (new List<(double x, double y, double z)> { (10.0, 1.0, 1.0), (10.0, 1.0, 1.0) }, 0.0),
            };
            Assert.Equal(4, Logic.CountCuts(((10.0, 0.0, 0.0), (0.0, -1.0, 0.0), (0.0, 0.0, 1.0), (-1.0, 0.0, 0.0)), 3.0, 2.0, runs));
            Assert.Equal(1, Logic.CountCuts(((10.0, 0.0, 0.0), (0.0, -1.0, 0.0), (0.0, 0.0, 1.0), (-1.0, 0.0, 0.0)), 1.0, 0.25, runs));
            Assert.Equal(0, Logic.CountCuts(((0.0, 10.0, 0.0), (1.0, 0.0, 0.0), (0.0, 0.0, 1.0), (0.0, -1.0, 0.0)), 3.0, 2.0, runs));
            Assert.Equal((1.0, 0.0), Logic.SideOutward(0, 0.0));
            Assert.Equal((0.8775825618903728, 0.479425538604203), Logic.SideOutward(0, 0.5));
            Assert.Equal((-0.6281736227227391, -0.7780731968879212), Logic.SideOutward(0, -2.25));
            Assert.Equal((-1.0, 1.2246467991473532e-16), Logic.SideOutward(0, 3.141592653589793));
            Assert.Equal((0.0, 1.0), Logic.SideOutward(1, 0.0));
            Assert.Equal((-0.479425538604203, 0.8775825618903728), Logic.SideOutward(1, 0.5));
            Assert.Equal((0.7780731968879212, -0.6281736227227391), Logic.SideOutward(1, -2.25));
            Assert.Equal((-1.2246467991473532e-16, -1.0), Logic.SideOutward(1, 3.141592653589793));
            Assert.Equal((-1.0, 0.0), Logic.SideOutward(2, 0.0));
            Assert.Equal((-0.8775825618903728, -0.479425538604203), Logic.SideOutward(2, 0.5));
            Assert.Equal((0.6281736227227391, 0.7780731968879212), Logic.SideOutward(2, -2.25));
            Assert.Equal((1.0, -1.2246467991473532e-16), Logic.SideOutward(2, 3.141592653589793));
            Assert.Equal((0.0, -1.0), Logic.SideOutward(3, 0.0));
            Assert.Equal((0.479425538604203, -0.8775825618903728), Logic.SideOutward(3, 0.5));
            Assert.Equal((-0.7780731968879212, 0.6281736227227391), Logic.SideOutward(3, -2.25));
            Assert.Equal((1.2246467991473532e-16, 1.0), Logic.SideOutward(3, 3.141592653589793));
            Assert.Equal(1.5 + 500.0 / 304.8, Logic.FixedHalfWidth(0, 1.0, 1.5));
            Assert.Equal(1.0 + 500.0 / 304.8, Logic.FixedHalfWidth(1, 1.0, 1.5));
            Assert.Equal(1.5 + 500.0 / 304.8, Logic.FixedHalfWidth(2, 1.0, 1.5));
            Assert.Equal(1.0 + 500.0 / 304.8, Logic.FixedHalfWidth(3, 1.0, 1.5));
        }

        private static List<string> RunReport(Logic.ReportData data)
        {
            var items = new List<string>();
            Logic.Report(data, md => items.Add("md|" + md),
                         (rows, cols) => items.Add("table|" + string.Join("/", cols) + "|" + string.Join("#", rows.Select(r => string.Join("/", r.Select(c => (string)c))))));
            return items;
        }

        [Fact]
        public void Report_matches_python_1()
        {
            var data = new Logic.ReportData
            {
                Source = "MH : 1200   (3 placed)",
                SideTypeNames = new List<(string letter, string name)> { ("A", "Building Section"), ("B", "Building Section") },
                ByParams = false,
                ParamX = "", ParamY = "", ParamH = "",
                ClearMm = null, OffsetMm = (double?)1500.0, HeightMm = (double?)3000.0, DepthMm = (double?)2750.4,
                Planned = 6, AssocStored = 3,
                Jobs = new List<Logic.ReportJob>
                {
                    new Logic.ReportJob { Stem = "LV1/Z1", Dims = null, DimsNote = "", Counts = new List<int> { 2, 0, 1, 0 }, Sides = new List<(int, string, string)> { (0, "A", "A"), (2, "C", "B") }, AllKept = false },
                    new Logic.ReportJob { Stem = "Id77", Dims = null, DimsNote = "", Counts = new List<int> { 0, 0, 0, 0 }, Sides = new List<(int, string, string)> { (0, "A", "A"), (1, "B", "B"), (2, "C", "C"), (3, "D", "D") }, AllKept = true },
                },
                Runs = 12, Fittings = 4, NoConn = 2, Excluded = 1, Links = 1,
                CutOnly = true, HaveMep = true,
                AssocReadError = null, AssocError = null,
                Created = new List<(string, int, string, int, string, string)> { ("LV1/Z1", 0, "A", 2, "Building Section", "LV1/Z1 SIDE A"), ("LV1/Z1", 2, "B", 1, "Building Section", "LV1/Z1 SIDE B_2"), ("Id77", 0, "A", 0, "Building Section", "Id77 SIDE A") },
                Skipped = new List<(string, string)> { ("Id 5", "no location point") },
                Errors = new List<(string, string, string)> { ("Id77", "B", "create failed: boom") },
            };
            var expected = new List<string>
            {
                "md|### Create chamber sections",
                "md|**Family / source:** MH : 1200   (3 placed)  |  **Chambers:** 2  |  **Section type:** Building Section",
                "md|**Offset:** 1500 mm  |  **Height:** 3000 mm  |  **Depth:** 2750 mm  |  **Sections created:** 3 of 6 planned  |  **Associations stored:** 3",
                "md|**Pipework checked:** 12 run(s), 4 fitting(s) by their connectors (2 without connectors ignored), including 1 linked model(s); 1 element(s) left out as chambers of the sectioned family type(s) or nested in them",
                "table|Chamber/Section/Chamber side/Pipework cut/Section type/Section view|LV1/Z1/SIDE A/A (+X)/2/Building Section/LV1/Z1 SIDE A#LV1/Z1/SIDE B/C (-X)/1/Building Section/LV1/Z1 SIDE B_2#Id77/SIDE A/A (+X)/0/Building Section/Id77 SIDE A",
                "md|**Cuts per chamber side** (side letter = chamber side, before re-lettering):",
                "md|- LV1/Z1: A (+X) = 2, B (+Y) = 0, C (-X) = 1, D (-Y) = 0",
                "md|- Id77: A (+X) = 0, B (+Y) = 0, C (-X) = 0, D (-Y) = 0",
                "md|**2 side(s) not created - no pipework crosses the section plane:**",
                "md|- LV1/Z1: chamber side B (+Y)",
                "md|- LV1/Z1: chamber side D (-Y)",
                "md|**1 chamber(s) where NO side cuts any pipework - all four sides kept:** Id77",
                "md|**1 chamber(s) skipped:**",
                "md|- Id 5: no location point",
                "md|**1 section(s) failed:**",
                "md|- Id77 SIDE B: create failed: boom",
            };
            Assert.Equal(expected, RunReport(data));
        }

        [Fact]
        public void Report_matches_python_2()
        {
            var data = new Logic.ReportData
            {
                Source = "(selection)",
                SideTypeNames = new List<(string letter, string name)> { ("A", "S1"), ("B", "S2"), ("C", "S1"), ("D", "S3") },
                ByParams = true,
                ParamX = "Width", ParamY = "Length", ParamH = "Height",
                ClearMm = (double?)250.0, OffsetMm = null, HeightMm = null, DepthMm = null,
                Planned = 8, AssocStored = 0,
                Jobs = new List<Logic.ReportJob>
                {
                    new Logic.ReportJob { Stem = "K_2", Dims = (4.0, 6.5, 3.25), DimsNote = "", Counts = new List<int> { 0, 0, 0, 0 }, Sides = new List<(int, string, string)> { (0, "A", "A"), (1, "B", "B"), (2, "C", "C"), (3, "D", "D") }, AllKept = false },
                    new Logic.ReportJob { Stem = "MH3", Dims = (3.3, 2.2, 1.1), DimsNote = "parameter(s) 'Height' not found - bounding box used", Counts = new List<int> { 0, 0, 0, 0 }, Sides = new List<(int, string, string)> { (0, "A", "A"), (1, "B", "B"), (2, "C", "C"), (3, "D", "D") }, AllKept = false },
                },
                Runs = 0, Fittings = 0, NoConn = 0, Excluded = 0, Links = 0,
                CutOnly = false, HaveMep = false,
                AssocReadError = "bad file", AssocError = "disk full",
                Created = new List<(string, int, string, int, string, string)> {  },
                Skipped = new List<(string, string)> {  },
                Errors = new List<(string, string, string)> {  },
            };
            var expected = new List<string>
            {
                "md|### Create chamber sections",
                "md|**Family / source:** (selection)  |  **Chambers:** 2  |  **Section type:** A=S1, B=S2, C=S1, D=S3",
                "md|**Box:** from parameters 'Width' x 'Length' x 'Height' + 250 mm clearance each side  |  **Sections created:** 0 of 8 planned  |  **Associations stored:** 0",
                "md|**Chamber sizes used** (X x Y x height):",
                "md|- K_2: 1.22 x 1.98 x 0.99 m",
                "md|- MH3: 1.01 x 0.67 x 0.34 m  -  parameter(s) 'Height' not found - bounding box used",
                "md|**Pipework checked:** 0 run(s), 0 fitting(s) by their connectors  -  the pipework check is OFF, so every side was created (counts shown for information).",
                "md|**Links file unreadable - associations NOT saved** (sections were still created). The existing links file was left untouched. Fix or delete it, then run Match Sections (Associate only) to store the associations. Detail: bad file",
                "md|**Association save FAILED:** disk full  (the sections were still created - run Match Sections to associate them).",
                "table|Chamber/Section/Chamber side/Pipework cut/Section type/Section view|",
            };
            Assert.Equal(expected, RunReport(data));
        }

        [Fact]
        public void Report_matches_python_3()
        {
            var data = new Logic.ReportData
            {
                Source = "(pipeline)",
                SideTypeNames = new List<(string letter, string name)> { ("A", "S1"), ("B", "S1"), ("C", "S1") },
                ByParams = false,
                ParamX = "", ParamY = "", ParamH = "",
                ClearMm = null, OffsetMm = (double?)1234.4, HeightMm = (double?)999.6, DepthMm = (double?)10.0,
                Planned = 7, AssocStored = 1,
                Jobs = new List<Logic.ReportJob>
                {
                    new Logic.ReportJob { Stem = "A1", Dims = null, DimsNote = "", Counts = new List<int> { 0, 0, 0, 0 }, Sides = new List<(int, string, string)> { (0, "A", "A"), (1, "B", "B"), (2, "C", "C"), (3, "D", "D") }, AllKept = true },
                    new Logic.ReportJob { Stem = "A2", Dims = null, DimsNote = "", Counts = new List<int> { 1, 1, 0, 3 }, Sides = new List<(int, string, string)> { (0, "A", "A"), (1, "B", "B"), (3, "D", "C") }, AllKept = false },
                },
                Runs = 0, Fittings = 0, NoConn = 0, Excluded = 0, Links = 0,
                CutOnly = true, HaveMep = false,
                AssocReadError = null, AssocError = null,
                Created = new List<(string, int, string, int, string, string)> { ("A2", 3, "C", 3, "S1", "A2 SIDE C") },
                Skipped = new List<(string, string)> {  },
                Errors = new List<(string, string, string)> {  },
            };
            var expected = new List<string>
            {
                "md|### Create chamber sections",
                "md|**Family / source:** (pipeline)  |  **Chambers:** 2  |  **Section type:** S1",
                "md|**Offset:** 1234 mm  |  **Height:** 1000 mm  |  **Depth:** 10 mm  |  **Sections created:** 1 of 7 planned  |  **Associations stored:** 1",
                "md|**Pipework checked:** 0 run(s), 0 fitting(s) by their connectors  -  no pipes, conduits, ducts or cable trays found in the model or its loaded links, so the cut check was skipped and every side was kept.",
                "table|Chamber/Section/Chamber side/Pipework cut/Section type/Section view|A2/SIDE C/D (-Y)/3/S1/A2 SIDE C",
                "md|**1 side(s) not created - no pipework crosses the section plane:**",
                "md|- A2: chamber side C (-X)",
            };
            Assert.Equal(expected, RunReport(data));
        }
    
        [Fact]
        public void Box_and_size_lines_round_ties_as_ironpython()
        {
            // expected text from the script's format strings under IronPython 2.7.12
            Assert.Equal("**Box:** from parameters 'W' x 'L' x 'H' + 13 mm clearance each side",
                         Logic.BoxDescParams("W", "L", "H", 12.5));
            Assert.Equal("**Offset:** 813 mm  |  **Height:** 1501 mm  |  **Depth:** 3 mm",
                         Logic.BoxDescFixed(812.5, 1500.5, 2.5));
            Assert.Equal("- MH1: 0.30 x 0.61 x 0.91 m", Logic.DimsLine("MH1", 1.0, 2.0, 3.0, ""));
            Assert.Equal("- MH1: 0.25 x 1.26 x 0.01 m",
                         Logic.DimsLine("MH1", 0.8202099737532808, 4.117454068241469, 0.016404199475065617, ""));
        }
}
}
