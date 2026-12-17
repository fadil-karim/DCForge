using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Lib;
using Xunit;
using BC = DCAccelerate.Lib.BulkChange;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Bulk Change against the Python original: expected values produced by
    /// running pymep_bulk_change.py under IronPython 2.7 (sort keys, filter
    /// labels, filter matches, schedule fields that are skipped).
    /// IronPython prints u"{0:032.9f}".format(n + 1e15) to 15 significant
    /// digits, so 0.5 and 0 give the same key - kept.
    /// </summary>
    public class BulkChangeDifferentialTests
    {
        public static TheoryData<string, string> SortKeys = new TheoryData<string, string>
        {
            { "0", "10000001000000000000000.000000000" },
            { "-1", "10000000999999999999999.000000000" },
            { "1e14", "10000001100000000000000.000000000" },
            { "-9.99e14", "10000000001000000000000.000000000" },
            { "1,250.00 kN", "10000001000000000001250.000000000" },
            { "P10", "2p000000000000010" },
            { "p2a3", "2p000000000000002a000000000000003" },
            { "Level 01", "2level 000000000000001" },
            { "  x  ", "2x" },
            { "1e15", "2000000000000001e000000000000015" },
            { "abc123def4567890123456789", "2abc000000000000123def4567890123456789" },
            { "", "3" },
            { "   ", "3" },
            { "-5", "10000000999999999999995.000000000" },
            { "20 kN", "10000001000000000000020.000000000" },
            { "100 kN", "10000001000000000000100.000000000" },
            { "2000", "10000001000000000002000.000000000" },
            { "-250.5", "10000000999999999999750.000000000" },
            { "0.5", "10000001000000000000000.000000000" },
            { "12.345", "10000001000000000000010.000000000" },
            { "3.25", "10000001000000000000000.000000000" },
            { "-0.5", "10000001000000000000000.000000000" },
            { "999999999999999.9", "10000002000000000000000.000000000" },
            { "1.25e3", "10000001000000000001250.000000000" },
            { "0.125", "10000001000000000000000.000000000" },
            { "1e-3", "10000001000000000000000.000000000" },
            { "2.5 kN", "10000001000000000000000.000000000" },
            { "-1.5", "10000000999999999999998.000000000" },
        };

        [Theory]
        [MemberData(nameof(SortKeys))]
        public void sort_key_as_ironpython(string text, string expected)
        {
            Assert.Equal(expected, BC.SortKey(text));
        }

        public static TheoryData<string, string, string> Labels = new TheoryData<string, string, string>
        {
            { "contains", "16;17", "Col contains '16' or '17'" },
            { "contains", "a; b ;c;d;e", "Col contains 'a' or 'b' or 'c' (+2 more)" },
            { "contains", "x", "Col contains 'x'" },
            { "notcontains", "16;17", "Col does not contain '16' nor '17'" },
            { "notcontains", "a; b ;c;d;e", "Col does not contain 'a' nor 'b' nor 'c' (+2 more)" },
            { "notcontains", "x", "Col does not contain 'x'" },
            { "equals", "16;17", "Col equals '16' or '17'" },
            { "equals", "a; b ;c;d;e", "Col equals 'a' or 'b' or 'c' (+2 more)" },
            { "equals", "x", "Col equals 'x'" },
            { "notequals", "16;17", "Col does not equal '16' nor '17'" },
            { "notequals", "a; b ;c;d;e", "Col does not equal 'a' nor 'b' nor 'c' (+2 more)" },
            { "notequals", "x", "Col does not equal 'x'" },
            { "starts", "16;17", "Col starts with '16' or '17'" },
            { "starts", "a; b ;c;d;e", "Col starts with 'a' or 'b' or 'c' (+2 more)" },
            { "starts", "x", "Col starts with 'x'" },
            { "gt", " 500 ", "Col > 500" },
            { "gt", "1,250 kN", "Col > 1,250 kN" },
            { "gt", "-3", "Col > -3" },
            { "lt", " 500 ", "Col < 500" },
            { "lt", "1,250 kN", "Col < 1,250 kN" },
            { "lt", "-3", "Col < -3" },
            { "ge", " 500 ", "Col >= 500" },
            { "ge", "1,250 kN", "Col >= 1,250 kN" },
            { "ge", "-3", "Col >= -3" },
            { "le", " 500 ", "Col <= 500" },
            { "le", "1,250 kN", "Col <= 1,250 kN" },
            { "le", "-3", "Col <= -3" },
        };

        [Theory]
        [MemberData(nameof(Labels))]
        public void filter_label_as_ironpython(string op, string text, string expected)
        {
            Assert.Equal(expected, BC.FilterLabel(BC.MakeFilter("k", op, text), "Col"));
        }

        private static readonly string[] CELLS =
        {
            "P1605", "1,250.00 kN", "1250", "", "  ", "500", "-1", "abc", "ABC def", "1.25e3", "12,5", null,
        };

        public static TheoryData<string, string, string> Matching = new TheoryData<string, string, string>
        {
            { "contains", "16", "100000000000" },
            { "contains", "1250", "001000000000" },
            { "contains", "abc", "000000011000" },
            { "contains", "1.25e3;x", "000000000100" },
            { "contains", "12.5", "000000000000" },
            { "notcontains", "16", "011111111111" },
            { "notcontains", "1250", "110111111111" },
            { "notcontains", "abc", "111111100111" },
            { "notcontains", "1.25e3;x", "111111111011" },
            { "notcontains", "12.5", "111111111111" },
            { "equals", "16", "000000000000" },
            { "equals", "1250", "011000000100" },
            { "equals", "abc", "000000010000" },
            { "equals", "1.25e3;x", "011000000100" },
            { "equals", "12.5", "000000000010" },
            { "notequals", "16", "111111111111" },
            { "notequals", "1250", "100111111011" },
            { "notequals", "abc", "111111101111" },
            { "notequals", "1.25e3;x", "100111111011" },
            { "notequals", "12.5", "111111111101" },
            { "starts", "16", "000000000000" },
            { "starts", "1250", "001000000000" },
            { "starts", "abc", "000000011000" },
            { "starts", "1.25e3;x", "000000000100" },
            { "starts", "12.5", "000000000000" },
            { "gt", "500", "011000000100" },
            { "gt", "1250", "000000000000" },
            { "gt", "-1", "011001000110" },
            { "lt", "500", "000000100010" },
            { "lt", "1250", "000001100010" },
            { "lt", "-1", "000000000000" },
            { "ge", "500", "011001000100" },
            { "ge", "1250", "011000000100" },
            { "ge", "-1", "011001100110" },
            { "le", "500", "000001100010" },
            { "le", "1250", "011001100110" },
            { "le", "-1", "000000100000" },
            { "blank", "", "000110000001" },
            { "notblank", "", "111001111110" },
        };

        [Theory]
        [MemberData(nameof(Matching))]
        public void matches_as_ironpython(string op, string text, string expected)
        {
            BC.Filter f = BC.MakeFilter("k", op, text);
            Assert.Equal(expected, string.Concat(CELLS.Select(c => BC.Matches(c, f) ? "1" : "0")));
        }

        [Fact]
        public void skipped_schedule_fields_as_ironpython()
        {
            var fields = new List<BC.ScheduleField>
            {
                new BC.ScheduleField(null, null, null, false, null),
                new BC.ScheduleField("", " H ", "Instance", false, null),
                new BC.ScheduleField("A", "  ", "Room", false, null),
            };
            var expected = new List<(string, string)>
            {
            ("", "None field - not an element parameter"),
            ("H", "no parameter name"),
            ("", "Room field - not an element parameter"),
            };
            var (usable, skipped) = BC.ScheduleFields(fields);
            Assert.Empty(usable);
            Assert.Equal(expected, skipped);
        }
    }
}
