using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DCForge.Core;
using DCForge.Lib;
using Xunit;

namespace DCForge.Tests
{
    /// <summary>
    /// The pure half of Dashboard (lib/pymep_dashboard.py) and StructuresPlace
    /// (lib/pymep_structures_place.py). Ports the Dashboard parts of
    /// tests/test_z_conventions.py (AnchorToZ, RowHeight, AnchorWithHeight,
    /// ConstantDelta) and tests/test_survey_rotation.py
    /// (SolvePointsDatumFromLevel, SolvePointsModelCandidate), and adds
    /// differential checks whose expected values come from IronPython 2.7
    /// running the original functions (and, for the report text that sits
    /// inline in place_dashboard_structures / run_place, the original lines
    /// copied verbatim).
    /// </summary>
    public class DashboardTests
    {
        private const double FT = 0.3048;

        // assertAlmostEqual(a, b, places): round(abs(b - a), places) == 0
        private static void AlmostEqual(double expected, double actual, int places = 7)
        {
            Assert.True(Math.Round(Math.Abs(actual - expected), places) == 0.0,
                        string.Format(CultureInfo.InvariantCulture, "{0:R} != {1:R} within {2} places", expected, actual, places));
        }

        private static Dashboard.StructRow Row(object rim = null, object sump = null, object depth = null)
        {
            return new Dashboard.StructRow { RimM = rim, SumpM = sump, DepthM = depth };
        }

        // =================================================================
        // test_z_conventions.py :: AnchorToZ
        // =================================================================

        private const double RIM = 12.6, SUMP = 7.83;

        [Fact]
        public void test_base_origin_sits_at_sump()
        {
            AlmostEqual(7.83, Dashboard.AnchorZ("base", RIM, SUMP, SUMP));
        }

        [Fact]
        public void test_top_origin_sits_at_rim()
        {
            AlmostEqual(12.6, Dashboard.AnchorZ("top", RIM, SUMP, SUMP));
        }

        [Fact]
        public void test_center_origin_sits_at_mid_height()
        {
            AlmostEqual(10.215, Dashboard.AnchorZ("center", RIM, SUMP, SUMP));
        }

        [Fact]
        public void test_missing_sump_falls_back_to_row_z()
        {
            AlmostEqual(9.9, Dashboard.AnchorZ("base", 12.6, null, 9.9));
        }

        [Fact]
        public void test_missing_rim_falls_back_to_sump()
        {
            AlmostEqual(7.83, Dashboard.AnchorZ("top", null, 7.83, 7.83));
        }

        // =================================================================
        // test_z_conventions.py :: RowHeight
        // =================================================================

        [Fact]
        public void test_rim_minus_sump_beats_depth()
        {
            AlmostEqual(4.77, Dashboard.RowHeightM(Row(12.6, 7.83, 99.0)).Value);
        }

        [Fact]
        public void test_depth_fallback_when_an_end_is_missing()
        {
            AlmostEqual(3.2, Dashboard.RowHeightM(Row(12.6, null, 3.2)).Value);
            AlmostEqual(3.2, Dashboard.RowHeightM(Row(null, 7.83, 3.2)).Value);
        }

        [Fact]
        public void test_nothing_derivable_is_none()
        {
            Assert.Null(Dashboard.RowHeightM(Row(null, null, null)));
            Assert.Null(Dashboard.RowHeightM(new Dashboard.StructRow()));
        }

        [Fact]
        public void test_inverted_ends_fall_back_to_depth()
        {
            // rim BELOW sump is bad data, not a negative chamber
            AlmostEqual(2.5, Dashboard.RowHeightM(Row(7.0, 9.0, 2.5)).Value);
        }

        [Fact]
        public void test_zero_depth_is_none()
        {
            Assert.Null(Dashboard.RowHeightM(Row(depth: 0.0)));
        }

        // =================================================================
        // test_z_conventions.py :: AnchorWithHeight
        // =================================================================

        [Fact]
        public void test_top_anchor_without_rim_sits_at_sump_plus_h()
        {
            AlmostEqual(10.83, Dashboard.AnchorZ("top", null, 7.83, 7.83, heightM: 3.0));
        }

        [Fact]
        public void test_base_anchor_without_sump_sits_at_rim_minus_h()
        {
            AlmostEqual(9.6, Dashboard.AnchorZ("base", 12.6, null, 12.6, heightM: 3.0));
        }

        [Fact]
        public void test_center_anchor_with_one_end_and_h()
        {
            AlmostEqual(9.33, Dashboard.AnchorZ("center", null, 7.83, 7.83, heightM: 3.0));
        }

        [Fact]
        public void test_both_ends_ignore_the_height()
        {
            // rim and sump pin everything; H changes nothing
            AlmostEqual(10.215, Dashboard.AnchorZ("center", 12.6, 7.83, 7.83, heightM: 99.0));
        }

        [Fact]
        public void test_legacy_fallbacks_without_height()
        {
            AlmostEqual(7.83, Dashboard.AnchorZ("top", null, 7.83, 7.83));
            AlmostEqual(9.9, Dashboard.AnchorZ("base", 12.6, null, 9.9));
        }

        // =================================================================
        // test_z_conventions.py :: ConstantDelta
        // =================================================================

        [Fact]
        public void test_same_offset_everywhere_is_constant()
        {
            Assert.True(Dashboard.QaConstantDelta(new List<(double, double)> { (250.0, 250.0), (251.0, 249.0), (250.5, 250.2) }));
        }

        [Fact]
        public void test_varying_offsets_are_not()
        {
            Assert.False(Dashboard.QaConstantDelta(new List<(double, double)> { (250.0, 250.0), (12.0, -40.0) }));
        }

