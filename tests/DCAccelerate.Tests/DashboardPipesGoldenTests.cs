using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Differential checks of DashboardPipes (pymep_dashboard_pipes has no
    /// Python test of its own): every expected value below was produced by
    /// the real module under IronPython 2.7 (read_pipes_export on the same
    /// file bytes, placement_rows, distinct_circular_sizes, mark_name).
    /// Floats are compared exactly; rows must carry the Python's keys in the
    /// Python's order.
    /// </summary>
    public class DashboardPipesGoldenTests
    {
        private static object[] L(params object[] items) { return items; }

        /// <summary>One expected row: key, value, key, value ... (a class, so L(R(..)) stays a list of one row).</summary>
        private sealed class RowSpec
        {
            public object[] Pairs;
        }

        private static RowSpec R(params object[] pairs) { return new RowSpec { Pairs = pairs }; }

        private static Dictionary<string, object> D(params object[] pairs)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i < pairs.Length; i += 2) d[(string)pairs[i]] = pairs[i + 1];
            return d;
        }

        private static string WriteFixture(string text, bool bom)
        {
            var bytes = new List<byte>();
            if (bom) bytes.AddRange(new byte[] { 0xEF, 0xBB, 0xBF });
            string[] parts = text.Split(new[] { "@@FF@@" }, StringSplitOptions.None);
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0) bytes.Add(0xFF);
                bytes.AddRange(Encoding.UTF8.GetBytes(parts[i]));
            }
            string path = Path.Combine(Path.GetTempPath(), "dca_dashpipes_" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllBytes(path, bytes.ToArray());
            return path;
        }

        private static (JObj meta, List<JObj> rows, List<string> notes) Read(string text, bool bom)
        {
            string path = WriteFixture(text, bom);
            try
            {
                return DashboardPipes.ReadPipesExport(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static void Error(string text, bool bom, string message)
        {
            string path = WriteFixture(text, bom);
            try
            {
                var ex = Assert.Throws<ValueError>(() => DashboardPipes.ReadPipesExport(path));
                Assert.Equal(message, ex.Message);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static void Eq(object expected, object actual, string where)
        {
            if (expected == null)
            {
                Assert.True(actual == null, where + ": expected None, got " + Py.Repr(actual));
                return;
            }
            if (expected is bool)
            {
                Assert.True(actual is bool && (bool)actual == (bool)expected, where + ": " + Py.Repr(actual));
                return;
            }
            if (expected is double)
            {
                Assert.True(actual is double, where + ": not a float: " + Py.Repr(actual));
                Assert.Equal((double)expected, (double)actual);
                return;
            }
            if (expected is long)
            {
                Assert.True(actual is long || actual is int, where + ": not an int: " + Py.Repr(actual));
                Assert.Equal((long)expected, Convert.ToInt64(actual));
                return;
            }
            if (expected is string)
            {
                Assert.Equal((string)expected, actual as string);
                return;
            }
            var ed = expected as Dictionary<string, object>;
            if (ed != null)
            {
                var ad = actual as IDictionary<string, object>;
                Assert.NotNull(ad);
                Assert.Equal(ed.Keys.OrderBy(k => k, StringComparer.Ordinal), ad.Keys.OrderBy(k => k, StringComparer.Ordinal));
                foreach (var kv in ed) Eq(kv.Value, ad[kv.Key], where + "." + kv.Key);
                return;
            }
            throw new InvalidOperationException("unexpected expected value " + expected);
        }

        private static void Row(object[] pairs, IDictionary<string, object> actual, string where)
        {
            var keys = new List<string>();
            for (int i = 0; i < pairs.Length; i += 2) keys.Add((string)pairs[i]);
            Assert.Equal(keys, actual.Keys.ToList());
            for (int i = 0; i < pairs.Length; i += 2) Eq(pairs[i + 1], actual[(string)pairs[i]], where + "." + pairs[i]);
        }

        private static void Rows(object[] expected, IEnumerable<IDictionary<string, object>> actual)
        {
            List<IDictionary<string, object>> got = actual.ToList();
            Assert.Equal(expected.Length, got.Count);
            for (int i = 0; i < expected.Length; i++) Row(((RowSpec)expected[i]).Pairs, got[i], "row " + i);
        }

        private static void Meta(RowSpec pairs, JObj meta)
        {
            Row(pairs.Pairs, meta, "meta");
        }

        private static void Same(object[] expected, List<string> actual)
        {
            Assert.Equal(expected.Cast<string>().ToList(), actual);
        }

        // generated by gold_dashpipes.py under IronPython 2.7.12
        [Fact]
        public void Gold_pipes_nested()
        {
            var (meta, rows, notes) = Read("{\"workset_map\": {\"ELV-P1\": \"Drainage\"}, \"source\": \"Site A\", \"origin\": {\"northing\": 180000.25, \"easting\": 530000.5}, \"scope\": \"all\", \"generated\": \"2025-01-02\", \"kind\": \"ol-utilities-pipes\", \"epsg\": 27700, \"count\": 6, \"pipes\": [{\"length_m\": 51.200000000000003, \"end\": {\"e\": 530150.0, \"n\": 180210.75, \"z\": 47.5}, \"layer\": \"ELV-P1\", \"start\": {\"northing\": 180200.5, \"easting\": 530100.125, \"z_m\": 47.850000000000001}, \"desc\": \"Storm@@FF@@\", \"name\": \"Pipe - (2562) (ELV-P1)\", \"material\": \"Concrete\", \"slope\": 0.0070000000000000001, \"dia_mm\": 900}, {\"network\": \"DUCT\", \"shape\": \"box\", \"sz\": 10, \"name\": \"Box  (A)\", \"sx\": 530000.0, \"sy\": 180000.0, \"h_m\": 0.59999999999999998, \"width_m\": 1.2000000000000000, \"ex\": 530010.0, \"ey\": 180001.0}, {\"layer\": \"ELV-P1\", \"dia_mm\": 300, \"name\": \"No coords\"}, \"not a dict\", {\"network\": \"\", \"name\": \"\", \"start_easting\": \"530300.5\", \"end_northing\": 180305, \"end_easting\": 530310, \"start_northing\": \" 180300 \", \"start_z_m\": null, \"end_z\": \"12.5\", \"dia_m\": 0.22500000000000001, \"layer\": \"\"}, {\"ey\": 180405.0, \"end\": [1, 2], \"layer\": \"ELV-P1\", \"shape\": \" Round \", \"start\": {\"x\": 530400.0, \"y\": 180400.0}, \"name\": null, \"diameter_mm\": \"150.04\", \"ex\": 530410.0, \"ez\": 9.25}, {\"z2\": 7.9000000000000004, \"dia_mm\": -5, \"x2\": 530510.0, \"name\": 1234, \"layer\": \"SW\", \"diameter_m\": 0.15049000000000001, \"x1\": 530500.0, \"y1\": 180500.0, \"y2\": 180505.0, \"z1\": 8}]}", true);
            Same(L("2 row(s) skipped - no readable start/end coordinates."), notes);
            Rows(L(R("raw_name", "Pipe - (2562) (ELV-P1)", "name", "Pipe - 2562", "layer", "ELV-P1", "desc", "Storm\uFFFD", "material", "Concrete", "is_circular", true, "dia_mm", 900.0, "width_m", null, "height_m", null, "length_m", 51.200000000000003, "slope", 0.0070000000000000001, "sx", 530100.125, "sy", 180200.5, "sz", 47.850000000000001, "ex", 530150.0, "ey", 180210.75, "ez", 47.5), R("raw_name", "Box  (A)", "name", "Box A", "layer", "DUCT", "desc", null, "material", null, "is_circular", false, "dia_mm", null, "width_m", 1.2000000000000000, "height_m", 0.59999999999999998, "length_m", null, "slope", null, "sx", 530000.0, "sy", 180000.0, "sz", 10.0, "ex", 530010.0, "ey", 180001.0, "ez", 0.0), R("raw_name", "?", "name", "", "layer", "(no layer)", "desc", null, "material", null, "is_circular", true, "dia_mm", 225.0, "width_m", null, "height_m", null, "length_m", null, "slope", null, "sx", 530300.5, "sy", 180300.0, "sz", 0.0, "ex", 530310.0, "ey", 180305.0, "ez", 12.5), R("raw_name", "?", "name", "", "layer", "ELV-P1", "desc", null, "material", null, "is_circular", true, "dia_mm", 150.03999999999999, "width_m", null, "height_m", null, "length_m", null, "slope", null, "sx", 530400.0, "sy", 180400.0, "sz", 0.0, "ex", 530410.0, "ey", 180405.0, "ez", 9.25), R("raw_name", 1234L, "name", "1234", "layer", "SW", "desc", null, "material", null, "is_circular", true, "dia_mm", 150.49000000000001, "width_m", null, "height_m", null, "length_m", null, "slope", null, "sx", 530500.0, "sy", 180500.0, "sz", 8.0, "ex", 530510.0, "ey", 180505.0, "ez", 7.9000000000000004)), rows);
            Meta(R("source", "Site A", "generated", "2025-01-02", "scope", "all", "origin", D("easting", 530000.5, "northing", 180000.25), "epsg", 27700L, "count", 6L, "workset_map", D("ELV-P1", "Drainage")), meta);
            Rows(L(R("name", "Pipe - 2562", "network", "ELV-P1", "dia_mm", 900.0, "sx", 530100.125, "sy", 180200.5, "sz", 48.300000000000004, "ex", 530150.0, "ey", 180210.75, "ez", 47.950000000000003), R("name", "", "network", "(no layer)", "dia_mm", 225.0, "sx", 530300.5, "sy", 180300.0, "sz", 0.1125, "ex", 530310.0, "ey", 180305.0, "ez", 12.612500000000001), R("name", "", "network", "ELV-P1", "dia_mm", 150.03999999999999, "sx", 530400.0, "sy", 180400.0, "sz", 0.075019999999999989, "ex", 530410.0, "ey", 180405.0, "ez", 9.3250200000000003), R("name", "1234", "network", "SW", "dia_mm", 150.49000000000001, "sx", 530500.0, "sy", 180500.0, "sz", 8.0752450000000007, "ex", 530510.0, "ey", 180505.0, "ez", 7.9752450000000001)), DashboardPipes.PlacementRows(rows));
            Rows(L(R("name", "Pipe - 2562", "network", "ELV-P1", "dia_mm", 900.0, "sx", 530100.125, "sy", 180200.5, "sz", 48.300000000000004, "ex", 530150.0, "ey", 180210.75, "ez", 47.950000000000003), R("name", "Box A", "network", "DUCT", "dia_mm", null, "sx", 530000.0, "sy", 180000.0, "sz", 10.0, "ex", 530010.0, "ey", 180001.0, "ez", 0.0), R("name", "", "network", "(no layer)", "dia_mm", 225.0, "sx", 530300.5, "sy", 180300.0, "sz", 0.1125, "ex", 530310.0, "ey", 180305.0, "ez", 12.612500000000001), R("name", "", "network", "ELV-P1", "dia_mm", 150.03999999999999, "sx", 530400.0, "sy", 180400.0, "sz", 0.075019999999999989, "ex", 530410.0, "ey", 180405.0, "ez", 9.3250200000000003), R("name", "1234", "network", "SW", "dia_mm", 150.49000000000001, "sx", 530500.0, "sy", 180500.0, "sz", 8.0752450000000007, "ex", 530510.0, "ey", 180505.0, "ez", 7.9752450000000001)), DashboardPipes.PlacementRows(rows, onlyCircular: false));
            Rows(L(R("name", "Pipe - 2562", "network", "ELV-P1", "dia_mm", 900.0, "sx", 530100.125, "sy", 180200.5, "sz", 48.300000000000004, "ex", 530150.0, "ey", 180210.75, "ez", 47.950000000000003), R("name", "", "network", "ELV-P1", "dia_mm", 150.03999999999999, "sx", 530400.0, "sy", 180400.0, "sz", 0.075019999999999989, "ex", 530410.0, "ey", 180405.0, "ez", 9.3250200000000003)), DashboardPipes.PlacementRows(rows, layers: new[] { "ELV-P1" }));
            Rows(L(R("nominal_mm", 150.0, "inner_mm", 150.0, "outer_mm", 150.0, "count", 1L), R("nominal_mm", 150.5, "inner_mm", 150.5, "outer_mm", 150.5, "count", 1L), R("nominal_mm", 225.0, "inner_mm", 225.0, "outer_mm", 225.0, "count", 1L), R("nominal_mm", 900.0, "inner_mm", 900.0, "outer_mm", 900.0, "count", 1L)), DashboardPipes.DistinctCircularSizes(rows));
        }
        [Fact]
        public void Gold_model_local()
        {
            var (meta, rows, notes) = Read("{\"pipes\": [{\"ey\": 40.0, \"layer\": \"SW\", \"ez\": 4.5, \"ex\": 30.0, \"name\": \"P1 (SW)\", \"dia_m\": 0.29999999999999999, \"sy\": -20.25, \"sx\": 10.5, \"sz\": 5.0}, {\"name\": \"P2\", \"sy\": 0, \"sx\": 0, \"dia_mm\": 150.05000000000001, \"ex\": 1, \"ey\": 1, \"layer\": \"FW\"}, {\"shape\": \"c\", \"sz\": 3, \"name\": \"P3\", \"sx\": 1, \"sy\": 2, \"ez\": 6, \"dia_mm\": 299.95999999999998, \"ex\": 4, \"ey\": 5, \"layer\": \"SW\"}, {\"shape\": \"R\", \"name\": \"Duct\", \"sx\": 1, \"sy\": 2, \"dia_mm\": 500, \"ex\": 3, \"ey\": 4, \"layer\": \"SW\"}], \"kind\": \"ol-utilities-model\", \"origin\": {\"northing\": 5123456.5, \"easting\": \"612345.678\"}, \"source\": \"Viewer\"}", false);
            Same(L("Combined MODEL export - reading its 'pipes' list (4 pipes).", "Coordinates were dashboard-local - export origin E 612345.678  N 5123456.500 added to every point."), notes);
            Rows(L(R("raw_name", "P1 (SW)", "name", "P1", "layer", "SW", "desc", null, "material", null, "is_circular", true, "dia_mm", 300.0, "width_m", null, "height_m", null, "length_m", null, "slope", null, "sx", 612356.17799999996, "sy", 5123436.25, "sz", 5.0, "ex", 612375.67799999996, "ey", 5123496.5, "ez", 4.5), R("raw_name", "P2", "name", "P2", "layer", "FW", "desc", null, "material", null, "is_circular", true, "dia_mm", 150.05000000000001, "width_m", null, "height_m", null, "length_m", null, "slope", null, "sx", 612345.67799999996, "sy", 5123456.5, "sz", 0.0, "ex", 612346.67799999996, "ey", 5123457.5, "ez", 0.0), R("raw_name", "P3", "name", "P3", "layer", "SW", "desc", null, "material", null, "is_circular", true, "dia_mm", 299.95999999999998, "width_m", null, "height_m", null, "length_m", null, "slope", null, "sx", 612346.67799999996, "sy", 5123458.5, "sz", 3.0, "ex", 612349.67799999996, "ey", 5123461.5, "ez", 6.0), R("raw_name", "Duct", "name", "Duct", "layer", "SW", "desc", null, "material", null, "is_circular", false, "dia_mm", 500.0, "width_m", null, "height_m", null, "length_m", null, "slope", null, "sx", 612346.67799999996, "sy", 5123458.5, "sz", 0.0, "ex", 612348.67799999996, "ey", 5123460.5, "ez", 0.0)), rows);
            Meta(R("source", "Viewer", "generated", null, "scope", null, "origin", D("easting", "612345.678", "northing", 5123456.5), "epsg", null, "count", null, "workset_map", null), meta);
            Rows(L(R("name", "P1", "network", "SW", "dia_mm", 300.0, "sx", 612356.17799999996, "sy", 5123436.25, "sz", 5.1500000000000004, "ex", 612375.67799999996, "ey", 5123496.5, "ez", 4.6500000000000004), R("name", "P2", "network", "FW", "dia_mm", 150.05000000000001, "sx", 612345.67799999996, "sy", 5123456.5, "sz", 0.075025000000000008, "ex", 612346.67799999996, "ey", 5123457.5, "ez", 0.075025000000000008), R("name", "P3", "network", "SW", "dia_mm", 299.95999999999998, "sx", 612346.67799999996, "sy", 5123458.5, "sz", 3.1499800000000002, "ex", 612349.67799999996, "ey", 5123461.5, "ez", 6.1499800000000002)), DashboardPipes.PlacementRows(rows));
            Rows(L(R("name", "P1", "network", "SW", "dia_mm", 300.0, "sx", 612356.17799999996, "sy", 5123436.25, "sz", 5.1500000000000004, "ex", 612375.67799999996, "ey", 5123496.5, "ez", 4.6500000000000004), R("name", "P2", "network", "FW", "dia_mm", 150.05000000000001, "sx", 612345.67799999996, "sy", 5123456.5, "sz", 0.075025000000000008, "ex", 612346.67799999996, "ey", 5123457.5, "ez", 0.075025000000000008), R("name", "P3", "network", "SW", "dia_mm", 299.95999999999998, "sx", 612346.67799999996, "sy", 5123458.5, "sz", 3.1499800000000002, "ex", 612349.67799999996, "ey", 5123461.5, "ez", 6.1499800000000002), R("name", "Duct", "network", "SW", "dia_mm", 500.0, "sx", 612346.67799999996, "sy", 5123458.5, "sz", 0.25, "ex", 612348.67799999996, "ey", 5123460.5, "ez", 0.25)), DashboardPipes.PlacementRows(rows, onlyCircular: false));
            Rows(L(R("name", "P1", "network", "SW", "dia_mm", 300.0, "sx", 612356.17799999996, "sy", 5123436.25, "sz", 5.1500000000000004, "ex", 612375.67799999996, "ey", 5123496.5, "ez", 4.6500000000000004), R("name", "P3", "network", "SW", "dia_mm", 299.95999999999998, "sx", 612346.67799999996, "sy", 5123458.5, "sz", 3.1499800000000002, "ex", 612349.67799999996, "ey", 5123461.5, "ez", 6.1499800000000002)), DashboardPipes.PlacementRows(rows, layers: new[] { "SW" }));
            Rows(L(R("nominal_mm", 150.09999999999999, "inner_mm", 150.09999999999999, "outer_mm", 150.09999999999999, "count", 1L), R("nominal_mm", 300.0, "inner_mm", 300.0, "outer_mm", 300.0, "count", 2L)), DashboardPipes.DistinctCircularSizes(rows));
        }
        [Fact]
        public void Gold_rows_unknown_kind()
        {
            var (meta, rows, notes) = Read("{\"rows\": [{\"shape\": \"circular\", \"name\": \"Run (a) (b)\", \"y2\": 4, \"y1\": \"2.5\", \"x1\": \"1.5\", \"x2\": 3, \"layer\": \"b\"}, {\"layer\": true, \"e1\": 1, \"name\": \"Run 2\", \"n1\": 2, \"e2\": 3, \"dia_mm\": true, \"n2\": 4}], \"kind\": \"something-else\"}", false);
            Same(L("Export kind is 'something-else' (expected 'ol-utilities-pipes') - reading its 'pipes' list anyway."), notes);
            Rows(L(R("raw_name", "Run (a) (b)", "name", "Run a", "layer", "b", "desc", null, "material", null, "is_circular", true, "dia_mm", null, "width_m", null, "height_m", null, "length_m", null, "slope", null, "sx", 1.5, "sy", 2.5, "sz", 0.0, "ex", 3.0, "ey", 4.0, "ez", 0.0), R("raw_name", "Run 2", "name", "Run 2", "layer", true, "desc", null, "material", null, "is_circular", true, "dia_mm", 1.0, "width_m", null, "height_m", null, "length_m", null, "slope", null, "sx", 1.0, "sy", 2.0, "sz", 0.0, "ex", 3.0, "ey", 4.0, "ez", 0.0)), rows);
            Meta(R("source", null, "generated", null, "scope", null, "origin", null, "epsg", null, "count", null, "workset_map", null), meta);
            Rows(L(R("name", "Run a", "network", "b", "dia_mm", null, "sx", 1.5, "sy", 2.5, "sz", 0.0, "ex", 3.0, "ey", 4.0, "ez", 0.0), R("name", "Run 2", "network", true, "dia_mm", 1.0, "sx", 1.0, "sy", 2.0, "sz", 0.00050000000000000001, "ex", 3.0, "ey", 4.0, "ez", 0.00050000000000000001)), DashboardPipes.PlacementRows(rows));
            Rows(L(R("name", "Run a", "network", "b", "dia_mm", null, "sx", 1.5, "sy", 2.5, "sz", 0.0, "ex", 3.0, "ey", 4.0, "ez", 0.0), R("name", "Run 2", "network", true, "dia_mm", 1.0, "sx", 1.0, "sy", 2.0, "sz", 0.00050000000000000001, "ex", 3.0, "ey", 4.0, "ez", 0.00050000000000000001)), DashboardPipes.PlacementRows(rows, onlyCircular: false));
            Rows(L(R("nominal_mm", 1.0, "inner_mm", 1.0, "outer_mm", 1.0, "count", 1L)), DashboardPipes.DistinctCircularSizes(rows));
        }
        [Fact]
        public void Gold_no_kind_pipes_and_rows()
        {
            var (meta, rows, notes) = Read("{\"pipes\": [{\"name\": \"Q\", \"sy\": 1, \"sx\": 1, \"dia_mm\": 100.25, \"ex\": 2, \"ey\": 2}], \"rows\": [{\"name\": \"ignored\"}], \"origin\": {\"northing\": 20, \"easting\": 10}}", false);
            Same(L("Export kind is 'None' (expected 'ol-utilities-pipes') - reading its 'pipes' list anyway."), notes);
            Rows(L(R("raw_name", "Q", "name", "Q", "layer", "(no layer)", "desc", null, "material", null, "is_circular", true, "dia_mm", 100.25, "width_m", null, "height_m", null, "length_m", null, "slope", null, "sx", 1.0, "sy", 1.0, "sz", 0.0, "ex", 2.0, "ey", 2.0, "ez", 0.0)), rows);
            Meta(R("source", null, "generated", null, "scope", null, "origin", D("easting", 10L, "northing", 20L), "epsg", null, "count", null, "workset_map", null), meta);
            Rows(L(R("name", "Q", "network", "(no layer)", "dia_mm", 100.25, "sx", 1.0, "sy", 1.0, "sz", 0.050125000000000003, "ex", 2.0, "ey", 2.0, "ez", 0.050125000000000003)), DashboardPipes.PlacementRows(rows));
            Rows(L(R("name", "Q", "network", "(no layer)", "dia_mm", 100.25, "sx", 1.0, "sy", 1.0, "sz", 0.050125000000000003, "ex", 2.0, "ey", 2.0, "ez", 0.050125000000000003)), DashboardPipes.PlacementRows(rows, onlyCircular: false));
            Rows(L(R("nominal_mm", 100.30000000000000, "inner_mm", 100.30000000000000, "outer_mm", 100.30000000000000, "count", 1L)), DashboardPipes.DistinctCircularSizes(rows));
        }
        [Fact]
        public void Gold_origin_not_large()
        {
            var (meta, rows, notes) = Read("{\"pipes\": [{\"name\": \"A\", \"sy\": 1, \"sx\": 1, \"dia_mm\": 200, \"ex\": 2, \"ey\": 2}], \"kind\": \"ol-utilities-pipes\", \"origin\": {\"northing\": 49999.0, \"easting\": 100.0}}", false);
            Same(L(), notes);
            Rows(L(R("raw_name", "A", "name", "A", "layer", "(no layer)", "desc", null, "material", null, "is_circular", true, "dia_mm", 200.0, "width_m", null, "height_m", null, "length_m", null, "slope", null, "sx", 1.0, "sy", 1.0, "sz", 0.0, "ex", 2.0, "ey", 2.0, "ez", 0.0)), rows);
            Meta(R("source", null, "generated", null, "scope", null, "origin", D("easting", 100.0, "northing", 49999.0), "epsg", null, "count", null, "workset_map", null), meta);
            Rows(L(R("name", "A", "network", "(no layer)", "dia_mm", 200.0, "sx", 1.0, "sy", 1.0, "sz", 0.10000000000000001, "ex", 2.0, "ey", 2.0, "ez", 0.10000000000000001)), DashboardPipes.PlacementRows(rows));
            Rows(L(R("name", "A", "network", "(no layer)", "dia_mm", 200.0, "sx", 1.0, "sy", 1.0, "sz", 0.10000000000000001, "ex", 2.0, "ey", 2.0, "ez", 0.10000000000000001)), DashboardPipes.PlacementRows(rows, onlyCircular: false));
            Rows(L(R("nominal_mm", 200.0, "inner_mm", 200.0, "outer_mm", 200.0, "count", 1L)), DashboardPipes.DistinctCircularSizes(rows));
        }
        [Fact] public void Gold_structures() { Error("{\"pipes\": [], \"kind\": \"ol-utilities-structures\"}", false, "This is a dashboard STRUCTURES export - it has no pipe geometry. Export MODEL or PIPES from the dashboard, or use Place Structures for structures."); }
        [Fact] public void Gold_no_pipes() { Error("{\"something\": 1}", false, "No 'pipes' list in this export (kind='None'). Expected a dashboard pipes export (kind 'ol-utilities-pipes')."); }
        [Fact] public void Gold_empty_pipes() { Error("{\"pipes\": [], \"kind\": \"ol-utilities-pipes\"}", false, "No 'pipes' list in this export (kind='ol-utilities-pipes'). Expected a dashboard pipes export (kind 'ol-utilities-pipes')."); }
        [Fact] public void Gold_pipes_not_list() { Error("{\"pipes\": {\"a\": 1}, \"kind\": 5}", false, "No 'pipes' list in this export (kind='5'). Expected a dashboard pipes export (kind 'ol-utilities-pipes')."); }
        [Fact] public void Gold_top_level_list() { Error("[1, 2, 3]", false, "'list' object has no attribute 'get'"); }
        [Fact] public void Gold_origin_not_dict() { Error("{\"pipes\": [{\"ey\": 2, \"sy\": 1, \"ex\": 2, \"sx\": 1}], \"kind\": \"ol-utilities-pipes\", \"origin\": [1]}", false, "'list' object has no attribute 'get'"); }
        [Fact]
        public void Gold_all_skipped()
        {
            var (meta, rows, notes) = Read("{\"pipes\": [{\"a\": 1}, 7], \"kind\": \"ol-utilities-pipes\"}", false);
            Same(L("2 row(s) skipped - no readable start/end coordinates."), notes);
            Rows(L(), rows);
            Meta(R("source", null, "generated", null, "scope", null, "origin", null, "epsg", null, "count", null, "workset_map", null), meta);
            Rows(L(), DashboardPipes.PlacementRows(rows));
            Rows(L(), DashboardPipes.PlacementRows(rows, onlyCircular: false));
            Rows(L(), DashboardPipes.DistinctCircularSizes(rows));
        }
        [Fact]
        public void Gold_mark_name()
        {
            Assert.Equal("Pipe - 2562", DashboardPipes.MarkName("Pipe - (2562) (ELV-P1)", "ELV-P1"));
            Assert.Equal("Pipe - 2562 ELV-P1", DashboardPipes.MarkName("Pipe - (2562) (ELV-P1)", null));
            Assert.Equal("A B", DashboardPipes.MarkName("  A   B  (L)  ", "L"));
            Assert.Equal("", DashboardPipes.MarkName("(L)", "L"));
            Assert.Equal("", DashboardPipes.MarkName(null, "L"));
            Assert.Equal("", DashboardPipes.MarkName("", null));
            Assert.Equal("x", DashboardPipes.MarkName("x(L) ", "L"));
            Assert.Equal("Run", DashboardPipes.MarkName("Run\t\t(a)", "a"));
            Assert.Equal("Name", DashboardPipes.MarkName("Name (5)", 5L));
            Assert.Equal("12", DashboardPipes.MarkName(12L, null));
            Assert.Equal("a b", DashboardPipes.MarkName("a (b)(c)", "c"));
        }
    }
}
