using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Port of tests/test_view_templates.py: the view-template transfer schema
    /// layer. VtSchema is pure; the serialize / deserialize halves share its
    /// vocabulary, so nailing the vocabulary here nails both.
    /// </summary>
    public class ViewTemplatesTests
    {
        // ---- EvaluatorVocabulary: the maps are bijective -------------------

        [Fact]
        public void test_string_round_trip()
        {
            foreach (var kv in VtSchema.STRING_EVALUATORS)
                Assert.Equal(kv.Key, VtSchema.STRING_EVALUATOR_NAMES[kv.Value]);
            Assert.Equal(VtSchema.STRING_EVALUATORS.Count, VtSchema.STRING_EVALUATOR_NAMES.Count);
        }

        [Fact]
        public void test_numeric_round_trip()
        {
            foreach (var kv in VtSchema.NUMERIC_EVALUATORS)
                Assert.Equal(kv.Key, VtSchema.NUMERIC_EVALUATOR_NAMES[kv.Value]);
            Assert.Equal(VtSchema.NUMERIC_EVALUATORS.Count, VtSchema.NUMERIC_EVALUATOR_NAMES.Count);
        }

        [Fact]
        public void test_all_documented_evaluators_present()
        {
            foreach (var word in new[] { "equals", "contains", "begins", "ends", "greater",
                                         "greater_or_equal", "less", "less_or_equal" })
                Assert.True(VtSchema.STRING_EVALUATOR_NAMES.ContainsKey(word), word);
            foreach (var word in new[] { "equals", "greater", "greater_or_equal", "less", "less_or_equal" })
                Assert.True(VtSchema.NUMERIC_EVALUATOR_NAMES.ContainsKey(word), word);
        }

        // ---- CanonicalJson ------------------------------------------------

        internal static JObj NestedFilter()
        {
            return new JObj
            {
                { "name", "EL - Conduit LV" },
                { "categories", new JArr { "OST_Conduit", "OST_ConduitFitting" } },
                { "element_filter", new JObj
                    {
                        { "logic", "and" },
                        { "children", new JArr
                            {
                                new JObj
                                {
                                    { "logic", "rules" },
                                    { "rules", new JArr
                                        {
                                            new JObj
                                            {
                                                { "parameter", new JObj { { "kind", "builtin" }, { "id", "ALL_MODEL_INSTANCE_COMMENTS" } } },
                                                { "rule", "string" }, { "evaluator", "contains" },
                                                { "value", "LV" }, { "inverted", true },
                                            },
                                            new JObj
                                            {
                                                { "parameter", new JObj
                                                    {
                                                        { "kind", "shared" },
                                                        { "guid", "f9c8b7a6-0000-1111-2222-333344445555" },
                                                        { "name", "Zone" },
                                                    } },
                                                { "rule", "double" }, { "evaluator", "greater" },
                                                { "value", 3.2808 }, { "epsilon", 1e-6 },
                                                { "inverted", false },
                                            },
                                        } },
                                },
                                new JObj
                                {
                                    { "logic", "or" },
                                    { "children", new JArr
                                        {
                                            new JObj
                                            {
                                                { "logic", "rules" },
                                                { "rules", new JArr
                                                    {
                                                        new JObj
                                                        {
                                                            { "parameter", new JObj { { "kind", "project" }, { "name", "Loop" } } },
                                                            { "rule", "has_value" }, { "inverted", false },
                                                        },
                                                    } },
                                            },
                                        } },
                                },
                            } },
                    } },
            };
        }

        /// <summary>Python == on parsed JSON values (1 == 1.0).</summary>
        internal static bool DeepEq(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (a is bool || b is bool) return Equals(a, b);
            if ((a is long || a is int || a is double) && (b is long || b is int || b is double))
                return Convert.ToDouble(a) == Convert.ToDouble(b);
            if (a is string || b is string) return Equals(a, b);
            var da = a as IDictionary<string, object>;
            var db = b as IDictionary<string, object>;
            if (da != null || db != null)
            {
                if (da == null || db == null || da.Count != db.Count) return false;
                return da.All(kv => db.ContainsKey(kv.Key) && DeepEq(kv.Value, db[kv.Key]));
            }
            var la = a as IList;
            var lb = b as IList;
            if (la != null || lb != null)
            {
                if (la == null || lb == null || la.Count != lb.Count) return false;
                for (int i = 0; i < la.Count; i++) if (!DeepEq(la[i], lb[i])) return false;
                return true;
            }
            return Equals(a, b);
        }

        [Fact]
        public void test_dumps_is_deterministic_and_sorted()
        {
            JObj doc = VtSchema.MakeDocument("2025", "20250401");
            ((JArr)doc["filters"]).Add(new JObj(NestedFilter()));
            string a = VtSchema.Dumps(doc);
            string b = VtSchema.Dumps(VtSchema.Loads(a));
            Assert.Equal(a, b);                                                   // byte-identical
            Assert.True(a.IndexOf("\"filters\"", StringComparison.Ordinal)
                        < a.IndexOf("\"view_templates\"", StringComparison.Ordinal));   // sorted keys
        }

        [Fact]
        public void test_nested_filter_survives_the_text_round_trip()
        {
            string text = VtSchema.Dumps(new JObj
            {
                { "filters", new JArr { NestedFilter() } },
                { "view_templates", new JArr() },
                { "schema_version", VtSchema.SCHEMA_VERSION },
            });
            var back = (JObj)VtSchema.Loads(text);
            Assert.True(DeepEq(((JArr)back["filters"])[0], NestedFilter()));
        }

        [Fact]
        public void test_document_skeleton()
        {
            JObj doc = VtSchema.MakeDocument("2022", "b1");
            foreach (var key in new[] { "schema_version", "revit_version", "revit_build",
                                        "exported", "filters", "view_templates" })
                Assert.True(doc.ContainsKey(key), key);
            Assert.True(DeepEq(doc["schema_version"], VtSchema.SCHEMA_VERSION));
        }

        /// <summary>Stands in for Python's _Byte (an int()-able stranger json does not know).</summary>
        private sealed class FakeByte : IConvertible
        {
            private readonly int _v;
            public FakeByte(int v) { _v = v; }
            public TypeCode GetTypeCode() { return TypeCode.Object; }
            public long ToInt64(IFormatProvider p) { return _v; }
            public double ToDouble(IFormatProvider p) { return _v; }
            public bool ToBoolean(IFormatProvider p) { throw new InvalidCastException(); }
            public byte ToByte(IFormatProvider p) { throw new InvalidCastException(); }
            public char ToChar(IFormatProvider p) { throw new InvalidCastException(); }
            public DateTime ToDateTime(IFormatProvider p) { throw new InvalidCastException(); }
            public decimal ToDecimal(IFormatProvider p) { throw new InvalidCastException(); }
            public short ToInt16(IFormatProvider p) { throw new InvalidCastException(); }
            public int ToInt32(IFormatProvider p) { throw new InvalidCastException(); }
            public sbyte ToSByte(IFormatProvider p) { throw new InvalidCastException(); }
            public float ToSingle(IFormatProvider p) { throw new InvalidCastException(); }
            public string ToString(IFormatProvider p) { return "byte"; }
            public object ToType(Type t, IFormatProvider p) { throw new InvalidCastException(); }
            public ushort ToUInt16(IFormatProvider p) { throw new InvalidCastException(); }
            public uint ToUInt32(IFormatProvider p) { throw new InvalidCastException(); }
            public ulong ToUInt64(IFormatProvider p) { throw new InvalidCastException(); }
        }

        /// <summary>Stands in for Python's _Weird (only str() works).</summary>
        private sealed class Weird
        {
            public override string ToString() { return "weird"; }
        }

        [Fact]
        public void test_dotnet_numerics_are_coerced_not_fatal()
        {
            // values json does not know must be coerced (int, then float, then
            // text) instead of failing the dump
            string text = VtSchema.Dumps(new JObj
            {
                { "color", new JArr { new FakeByte(0), new FakeByte(128), new FakeByte(255) } },
                { "odd", new Weird() },
            });
            var back = (JObj)VtSchema.Loads(text);
            Assert.True(DeepEq(back["color"], new JArr { 0L, 128L, 255L }));
            Assert.Equal("weird", back["odd"]);
        }

        // ---- Validation ---------------------------------------------------

        private static JObj Doc()
        {
            JObj d = VtSchema.MakeDocument("2025", "x");
            ((JArr)d["filters"]).Add(new JObj(NestedFilter()));
            ((JArr)d["view_templates"]).Add(new JObj { { "name", "T" }, { "filters", new JArr() } });
            return d;
        }

        [Fact]
        public void test_good_document_passes()
        {
            Assert.Empty(VtSchema.ValidateDocument(Doc()));
        }

        [Fact]
        public void test_wrong_schema_version_flagged()
        {
            JObj d = Doc();
            d["schema_version"] = 999L;
            Assert.Contains(VtSchema.ValidateDocument(d), n => n.Contains("schema_version"));
        }

        [Fact]
        public void test_unknown_rule_kind_flagged()
        {
            JObj d = Doc();
            ((JArr)d["filters"])[0] = new JObj
            {
                { "name", "Bad" }, { "categories", new JArr() },
                { "element_filter", new JObj
                    {
                        { "logic", "rules" },
                        { "rules", new JArr
                            {
                                new JObj { { "parameter", new JObj { { "kind", "builtin" }, { "id", "X" } } }, { "rule", "regex" } },
                            } },
                    } },
            };
            List<string> notes = VtSchema.ValidateDocument(d);
            Assert.Contains(notes, n => n.Contains("unknown rule kind 'regex'"));
        }

        [Fact]
        public void test_unknown_logic_flagged()
        {
            JObj d = Doc();
            ((JArr)d["filters"])[0] = new JObj
            {
                { "name", "Bad" }, { "categories", new JArr() },
                { "element_filter", new JObj { { "logic", "xor" }, { "children", new JArr() } } },
            };
            List<string> notes = VtSchema.ValidateDocument(d);
            Assert.Contains(notes, n => n.Contains("unknown logic 'xor'"));
        }

        [Fact]
        public void test_filters_used_by()
        {
            var t = new JObj
            {
                { "name", "T" },
                { "filters", new JArr { new JObj { { "name", "A" } }, new JObj { { "name", "B" } }, new JObj { { "name", null } } } },
            };
            Assert.Equal(new object[] { "A", "B" }, VtSchema.FiltersUsedBy(t).ToArray());
        }

        // ---- FamilyLabels: people see '3D' and 'Floor Plan' ---------------

        [Fact]
        public void test_threed_reads_3d()
        {
            Assert.Equal("3D", VtSchema.FamilyLabel("ThreeD"));
        }

        [Fact]
        public void test_camel_case_splits()
        {
            Assert.Equal("Floor Plan", VtSchema.FamilyLabel("FloorPlan"));
            Assert.Equal("Ceiling Plan", VtSchema.FamilyLabel("CeilingPlan"));
            Assert.Equal("Section", VtSchema.FamilyLabel("Section"));
        }

        [Fact]
        public void test_specials()
        {
            Assert.Equal("Drafting", VtSchema.FamilyLabel("DraftingView"));
            Assert.Equal("Structural Plan", VtSchema.FamilyLabel("EngineeringPlan"));
            Assert.Equal("Other", VtSchema.FamilyLabel(null));
        }
    }
}