        [Fact]
        public void test_one_instance_proves_nothing()
        {
            Assert.False(Dashboard.QaConstantDelta(new List<(double, double)> { (250.0, 250.0) }));
        }

        // =================================================================
        // test_survey_rotation.py stand-ins
        // =================================================================

        private sealed class Pos : LandXmlPlace2.IProjectPosition
        {
            public Pos(double ew, double ns, double elev, double angle)
            {
                EastWest = ew;
                NorthSouth = ns;
                Elevation = elev;
                Angle = angle;
            }

            public double EastWest { get; }
            public double NorthSouth { get; }
            public double Elevation { get; }
            public double Angle { get; }
        }

        /// <summary>Georeferenced model: internal->shared is R(theta_fwd) + origin, all in feet.</summary>
        private sealed class FakeLocation : LandXmlPlace2.IProjectLocation
        {
            private readonly double _th, _oe, _on, _el, _rep;

            public FakeLocation(double thetaFwd, double oeFt, double onFt, double elevFt, double reportedAngle)
            {
                _th = thetaFwd;
                _oe = oeFt;
                _on = onFt;
                _el = elevFt;
                _rep = reportedAngle;
            }

            public LandXmlPlace2.IProjectPosition GetProjectPosition(double x, double y, double z)
            {
                double c = Math.Cos(_th), s = Math.Sin(_th);
                return new Pos(_oe + x * c - y * s, _on + x * s + y * c, _el + z, _rep);
            }
        }

        private sealed class FakeDoc : LandXmlPlace2.ISurveyDoc
        {
            public FakeDoc(LandXmlPlace2.IProjectLocation loc) { ActiveProjectLocation = loc; }
            public LandXmlPlace2.IProjectLocation ActiveProjectLocation { get; }
        }

        private static (double e, double n, double z) SharedM(FakeLocation loc, double xFt, double yFt, double zFt)
        {
            LandXmlPlace2.IProjectPosition p = loc.GetProjectPosition(xFt, yFt, zFt);
            return (p.EastWest * FT, p.NorthSouth * FT, p.Elevation * FT);
        }

        private static double Rad(double deg) { return deg * (Math.PI / 180.0); }

        private static readonly double[] SETTINGS = { 3400000.0, 5500000.0, 45.667, 12.5 };   // deliberately another site
        private static readonly double THETA_FWD = Rad(-40.36);
        private const double ORIGIN_E_FT = 3498151.6589 / FT;
        private const double ORIGIN_N_FT = 5554088.8918 / FT;
        private const double ELEV_FT = 45.667 / FT;
        private static readonly (double x, double y)[] INTERNAL_TRUTH =
            { (1000.0, 0.0), (0.0, 2000.0), (-500.0, 700.0), (2500.0, -1200.0) };

        private static FakeLocation Site()
        {
            return new FakeLocation(THETA_FWD, ORIGIN_E_FT, ORIGIN_N_FT, ELEV_FT, THETA_FWD);
        }

        private static List<Dashboard.StructRow> TruthRows(FakeLocation loc, double zM)
        {
            var rows = new List<Dashboard.StructRow>();
            foreach (var t in INTERNAL_TRUTH)
            {
                var s = SharedM(loc, t.x, t.y, 0.0);
                rows.Add(new Dashboard.StructRow { X = s.e, Y = s.n, ZM = zM });
            }
            return rows;
        }

        // =================================================================
        // test_survey_rotation.py :: SolvePointsDatumFromLevel
        // =================================================================

        private const double SITE_M = 47.85;

        [Fact]
        public void test_level_datum_single_counts_shared_elevation()
        {
            // datum level at internal 0 -> off_z_m = 0; the flag adds elev0
            // so the DISPLAYED (shared) elevation reads the site value once
            FakeLocation loc = Site();
            var res = Dashboard.SolvePoints(new FakeDoc(loc), TruthRows(loc, SITE_M), preferModel: true,
                                            offZM: 0.0, datumFromLevel: true, surveyTransform: () => SETTINGS);
            AlmostEqual(ELEV_FT * FT, res.offs.z, 6);
            foreach (Dashboard.SolvedPoint p in res.pts)
                AlmostEqual(SITE_M, (p.Pz + ELEV_FT) * FT, 5);
        }

        [Fact]
        public void test_flag_off_keeps_raw_datum()
        {
            // numeric Settings Z stays exactly what the user calibrated
            FakeLocation loc = Site();
            var res = Dashboard.SolvePoints(new FakeDoc(loc), TruthRows(loc, SITE_M), preferModel: true,
                                            offZM: 0.0, datumFromLevel: false, surveyTransform: () => SETTINGS);
            AlmostEqual(0.0, res.offs.z, 9);
            foreach (Dashboard.SolvedPoint p in res.pts)
                AlmostEqual(SITE_M, p.Pz * FT, 5);
        }

        // =================================================================
        // test_survey_rotation.py :: SolvePointsModelCandidate
        // =================================================================

        private static (List<Dashboard.SolvedPoint> pts, string mode, (double e, double n, double z, double rot) offs) SolveModel()
        {
            FakeLocation loc = Site();
            return Dashboard.SolvePoints(new FakeDoc(loc), TruthRows(loc, 12.0), preferModel: true,
                                         surveyTransform: () => SETTINGS);
        }

        [Fact]
        public void test_lands_on_internal_truth()
        {
            var res = SolveModel();
            Assert.Equal("model project position", res.mode);
            AlmostEqual(-(THETA_FWD / (Math.PI / 180.0)), res.offs.rot, 9);
            for (int i = 0; i < INTERNAL_TRUTH.Length; i++)
            {
                AlmostEqual(INTERNAL_TRUTH[i].x, res.pts[i].X, 5);
                AlmostEqual(INTERNAL_TRUTH[i].y, res.pts[i].Y, 5);
            }
        }

