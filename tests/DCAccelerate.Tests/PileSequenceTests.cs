using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;
using PS = DCAccelerate.Lib.PileSequence;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Pile sequencing - mark parsing, the number box, grouping, the
    /// insertion plan, numbering unmarked piles and the preview page.
    /// Ports tests/test_pile_sequence.py one to one (the Python test classes
    /// are the sections below); PileSequenceDifferentialTests holds the
    /// checks against values computed by the Python original.
    /// </summary>
    public class PileSequenceTests
    {
        private static List<(long id, string mark)> Marks(params string[] texts)
        {
            var res = new List<(long id, string mark)>();
            for (int i = 0; i < texts.Length; i++) res.Add((i + 1, texts[i]));
            return res;
        }

        private static List<PS.Entry> Entries(params string[] texts)
        {
            var grouped = PS.GroupMarks(Marks(texts));
            Assert.Single(grouped.groups);
            return grouped.groups.Values.First();
        }

        /// <summary>
        /// {old mark: new mark} for the piles - freed numbers are not piles
        /// and are left out (they are in plan["freed"]).
        /// </summary>
        private static Dictionary<string, string> Final(PS.Plan plan)
        {
            var res = new Dictionary<string, string>();
            foreach (PS.Row r in plan.Rows)
            {
                if (r.Kind == "freed")
                    continue;
                res[r.Old] = r.New;
            }
            return res;
        }

        private static long[] N(params long[] numbers) { return numbers; }

        private static readonly (string key, string value)[] NoMeta = new (string key, string value)[0];

        private static Dictionary<long, (double x, double y)> Points(params (long id, double x, double y)[] pts)
        {
            var res = new Dictionary<long, (double x, double y)>();
            foreach ((long id, double x, double y) p in pts) res[p.id] = (p.x, p.y);
            return res;
        }

        // ---------------------------------------------------------------
        // class Marks
        // ---------------------------------------------------------------

        [Fact]
        public void Parse()
        {
            PS.ParsedMark p = PS.ParseMark("P1604");
            Assert.Equal("P", p.Prefix);
            Assert.Equal(1604, p.Number);
            Assert.Equal(4, p.Width);
            Assert.Equal("", p.Suffix);
            Assert.Equal("-1", PS.ParseMark("P1604-1").Suffix);
            Assert.Equal(4, PS.ParseMark("p0012").Width);
            Assert.Equal("", PS.ParseMark("1604").Prefix);
            Assert.Equal("TP-", PS.ParseMark("TP-07").Prefix);
            Assert.Equal(1604, PS.ParseMark(" P 1604 ").Number);
            Assert.Equal("A", PS.ParseMark("P1604 A").Suffix);
            Assert.Null(PS.ParseMark("ABC"));
            Assert.Null(PS.ParseMark(""));
            Assert.Null(PS.ParseMark(null));
        }

        [Fact]
        public void Format_keeps_prefix_and_padding()
        {
            Assert.Equal("P1605", PS.FormatMark("P", 1605, 4));
            Assert.Equal("p0013", PS.FormatMark("p", 13, 4));
            Assert.Equal("TP-08", PS.FormatMark("TP-", 8, 2));
            Assert.Equal("10000", PS.FormatMark("", 10000, 4));
        }

        [Fact]
        public void Numbers_box()
        {
            Assert.Equal(N(1605, 1606), PS.ParseNumbers("1605, 1606"));
            Assert.Equal(N(1605, 1606), PS.ParseNumbers("P1606 p1605 1605"));
            Assert.Equal(N(1605, 1606, 1607, 1608), PS.ParseNumbers("1605-1608"));
            Assert.Equal(N(1, 1606, 1607, 1608), PS.ParseNumbers("P1608-P1606;1"));
            Assert.Equal(N(), PS.ParseNumbers(""));
            Assert.Throws<ValueError>(() => PS.ParseNumbers("1605, next"));
            Assert.Throws<ValueError>(() => PS.ParseNumbers("1-99999"));
        }

        [Fact]
        public void Grouping_and_ignored()
        {
            var grouped = PS.GroupMarks(Marks("P1604", "p1606", "TP01",
                                              "P1604-1", "Pile", "", null));
            Dictionary<string, List<PS.Entry>> groups = grouped.groups;
            List<PS.IgnoredMark> ignored = grouped.ignored;
            Assert.Equal(new[] { "P", "TP" }, Py.Sorted(groups.Keys));
            Assert.Equal(N(1604, 1606), groups["P"].Select(e => e.Number));
            Assert.Equal(new[]
                         {
                             ("P1604-1", "suffix '-1'"), ("Pile", "no number"),
                             ("", "no number"), ("", "no number")
                         },
                         ignored.Select(g => (g.Mark, g.Reason)));
            Assert.Contains("P  -  2 mark(s), 1604 to 1606, 1 gap(s)",
                            PS.GroupLabel("P", groups["P"]));
        }

        [Fact]
        public void Summary()
        {
            PS.Summary s = PS.SequenceSummary(Entries("P1", "P2", "P2", "P5"));
            Assert.Equal(4, s.Count);
            Assert.Equal(1, s.Low);
            Assert.Equal(5, s.High);
            Assert.Equal(N(3, 4), s.Gaps);
            Assert.Equal(new Dictionary<long, int> { { 2, 2 } }, s.Duplicates);
            Assert.Equal(0, PS.SequenceSummary(new List<PS.Entry>()).Count);
        }

        // ---------------------------------------------------------------
        // class Plan
        // ---------------------------------------------------------------

        [Fact]
        public void The_example_from_the_brief()
        {
            // 1605 and 1606 are missing; 1608 is duplicated
            List<PS.Entry> e = Entries("P1604", "P1607", "P1608", "P1608", "P1609", "P1610");
            PS.Plan plan = PS.PlanFill(e, N(1605, 1606));
            Assert.Equal(new Dictionary<string, string>
                         {
                             { "P1604", "P1604" }, { "P1607", "P1605" },
                             { "P1608", "P1606" }, { "P1609", "P1607" },
                             { "P1610", "P1608" }
                         }, Final(plan));
            Assert.Equal(N(1605, 1606), plan.Filled);
            Assert.Equal(N(1609, 1610), plan.Freed);
            Assert.Equal(5, plan.Renamed);
            Assert.Equal(new Dictionary<long, int> { { 1606, 2 } }, plan.DuplicatesAfter);
            Assert.Equal(N(), plan.GapsAfter);
            List<PS.Row> both = plan.Rows.Where(r => r.Old == "P1608").ToList();
            Assert.Equal(new[] { "P1606", "P1606" }, both.Select(r => r.New));
            Assert.True(both.All(r => r.Duplicate));
            List<PS.Row> freedRows = plan.Rows.Where(r => r.Kind == "freed").ToList();
            Assert.Equal(new[] { "P1609", "P1610" }, freedRows.Select(r => r.New));
        }

        [Fact]
        public void Then_the_duplicates_get_suffixes()
        {
            var grouped = PS.GroupMarks(new List<(long id, string mark)>
            {
                (1, "P1604"), (2, "P1607"), (9, "P1608"),
                (3, "P1608"), (4, "P1609")
            });
            PS.Plan plan = PS.PlanFill(grouped.groups["P"], N(1605, 1606), suffixDuplicates: true);
            Dictionary<long, string> got = plan.Rows.Where(r => r.Id != null && r.Id != 0)
                                               .ToDictionary(r => r.Id.Value, r => r.New);
            Assert.Equal(new Dictionary<long, string>
                         {
                             { 1, "P1604" }, { 2, "P1605" }, { 3, "P1606-1" },
                             { 9, "P1606-2" }, { 4, "P1607" }
                         }, got);
            Assert.Equal(2, plan.Suffixed);
            Assert.Empty(plan.DuplicatesAfter);
        }

        [Fact]
        public void Piles_below_a_filled_number_do_not_move()
        {
            PS.Plan plan = PS.PlanFill(Entries("P1", "P2", "P4", "P5"), N(3));
            Assert.Equal(new Dictionary<string, string>
                         {
                             { "P1", "P1" }, { "P2", "P2" }, { "P4", "P3" },
                             { "P5", "P4" }
                         }, Final(plan));
            Assert.Equal(N(5), plan.Freed);
        }

        [Fact]
        public void Each_pile_moves_by_the_count_of_filled_numbers_below_it()
        {
            PS.Plan plan = PS.PlanFill(Entries("P1", "P3", "P5", "P7"), N(2, 4, 6));
            Assert.Equal(new Dictionary<string, string>
                         {
                             { "P1", "P1" }, { "P3", "P2" }, { "P5", "P3" },
                             { "P7", "P4" }
                         }, Final(plan));
            Assert.Equal(N(5, 6, 7), plan.Freed);
        }

        [Fact]
        public void Other_gaps_move_down_but_stay()
        {
            PS.Plan plan = PS.PlanFill(Entries("P1", "P3", "P4", "P7"), N(2));
            Assert.Equal(new Dictionary<string, string>
                         {
                             { "P1", "P1" }, { "P3", "P2" }, { "P4", "P3" },
                             { "P7", "P6" }
                         }, Final(plan));
            Assert.Equal(N(4, 5), plan.GapsAfter);
        }

        [Fact]
        public void Filling_below_the_first_pile_renumbers_from_there()
        {
            PS.Plan plan = PS.PlanFill(Entries("P1604", "P1605"), N(1601, 1602, 1603));
            Assert.Equal(new Dictionary<string, string> { { "P1604", "P1601" }, { "P1605", "P1602" } },
                         Final(plan));
        }

        [Fact]
        public void Padding_and_case_survive()
        {
            PS.Plan plan = PS.PlanFill(Entries("p0009", "P0011"), N(10));
            Assert.Equal(new Dictionary<string, string> { { "p0009", "p0009" }, { "P0011", "P0010" } },
                         Final(plan));
        }

        [Fact]
        public void Refusals()
        {
            List<PS.Entry> e = Entries("P1604", "P1607");
            ValueError ex = Assert.Throws<ValueError>(() => PS.PlanFill(e, N(1607)));
            Assert.Contains("in use", ex.Message);
            ex = Assert.Throws<ValueError>(() => PS.PlanFill(e, N(1620)));
            Assert.Contains("above the last pile", ex.Message);
            ex = Assert.Throws<ValueError>(() => PS.PlanFill(e, N(2001), bounds: (1000, 1999)));
            Assert.Contains("outside this set", ex.Message);
        }

        [Fact]
        public void Apply_order_is_lowest_first()
        {
            PS.Plan plan = PS.PlanFill(Entries("P1", "P3", "P4", "P5"), N(2));
            Assert.Equal(new[] { "P3", "P4", "P5" },
                         PS.ApplyOrder(plan.Rows).Select(r => r.Old));
        }

        [Fact]
        public void No_numbers_changes_nothing()
        {
            PS.Plan plan = PS.PlanFill(Entries("P1", "P2"), N());
            Assert.Equal(0, plan.Renamed);
            Assert.Equal(N(), plan.Freed);
            Assert.Equal(N(), plan.Filled);
        }

        // ---------------------------------------------------------------
        // class NumbersToFill - what a run fills: nothing typed means nothing filled
        // ---------------------------------------------------------------

        [Fact]
        public void Nothing_typed_fills_nothing_even_with_the_tick()
        {
            Assert.Equal(N(), PS.NumbersToFill(N(), N(2, 5), allGaps: true));
            Assert.Equal(N(), PS.NumbersToFill(null, N(2, 5), allGaps: true));
            // the Python passes "" here (falsy, like []); a text is not a list of numbers in C#
            Assert.Equal(N(), PS.NumbersToFill(new List<long>(), N(2, 5), allGaps: false));
        }

        [Fact]
        public void Typed_numbers_only()
        {
            Assert.Equal(N(2, 5), PS.NumbersToFill(N(5, 2, 2), N(2, 5, 7)));
        }

        [Fact]
        public void Tick_widens_a_typed_list_to_the_other_gaps()
        {
            Assert.Equal(N(2, 5, 7), PS.NumbersToFill(N(2), N(2, 5, 7), allGaps: true));
            Assert.Equal(N(9), PS.NumbersToFill(N(9), N(), allGaps: true));
        }

        // ---------------------------------------------------------------
        // class Sets
        // ---------------------------------------------------------------

        [Fact]
        public void Bounds()
        {
            Assert.Equal((1000L, 1999L), PS.SetBounds(1604, 4));
            Assert.Equal((2000L, 2999L), PS.SetBounds(2001, 4));
            Assert.Equal((6000L, 6999L), PS.SetBounds(6350, 4));
            Assert.Equal((0L, 99L), PS.SetBounds(12, 3));
            Assert.Equal((0L, 9L), PS.SetBounds(7, 1));
            Assert.Equal((1000L, 1999L), PS.SetBounds(1604, 2));
        }

        [Fact]
        public void Split_and_labels()
        {
            List<PS.Entry> e = Entries("P1001", "P1002", "P2001", "P2003", "P6001");
            var sets = PS.SplitSets(e);
            Assert.Equal(new[] { (1000L, 1999L), (2000L, 2999L), (6000L, 6999L) },
                         sets.Select(s => s.bounds));
            Assert.Equal(new[] { 2, 2, 1 }, sets.Select(s => s.entries.Count));
            Assert.Equal("2000-2999  (set 2)  -  2 pile(s), 2001 to 2003, 1 gap(s)",
                         PS.SetLabel((2000, 2999), sets[1].entries));
            Assert.Equal("3000-3999  (set 3)  -  empty",
                         PS.SetLabel((3000, 3999), new List<PS.Entry>()));
        }

        [Fact]
        public void Numbers_set()
        {
            Assert.Equal((1000L, 1999L), PS.NumbersSet(N(1605, 1606), 4));
            Assert.Null(PS.NumbersSet(N(1605, 2001), 4));
            Assert.Null(PS.NumbersSet(N(), 4));
        }

        [Fact]
        public void Only_the_chosen_set_moves()
        {
            List<PS.Entry> e = Entries("P1001", "P1003", "P2000", "P2002");
            Dictionary<(long low, long high), List<PS.Entry>> sets =
                PS.SplitSets(e).ToDictionary(s => s.bounds, s => s.entries);
            PS.Plan plan = PS.PlanFill(sets[(1000, 1999)], N(1002), bounds: (1000, 1999));
            Assert.Equal(new Dictionary<string, string> { { "P1001", "P1001" }, { "P1003", "P1002" } },
                         Final(plan));
            PS.Plan plan2 = PS.PlanFill(sets[(2000, 2999)], N(2001), bounds: (2000, 2999));
            Assert.Equal(new Dictionary<string, string> { { "P2000", "P2000" }, { "P2002", "P2001" } },
                         Final(plan2));
        }

        // ---------------------------------------------------------------
        // class Duplicates
        // ---------------------------------------------------------------

        [Fact]
        public void Suffixes_in_id_order_including_the_first()
        {
            var grouped = PS.GroupMarks(new List<(long id, string mark)>
            {
                (50, "P1607"), (12, "P1607"), (7, "P1608"),
                (31, "P1607")
            });
            PS.Plan plan = PS.PlanFill(grouped.groups["P"], N(), suffixDuplicates: true);
            Dictionary<long, string> got = plan.Rows.ToDictionary(r => r.Id.Value, r => r.New);
            Assert.Equal(new Dictionary<long, string>
                         {
                             { 12, "P1607-1" }, { 31, "P1607-2" }, { 50, "P1607-3" },
                             { 7, "P1608" }
                         }, got);
            Assert.Equal(3, plan.Suffixed);
            Assert.Empty(plan.DuplicatesAfter);
        }

        [Fact]
        public void Taken_suffixes_are_skipped()
        {
            var ignored = new List<PS.IgnoredMark>
            {
                new PS.IgnoredMark { Id = 1, Mark = "P1607-1", Reason = "suffix '-1'" },
                new PS.IgnoredMark { Id = 2, Mark = "p1607-3", Reason = "suffix '-3'" },
                new PS.IgnoredMark { Id = 3, Mark = "TP1607-2", Reason = "suffix '-2'" },
                new PS.IgnoredMark { Id = 4, Mark = "P1607-A", Reason = "suffix '-A'" }
            };
            Dictionary<long, HashSet<long>> taken = PS.TakenSuffixes(ignored, "P");
            Assert.Equal(new long[] { 1607 }, taken.Keys);
            Assert.Equal(new HashSet<long> { 1, 3 }, taken[1607]);
            PS.Plan plan = PS.PlanFill(Entries("P1607", "P1607", "P1607"), N(),
                                       suffixDuplicates: true, taken: taken);
            Assert.Equal(new[] { "P1607-2", "P1607-4", "P1607-5" },
                         Py.Sorted(plan.Rows.Select(r => r.New)));
        }

        [Fact]
        public void Off_by_default_keeps_flagging()
        {
            PS.Plan plan = PS.PlanFill(Entries("P1", "P1"), N());
            Assert.Equal(0, plan.Suffixed);
            Assert.Equal(new Dictionary<long, int> { { 1, 2 } }, plan.DuplicatesAfter);
        }

        [Fact]
        public void Apply_order_includes_suffixed()
        {
            PS.Plan plan = PS.PlanFill(Entries("P1", "P3", "P3"), N(2), suffixDuplicates: true);
            Assert.Equal(new[] { "P2-1", "P2-2" },
                         PS.ApplyOrder(plan.Rows).Select(r => r.New));
        }

        [Fact]
        public void Preview_marks_suffixed_rows()
        {
            PS.Plan plan = PS.PlanFill(Entries("P1", "P1"), N(), suffixDuplicates: true);
            string html = PS.PreviewHtml("t", NoMeta, plan);
            Assert.Contains("<tr class='suffixed'>", html);
            Assert.Contains("given the suffix -1", html);
            Assert.Contains("given the suffix -2", html);
            Assert.DoesNotContain("DUPLICATE x", html);
        }

        // ---------------------------------------------------------------
        // class Preview
        // ---------------------------------------------------------------

        [Fact]
        public void Page_marks_up_changes_duplicates_gaps_and_ignored()
        {
            List<PS.Entry> e = Entries("P2", "P3", "P3", "P6");
            PS.Plan plan = PS.PlanFill(e, N(1));
            string html = PS.PreviewHtml("Piles", new[] { ("Model", "A.rvt"), ("Prefix", "P") },
                                         plan, ignored: new List<PS.IgnoredMark>
                                         {
                                             new PS.IgnoredMark { Id = 9, Mark = "P7-1", Reason = "suffix '-1'" }
                                         });
            Assert.Contains("<tr class='freed'>", html);
            Assert.Contains("<tr class='renamed dup'>", html);
            Assert.Contains("<tr class='gap'>", html);
            Assert.Contains("P7-1", html);
            Assert.Contains("suffix '-1'", html);
            Assert.Contains("Filled: <b>1</b>", html);
            Assert.Contains("freed at the top: <b>6</b>", html);
            Assert.Contains("DUPLICATE x2", html);
            Assert.Contains("Model: A.rvt", html);
            Assert.DoesNotContain("Plan</button>", html);       // no points, no plan tab
            Assert.DoesNotContain("src=", html);                // nothing loaded from outside
            Assert.DoesNotContain("http", html.Replace("http://www.w3.org/2000/svg", ""));
            // escaping
            string html2 = PS.PreviewHtml("<b>", NoMeta, PS.PlanFill(Entries("P1"), N()));
            Assert.Contains("&lt;b&gt;", html2);
        }

        [Fact]
        public void Plan_tab()
        {
            var grouped = PS.GroupMarks(new List<(long id, string mark)> { (1, "P1"), (2, "P3"), (3, "P3"), (4, "P6") });
            PS.Plan plan = PS.PlanFill(grouped.groups["P"], N(2));      // P1 stays, the rest move down
            Dictionary<long, (double x, double y)> points = Points((1, 100.0, 200.0), (2, 110.0, 200.0), (3, 110.0, 205.0),
                                                                    (4, 120.0, 260.0));
            string html = PS.PreviewHtml("t", NoMeta, plan, points: points);
            Assert.Contains("Plan</button>", html);
            Assert.Contains("<svg id='plan'", html);
            Assert.Equal(4, Py.Count(html, "<circle"));
            Assert.Contains("class='plan-renamed plan-dup'", html);
            Assert.Contains("class='plan-renamed'", html);
            Assert.Contains("class='plan-kept'", html);
            Assert.Contains("data-old='P1' data-nw='P1' data-change='unchanged'", html);
            Assert.Contains("data-old='P6' data-nw='P5' data-change='renamed (-1)'", html);
            Assert.Contains("data-old='P3' data-nw='P2' data-change='renamed (-1) - DUPLICATE'", html);
            Assert.Contains("<title>P5  (P6) - renamed (-1)</title>", html);
            var cys = new Dictionary<string, double>();
            foreach (Match m in Regex.Matches(html, @"cy='([\d.]+)' r='[\d.]+' data-old='([^']*)'"))
                cys[m.Groups[2].Value] = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            Assert.True(cys["P6"] < cys["P1"]);          // north up
            Assert.Contains("freed at the top have no pile yet", html);
            Assert.Contains("plan-labels", html);
            string html2 = PS.PreviewHtml("t", NoMeta, plan, points: Points((1, 0.0, 0.0)));
            Assert.Equal(1, Py.Count(html2, "<circle"));
            Assert.Equal("", PS.PlanMarkup(plan.Rows, new Dictionary<long, (double x, double y)>()));
        }

        [Fact]
        public void Plan_tab_suffixed()
        {
            PS.Plan plan = PS.PlanFill(Entries("P1", "P1"), N(), suffixDuplicates: true);
            string html = PS.PreviewHtml("t", NoMeta, plan, points: Points((1, 0, 0), (2, 1, 0)));
            Assert.Equal(2, Py.Count(html, "class='plan-suffixed'"));
            Assert.DoesNotContain("plan-dup'", Py.Split(html, "<svg")[1]);
            Assert.Contains("given the suffix -2", html);
        }

        [Fact]
        public void Hide_unchanged()
        {
            PS.Plan plan = PS.PlanFill(Entries("P1", "P3", "P9"), N(2));
            string html = PS.PreviewHtml("t", NoMeta, plan, showUnchanged: false);
            Assert.DoesNotContain(">P1<", html);       // unchanged, hidden
            Assert.Contains("Unchanged piles are hidden", html);
            Assert.Contains(">P2<", html);          // the renamed P3
        }

        // ---------------------------------------------------------------
        // class NumberUnmarked - Number Unmarked Piles: new numbers for piles with an empty mark
        // ---------------------------------------------------------------

        [Fact]
        public void Above_the_highest()
        {
            var used = new HashSet<long> { 1601, 1602, 1605, 1610 };
            Assert.Equal(N(1611, 1612, 1613), PS.NumbersFree(used, (1000, 1999), 3));
            Assert.Equal(N(3001, 3002), PS.NumbersFree(new HashSet<long>(), (3000, 3999), 2));      // an empty set starts at x001
            Assert.Equal(N(), PS.NumbersFree(new HashSet<long> { 7, 9 }, (0, 9), 0));
        }

        [Fact]
        public void Gaps_first_then_above()
        {
            var used = new HashSet<long> { 1601, 1602, 1605, 1610 };
            Assert.Equal(N(1603, 1604, 1606), PS.NumbersFree(used, (1000, 1999), 3, "gaps"));
            Assert.Equal(N(1603, 1604, 1606, 1607, 1608, 1609, 1611, 1612),
                         PS.NumbersFree(used, (1000, 1999), 8, "gaps"));          // then over the top
            Assert.Equal(N(1003, 1004), PS.NumbersFree(new HashSet<long> { 1001, 1002 }, (1000, 1999), 2, "gaps"));   // no gaps: above
            Assert.Equal(N(2001), PS.NumbersFree(new HashSet<long>(), (2000, 2999), 1, "gaps"));
        }

        [Fact]
        public void The_set_is_never_overrun()
        {
            Assert.Throws<ValueError>(() => PS.NumbersFree(new HashSet<long> { 1998 }, (1000, 1999), 2));   // only 1999 is left above
            Assert.Equal(N(1998), PS.NumbersFree(new HashSet<long> { 1997, 1999 }, (1000, 1999), 1, "gaps"));
            Assert.Throws<ValueError>(() => PS.NumbersFree(new HashSet<long> { 1997, 1999 }, (1000, 1999), 2, "gaps"));
            Assert.Equal(N(1602), PS.NumbersFree(new HashSet<long> { 1601, 2005 }, (1000, 1999), 1));   // other sets do not count
        }

        [Fact]
        public void Suffixed_marks_hold_their_number()
        {
            var grouped = PS.GroupMarks(new List<(long id, string mark)>
            {
                (1, "P1601"), (2, "P1603-1"), (3, "P1605"), (4, "TP1604-1")
            });
            HashSet<long> used = PS.NumbersInUse(grouped.groups["P"], grouped.ignored, "P", (1000, 1999));
            Assert.Equal(new HashSet<long> { 1601, 1603, 1605 }, used);                    // TP's suffix is another sequence
            Assert.Equal(N(1602, 1604), PS.NumbersFree(used, (1000, 1999), 2, "gaps"));
        }

        [Fact]
        public void Plan()
        {
            List<PS.Entry> ents = Entries("P1601", "P1602", "P1605");
            PS.Plan plan = PS.PlanNumbering(ents, N(21, 22, 23), (1000, 1999), "gaps", "P", 4);
            Assert.Equal(new[] { (21L, "P1603"), (22L, "P1604"), (23L, "P1606") },
                         plan.Rows.Where(r => r.Kind == "numbered").Select(r => (r.Id.Value, r.New)));
            Assert.Equal(3, plan.Rows.Count(r => r.Kind == "kept"));
            Assert.Equal(N(1603, 1604), plan.BelowTop);
            Assert.Equal(N(1606), plan.AboveTop);
            Assert.Equal(1605, plan.TopBefore);
            Assert.Equal(N(), plan.GapsAfter);
            PS.Plan padded = PS.PlanNumbering(Entries("P0012"), N(5), (0, 99), "above", "P", 4);
            Assert.Equal(new[] { "P0013" }, padded.Rows.Where(r => r.Kind == "numbered").Select(r => r.New));
            string text = PS.NumberingText(plan, "P", 4);
            Assert.Contains("2 unused below the top (P1603 to P1604)", text);
            Assert.Contains("1 above P1605 (P1606)", text);
        }

        [Fact]
        public void Order()
        {
            Dictionary<long, (double x, double y)> pts = Points((1, 10.0, 0.0), (2, 0.0, 5.0), (3, 0.0, 9.0), (4, 5.0, 2.0));
            Assert.Equal(N(1, 2, 3, 4, 7), PS.OrderUnmarked(N(4, 3, 2, 1, 7), pts, "placement"));
            Assert.Equal(N(3, 2, 4, 1, 7), PS.OrderUnmarked(N(4, 3, 2, 1, 7), pts, "west_east"));   // x, then north first
            Assert.Equal(N(3, 2, 4, 1, 7), PS.OrderUnmarked(N(4, 3, 2, 1, 7), pts, "north_south"));  // y down, then x
            Assert.Equal(N(4, 1), PS.OrderUnmarked(N(1, 4), Points((1, 0.0, 0.0), (4, 0.0, 8.0)), "north_south"));
        }

        [Fact]
        public void Preview()
        {
            PS.Plan plan = PS.PlanNumbering(Entries("P1601", "P1602"), N(9), (1000, 1999), "above", "P", 4);
            string html = PS.PreviewHtml("t", NoMeta, plan, points: Points((1, 0, 0), (2, 1, 0), (9, 2, 0)));
            Assert.Contains("had no mark - numbered", html);
            Assert.Contains("class='plan-numbered'", html);
            Assert.Contains(">P1603<", html);
            string plain = PS.PreviewHtml("t", NoMeta, PS.PlanFill(Entries("P1", "P3"), N(2)));
            Assert.DoesNotContain("had no mark - numbered", plain);                         // the old tool's page is as it was
        }

        // ---------------------------------------------------------------
        // beyond the Python tests: what the port does differently
        // ---------------------------------------------------------------

        [Fact]
        public void A_run_of_more_than_18_digits_is_not_a_number()
        {
            // numbers are 64-bit here; Python's are unbounded
            Assert.Equal(123456789012345678, PS.ParseMark("P123456789012345678").Number);
            Assert.Null(PS.ParseMark("P1234567890123456789"));
            var grouped = PS.GroupMarks(Marks("P1234567890123456789"));
            Assert.Empty(grouped.groups);
            Assert.Equal("no number", grouped.ignored.Single().Reason);
            Assert.Equal(N(123456789012345678), PS.ParseNumbers("123456789012345678"));
            ValueError ex = Assert.Throws<ValueError>(() => PS.ParseNumbers("7, P1234567890123456789"));
            Assert.Equal("P1234567890123456789", ex.Message);
            // a suffix that long can never clash with -1, -2, ...: it is left out
            Assert.Empty(PS.TakenSuffixes(new List<PS.IgnoredMark>
            {
                new PS.IgnoredMark { Id = 1, Mark = "P7-1234567890123456789", Reason = "" }
            }, "P"));
        }

        [Fact]
        public void The_most_frequent_value_wins_and_a_tie_goes_to_the_text_that_sorts_first()
        {
            Assert.Null(PS.Dominant(new string[0]));
            Assert.Null(PS.Dominant(new int[0]));
            Assert.Equal("P", PS.Dominant(new[] { "p", "P", "P" }));
            Assert.Equal("P", PS.Dominant(new[] { "p", "P" }));       // "P" < "p"
            Assert.Equal(4, PS.Dominant(new[] { 3, 4, 4 }));
            Assert.Equal(10, PS.Dominant(new[] { 4, 10 }));           // by text: "10" < "4"
        }
    }
}
