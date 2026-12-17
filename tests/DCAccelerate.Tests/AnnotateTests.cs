using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;
using A = DCAccelerate.Lib.Annotate;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The Annotate button's pure half. Ports tests/test_annotate.py one to
    /// one (grouping runs into banks, reading a bank's arrangement as '2x2',
    /// composing the label's parts in order across lines), then adds checks
    /// of the script helpers that moved to Core: AnnotateLogic,
    /// PipeEndElevLogic and PipeDiaSlopeLabelLogic.
    /// </summary>
    public class AnnotateTests
    {
        private const string DIA_SYMBOL = "\u00d8";

        /// <summary>A run item as the script builds them (mm).</summary>
        private static A.RunItem Run(double x0, double y0, double x1, double y1, double z = 0.0,
                                     double dia = 150.0, double slope = 0.0)
        {
            (double x, double y)? d = A.NormaliseDir(x1 - x0, y1 - y0);
            return new A.RunItem
            {
                Dir = d.Value,
                Mid = ((x0 + x1) / 2.0, (y0 + y1) / 2.0, z),
                Ends = ((x0, y0, z), (x1, y1, z)),
                Dia = dia,
                Slope = slope,
            };
        }

        private static List<(double, double)> Cells(params (double, double)[] cells)
        {
            return cells.ToList();
        }

        private static Dictionary<string, object> S(params (string key, object value)[] items)
        {
            var d = new Dictionary<string, object>();
            foreach (var kv in items) d[kv.key] = kv.value;
            return d;
        }

        // ------------------------------------------------------------ Direction

        [Fact]
        public void Direction_test_sign_normalised()
        {
            // the same line drawn backwards gives the SAME direction, so
            // neighbours in a bank still match
            Assert.Equal(A.NormaliseDir(10.0, 0.0), A.NormaliseDir(-10.0, 0.0));
            Assert.Equal(((double, double)?)(0.0, 1.0), A.NormaliseDir(0.0, -5.0));
        }

        [Fact]
        public void Direction_test_no_plan_length()
        {
            Assert.Null(A.NormaliseDir(0.0, 0.0));
        }

        [Fact]
        public void Direction_test_parallel_within_tolerance()
        {
            var a = A.NormaliseDir(1.0, 0.0).Value;
            Assert.True(A.Parallel(a, A.NormaliseDir(1.0, 0.05).Value));
            Assert.False(A.Parallel(a, A.NormaliseDir(1.0, 1.0).Value));
        }

        // ------------------------------------------------------------- SameBank

        [Fact]
        public void SameBank_test_side_by_side_is_one_bank()
        {
            Assert.True(A.SameBank(Run(0, 0, 10000, 0), Run(0, 200, 10000, 200)));
        }

        [Fact]
        public void SameBank_test_stacked_is_one_bank()
        {
            Assert.True(A.SameBank(Run(0, 0, 10000, 0, z: 0.0), Run(0, 0, 10000, 0, z: 200.0)));
        }

        [Fact]
        public void SameBank_test_far_apart_across_is_not()
        {
            // 5 m away, 150 mm runs
            Assert.False(A.SameBank(Run(0, 0, 10000, 0), Run(0, 5000, 10000, 5000)));
        }

        [Fact]
        public void SameBank_test_crossing_runs_are_not()
        {
            // perpendicular
            Assert.False(A.SameBank(Run(0, 0, 10000, 0), Run(5000, -5000, 5000, 5000)));
        }

        [Fact]
        public void SameBank_test_collinear_but_distant_along_is_not()
        {
            // the bug this guards: two conduits on the SAME line but in
            // different trenches 100 m apart must not be one bank
            Assert.False(A.SameBank(Run(0, 0, 10000, 0), Run(100000, 0, 110000, 0)));
        }

        [Fact]
        public void SameBank_test_touching_segments_of_one_run_join()
        {
            Assert.True(A.SameBank(Run(0, 0, 10000, 0), Run(10000, 0, 20000, 0)));
        }

        [Fact]
        public void SameBank_test_two_50mm_conduits_at_210_centres()
        {
            // 50 mm conduits 210 mm apart are ONE bank
            Assert.True(A.SameBank(Run(0, 0, 10000, 0, dia: 50.0), Run(0, 210, 10000, 210, dia: 50.0)));
        }

        [Fact]
        public void SameBank_test_gap_is_the_clear_distance_between_surfaces()
        {
            // 600 mm pipes at 900 mm centres: 300 mm of clear air, inside
            // the default gap
            Assert.True(A.SameBank(Run(0, 0, 10000, 0, dia: 600.0), Run(0, 900, 10000, 900, dia: 600.0)));
            // 50 mm conduits at the same centres: 850 mm of air, outside it
            Assert.False(A.SameBank(Run(0, 0, 10000, 0, dia: 50.0), Run(0, 900, 10000, 900, dia: 50.0)));
        }

        [Fact]
        public void SameBank_test_gap_is_tunable()
        {
            var a = Run(0, 0, 10000, 0, dia: 50.0);
            var b = Run(0, 900, 10000, 900, dia: 50.0);
            Assert.True(A.SameBank(a, b, gapMm: 1000.0));
            Assert.False(A.SameBank(a, b, gapMm: 100.0));
            // a tighter gap splits the 210 mm pair back apart
            var c = Run(0, 210, 10000, 210, dia: 50.0);
            Assert.False(A.SameBank(a, c, gapMm: 100.0));
        }

        // -------------------------------------------------------------- Cluster

        [Fact]
        public void Cluster_test_chains_transitively()
        {
            // a row of four, each only reaching its neighbour
            var items = Enumerable.Range(0, 4).Select(i => Run(0, i * 200, 10000, i * 200)).ToList();
            var groups = A.Cluster(items.Count, (i, j) => A.SameBank(items[i], items[j]));
            Assert.Single(groups);
            Assert.Equal(new[] { 0, 1, 2, 3 }, groups[0]);
        }

        [Fact]
        public void Cluster_test_two_separate_banks()
        {
            var items = new List<A.RunItem>
            {
                Run(0, 0, 10000, 0), Run(0, 200, 10000, 200), Run(0, 50000, 10000, 50000),
            };
            var groups = A.Cluster(items.Count, (i, j) => A.SameBank(items[i], items[j]));
            Assert.Equal(new[] { new[] { 0, 1 }, new[] { 2 } },
                         groups.Select(g => Py.Sorted(g).ToArray()).ToArray());
        }

        [Fact]
        public void Cluster_test_singletons()
        {
            Assert.Equal(new[] { new[] { 0 }, new[] { 1 }, new[] { 2 } },
                         A.Cluster(3, (i, j) => false).Select(g => g.ToArray()).ToArray());
        }

        // ---------------------------------------------------------- DrawingCase

        [Fact]
        public void DrawingCase_test_one_bank_reading_2x1()
        {
            // two 50 mm ELV conduits at 210 mm centres came out as two
            // '1x1 50mm' labels instead of one bank
            var items = new List<A.RunItem>
            {
                Run(0, 0, 20000, 0, dia: 50.0), Run(0, 210, 20000, 210, dia: 50.0),
            };
            var groups = A.Cluster(items.Count, (i, j) => A.SameBank(items[i], items[j]));
            Assert.Single(groups);
            // cells as the script builds them, in the bank's own frame
            var cells = Cells((0.0, 0.0), (210.0, 0.0));
            double tol = Math.Max(10.0, 0.4 * 50.0);
            Assert.Equal("2x1", A.ComboText(cells, tol));
            Assert.Equal("50", A.DiaText(new[] { 50.0, 50.0 }));
            var vals = new Dictionary<string, string>
            {
                { A.ITEM_PREFIX, "ELV" }, { A.ITEM_COMBO, "2x1" }, { A.ITEM_DIA, "50" },
            };
            Assert.Equal("ELV\n2x1 50" + DIA_SYMBOL,
                         A.Compose(vals, A.DEFAULT_ORDER, new[] { true, false, false }, A.DEFAULT_SUFFIXES));
        }

        // ---------------------------------------------------------- Arrangement

        private const double TOL = 60.0;

        [Fact]
        public void Arrangement_test_two_by_two()
        {
            Assert.Equal("2x2", A.ComboText(Cells((0, 0), (200, 0), (0, 200), (200, 200)), TOL));
        }

        [Fact]
        public void Arrangement_test_one_by_two_is_across_by_up()
        {
            // one across, two stacked
            Assert.Equal("1x2", A.ComboText(Cells((0, 0), (0, 200)), TOL));
            // two across, one high
            Assert.Equal("2x1", A.ComboText(Cells((0, 0), (200, 0)), TOL));
        }

        [Fact]
        public void Arrangement_test_single_run()
        {
            Assert.Equal("1x1", A.ComboText(Cells((0, 0)), TOL));
        }

        [Fact]
        public void Arrangement_test_segments_of_one_run_count_once()
        {
            // three segments at the SAME position in the bank
            Assert.Equal("1x1", A.ComboText(Cells((0, 0), (0, 0), (0, 10)), TOL));
        }

        [Fact]
        public void Arrangement_test_ragged_bank_is_counted_not_gridded()
        {
            // an L of three is NOT a 2x2
            Assert.Equal("3 no.", A.ComboText(Cells((0, 0), (200, 0), (0, 200)), TOL));
        }

        [Fact]
        public void Arrangement_test_empty()
        {
            Assert.Equal("", A.ComboText(Cells(), TOL));
        }

        [Fact]
        public void Arrangement_test_swap_writes_up_by_across()
        {
            // the option: a row of 4 side by side reads 1x4 instead of 4x1
            var row4 = Cells((0, 0), (200, 0), (400, 0), (600, 0));
            Assert.Equal("4x1", A.ComboText(row4, TOL));
            Assert.Equal("1x4", A.ComboText(row4, TOL, swap: true));
            Assert.Equal("2x1", A.ComboText(Cells((0, 0), (0, 200)), TOL, swap: true));
        }

        [Fact]
        public void Arrangement_test_swap_leaves_squares_and_counts_alone()
        {
            Assert.Equal("2x2", A.ComboText(Cells((0, 0), (200, 0), (0, 200), (200, 200)), TOL, swap: true));
            Assert.Equal("3 no.", A.ComboText(Cells((0, 0), (200, 0), (0, 200)), TOL, swap: true));
        }

        // ---------------------------------------------------------------- Parts

        [Fact]
        public void Parts_test_dia_text_single_and_mixed()
        {
            Assert.Equal("150", A.DiaText(new[] { 150.0, 150.0 }));
            Assert.Equal("100/150", A.DiaText(new[] { 150.0, 100.0 }));
            Assert.Equal("", A.DiaText(new double[0]));
        }

        [Fact]
        public void Parts_test_sizes_text_from_run_texts()
        {
            // pipes/conduits give plain numbers, rectangular ducts WxH
            Assert.Equal("150", A.SizesText(new[] { "150", "150" }));
            Assert.Equal("250/300", A.SizesText(new[] { "300", "250" }));
            Assert.Equal("400x250", A.SizesText(new[] { "400x250", "400x250" }));
            // a mixed duct bank sorts by the leading number
            Assert.Equal("300/400x250", A.SizesText(new[] { "400x250", "300" }));
            Assert.Equal("", A.SizesText(new[] { "", "" }));
        }

        [Fact]
        public void Parts_test_slope_text()
        {
            Assert.Equal("1:150", A.SlopeText(1.0 / 150.0));
            Assert.Equal("1:0", A.SlopeText(0.0));
            Assert.Equal("1:80", A.SlopeText(-1.0 / 80.0));
        }

        // -------------------------------------------------------------- Compose

        private static Dictionary<string, string> Values()
        {
            return new Dictionary<string, string>
            {
                { A.ITEM_PREFIX, "HV" }, { A.ITEM_COMBO, "2x2" }, { A.ITEM_DIA, "150" }, { A.ITEM_SLOPE, "1:150" },
            };
        }

        [Fact]
        public void Compose_test_default_order_one_line()
        {
            Assert.Equal("HV 2x2 150", A.Compose(Values(), A.DEFAULT_ORDER, A.DEFAULT_BREAKS));
        }

        [Fact]
        public void Compose_test_reordered()
        {
            var order = new[] { A.ITEM_DIA, A.ITEM_COMBO, A.ITEM_PREFIX, A.ITEM_NONE };
            Assert.Equal("150 2x2 HV", A.Compose(Values(), order, new bool[3]));
        }

        [Fact]
        public void Compose_test_line_breaks()
        {
            Assert.Equal("HV\n2x2 150", A.Compose(Values(), A.DEFAULT_ORDER, new[] { true, false, false }));
            Assert.Equal("HV\n2x2\n150", A.Compose(Values(), A.DEFAULT_ORDER, new[] { true, true, false }));
        }

        [Fact]
        public void Compose_test_empty_part_takes_its_separator_with_it()
        {
            // an empty prefix must not leave a leading space or blank line
            var vals = Values();
            vals[A.ITEM_PREFIX] = "";
            Assert.Equal("2x2 150", A.Compose(vals, A.DEFAULT_ORDER, new[] { true, false, false }));
        }

        [Fact]
        public void Compose_test_break_survives_a_skipped_neighbour()
        {
            // prefix breaks, combination is missing -> the break still
            // separates the prefix from the diameter
            var vals = new Dictionary<string, string>
            {
                { A.ITEM_PREFIX, "HV" }, { A.ITEM_COMBO, "" }, { A.ITEM_DIA, "150" },
            };
            Assert.Equal("HV\n150", A.Compose(vals, A.DEFAULT_ORDER, new[] { true, false, false }));
        }

        [Fact]
        public void Compose_test_slope_omitted_for_conduits()
        {
            var vals = Values();
            vals[A.ITEM_SLOPE] = "";            // conduits never set it
            var order = new[] { A.ITEM_COMBO, A.ITEM_DIA, A.ITEM_SLOPE, A.ITEM_NONE };
            Assert.Equal("2x2 150", A.Compose(vals, order, new bool[3]));
        }

        // ------------------------------------------------------------- Suffixes

        private static Dictionary<string, string> SufValues()
        {
            return new Dictionary<string, string>
            {
                { A.ITEM_PREFIX, "ELV" }, { A.ITEM_COMBO, "2x2" }, { A.ITEM_DIA, "150" }, { A.ITEM_SLOPE, "1:150" },
            };
        }

        [Fact]
        public void Suffixes_test_default_diameter_suffix_is_the_symbol()
        {
            Assert.Equal(DIA_SYMBOL, A.DEFAULT_SUFFIXES[A.ITEM_DIA]);
            Assert.Equal("ELV 2x2 150" + DIA_SYMBOL,
                         A.Compose(SufValues(), A.DEFAULT_ORDER, A.DEFAULT_BREAKS, A.DEFAULT_SUFFIXES));
        }

        [Fact]
        public void Suffixes_test_suffix_joins_with_no_space()
        {
            var sufs = new Dictionary<string, string> { { A.ITEM_DIA, "dia" }, { A.ITEM_COMBO, "no." } };
            Assert.Equal("ELV 2x2no. 150dia", A.Compose(SufValues(), A.DEFAULT_ORDER, A.DEFAULT_BREAKS, sufs));
        }

        [Fact]
        public void Suffixes_test_a_spaced_suffix_is_kept_verbatim()
        {
            // typing ' mm' (with the space) must survive
            Assert.Equal("ELV 2x2 150 mm",
                         A.Compose(SufValues(), A.DEFAULT_ORDER, A.DEFAULT_BREAKS,
                                   new Dictionary<string, string> { { A.ITEM_DIA, " mm" } }));
        }

        [Fact]
        public void Suffixes_test_a_skipped_part_takes_its_suffix_with_it()
        {
            var vals = SufValues();
            vals[A.ITEM_COMBO] = "";
            Assert.Equal("ELV 150" + DIA_SYMBOL,
                         A.Compose(vals, A.DEFAULT_ORDER, A.DEFAULT_BREAKS, A.DEFAULT_SUFFIXES));
        }

        [Fact]
        public void Suffixes_test_no_suffixes_at_all_is_bare()
        {
            Assert.Equal("ELV 2x2 150", A.Compose(SufValues(), A.DEFAULT_ORDER, A.DEFAULT_BREAKS));
        }

        [Fact]
        public void Suffixes_test_remembered_and_defaulted()
        {
            var saved = A.AnnotateSettings(S((A.SETTINGS_SUFFIXES,
                new Dictionary<string, object> { { A.ITEM_DIA, " mm" } })));
            Assert.Equal(" mm", saved.Suffixes[A.ITEM_DIA]);
            // the parts that were not stored keep their defaults
            Assert.Equal(A.DEFAULT_SUFFIXES[A.ITEM_COMBO], saved.Suffixes[A.ITEM_COMBO]);
            Assert.Equal(A.DEFAULT_SUFFIXES, A.AnnotateSettings(S()).Suffixes);
        }

        // ------------------------------------------------------------- Settings

        [Fact]
        public void Settings_test_defaults()
        {
            var s = A.AnnotateSettings(S());
            Assert.Equal(("", ""), (s.Prefix, s.TextType));
            Assert.Equal(A.DEFAULT_ORDER, s.Order);
            Assert.Equal(A.DEFAULT_BREAKS, s.Breaks);
            Assert.Equal(A.DEFAULT_BANK_GAP_MM, s.Gap);
            Assert.False(s.Swap);          // across x up by default
        }

        [Fact]
        public void Settings_test_remembered()
        {
            var s = S((A.SETTINGS_PREFIX, "COMMS"),
                      (A.SETTINGS_TEXT_TYPE, "2.5mm Arial"),
                      (A.SETTINGS_ORDER, new List<object> { A.ITEM_COMBO, A.ITEM_DIA, A.ITEM_PREFIX, A.ITEM_NONE }),
                      (A.SETTINGS_BREAKS, new List<object> { false, true, false }));
            var got = A.AnnotateSettings(s);
            Assert.Equal("COMMS", got.Prefix);
            Assert.Equal("2.5mm Arial", got.TextType);
            Assert.Equal(A.ITEM_COMBO, got.Order[0]);
            Assert.Equal(new[] { false, true, false }, got.Breaks);
        }

        [Fact]
        public void Settings_test_repeats_and_junk_are_repaired()
        {
            var got = A.AnnotateSettings(S((A.SETTINGS_ORDER, new List<object> { A.ITEM_DIA, A.ITEM_DIA, "nonsense" })));
            Assert.Equal(new[] { A.ITEM_DIA, A.ITEM_NONE, A.ITEM_NONE, A.ITEM_NONE }, got.Order);
            Assert.Equal(A.SLOTS - 1, got.Breaks.Count);
        }

        [Fact]
        public void Settings_test_bank_gap_remembered_and_repaired()
        {
            Assert.Equal(250.0, A.AnnotateSettings(S((A.SETTINGS_BANK_GAP, "250"))).Gap);
            foreach (object bad in new object[] { "abc", -5, null })
                Assert.Equal(A.DEFAULT_BANK_GAP_MM, A.AnnotateSettings(S((A.SETTINGS_BANK_GAP, bad))).Gap);
        }

        [Fact]
        public void Settings_test_swap_remembered()
        {
            Assert.True(A.AnnotateSettings(S((A.SETTINGS_COMBO_SWAP, true))).Swap);
        }

        [Fact]
        public void Settings_test_all_none_falls_back_to_default()
        {
            var s = S((A.SETTINGS_ORDER, new List<object> { "", "", "", "" }));
            Assert.Equal(A.DEFAULT_ORDER, A.AnnotateSettings(s).Order);
        }

        // ------------------------------------------- added: settings as saved

        [Fact]
        public void Settings_round_trip_through_the_settings_json()
        {
            // what the command writes back is read again the same way
            var settings = new JObj();
            settings[A.SETTINGS_PREFIX] = "HV";
            settings[A.SETTINGS_TEXT_TYPE] = "2.5mm";
            settings[A.SETTINGS_ORDER] = JArr.From(new[] { A.ITEM_DIA, A.ITEM_NONE, A.ITEM_PREFIX, A.ITEM_COMBO });
            settings[A.SETTINGS_BREAKS] = JArr.From(new[] { true, false, true });
            settings[A.SETTINGS_BANK_GAP] = 250.0;
            var sufs = new JObj();
            sufs[A.ITEM_DIA] = " mm";
            settings[A.SETTINGS_SUFFIXES] = sufs;
            settings[A.SETTINGS_COMBO_SWAP] = true;
            var parsed = (JObj)Json.Parse(Json.Dumps(settings));
            var got = A.AnnotateSettings(parsed);
            Assert.Equal("HV", got.Prefix);
            Assert.Equal("2.5mm", got.TextType);
            Assert.Equal(new[] { A.ITEM_DIA, A.ITEM_NONE, A.ITEM_PREFIX, A.ITEM_COMBO }, got.Order);
            Assert.Equal(new[] { true, false, true }, got.Breaks);
            Assert.Equal(250.0, got.Gap);
            Assert.Equal(" mm", got.Suffixes[A.ITEM_DIA]);
            Assert.Equal("", got.Suffixes[A.ITEM_PREFIX]);
            Assert.True(got.Swap);
        }

        [Fact]
        public void Settings_odd_stored_values_behave_as_in_python()
        {
            // a whole-number gap comes back from JSON as a long
            Assert.Equal(300.0, A.AnnotateSettings(S((A.SETTINGS_BANK_GAP, 300L))).Gap);
            // short order padded with (none); long order cut to four slots
            Assert.Equal(new[] { A.ITEM_SLOPE, A.ITEM_NONE, A.ITEM_NONE, A.ITEM_NONE },
                         A.AnnotateSettings(S((A.SETTINGS_ORDER, new List<object> { A.ITEM_SLOPE }))).Order);
            Assert.Equal(new[] { A.ITEM_PREFIX, A.ITEM_NONE, A.ITEM_COMBO, A.ITEM_DIA },
                         A.AnnotateSettings(S((A.SETTINGS_ORDER, new List<object>
                         { A.ITEM_PREFIX, null, A.ITEM_COMBO, A.ITEM_DIA, A.ITEM_SLOPE }))).Order);
            // breaks are truthiness, padded and cut to three
            Assert.Equal(new[] { true, false, false },
                         A.AnnotateSettings(S((A.SETTINGS_BREAKS, new List<object> { 1L }))).Breaks);
            Assert.Equal(new[] { false, true, true },
                         A.AnnotateSettings(S((A.SETTINGS_BREAKS, new List<object> { "", "x", 2.0, true }))).Breaks);
            // a None suffix is an empty one; a non-dict is ignored
            var sufs = A.AnnotateSettings(S((A.SETTINGS_SUFFIXES, new Dictionary<string, object> { { A.ITEM_DIA, null } }))).Suffixes;
            Assert.Equal("", sufs[A.ITEM_DIA]);
            Assert.Equal(A.DEFAULT_SUFFIXES, A.AnnotateSettings(S((A.SETTINGS_SUFFIXES, "nope"))).Suffixes);
            // an order stored as a non-sequence raises TypeError, as list(5) does
            Assert.Throws<TypeError>(() => A.AnnotateSettings(S((A.SETTINGS_ORDER, 5L))));
        }

        [Fact]
        public void Bank_gap_shown_as_ironpython_formats_it()
        {
            // the dialog fills its bank-gap box with "{:g}".format(gap); values from IronPython 2.7
            Assert.Equal("600", Py.Fmt("{:g}", 600.0));
            Assert.Equal("0.3", Py.Fmt("{:g}", 0.1 + 0.2));
            Assert.Equal("1.23457e+06", Py.Fmt("{:g}", 1234567.0));
        }

        // --------------------------------------------- added: AnnotateLogic

        [Fact]
        public void Logic_messages()
        {
            Assert.Equal("The selection mixes 2 pipe(s) and 3 duct(s) - annotate one kind at a " +
                         "time: a bank's arrangement and size only mean something within a single category.",
                         AnnotateLogic.MixedKindsMessage(new[] { ("pipe", 2), ("duct", 3) }));
            Assert.Equal("Select one or more PIPES, CONDUITS or DUCTS in the view first, then click the button.",
                         AnnotateLogic.NoRunsMessage(0, new string[0]));
            Assert.Equal("Select one or more PIPES, CONDUITS or DUCTS in the view first, then click the button." +
                         "\n\nThe 3 selected element(s) are neither: Conduit Fittings, Walls.",
                         AnnotateLogic.NoRunsMessage(3, new[] { "Walls", "Conduit Fittings" }));
            Assert.Equal("4 conduit(s) selected.", AnnotateLogic.InfoText(4, "conduit", 0));
            Assert.Equal("4 conduit(s) selected - 2 skipped (no size / vertical).",
                         AnnotateLogic.InfoText(4, "conduit", 2));
            Assert.Equal("Annotated 2 bank(s) of pipes from 5 run(s).",
                         AnnotateLogic.DoneMessage(2, "pipe", 5, 0, 0, 0));
            Assert.Equal("Annotated 2 bank(s) of ducts from 5 run(s), 1 skipped, 4 other element(s) ignored, " +
                         "3 label(s) NOT placed (see the output window).",
                         AnnotateLogic.DoneMessage(2, "duct", 5, 1, 4, 3));
        }

        [Fact]
        public void Logic_bank_of_four_conduits()
        {
            // a 2x2 bank of 50 mm conduits, the second column split into two
            // segments, running along +X
            var items = new List<A.RunItem>
            {
                Run(0, 0, 10000, 0, 0.0, 50.0),
                Run(0, 210, 10000, 210, 0.0, 50.0),
                Run(0, 0, 10000, 0, 200.0, 50.0),
                Run(0, 210, 4000, 210, 200.0, 50.0),
                Run(4000, 210, 12000, 210, 200.0, 50.0),
            };
            foreach (var it in items) it.Size = "50";
            var members = new List<int> { 0, 1, 2, 3, 4 };
            var rec = AnnotateLogic.Bank(items, members, false, false);
            Assert.Equal("2x2", rec.Values[A.ITEM_COMBO]);
            Assert.Equal("50", rec.Values[A.ITEM_DIA]);
            Assert.Equal("", rec.Values[A.ITEM_SLOPE]);
            Assert.Equal(5, rec.N);
            Assert.Equal((-0.0, 1.0), rec.Perp);
            // mid-run along (0 .. 12000), across mean of 0/210/0/210/210
            Assert.Equal(RevitUtil.Mm2Ft(6000.0), rec.Point.x, 9);
            Assert.Equal(RevitUtil.Mm2Ft((0 + 210 + 0 + 210 + 210) / 5.0), rec.Point.y, 9);
            Assert.Equal(RevitUtil.Mm2Ft((0 + 0 + 200 + 200 + 200) / 5.0), rec.Point.z, 9);

            var opt = A.AnnotateSettings(S((A.SETTINGS_PREFIX, "ELV")));
            var label = AnnotateLogic.MakeLabel(rec, opt, 2.0);
            Assert.Equal("ELV 2x2 50" + DIA_SYMBOL, label.Text);
            Assert.Equal(rec.Point, label.LeaderEnd);
            Assert.Equal((rec.Point.x, rec.Point.y + 2.0, rec.Point.z), label.Anchor);
            Assert.Equal(AnnotateLogic.LEADER_RIGHT, label.LeaderSide);   // px is not > 0
        }

        [Fact]
        public void Logic_pipe_bank_slope_and_empty_label()
        {
            var items = new List<A.RunItem>
            {
                Run(0, 0, 0, 10000, 0.0, 150.0, 1.0 / 150.0),
                Run(300, 0, 300, 10000, 0.0, 100.0, 1.0 / 80.0),
            };
            items[0].Size = "150";
            items[1].Size = "100";
            var rec = AnnotateLogic.Bank(items, new List<int> { 0, 1 }, false, true);
            // direction +Y: perpendicular (-1, 0), so the second pipe sits at -300 across
            Assert.Equal("2x1", rec.Values[A.ITEM_COMBO]);
            Assert.Equal("100/150", rec.Values[A.ITEM_DIA]);
            Assert.Equal("1:80", rec.Values[A.ITEM_SLOPE]);       // the steepest member
            var opt = A.AnnotateSettings(S());
            opt.Order = new List<string> { A.ITEM_SLOPE, A.ITEM_NONE, A.ITEM_NONE, A.ITEM_NONE };
            Assert.Equal("1:80", AnnotateLogic.MakeLabel(rec, opt, 1.0).Text);
            opt.Order = new List<string> { A.ITEM_PREFIX, A.ITEM_NONE, A.ITEM_NONE, A.ITEM_NONE };
            Assert.Null(AnnotateLogic.MakeLabel(rec, opt, 1.0));     // empty prefix -> no label
        }

        // ------------------------------------------- added: PipeEndElevLogic

        [Fact]
        public void PipeEndElev_number_text()
        {
            Assert.Equal("12.345", PipeEndElevLogic.NumberText("EL +12.345 m", '.'));
            Assert.Equal("-1234.5", PipeEndElevLogic.NumberText("-1 234,5 mm", ','));
            Assert.Equal("1234", PipeEndElevLogic.NumberText("1'234", '.'));
            Assert.Equal("12345.6", PipeEndElevLogic.NumberText("12.345,6", ','));   // '.' dropped, ',' becomes '.'
            Assert.Null(PipeEndElevLogic.NumberText("no digits", '.'));
        }

        /// <summary>A fake project formatted in millimetres with no decimals ("12345 mm").</summary>
        private static string FmtMm(double ft) { return Py.Fmt("{} mm", Py.RoundInt(ft * 304.8)); }

        private static double? ParseMm(string text)
        {
            string n = PipeEndElevLogic.NumberText(text, '.');
            double v;
            if (n == null || !Py.TryFloat(n, out v)) return null;
            return v / 304.8;
        }

        [Fact]
        public void PipeEndElev_invert_text()
        {
            double r = 75.0 / 304.8;
            var got = PipeEndElevLogic.InvertText("EL 12345 mm", r, ParseMm, t => null, FmtMm);
            Assert.Equal(("EL 12270 mm", ""), got);

            Assert.Equal(((string)null, "value text not understood"),
                         PipeEndElevLogic.InvertText("level", r, t => null, t => null, FmtMm));
            // the formatted value is not in the text (different format)
            Assert.Equal(((string)null, "formatted value not found in the text"),
                         PipeEndElevLogic.InvertText("12.345 m", r, t => 12345 / 304.8, t => null, FmtMm));
            // the new text does not parse back to the target
            Assert.Equal(((string)null, "formatted value not found in the text"),
                         PipeEndElevLogic.InvertText("12345 mm", r, t => t == "12345 mm" ? 12345 / 304.8 : (double?)99.0,
                                                     t => null, FmtMm));
            // the second candidate is used when the first cannot be found
            var two = PipeEndElevLogic.InvertText("12345 mm", r, t => t == "12345 mm" ? 1.0 : ParseMm(t),
                                                  t => 12345 / 304.8, FmtMm);
            Assert.Equal(("12270 mm", ""), two);
            // only the first occurrence is replaced
            Assert.Equal(("12270 mm / 12345 mm", ""),
                         PipeEndElevLogic.InvertText("12345 mm / 12345 mm", r, ParseMm, t => null, FmtMm));
        }

        [Fact]
        public void PipeEndElev_report()
        {
            Assert.Null(PipeEndElevLogic.Report(4, 2, 0, new Dictionary<string, int>(), 1, 0, 0, 0, 0, ""));
            Assert.Equal("Placed: 0    Pipes selected: 1",
                         PipeEndElevLogic.Report(0, 1, 0, new Dictionary<string, int>(), 0, 0, 0, 0, 0, ""));
            var reasons = new Dictionary<string, int> { { "no value text", 1 }, { "formatted value not found in the text", 2 } };
            Assert.Equal("Placed: 3    Pipes selected: 3\n\n" +
                         "Invert value NOT written on 3 spot(s) - they show the CENTRELINE level: " +
                         "2 x formatted value not found in the text; 1 x no value text\n\n" +
                         "Vertical pipes (placed with default +Y offset): 1\n\n" +
                         "Skipped (no usable centreline): 1\n\n" +
                         "Skipped (no Reference could be built for the pipe centreline - try a different view): 1\n\n" +
                         "NewSpotElevation returned null: 1  (often means the active SpotDimensionType isn't valid for pipes)\n\n" +
                         "NewSpotElevation threw an exception: 1  (last: X: y)",
                         PipeEndElevLogic.Report(3, 3, 3, reasons, 1, 1, 1, 1, 1, "X: y"));
        }

        // -------------------------------------- added: PipeDiaSlopeLabelLogic

        [Fact]
        public void PipeDiaSlope_label_text()
        {
            Assert.Equal("160mm @ 1:100", PipeDiaSlopeLabelLogic.LabelText(160.0 / 304.8, 0.01));
            Assert.Equal("160mm @ 1:100", PipeDiaSlopeLabelLogic.LabelText(160.0 / 304.8, -0.01));
            Assert.Equal("110mm @ level", PipeDiaSlopeLabelLogic.LabelText(110.0 / 304.8, 1e-10));
            Assert.Equal("0mm @ level", PipeDiaSlopeLabelLogic.LabelText(null, null));
            // half away from zero, as IronPython rounds
            Assert.Equal("3mm @ 1:3", PipeDiaSlopeLabelLogic.LabelText(2.5 / 304.8, 1.0 / 2.5));
        }

        [Fact]
        public void PipeDiaSlope_summary()
        {
            Assert.Equal("Pipes processed: 3\nLabels written:  3",
                         PipeDiaSlopeLabelLogic.Summary(3, 3, 0, 0, 0, ""));
            Assert.Equal("Pipes processed: 5\nLabels written:  1\n" +
                         "Skipped (no 'MEP_pipe_dia_slope_label' param): 2\n" +
                         "Skipped (param is read-only): 1\n" +
                         "Skipped (Set() threw): 1  (last: E: m)",
                         PipeDiaSlopeLabelLogic.Summary(5, 1, 2, 1, 1, "E: m"));
        }

        [Fact]
        public void Leader_side_follows_the_side_of_the_bank()
        {
            // the label sits on the +perp side of its bank; the leader leaves
            // the side of the text nearest the bank
            var opt = A.AnnotateSettings(S((A.SETTINGS_PREFIX, "ELV")));
            AnnotateLogic.Label Place(double px, double py)
            {
                var rec = new AnnotateLogic.BankRecord
                {
                    Values = new Dictionary<string, string>
                    {
                        { A.ITEM_COMBO, "1" }, { A.ITEM_DIA, "50" }, { A.ITEM_SLOPE, "" },
                    },
                    Point = (10.0, 20.0, 3.0),
                    Perp = (px, py),
                    N = 1,
                };
                return AnnotateLogic.MakeLabel(rec, opt, 2.0);
            }

            var right = Place(1.0, 0.0);              // run along -Y: label right of the bank
            Assert.Equal((12.0, 20.0, 3.0), right.Anchor);
            Assert.Equal((10.0, 20.0, 3.0), right.LeaderEnd);
            Assert.Equal(AnnotateLogic.LEADER_LEFT, right.LeaderSide);

            var left = Place(-1.0, 0.0);              // run along +Y: label left of the bank
            Assert.Equal((8.0, 20.0, 3.0), left.Anchor);
            Assert.Equal((10.0, 20.0, 3.0), left.LeaderEnd);
            Assert.Equal(AnnotateLogic.LEADER_RIGHT, left.LeaderSide);
        }
    }
}