        [Fact]
        public void test_z_datum_is_settings_not_model_elevation()
        {
            var res = SolveModel();
            // offs[2] must be the SETTINGS Z (pipes use it too) - NOT the
            // model's survey elevation
            AlmostEqual(SETTINGS[2], res.offs.z, 9);
            foreach (Dashboard.SolvedPoint p in res.pts)
                AlmostEqual((12.0 - SETTINGS[2]) / FT, p.Pz, 6);
        }

        [Fact]
        public void test_instance_rotation_base_matches_frame()
        {
            // rot_base = radians(offs[3]) must map a world-frame bearing onto
            // the same feature's internal-frame bearing
            FakeLocation loc = Site();
            var res = SolveModel();
            double phi = Rad(25.0);
            var a = SharedM(loc, 0.0, 0.0, 0.0);
            const double step = 100.0;
            double e2 = a.e + step * Math.Cos(phi), n2 = a.n + step * Math.Sin(phi);
            LandXmlPlace2.SurveyFn fn = LandXmlPlace2.MakeSurveyFn(res.offs.e, res.offs.n, res.offs.rot, res.offs.z);
            var p1 = fn(a.e, a.n, 0.0);
            var p2 = fn(e2, n2, 0.0);
            double got = Math.Atan2(p2.Y - p1.Y, p2.X - p1.X);
            double want = phi + Rad(res.offs.rot);
            double diff = Py.Mod(got - want + Math.PI, 2 * Math.PI) - Math.PI;
            AlmostEqual(0.0, diff, 9);
        }

        // =================================================================
        // differential: SolvePoints logs, errors and points vs IronPython
        // =================================================================

        private static double D(string repr) { return double.Parse(repr, CultureInfo.InvariantCulture); }

        // the rows the IronPython run solved (repr of their E/N)
        private static List<Dashboard.StructRow> GoldRows()
        {
            return new List<Dashboard.StructRow>
            {
                new Dashboard.StructRow { X = D("3498383.9136333461"), Y = D("5553891.5069504334"), ZM = 12.0 },
                new Dashboard.StructRow { X = D("3498546.4285991341"), Y = D("5554553.4012666922"), ZM = 12.0 },
                new Dashboard.StructRow { X = D("3498173.7009280240"), Y = D("5554350.1625381261"), ZM = 12.0 },
            };
        }

        private static FakeLocation GoldLoc()
        {
            return new FakeLocation(Rad(-40.36), 3498151.6589 / FT, 5554088.8918 / FT, 45.667 / FT, Rad(-40.36));
        }

        private static (List<string> log, (List<Dashboard.SolvedPoint> pts, string mode, (double e, double n, double z, double rot) offs)? res, string error)
            Solve(LandXmlPlace2.ISurveyDoc doc, List<Dashboard.StructRow> rows, double[] settings,
                  (double, double, double, double)? force = null, bool preferModel = false, double? offZ = null,
                  bool datumFromLevel = false)
        {
            var log = new List<string>();
            try
            {
                var r = Dashboard.SolvePoints(doc, rows, log.Add, force, preferModel, offZ, datumFromLevel, () => settings);
                return (log, r, null);
            }
            catch (RuntimeError ex)
            {
                return (log, null, ex.Message);
            }
        }

        [Fact]
        public void Solve_model_first_matches_ironpython()
        {
            var r = Solve(new FakeDoc(GoldLoc()), GoldRows(), SETTINGS, preferModel: true);
            Assert.Equal(new[]
            {
                "Export centroid: E **3498368.0**  N **5554265.0**",
                "model project position: E 3498151.659  N 5554088.892  rot 40.36 deg -> max |XY| **0.61 km**",
                "Transform used: **model project position**",
                "(a **40.36 deg** plan rotation is applied to every instance)",
            }, r.log);
            Assert.Equal("model project position", r.res.Value.mode);
            AlmostEqual(45.667, r.res.Value.offs.z, 12);
            AlmostEqual(40.360000000063174, r.res.Value.offs.rot, 9);
            double[][] want =
            {
                new[] { 1000.0000000008944, 6.8769720160508385e-10, -110.45603674540682 },
                new[] { -1.3753944032101677e-09, 2000.0000000017887, -110.45603674540682 },
                new[] { -500.00000000134173, 700.00000000053262, -110.45603674540682 },
            };
            for (int i = 0; i < 3; i++)
            {
                AlmostEqual(want[i][0], r.res.Value.pts[i].X, 6);
                AlmostEqual(want[i][1], r.res.Value.pts[i].Y, 6);
                AlmostEqual(want[i][2], r.res.Value.pts[i].Pz, 9);
            }
        }

        [Fact]
        public void Solve_settings_first_falls_back_to_the_model()
        {
            var r = Solve(new FakeDoc(GoldLoc()), GoldRows(), SETTINGS);
            Assert.Equal(new[]
            {
                "Export centroid: E **3498368.0**  N **5554265.0**",
                "Settings offset: E 3400000.000  N 5500000.000  rot 12.50 deg -> max |XY| **84.40 km**",
                "model project position: E 3498151.659  N 5554088.892  rot 40.36 deg -> max |XY| **0.61 km**",
                "Transform used: **model project position**",
                "(a **40.36 deg** plan rotation is applied to every instance)",
            }, r.log);
        }

        [Fact]
        public void Solve_datum_level_logs_the_single_count()
        {
            var r = Solve(new FakeDoc(GoldLoc()), GoldRows(), SETTINGS, preferModel: true, offZ: 0.0, datumFromLevel: true);
            Assert.Equal("Vertical datum: this model's shared coordinates already raise the internal origin by " +
                         "+45.667 m - counted ONCE, not added on top of the datum level.", r.log[1]);
            AlmostEqual(-110.45603674540685, r.res.Value.pts[0].Pz, 9);
        }

