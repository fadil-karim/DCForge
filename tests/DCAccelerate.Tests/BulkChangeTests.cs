using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;
using BC = DCAccelerate.Lib.BulkChange;
using Info = DCAccelerate.Lib.ParamRw.ParamInfo;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Bulk Change's pure part (port of tests/test_bulk_change.py) - the
    /// filter, the parameter list, the one-column check and the change plan -
    /// plus a few differential checks against the Python original.
    /// </summary>
    public class BulkChangeTests
    {
        private static readonly List<BC.Row> ROWS = new List<BC.Row>
        {
            new BC.Row(1, "Structural Foundations", "Pile Cap", "600 dia", 100),
            new BC.Row(2, "Structural Foundations", "Pile Cap", "600 dia", 100),
            new BC.Row(3, "Structural Foundations", "Pile Cap", "900 dia", 101),
            new BC.Row(4, "Structural Foundations", "Pad Footing", "1200", 102),
            new BC.Row(5, "Rooms", BC.NO_TYPE, BC.NO_TYPE, null),
        };

        private static List<long> Ids(IEnumerable<BC.Row> rs) { return rs.Select(r => r.Id).ToList(); }

        // -- Filter -----------------------------------------------------------

        [Fact]
        public void test_categories()
        {
            Assert.Equal(new List<(string, int)> { ("Structural Foundations", 4), ("Rooms", 1) },
                         BC.Categories(ROWS));
        }

        [Fact]
        public void test_options()
        {
            Assert.Equal(new List<string> { BC.ALL_FAMILIES, "Pad Footing", "Pile Cap" },
                         BC.FamilyOptions(ROWS, "Structural Foundations"));
            Assert.Equal(new List<string> { BC.ALL_TYPES, "1200", "600 dia", "900 dia" },
                         BC.TypeOptions(ROWS, "Structural Foundations"));
            Assert.Equal(new List<string> { BC.ALL_TYPES, "600 dia", "900 dia" },
                         BC.TypeOptions(ROWS, "Structural Foundations", "Pile Cap"));
            Assert.Equal(BC.ALL_TYPES, BC.TypeOptions(ROWS, "Structural Foundations", BC.ALL_FAMILIES)[0]);
        }

        [Fact]
        public void test_filter()
        {
            Assert.Equal(new List<long> { 1, 2, 3, 4 }, Ids(BC.FilterRows(ROWS, "Structural Foundations")));
            Assert.Equal(new List<long> { 1, 2, 3 }, Ids(BC.FilterRows(ROWS, "Structural Foundations", "Pile Cap")));
            Assert.Equal(new List<long> { 3 }, Ids(BC.FilterRows(ROWS, "Structural Foundations", "Pile Cap", "900 dia")));
            Assert.Equal(new List<long> { 2, 4 }, Ids(BC.FilterRows(ROWS, "Structural Foundations", BC.ALL_FAMILIES,
                                                                    BC.ALL_TYPES, ids: new HashSet<long> { 2, 4, 5 })));
            Assert.Equal(new List<long> { 5 }, Ids(BC.FilterRows(ROWS, "Rooms")));
        }

        [Fact]
        public void test_sample_takes_one_of_each_type_first()
        {
            List<BC.Row> s = BC.SampleRows(ROWS.Take(4), cap: 3);
            Assert.Equal(new List<long> { 1, 3, 4 }, Ids(s));
        }

        // -- Params -----------------------------------------------------------

        private static Dictionary<string, Info> INST()
        {
            return new Dictionary<string, Info>
            {
                { "Mark", new Info("String", false, false) },
                { "Peak Load", new Info("Double", false, false) },
                { "Count", new Info("Integer", false, false) },
                { "Founded", new Info("Integer", false, true) },
                { "Volume", new Info("Double", true, false) },
                { "Level", new Info("ElementId", false, false) },
            };
        }

        private static Dictionary<string, Info> TYPE()
        {
            return new Dictionary<string, Info> { { "Type Mark", new Info("String", false, false) } };
        }

        private static Dictionary<string, BC.Param> ByName(IEnumerable<BC.Param> ps)
        {
            var d = new Dictionary<string, BC.Param>();
            foreach (BC.Param p in ps) d[p.Name] = p;
            return d;
        }

        [Fact]
        public void test_build_and_keys()
        {
            List<BC.Param> ps = BC.BuildParams(INST(), TYPE());
            Assert.Equal(new List<string> { "Count", "Founded", "Level", "Mark", "Peak Load", "Volume", "Type Mark [type]" },
                         ps.Select(p => p.Label).ToList());
            var by = ByName(ps);
            Assert.True(by["Mark"].Editable);
            Assert.False(by["Volume"].Editable);
            Assert.False(by["Level"].Editable);
            Assert.Equal("t:Type Mark", by["Type Mark"].Key);
            Assert.Equal(("t", "Type Mark"), BC.SplitKey("t:Type Mark"));
            Assert.Equal(("i", "Note: a"), BC.SplitKey("i:Note: a"));
            Assert.Equal(new List<string> { "i:Mark" }, BC.DefaultKeys(ps));
        }

        [Fact]
        public void test_search()
        {
            List<BC.Param> ps = BC.BuildParams(INST(), TYPE());
            Assert.Equal(new List<string> { "Mark", "Type Mark" }, BC.SearchParams(ps, "mark").Select(p => p.Name).ToList());
            Assert.Equal(new List<string> { "Type Mark" }, BC.SearchParams(ps, "type mark").Select(p => p.Name).ToList());
            Assert.Equal(7, BC.SearchParams(ps, "").Count);
        }

        // -- Schedules --------------------------------------------------------

        private static List<BC.ScheduleField> FIELDS()
        {
            return new List<BC.ScheduleField>
            {
                new BC.ScheduleField("Mark", "Pile Ref", "Instance", false, -1001203),
                new BC.ScheduleField("Type Mark", "Type Mark", "ElementType", false, -1002),
                new BC.ScheduleField("Count", "Count", "Count", false, -1),
                new BC.ScheduleField("Load x2", "Load x2", "Formula", false, -1),
                new BC.ScheduleField("Peak Load", "", "Instance", true, 345),
                new BC.ScheduleField("Mark", "Mark again", "Instance", false, -1001203),
            };
        }

        private static Dictionary<string, Info> SchedInfo()
        {
            return new Dictionary<string, Info>
            {
                { "i:Mark", new Info("String", false, false) },
                { "t:Type Mark", new Info("String", false, false) },
            };
        }

        [Fact]
        public void test_fields()
        {
            var (usable, skipped) = BC.ScheduleFields(FIELDS());
            Assert.Equal(new List<string> { "i:Mark", "t:Type Mark", "i:Peak Load" }, usable.Select(u => u.Key).ToList());
            Assert.Equal("Pile Ref", usable[0].Heading);
            Assert.Equal("Peak Load", usable[2].Heading);        // blank heading -> the name
            Assert.True(usable[2].Hidden);
            Assert.Equal(-1001203L, usable[0].Pid);
            Assert.Equal(new List<string> { "Count", "Load x2" }, skipped.Select(s => s.heading).ToList());
            Assert.Contains("Formula field", skipped[1].why);
        }

        [Fact]
        public void test_params_and_merge()
        {
            var (usable, _) = BC.ScheduleFields(FIELDS());
            List<BC.Param> sp = BC.ScheduleParams(usable, SchedInfo());
            Assert.Equal(new List<bool> { true, true, false }, sp.Select(p => p.Editable).ToList());   // Peak Load not found
            Assert.True(sp[2].Readonly);
            Assert.Equal("Type Mark [type]", sp[1].Label);
            List<BC.Param> catalog = BC.BuildParams(INST(), TYPE());
            List<BC.Param> merged = BC.MergeParams(sp, catalog);
            Assert.Equal(new List<string> { "i:Mark", "t:Type Mark", "i:Peak Load" }, merged.Take(3).Select(p => p.Key).ToList());
            Assert.Single(merged, p => p.Key == "i:Mark");
            Assert.Equal(3 + catalog.Count - 3, merged.Count);    // Mark, Type Mark, Peak Load overlap
        }

        [Fact]
        public void test_headers()
        {
            var (usable, _) = BC.ScheduleFields(FIELDS());
            List<BC.Param> sp = BC.ScheduleParams(usable, SchedInfo());
            Assert.Equal("Pile Ref (Mark)", BC.ColumnHeader(sp[0]));
            Assert.Equal("Type Mark [type]", BC.ColumnHeader(sp[1]));
            Assert.Equal("Peak Load (read-only)", BC.ColumnHeader(sp[2]));
            BC.Param plain = BC.BuildParams(INST(), new Dictionary<string, Info>())[0];
            Assert.Equal(plain.Label, BC.ColumnHeader(plain));
        }

        // -- Selection --------------------------------------------------------

        [Fact]
        public void test_one_column()
        {
            Assert.Equal(("i:Mark", ""), BC.SelectionColumn(new List<(long, string)> { (1, "i:Mark"), (2, "i:Mark") }));
            var (key, why) = BC.SelectionColumn(new List<(long, string)> { (1, "i:Mark"), (2, "i:Peak Load") });
            Assert.Null(key);
            Assert.Contains("spans 2 columns", why);
            (key, why) = BC.SelectionColumn(new List<(long, string)> { (1, null), (1, "i:Mark") });
            Assert.Null(key);
            Assert.Contains("cannot be changed", why);
            Assert.Null(BC.SelectionColumn(new List<(long, string)>()).key);
        }

        [Fact]
        public void test_check_value()
        {
            var by = ByName(BC.BuildParams(INST(), TYPE()));
            Assert.Equal("", BC.CheckValue(by["Mark"], ""));
            Assert.Equal("", BC.CheckValue(by["Peak Load"], "150 kN"));
            Assert.Equal("type a number", BC.CheckValue(by["Peak Load"], "abc"));
            Assert.Equal("not a whole number", BC.CheckValue(by["Count"], "2.5"));
            Assert.Equal("too large for an Integer parameter", BC.CheckValue(by["Count"], "3000000000"));
            Assert.Equal("", BC.CheckValue(by["Founded"], "yes"));
            Assert.Equal("not yes/no", BC.CheckValue(by["Founded"], "perhaps"));
            Assert.Contains("read-only", BC.CheckValue(by["Volume"], "1"));
            Assert.Contains("another element", BC.CheckValue(by["Level"], "L1"));
        }

        [Fact]
        public void test_unchanged()
        {
            Assert.True(BC.Unchanged("P1", "P1", "String"));
            Assert.False(BC.Unchanged("p1", "P1", "String"));        // case can be fixed
            Assert.True(BC.Unchanged("1,250.00 kN", "1250", "Double"));
            Assert.False(BC.Unchanged(null, "1", "Double"));
        }

        // -- Plan -------------------------------------------------------------

        private readonly Dictionary<string, BC.Param> ps = ByName(BC.BuildParams(INST(), TYPE()));
        private readonly Dictionary<long, BC.Row> rows = ROWS.ToDictionary(r => r.Id);
        private readonly Dictionary<(long, string), string> values = new Dictionary<(long, string), string>
        {
            { (1, "i:Mark"), "P1" }, { (2, "i:Mark"), "P2" }, { (3, "i:Mark"), "NEW" },
            { (4, "i:Mark"), null },
            { (1, "t:Type Mark"), "A" }, { (2, "t:Type Mark"), "A" },
            { (3, "t:Type Mark"), "B" }, { (4, "t:Type Mark"), "C" },
            { (1, "i:Peak Load"), "100 kN" }, { (2, "i:Peak Load"), "200 kN" },
        };

        private static Dictionary<string, int> Counts(int set, int same, int missing, int invalid)
        {
            return new Dictionary<string, int> { { "set", set }, { "same", same }, { "missing", missing }, { "invalid", invalid } };
        }

        [Fact]
        public void test_instance_column()
        {
            var cells = new List<(long, string)> { (1, "i:Mark"), (2, "i:Mark"), (3, "i:Mark"), (4, "i:Mark") };
            BC.ChangePlan plan = BC.PlanChange(cells, rows, ps["Mark"], "NEW", values);
            Assert.Equal(new List<long?> { 1, 2 }, plan.Targets.Select(t => t.Owner).ToList());
            Assert.Equal(Counts(2, 1, 1, 0), plan.Counts);
            string text = BC.PlanText(plan, ps["Mark"]);
            Assert.Contains("4 cell(s) selected in 'Mark'", text);
            Assert.Contains("2 to change", text);
            Assert.Contains("1 already that value", text);
            Assert.Contains("1 without the parameter", text);
        }

        [Fact]
        public void test_text_keeps_spaces_numbers_are_trimmed()
        {
            BC.ChangePlan plan = BC.PlanChange(new List<(long, string)> { (1, "i:Mark") }, rows, ps["Mark"], " A ", values);
            Assert.Equal(" A ", plan.Targets[0].New);
            plan = BC.PlanChange(new List<(long, string)> { (1, "i:Peak Load") }, rows, ps["Peak Load"], " 150 ", values);
            Assert.Equal("150", plan.Targets[0].New);
        }

        [Fact]
        public void test_type_column_writes_once_per_type()
        {
            var cells = new List<(long, string)> { (1, "t:Type Mark"), (2, "t:Type Mark"), (3, "t:Type Mark") };
            BC.ChangePlan plan = BC.PlanChange(cells, rows, ps["Type Mark"], "Z", values);
            Assert.Equal(2, plan.Targets.Count);
            Assert.Equal(100L, plan.Targets[0].Owner);
            Assert.Equal(new List<long> { 1, 2 }, plan.Targets[0].Rows);
            Assert.Equal(101L, plan.Targets[1].Owner);
            Assert.Equal(new List<long> { 3 }, plan.Targets[1].Rows);
            Assert.Equal(2, plan.TypesHit);
            Assert.Contains("2 type(s) to change - every instance of them changes",
                            BC.PlanText(plan, ps["Type Mark"], rowsInTable: 3));
        }

        [Fact]
        public void test_invalid_value()
        {
            var cells = new List<(long, string)> { (1, "i:Peak Load"), (2, "i:Peak Load") };
            BC.ChangePlan plan = BC.PlanChange(cells, rows, ps["Peak Load"], "lots", values);
            Assert.Empty(plan.Targets);
            Assert.Equal(2, plan.Counts["invalid"]);
            Assert.Contains("2 refused - type a number", BC.PlanText(plan, ps["Peak Load"]));
        }

        // -- Sorting ----------------------------------------------------------

        [Fact]
        public void test_numbers_by_value_text_naturally_blanks_last()
        {
            var cells = new List<string> { "100 kN", "", "P10", "20 kN", "P2", null, "-5", "1,250.00 kN", "abc" };
            List<string> ordered = Py.Sorted(cells, c => BC.SortKey(c));
            Assert.Equal(new List<string> { "-5", "20 kN", "100 kN", "1,250.00 kN" }, ordered.Take(4).ToList());
            Assert.Equal(new List<string> { "abc", "P2", "P10" }, ordered.Skip(4).Take(3).ToList());
            Assert.Equal(new HashSet<string> { "", null }, new HashSet<string>(ordered.Skip(7)));
        }

        // -- Filters ----------------------------------------------------------

        [Fact]
        public void test_text_conditions()
        {
            BC.Filter f = BC.MakeFilter("i:Mark", "contains", "16; 17");
            Assert.Equal(new List<string> { "16", "17" }, f.Values);
            Assert.True(BC.Matches("P1605", f));
            Assert.True(BC.Matches("p1702", f));
            Assert.False(BC.Matches("P1805", f));
            Assert.False(BC.Matches(null, f));
            BC.Filter nf = BC.MakeFilter("i:Mark", "notcontains", "16");
            Assert.True(BC.Matches("P1805", nf));
            Assert.True(BC.Matches(null, nf));
            BC.Filter sf = BC.MakeFilter("i:Mark", "starts", "p");
            Assert.True(BC.Matches("P1605", sf));
            Assert.False(BC.Matches("XP1", sf));
        }

        [Fact]
        public void test_equals_reads_numbers_too()
        {
            BC.Filter f = BC.MakeFilter("i:Peak Load", "equals", "1250");
            Assert.True(BC.Matches("1,250.00 kN", f));
            Assert.False(BC.Matches("1251 kN", f));
            BC.Filter e = BC.MakeFilter("i:Mark", "equals", values: new object[] { "600 dia", "900 dia" });
            Assert.True(BC.Matches("900 DIA", e));
            Assert.False(BC.Matches("900 dia x", e));
            BC.Filter ne = BC.MakeFilter("i:Mark", "notequals", "P1");
            Assert.False(BC.Matches("p1", ne));
            Assert.True(BC.Matches("P2", ne));
        }

        [Fact]
        public void test_numbers_and_blanks()
        {
            BC.Filter gt = BC.MakeFilter("i:Peak Load", "gt", "500");
            Assert.True(BC.Matches("1,250.00 kN", gt));
            Assert.False(BC.Matches("500 kN", gt));
            Assert.False(BC.Matches("n/a", gt));
            Assert.True(BC.Matches("500 kN", BC.MakeFilter("k", "ge", "500")));
            Assert.True(BC.Matches("-1", BC.MakeFilter("k", "lt", "0")));
            Assert.True(BC.Matches("0", BC.MakeFilter("k", "le", "0")));
            Assert.True(BC.Matches("  ", BC.MakeFilter("k", "blank")));
            Assert.True(BC.Matches(null, BC.MakeFilter("k", "blank")));
            Assert.True(BC.Matches("x", BC.MakeFilter("k", "notblank")));
        }

        [Fact]
        public void test_refusals()
        {
            Assert.Throws<ValueError>(() => BC.MakeFilter("k", "gt", "lots"));
            Assert.Throws<ValueError>(() => BC.MakeFilter("k", "contains", " ; "));
            Assert.Throws<ValueError>(() => BC.MakeFilter("k", "bogus", "1"));
        }

        [Fact]
        public void test_labels()
        {
            Assert.Equal("Mark contains '16' or '17'", BC.FilterLabel(BC.MakeFilter("k", "contains", "16;17"), "Mark"));
            Assert.Equal("Peak Load >= 500", BC.FilterLabel(BC.MakeFilter("k", "ge", "500"), "Peak Load"));
            Assert.Equal("Comments is blank", BC.FilterLabel(BC.MakeFilter("k", "blank"), "Comments"));
            BC.Filter many = BC.MakeFilter("k", "equals", values: new object[] { "a", "b", "c", "d", "e" });
            Assert.Equal("Type equals 'a' or 'b' or 'c' (+2 more)", BC.FilterLabel(many, "Type"));
        }

        [Fact]
        public void test_apply_all_filters()
        {
            var cells = new Dictionary<(long, string), string>
            {
                { (1, "m"), "P1605" }, { (2, "m"), "P1606" }, { (3, "m"), "P1805" },
                { (1, "l"), "100" }, { (2, "l"), "900" }, { (3, "l"), "950" },
            };
            Func<long, string, string> get = (r, k) => Py.Get(cells, (r, k), null);
            var filters = new List<BC.Filter> { BC.MakeFilter("m", "contains", "16"), BC.MakeFilter("l", "gt", "500") };
            Assert.Equal(new List<long> { 2 }, BC.ApplyFilters(new List<long> { 1, 2, 3 }, get, filters));
            Assert.Equal(new List<long> { 1, 2, 3 }, BC.ApplyFilters(new List<long> { 1, 2, 3 }, get, new List<BC.Filter>()));
        }
    }
}
