using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Lib;
using Xunit;
using SymbolRow = DCAccelerate.Lib.PipeToFamily.SymbolRow;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Port of tests/test_pipe_to_family.py - the Family at Pipe Top
    /// decisions: which end of a line element is the top, where the top of a
    /// placed family's box is, how the category &gt; family &gt; type picker
    /// lists are shaped, how the search matches, and how the result sentence
    /// reads.
    /// </summary>
    public class PipeToFamilyTests
    {
        private static SymbolRow Row(string cat, string fam, string typ)
        {
            return new SymbolRow(cat, fam, typ, 1);
        }

        private static readonly List<SymbolRow> ROWS = new List<SymbolRow>
        {
            Row("Pipe Fittings", "Bend", "45 deg"),
            Row("Generic Models", "Chamber", "1200 dia"),
            Row("Generic Models", "Chamber", "900 dia"),
            Row("Generic Models", "Cover", "D400"),
        };

        // ---- TopPoint ------------------------------------------------------

        [Fact]
        public void TopPoint_test_riser_takes_its_head()
        {
            var bas = (10.0, 4.0, 2.5);
            var head = (10.0, 4.0, 18.75);
            Assert.Equal(head, PipeToFamily.TopPoint(bas, head));
            Assert.Equal(head, PipeToFamily.TopPoint(head, bas));
        }

        [Fact]
        public void TopPoint_test_graded_run_takes_the_upstream_end()
        {
            var upper = (0.0, 0.0, 3.2);
            var lower = (100.0, 0.0, 2.2);
            Assert.Equal(upper, PipeToFamily.TopPoint(lower, upper));
        }

        [Fact]
        public void TopPoint_test_flat_pipe_keeps_its_start()
        {
            var a = (1.0, 2.0, 5.0);
            var b = (9.0, 2.0, 5.0);
            Assert.Equal(a, PipeToFamily.TopPoint(a, b));
        }

        [Fact]
        public void TopPoint_test_coordinates_are_not_rounded()
        {
            var a = (123.456789, -987.654321, 0.1);
            var b = (0.0, 0.0, 0.2000000001);
            // assertIs(top_point(a, b), b): value tuples have no identity - the same values
            Assert.Equal(b, PipeToFamily.TopPoint(a, b));
            Assert.Equal(b, PipeToFamily.TopPoint(b, a));
        }

        // ---- BoxTop --------------------------------------------------------

        [Fact]
        public void BoxTop_test_family_gets_its_own_xy_at_the_box_top()
        {
            Assert.Equal((12.5, -3.0, 4.25), PipeToFamily.BoxTop(12.5, -3.0, 1.0, 4.25));
        }

        [Fact]
        public void BoxTop_test_a_flat_box_gives_the_point_itself()
        {
            Assert.Equal((0.0, 0.0, 2.0), PipeToFamily.BoxTop(0.0, 0.0, 2.0, 2.0));
        }

        [Fact]
        public void BoxTop_test_an_inverted_box_never_lands_below_the_element()
        {
            Assert.Equal((1.0, 1.0, 5.0), PipeToFamily.BoxTop(1.0, 1.0, 5.0, 3.0));
        }

        [Fact]
        public void BoxTop_test_coordinates_are_not_rounded()
        {
            Assert.Equal((123.456789, -987.654321, 0.30000001),
                         PipeToFamily.BoxTop(123.456789, -987.654321, 0.0, 0.30000001));
        }

        // ---- PickerLists ---------------------------------------------------

        [Fact]
        public void PickerLists_test_categories_are_unique_and_sorted()
        {
            Assert.Equal(new List<string> { "Generic Models", "Pipe Fittings" },
                         PipeToFamily.SymbolCategories(ROWS));
        }

        [Fact]
        public void PickerLists_test_families_are_scoped_to_the_category()
        {
            Assert.Equal(new List<string> { "Chamber", "Cover" },
                         PipeToFamily.SymbolFamilies(ROWS, "Generic Models"));
            Assert.Equal(new List<string> { "Bend" }, PipeToFamily.SymbolFamilies(ROWS, "Pipe Fittings"));
        }

        [Fact]
        public void PickerLists_test_unknown_category_gives_nothing()
        {
            Assert.Empty(PipeToFamily.SymbolFamilies(ROWS, "Ducts"));
        }

        [Fact]
        public void PickerLists_test_types_are_scoped_to_category_and_family()
        {
            List<SymbolRow> got = PipeToFamily.SymbolTypesIn(ROWS, "Generic Models", "Chamber");
            Assert.Equal(new List<string> { "1200 dia", "900 dia" }, got.Select(r => r.Type).ToList());
        }

        [Fact]
        public void PickerLists_test_types_of_a_foreign_pair_are_empty()
        {
            Assert.Empty(PipeToFamily.SymbolTypesIn(ROWS, "Pipe Fittings", "Chamber"));
        }

        // ---- Search --------------------------------------------------------

        [Fact]
        public void Search_test_every_word_must_match()
        {
            List<SymbolRow> got = PipeToFamily.SearchSymbolRows(ROWS, "chamber 900");
            Assert.Equal(new List<string> { "900 dia" }, got.Select(r => r.Type).ToList());
        }

        [Fact]
        public void Search_test_matching_is_case_insensitive()
        {
            Assert.Single(PipeToFamily.SearchSymbolRows(ROWS, "COVER"));
        }

        [Fact]
        public void Search_test_empty_query_falls_back_to_the_cascade()
        {
            Assert.Empty(PipeToFamily.SearchSymbolRows(ROWS, ""));
            Assert.Empty(PipeToFamily.SearchSymbolRows(ROWS, "   "));
            Assert.Empty(PipeToFamily.SearchSymbolRows(ROWS, null));
        }

        [Fact]
        public void Search_test_no_hit_is_empty_not_everything()
        {
            Assert.Empty(PipeToFamily.SearchSymbolRows(ROWS, "manhole"));
        }

        [Fact]
        public void Search_test_a_word_may_match_the_category()
        {
            Assert.Equal(2, PipeToFamily.SearchSymbolRows(ROWS, "generic dia").Count);
        }

        // ---- Summary -------------------------------------------------------

        [Fact]
        public void Summary_test_single_placement_reads_singular()
        {
            Assert.Equal("Placed 1 family on top.", PipeToFamily.PlacementSummary(1, 0, 0));
        }

        [Fact]
        public void Summary_test_deletions_are_reported()
        {
            Assert.Contains("4 original(s) deleted", PipeToFamily.PlacementSummary(4, 4, 0));
        }

        [Fact]
        public void Summary_test_failures_point_at_the_report()
        {
            string msg = PipeToFamily.PlacementSummary(3, 0, 2);
            Assert.Contains("Placed 3 families", msg);
            Assert.Contains("2 failed", msg);
        }

        [Fact]
        public void Summary_test_clean_run_mentions_neither()
        {
            string msg = PipeToFamily.PlacementSummary(6, 0, 0);
            Assert.DoesNotContain("deleted", msg);
            Assert.DoesNotContain("failed", msg);
        }

        // ---- extra checks (not in the Python file) -------------------------

        [Fact]
        public void Row_label_is_category_family_type()
        {
            Assert.Equal("Generic Models : Chamber : 900 dia", ROWS[2].Label);
        }

        [Fact]
        public void Summary_full_sentence()
        {
            Assert.Equal("Placed 0 families on top. 2 original(s) deleted. 1 failed - see the report.",
                         PipeToFamily.PlacementSummary(0, 2, 1));
        }

        [Fact]
        public void Categories_sort_case_insensitively_and_stably()
        {
            var rows = new List<SymbolRow>
            {
                Row("pipes", "a", "x"), Row("Ducts", "a", "x"), Row("Pipes", "a", "x"), Row("ducts", "b", "y"),
            };
            Assert.Equal(new List<string> { "Ducts", "ducts", "pipes", "Pipes" }, PipeToFamily.SymbolCategories(rows));
        }

        [Fact]
        public void Row_sort_key_lowers_every_part()
        {
            Assert.Equal(("generic models", "chamber", "900 dia"), PipeToFamily.RowSortKey(ROWS[2]));
        }
    }
}