        [Fact]
        public void Solve_force_offset_with_datum()
        {
            List<Dashboard.StructRow> rows = GoldRows();
            var r = Solve(new FakeDoc(GoldLoc()), rows, SETTINGS, force: (rows[0].X, rows[0].Y, 0.0, 0.0), offZ: -1.5);
            Assert.Equal(new[]
            {
                "Export centroid: E **3498368.0**  N **5554265.0**",
                "export origin (site at internal origin): E 3498383.914  N 5553891.507  rot 0.00 deg -> max |XY| **0.66 km**",
                "Transform used: **export origin (site at internal origin)**",
            }, r.log);
            Assert.Equal(-1.5, r.res.Value.offs.z);
            AlmostEqual(533.18558329394887, r.res.Value.pts[1].X, 8);
            AlmostEqual(2171.5692790644366, r.res.Value.pts[1].Y, 8);
            AlmostEqual(44.291338582677163, r.res.Value.pts[1].Pz, 10);
        }

        [Fact]
        public void Solve_no_model_reports_the_centroid_fix()
        {
            var r = Solve(new FakeDoc(null), GoldRows(), SETTINGS);
            Assert.Equal(
                "No transform brings the structures within 16.0 km of the model origin - NOTHING was created.\n" +
                "Export centroid: E 3498368.0  N 5554265.0\n" +
                "  Settings offset: E 3400000.000  N 5500000.000  rot 12.50 -> 84.4 km\n" +
                "Fix: set Settings > Pipes-Coordinates E/N to the OS coordinates of this model's internal origin " +
                "(near E 3498368  N 5554265 if the origin sits on the site).", r.error);
            Assert.Equal(2, r.log.Count);
        }

        [Fact]
        public void Solve_model_out_of_range_reports_the_model_position()
        {
            var r = Solve(new FakeDoc(new FakeLocation(0.0, 0.0, 0.0, 0.0, 0.0)), GoldRows(), SETTINGS);
            Assert.Equal("model project position: E 0.000  N 0.000  rot -0.00 deg -> max |XY| **5554.55 km**", r.log[2]);
            Assert.Equal(
                "No transform brings the structures within 16.0 km of the model origin - NOTHING was created.\n" +
                "Export centroid: E 3498368.0  N 5554265.0\n" +
                "  Settings offset: E 3400000.000  N 5500000.000  rot 12.50 -> 84.4 km\n" +
                "  model project position: E 0.000  N 0.000  rot -0.00 -> 5554.6 km\n" +
                "Fix: Settings > Pipes-Coordinates should hold the OS coordinates of this model's internal origin. " +
                "The model itself reports E 0.000  N 0.000  rot -0.00 deg - enter those.", r.error);
        }

        [Fact]
        public void Solve_settings_in_range()
        {
            List<Dashboard.StructRow> rows = GoldRows();
            double[] settings = { rows[1].X - 10.0, rows[1].Y + 20.0, 1.25, 0.0 };
            var r = Solve(new FakeDoc(null), rows, settings);
            Assert.Equal(new[]
            {
                "Export centroid: E **3498368.0**  N **5554265.0**",
                "Settings offset: E 3498536.429  N 5554573.401  rot 0.00 deg -> max |XY| **0.68 km**",
                "Transform used: **Settings offset**",
            }, r.log);
            Assert.Equal("Settings offset", r.res.Value.mode);
            AlmostEqual(32.808398950131235, r.res.Value.pts[1].X, 9);
            AlmostEqual(-65.616797900262469, r.res.Value.pts[1].Y, 9);
            AlmostEqual(35.269028871391072, r.res.Value.pts[1].Pz, 12);
        }

        [Fact]
        public void Solve_without_rows_raises()
        {
            Assert.Throws<ValueError>(() => Dashboard.SolvePoints(new FakeDoc(null), new List<Dashboard.StructRow>(),
                                                                  surveyTransform: () => SETTINGS));
        }

        // =================================================================
        // differential: export reading, naming, vertical maths
        // =================================================================

        private const string SAMPLE =
            "{\"kind\": \"ol-utilities-model\", \"source\": \"HEL18.xml\", \"generated\": \"2026-01-01\", \"scope\": \"all\"," +
            " \"origin\": {\"easting\": 1000.5, \"northing\": 2000}, \"epsg\": 27700, \"count\": 4," +
            " \"workset_map\": {\"SW\": \"WS-SW\"}, \"structures\": [" +
            "{\"name\": \"SW1 (HEL18)\", \"layer\": \"SW\", \"shape\": \"box\", \"easting\": 1000.5, \"northing\": 2000," +
            " \"rim_m\": 12.6, \"sump_m\": 7.83, \"length_m\": 1.2, \"width_m\": 0.9, \"rotation_deg\": 15}," +
            "{\"name\": \"\", \"layer\": \"\", \"shape\": \"cyl\", \"easting\": \"1001.25\", \"northing\": 2001.5," +
            " \"rim_m\": 10, \"dia_m\": 1.05, \"desc\": \"Manhole\"}," +
            "{\"layer\": \"FW\", \"shape\": \"cyl\", \"easting\": 1002, \"northing\": 2002, \"z_m\": 3.5, \"rotation_deg\": null}," +
            "{\"name\": \"X\", \"shape\": \"other\", \"easting\": 1003, \"northing\": 2003}]}";

        [Fact]
        public void ReadExport_matches_ironpython()
        {
            string path = Path.Combine(Path.GetTempPath(), "dcf_dash_" + Guid.NewGuid().ToString("N") + ".json");
            // with a BOM, as utf-8-sig tolerates
            File.WriteAllBytes(path, new byte[] { 0xEF, 0xBB, 0xBF }.Concat(System.Text.Encoding.UTF8.GetBytes(SAMPLE)).ToArray());
            try
            {
                (JObj meta, List<Dashboard.StructRow> rows) = Dashboard.ReadExport(path);
                Assert.Equal(new[] { "source", "generated", "scope", "origin", "epsg", "count", "workset_map" }, meta.Keys);
                Assert.Equal("HEL18.xml", meta["source"]);
                Assert.Equal(27700L, meta["epsg"]);
                Assert.Equal("WS-SW", ((JObj)meta["workset_map"])["SW"]);
                Assert.Equal(4, rows.Count);

                Dashboard.StructRow r0 = rows[0];
                Assert.Equal("SW1 (HEL18)", r0.Name);
                Assert.Equal("SW", r0.Layer);
                Assert.Equal("box", r0.Shape);
                Assert.Equal(1000.5, r0.X);
                Assert.Equal(2000.0, r0.Y);
                Assert.Equal(7.83, r0.ZM);
                Assert.Equal(15.0, r0.RotDeg);
                Assert.Equal(12.6, r0.RimM);
                Assert.Equal(7.83, r0.SumpM);
                Assert.Null(r0.DepthM);
                Assert.Equal(1.2, r0.LengthM);
                Assert.Equal(0.9, r0.WidthM);
                Assert.Null(r0.DiaM);
                Assert.Null(r0.Desc);

                Dashboard.StructRow r1 = rows[1];
                Assert.Equal("?", r1.Name);
                Assert.Equal("(no layer)", r1.Layer);
                Assert.Equal("cyl", r1.Shape);
                Assert.Equal(1001.25, r1.X);
                Assert.Equal(10.0, r1.ZM);
                Assert.Equal(0.0, r1.RotDeg);
                Assert.Equal(10L, r1.RimM);
                Assert.Null(r1.SumpM);
                Assert.Equal(1.05, r1.DiaM);
                Assert.Equal("Manhole", r1.Desc);

                Dashboard.StructRow r2 = rows[2];
                Assert.Equal("?", r2.Name);
                Assert.Equal("FW", r2.Layer);
                Assert.Equal(3.5, r2.ZM);
                Assert.Equal(0.0, r2.RotDeg);

                Dashboard.StructRow r3 = rows[3];
                Assert.Equal("X", r3.Name);
                Assert.Equal("(no layer)", r3.Layer);
                Assert.Equal("other", r3.Shape);
                Assert.Equal(0.0, r3.ZM);

                Dictionary<string, List<Dashboard.StructRow>> byLayer = Dashboard.RowsByLayer(rows);
                Assert.Equal(new[] { "SW", "(no layer)", "FW" }, byLayer.Keys);
                Assert.Equal(2, byLayer["(no layer)"].Count);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void ParseExport_refuses_other_kinds()
        {
            var ex = Assert.Throws<ValueError>(() => Dashboard.ParseExport("{\"kind\": \"nope\"}"));
            Assert.Equal("Not a dashboard structures or model export (kind='nope', expected 'ol-utilities-model' or " +
                         "'ol-utilities-structures'). Use the Export model / Export structs button in the 3D dashboard.",
                         ex.Message);
            ex = Assert.Throws<ValueError>(() => Dashboard.ParseExport("{\"structures\": []}"));
            Assert.Equal("Not a dashboard structures or model export (kind='None', expected 'ol-utilities-model' or " +
                         "'ol-utilities-structures'). Use the Export model / Export structs button in the 3D dashboard.",
                         ex.Message);
        }

        [Fact]
        public void ParseExport_missing_and_bad_coordinates()
        {
            var kex = Assert.Throws<KeyError>(() => Dashboard.ParseExport(
                "{\"kind\": \"ol-utilities-structures\", \"structures\": [{\"northing\": 1}]}"));
            Assert.Equal("easting", kex.Message);
            // the ValueError text differs from IronPython's ("invalid literal for float(): x1") - the shared Py.Float's
            Assert.Throws<ValueError>(() => Dashboard.ParseExport(
                "{\"kind\": \"ol-utilities-structures\", \"structures\": [{\"easting\": \"x1\", \"northing\": 1}]}"));
            Assert.Empty(Dashboard.ParseExport("{\"kind\": \"ol-utilities-structures\"}").rows);
        }

        [Theory]
        [InlineData("SW - Phase 1", "SW - Phase 1")]
        [InlineData("  a:b{c}[d]|e;f<g>h?i`j~k\\l  ", "a-b-c--d--e-f-g-h-i-j-k-l")]
        [InlineData("\t\n", "--")]
        [InlineData("", "Layer")]
        [InlineData("x\ry", "x-y")]
        [InlineData(" Foul Water ", "Foul Water")]
        public void TypeNameForLayer_matches_ironpython(string layer, string want)
        {
            Assert.Equal(want, Dashboard.TypeNameForLayer(layer));
        }

        [Fact]
        public void AnchorZ_matches_ironpython()
        {
            Assert.Equal(7.8300000000000001, Dashboard.AnchorZ("base", 12.6, 7.83, 7.83));
            Assert.Equal(12.6, Dashboard.AnchorZ("top", 12.6, 7.83, 7.83));
            Assert.Equal(10.215, Dashboard.AnchorZ("center", 12.6, 7.83, 7.83));
            Assert.Equal(9.3300000000000001, Dashboard.AnchorZ("center", null, 7.83, 7.83, 3.0));
            Assert.Equal(9.5999999999999996, Dashboard.AnchorZ("base", 12.6, null, 12.6, 3.0));
            Assert.Equal(4.5, Dashboard.AnchorZ("top", null, null, 4.5, 3.0));
            Assert.Equal(7.0, Dashboard.AnchorZ("other", 12L, 7L, 7.0));
            Assert.Equal(6.5, Dashboard.AnchorZ("center", 10L, 3L, 3.0, 2.0));
        }

        [Fact]
        public void RowHeightM_matches_ironpython()
        {
            Assert.Equal(4.7699999999999996, Dashboard.RowHeightM(Row(12.6, 7.83)));
            Assert.Equal(3.0, Dashboard.RowHeightM(Row(10L, 7L)));
            Assert.Equal(2.5, Dashboard.RowHeightM(Row(depth: "2.5")));
            Assert.Null(Dashboard.RowHeightM(Row(depth: "abc")));
            Assert.Equal(0.5, Dashboard.RowHeightM(Row(1.0, 1.0, 0.5)));
            Assert.Null(Dashboard.RowHeightM(Row(depth: -1L)));
        }

        [Theory]
        [InlineData(0.0, 3.0, 3.0, "base", "bbox +0.00..+3.00 m at H=3.0 m")]
        [InlineData(0.004, 2.996, 3.0, "base", "bbox +0.00..+3.00 m at H=3.0 m")]
        [InlineData(-3.0, 0.0, 3.0, "top", "bbox -3.00..+0.00 m at H=3.0 m")]
        [InlineData(-1.5, 1.5, 3.0, "center", "bbox -1.50..+1.50 m at H=3.0 m")]
        [InlineData(-0.4, 2.6, 3.0, "base", "bbox -0.40..+2.60 m at H=3.0 m")]
        [InlineData(1.0, 4.0, 3.0, null, "unclassifiable bbox +1.00..+4.00 m at H=3.0 m")]
        [InlineData(0.45, 3.45, 3.0, null, "unclassifiable bbox +0.45..+3.45 m at H=3.0 m")]
        [InlineData(0.4501, 3.0, 3.0, null, "unclassifiable bbox +0.45..+3.00 m at H=3.0 m")]
        [InlineData(0.02, 0.3, 0.3, "base", "bbox +0.02..+0.30 m at H=0.3 m")]
        public void ClassifyAnchor_matches_ironpython(double bot, double top, double h, string anchor, string detail)
        {
            var r = Dashboard.ClassifyAnchor(bot, top, h);
            Assert.Equal(anchor, r.anchor);
            Assert.Equal(detail, r.detail);
        }

        [Fact]
        public void ClassifyAnchor_negative_zero()
        {
            Assert.Equal("unclassifiable bbox -0.00..+0.00 m at H=3.0 m", Dashboard.ClassifyAnchor(-0.0, 0.0, 3.0).detail);
        }

        // =================================================================
        // differential: the dialog's choices
        // =================================================================

        private static readonly string[] PN =
            { "Width", "W", "Wall Thickness", "height", "H", "Chamber Height", "Length", "l2", "DIA", "Diameter", "Inner dia", "a" };

        [Fact]
        public void OrderParamNames_matches_ironpython()
        {
            List<string> l = Dashboard.OrderParamNames(PN, "L");
            Assert.Equal(new[] { "l2", "Length", "Wall Thickness", "a", "Chamber Height", "DIA", "Diameter", "H", "height", "Inner dia", "W", "Width" }, l);
            Assert.Equal(1, Dashboard.ParamDefaultIndex(l, "L"));
            Assert.Equal(new[] { "W", "Wall Thickness", "Width", "a", "Chamber Height", "DIA", "Diameter", "H", "height", "Inner dia", "l2", "Length" },
                         Dashboard.OrderParamNames(PN, "W"));
            Assert.Equal(new[] { "H", "Chamber Height", "height", "Length", "Wall Thickness", "Width", "a", "DIA", "Diameter", "Inner dia", "l2", "W" },
                         Dashboard.OrderParamNames(PN, "H"));
            Assert.Equal(new[] { "DIA", "Diameter", "Inner dia", "a", "Chamber Height", "H", "height", "l2", "Length", "W", "Wall Thickness", "Width" },
                         Dashboard.OrderParamNames(PN, "DIA"));
            List<string> none = Dashboard.OrderParamNames(new[] { "y", "x" }, "H");
            Assert.Equal(new[] { "x", "y" }, none);
            Assert.Equal(0, Dashboard.ParamDefaultIndex(none, "H"));
            Assert.Equal(0, Dashboard.ParamDefaultIndex(new List<string>(), "H"));
        }

        [Fact]
        public void DatumDefault_follows_the_remembered_pick()
        {
            var lvls = new List<string> { "B1", "Site Datum", "L0", "datum 2" };
            Assert.Equal((-1, "L0"), Dashboard.DatumDefault(lvls, "L0"));
            Assert.Equal((0, (string)null), Dashboard.DatumDefault(lvls, Dashboard.DATUM_SETTINGS));
            Assert.Equal((-1, "Site Datum"), Dashboard.DatumDefault(lvls, ""));
            Assert.Equal((-1, "Site Datum"), Dashboard.DatumDefault(lvls, "Gone"));
            Assert.Equal((0, (string)null), Dashboard.DatumDefault(new List<string> { "L0" }, ""));
        }

        [Fact]
        public void TallyLayers_sorts_and_counts()
        {
            var rows = new List<Dashboard.StructRow>
            {
                new Dashboard.StructRow { Layer = "sw", Shape = "box" },
                new Dashboard.StructRow { Layer = "FW", Shape = "cyl" },
                new Dashboard.StructRow { Layer = "sw", Shape = "cyl" },
                new Dashboard.StructRow { Layer = "Ducts", Shape = "box" },
                new Dashboard.StructRow { Layer = "sw", Shape = "box" },
            };
            List<Dashboard.LayerTally> t = Dashboard.TallyLayers(rows);
            Assert.Equal(new[] { "Ducts", "FW", "sw" }, t.Select(x => x.Layer));
            Assert.Equal(new[] { "1", "", "2" }, t.Select(x => Dashboard.CountCell(x.Box)));
            Assert.Equal(new[] { "", "1", "1" }, t.Select(x => Dashboard.CountCell(x.Cyl)));
        }

        [Fact]
        public void LayerWorkset_export_then_saved_then_active()
        {
            var export = new JObj { { "SW", "WS-SW" }, { "FW", "" } };
            var saved = new JObj { { "FW", "WS-FW" }, { "X", "Gone" }, { "N", 5L } };
            var ws = new List<string> { "WS-SW", "WS-FW" };
            Assert.Equal("WS-SW", Dashboard.LayerWorkset("SW", export, saved, ws));
            Assert.Equal("WS-FW", Dashboard.LayerWorkset("FW", export, saved, ws));
            Assert.Equal("", Dashboard.LayerWorkset("X", export, saved, ws));
            Assert.Equal("Gone", Dashboard.LayerWorkset("X", export, saved, new List<string>()));
            Assert.Equal("", Dashboard.LayerWorkset("Q", null, saved, ws));
            Assert.Equal("5", Dashboard.LayerWorkset("N", null, saved, new List<string>()));
        }

        // =================================================================
        // differential: report text (IronPython ran the original lines)
        // =================================================================

        [Fact]
        public void FmtHits_matches_ironpython()
        {
            Assert.Equal("(no matching parameter found)", StructuresPlace.FmtHits(new Dictionary<string, int>()));
            var d = new Dictionary<string, int> { { "Rim Level", 3 }, { "Cover Level", 5 }, { "Level", 3 } };
            Assert.Equal("'Cover Level' x5, 'Rim Level' x3, 'Level' x3", StructuresPlace.FmtHits(d));
            Assert.Equal("Instance params written: 'Cover Level' x5, 'Rim Level' x3, 'Level' x3", Dashboard.HitsLine(d.ToList()));
            Assert.StartsWith("NOTE: no named size/level parameters matched this family", Dashboard.HitsLine(new List<KeyValuePair<string, int>>()));
        }

        [Fact]
        public void StructuresPlace_ParamReport()
        {
            var rim = new Dictionary<string, int> { { "Rim Level", 2 } };
            List<string> lines = StructuresPlace.ParamReport(3, 1, "explicit survey transform (Settings)", 3, 0, 2, 0,
                                                             rim, new Dictionary<string, int>());
            Assert.Equal(new[]
            {
                "Inserted at Z=0; Mark set on **3**.",
                "Offset from Host set to the rim level on **0** of 3.",
                "NOTE: couldn't write 'Offset from Host' / 'Elevation from Level' on this family - tell me the " +
                "parameter that controls its height and I'll target it.",
                "Also wrote named rim/invert params (rim 'Rim Level' x2, invert (no matching parameter found)).",
                "### Placed **3** structures, failed **1** (transform: explicit survey transform (Settings))",
            }, lines);
            Assert.Equal(3, StructuresPlace.ParamReport(0, 0, "m", 0, 0, 0, 0, null, null).Count);
        }

        [Fact]
        public void HeightReport_matches_ironpython()
        {
            Assert.Equal(new[] { "Height (H) verified on **3** of 3 instance(s)." },
                         Dashboard.HeightReport(3, 3, 0, new List<(string, string)>()));
            var bad = Enumerable.Range(0, 12).Select(i => ("MH" + i, "value did not stick")).ToList();
            List<string> l = Dashboard.HeightReport(14, 2, 4, bad);
            Assert.Equal(13, l.Count);
            Assert.Equal("Height (H) verified on **2** of 14 instance(s); **4** row(s) had no rim/sump/depth to derive a height from.", l[0]);
            Assert.Equal("**12 height write(s) FAILED** - the base of those chambers is wherever the family default puts it:", l[1]);
            Assert.Equal("  - MH0: value did not stick", l[2]);
            Assert.Equal("  - MH9: value did not stick", l[11]);
            Assert.Equal("  - ... and 2 more", l[12]);
            Assert.Equal(new[] { "NOTE: no row carried rim/sump/depth - no heights were written (5 row(s))." },
                         Dashboard.HeightReport(0, 0, 5, new List<(string, string)>()));
            Assert.Empty(Dashboard.HeightReport(0, 0, 0, new List<(string, string)>()));
        }

        private static Dashboard.QaInput Qa(string mark, double rim, double sump, double origin, double pz, double max, double min)
        {
            return new Dashboard.QaInput { Mark = mark, Rim = rim, Sump = sump, Origin = origin, Pz = pz, BbMaxZ = max, BbMinZ = min };
        }

        [Fact]
        public void GeometryQaReport_matches_ironpython()
        {
            const double F = 0.3048;
            Assert.Equal(new[] { "Geometry QA: **2** of 2 checked instance(s) span sump..rim within 10 mm." },
                         Dashboard.GeometryQaReport(new[]
                         {
                             Qa("MH1", 12.6, 7.83, 7.83, 7.83 / F, 12.6 / F, 7.83 / F),
                             Qa("MH2", 10.0, 6.5, 6.5, 6.5 / F, 10.0 / F + 0.002 / F, 6.5 / F),
                         }));

            var cnst = Enumerable.Range(0, 3).Select(i => Qa("A" + i, 10.0 + i, 5.0, 5.0, 5.0 / F, (10.0 + i + 0.25) / F,
                                                             (5.0 + 0.249 + i * 0.001) / F)).ToList();
            Assert.Equal(new[]
            {
                "Geometry QA: **0** of 3 checked instance(s) span sump..rim within 10 mm.",
                "Every instance is off by the SAME amount (top +250 mm, bottom +249 mm) - family geometry does not span " +
                "origin-to-H (fixed frame/cone below origin?). Fix the FAMILY, the placement is consistent.",
                "Offenders (mark: expected rim/sump -> actual top/bottom, delta mm):",
                "  - A0: 10.000/5.000 -> 10.250/5.249  (top +250, bottom +249)",
                "  - A1: 11.000/5.000 -> 11.250/5.250  (top +250, bottom +250)",
                "  - A2: 12.000/5.000 -> 12.250/5.251  (top +250, bottom +251)",
            }, Dashboard.GeometryQaReport(cnst));

            var mixed = Enumerable.Range(0, 18).Select(i => Qa("M" + i, 10.0, 5.0, 10.0, 10.0 / F, (10.0 + 0.1 * i) / F,
                                                               (5.0 - 0.05 * i) / F)).ToList();
            List<string> l = Dashboard.GeometryQaReport(mixed);
            Assert.Equal(18, l.Count);
            Assert.Equal("Geometry QA: **1** of 18 checked instance(s) span sump..rim within 10 mm.", l[0]);
            Assert.Equal("  - M1: 10.000/5.000 -> 10.100/4.950  (top +100, bottom -50)", l[2]);
            Assert.Equal("  - M15: 10.000/5.000 -> 11.500/4.250  (top +1500, bottom -750)", l[16]);
            Assert.Equal("  - ... and 2 more", l[17]);

            Assert.Equal(new[] { "Geometry QA skipped - no row carried both rim and sump." },
                         Dashboard.GeometryQaReport(new List<Dashboard.QaInput>()));
        }

        [Fact]
        public void SpanReport_matches_ironpython()
        {
            Assert.Equal(new[]
            {
                "Internal position span (m): X -152.4 .. 304.8   Y 0.0 .. 609.6   Z -33.67 .. 10.75",
                "Centroid distance from internal origin: **279 m** (X 51, Y 274).",
            }, Dashboard.SpanReport(new[] { 1000.0, -1.37e-9, -500.0 }, new[] { 6.9e-10, 2000.0, 700.0 },
                                    new[] { -110.456, -110.456, 35.27 }));
            Assert.Equal(new[]
            {
                "Internal position span (m): X 3.8 .. 3.8   Y -2.2 .. -2.2   Z 0.00 .. 0.00",
                "Centroid distance from internal origin: **4 m** (X 4, Y -2).",
            }, Dashboard.SpanReport(new[] { 12.5 }, new[] { -7.25 }, new[] { 0.0 }));
        }

        [Fact]
        public void SystemTypeReport_and_HostedLine_match_ironpython()
        {
            Assert.Equal(new[] { "Layer-named system type set on **4** instance(s) (2 had no writable system parameter)." },
                         Dashboard.SystemTypeReport(true, 4, 2));
            Assert.Equal(new[] { "This family exposes no writable system-type parameter - the layer name still went to the text parameters above." },
                         Dashboard.SystemTypeReport(true, 0, 3));
            Assert.Empty(Dashboard.SystemTypeReport(false, 0, 0));
            Assert.Equal("Hosted on the level at Z=0; 'Offset from level' driven to the structure Z on **3** (physically moved: 1). Mark set on **2**.",
                         Dashboard.HostedLine(3, 1, 2));
        }

        [Fact]
        public void PlacementErrorLines_match_ironpython()
        {
            var errors = new Dictionary<string, int> { { "a / b", 2 }, { "c / d", 5 }, { "e / f", 1 }, { "g / h", 5 } };
            Assert.Equal(new[] { "  - x5: c / d", "  - x5: g / h", "  - x2: a / b" }, Dashboard.PlacementErrorLines(errors));
        }

        [Fact]
        public void RunPlace_lines_match_ironpython()
        {
            var pm = new Dictionary<string, string> { { "L", "Length" }, { "W", null }, { "H", "Depth" } };
            Assert.Equal("Param map (Box : 1200): H -> Depth, L -> Length, W -> (skip)", Dashboard.ParamMapLine("Box : 1200", pm));
            Assert.Equal("Layer-named system types found for **1** of 3 layer(s) - missing: FW, Ducts (run Project Setup " +
                         "from this export to create them).",
                         Dashboard.SystemTypesFoundLine(1, 3, new List<string> { "FW", "Ducts" }));
            Assert.Equal("Layer-named system types found for **2** of 2 layer(s).",
                         Dashboard.SystemTypesFoundLine(2, 2, new List<string>()));
            // the inline format strings of run_place / ensure_layer_types
            Assert.Equal("Vertical datum: site levels measured above level **Datum** (internal -45.667 m).",
                         Py.Fmt("Vertical datum: site levels measured above level **{}** (internal {:+.3f} m).", "Datum", -45.6667));
            Assert.Equal("Vertical datum: site levels measured above level **L0** (internal -0.000 m).",
                         Py.Fmt("Vertical datum: site levels measured above level **{}** (internal {:+.3f} m).", "L0", -0.0));
            Assert.Equal("Export **HEL18.xml** - scope: *None* - generated 3",
                         Py.Fmt("Export **{}** - scope: *{}* - generated {}", "HEL18.xml", null, 3L));
            Assert.Equal("    E 1000.500    N 2000.000    rot 0", Py.Fmt("    E {:.3f}    N {:.3f}    rot 0", 1000.5, 2000.0));
            Assert.Equal("Types: **0** created (-), **3** reused.", Py.Fmt("Types: **{}** created ({}), **{}** reused.", 0, "-", 3));
            Assert.Equal(160, Py.Slice(Py.Fmt("{} / {}", new string('x', 100), new string('y', 100)), null, 160).Length);
        }
    }
}
