using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Port of tests/test_cobie.py - the pure half of the COBie / Uniclass
    /// parameter population (rules, tokens, parameter kinds, Uniclass tables,
    /// rule-set files, checks) - followed by the Gold_* differential checks,
    /// which replay a few hundred more cases and compare each with what the
    /// Python original answered (GOLD, in CobieTests.Gold.cs).
    /// </summary>
    public partial class CobieTests
    {
        internal static readonly string BOM = ((char)0xFEFF).ToString();

        private static readonly JObj PIPE = new JObj
        {
            { "category", "Pipes" }, { "family", "Pipe Types" }, { "type", "PE SDR11" },
            { "system", "Storm Drainage" }, { "mark", "P12" }, { "level", "LVL 0.00" }, { "id", 4711L },
        };

        private static readonly JObj CHAMBER = new JObj
        {
            { "category", "Plumbing Fixtures" }, { "family", "MH_1200" }, { "type", "1200x1200" },
            { "system", "" }, { "mark", "LV1/Z1" }, { "id", 99L },
        };

        /// <summary>dict(d, key=value).</summary>
        private static JObj With(JObj d, string key, object value)
        {
            var copy = new JObj(d);
            copy[key] = value;
            return copy;
        }

        /// <summary>assertEqual on dictionaries and lists: the same content, whatever the key order.</summary>
        private static void AssertSame(object expected, object actual)
        {
            Assert.Equal(Json.Dumps(expected, null, true), Json.Dumps(actual, null, true));
        }

        // =================================================================
        // class Rules
        // =================================================================

        [Fact]
        public void Rules_normalise()
        {
            JObj r = Cobie.NormaliseRule(new JObj
            {
                { "name", " Pipes " },
                { "categories", new JArr { "Pipes", "", "Pipes" } },
                { "family", "pe " },
                { "uniclass", new JObj { { "Pr", "Pr_65" }, { "Ss", new JObj { { "code", "Ss_50" }, { "title", "Drainage" } } } } },
                { "values", new JArr { ("COBie", "Yes"), ("", "x") } },
            });
            Assert.Equal("Pipes", (string)r["name"]);
            Assert.Equal(new[] { "Pipes" }, ((JArr)r["categories"]).Cast<string>());
            Assert.Equal("pe", (string)r["family"]);
            var uni = (JObj)r["uniclass"];
            AssertSame(new JObj { { "code", "Pr_65" }, { "title", "" } }, uni["Pr"]);
            Assert.Equal("Drainage", (string)((JObj)uni["Ss"])["title"]);
            AssertSame(new JObj { { "code", "" }, { "title", "" } }, uni["EF"]);
            AssertSame(new JObj { { "COBie", "Yes" } }, r["values"]);
            Assert.True((bool)r["enabled"]);
            Assert.Null(Cobie.NormaliseRule("nope"));
            // a broken regex is refused when regex mode is on, kept as text otherwise
            Assert.Null(Cobie.NormaliseRule(new JObj { { "family", "(" }, { "regex", true } }));
            Assert.Equal("(", (string)Cobie.NormaliseRule(new JObj { { "family", "(" } })["family"]);
            Assert.Equal("(all elements)", (string)Cobie.NormaliseRule(new JObj())["name"]);
        }

        [Fact]
        public void Rules_matching()
        {
            var r = new JObj { { "categories", new JArr { "Pipes" } }, { "family", "pipe" }, { "system", "storm" } };
            Assert.True(Cobie.RuleMatches(r, PIPE));
            Assert.False(Cobie.RuleMatches(r, CHAMBER));
            Assert.False(Cobie.RuleMatches(With(r, "system", "foul"), PIPE));
            Assert.True(Cobie.RuleMatches(new JObj { { "categories", new JArr { "pipes" } } }, PIPE));
            Assert.True(Cobie.RuleMatches(new JObj(), PIPE));
            Assert.False(Cobie.RuleMatches(new JObj { { "enabled", false } }, PIPE));
            var rx = new JObj { { "type", @"^PE\s+SDR\d+$" }, { "regex", true } };
            Assert.True(Cobie.RuleMatches(rx, PIPE));
            Assert.False(Cobie.RuleMatches(With(rx, "type", "^PVC"), PIPE));
        }

        [Fact]
        public void Rules_expand_tokens()
        {
            JObj r = Cobie.NormaliseRule(new JObj
            {
                { "uniclass", new JObj { { "Pr", new JObj { { "code", "Pr_65_52" }, { "title", "Pipes" } } } } },
            });
            Assert.Equal("Pipe Types : PE SDR11", Cobie.Expand("{family} : {type}", PIPE, r));
            Assert.Equal("Pr_65_52 : Pipes", Cobie.Expand("{uniclass}", PIPE, r));
            Assert.Equal("Pr_65_52//P12/4711", Cobie.Expand("{pr}/{ss}/{mark}/{id}", PIPE, r));
            Assert.Equal("{unknown}", Cobie.Expand("{unknown}", PIPE, r));
            Assert.Equal("Pr_1", Cobie.Expand("{uniclass}", PIPE, new JObj { { "uniclass", new JObj { { "Pr", "Pr_1" } } } }));
            Assert.Equal("Fixed", Cobie.Expand("  Fixed ", PIPE));
        }

        [Fact]
        public void Rules_plan_layers_rules_in_order()
        {
            var @base = new JObj
            {
                { "name", "all pipes" }, { "categories", new JArr { "Pipes" } },
                { "uniclass", new JObj { { "Ss", new JObj { { "code", "Ss_50" }, { "title", "Drain" } } } } },
                {
                    "values", new JObj
                    {
                        { "COBie", "Yes" },
                        { "Classification.Uniclass.Ss.Number", "{ss}" },
                        { "Classification.Uniclass.Pr.Number", "{pr}" },
                    }
                },
            };
            var pe = new JObj
            {
                { "name", "PE pipes" }, { "family", "Pipe" }, { "type", "PE" },
                { "uniclass", new JObj { { "Pr", "Pr_65_52_63" } } },
                {
                    "values", new JObj
                    {
                        { "Classification.Uniclass.Pr.Number", "{pr}" },
                        { "COBie.Type.Name", "{family} : {type}" },
                    }
                },
            };
            var plan = Cobie.PlanElement(PIPE, new[] { @base, pe });
            Assert.Equal(("Yes", "all pipes"), plan["COBie"]);
            Assert.Equal(("Ss_50", "all pipes"), plan["Classification.Uniclass.Ss.Number"]);
            // the later rule overrides the earlier blank Pr
            Assert.Equal(("Pr_65_52_63", "PE pipes"), plan["Classification.Uniclass.Pr.Number"]);
            Assert.Equal(("Pipe Types : PE SDR11", "PE pipes"), plan["COBie.Type.Name"]);
            // the chamber matches neither
            Assert.Empty(Cobie.PlanElement(CHAMBER, new[] { @base, pe }));
            // blanks are dropped unless asked for
            Assert.False(Cobie.PlanElement(PIPE, new[] { @base }).ContainsKey("Classification.Uniclass.Pr.Number"));
            Assert.Equal(("", "all pipes"),
                         Cobie.PlanElement(PIPE, new[] { @base }, writeBlanks: true)["Classification.Uniclass.Pr.Number"]);
        }

        [Fact]
        public void Rules_starter_and_label()
        {
            JObj r = Cobie.StarterRule("Chambers", new[] { "Plumbing Fixtures" });
            Assert.Equal(Cobie.DEFAULT_VALUES.Length, ((JObj)r["values"]).Count);
            Assert.Equal("Yes", (string)((JObj)r["values"])["COBie"]);
            string lab = Cobie.RuleLabel(r);
            Assert.Contains("Chambers", lab);
            Assert.Contains("Plumbing Fixtures", lab);
            Assert.Contains("12 value(s)", lab);
            Assert.Contains("(off)", Cobie.RuleLabel(With(r, "enabled", false)));
            Assert.Equal("(invalid rule)", Cobie.RuleLabel(null));
            Assert.Equal(new[] { "COBie", "COBie.Type.Category" }, Cobie.ParametersIn(new[] { r }).Take(2));
        }

        // =================================================================
        // class Parameters
        // =================================================================

        [Fact]
        public void Parameters_kind_and_type_conventions()
        {
            Assert.Equal("instance", Cobie.ParamKind("COBie"));
            Assert.Equal("yesno", Cobie.ParamType("COBie"));
            Assert.Equal("type", Cobie.ParamKind("COBie.Type.Category"));
            Assert.Equal("instance", Cobie.ParamKind("COBie.Component.Name"));
            Assert.Equal("type", Cobie.ParamKind("Classification.Uniclass.Pr.Number"));
            Assert.Equal("instance", Cobie.ParamKind("Classification.Uniclass.Ss.Number"));
            Assert.Equal("type", Cobie.ParamKind("Classification.Uniclass.EF.Number"));
            Assert.Equal("text", Cobie.ParamType("COBie.Type.Name"));
            Assert.Equal("instance", Cobie.ParamKind("Anything Else"));
        }

        [Fact]
        public void Parameters_overrides()
        {
            var ov = new JObj
            {
                { "COBie", new JObj { { "kind", "type" } } },
                { "Classification.Uniclass.Ss.Number", new JObj { { "kind", "type" }, { "type", "text" } } },
                { "junk", "no" },
            };
            Assert.Equal("type", Cobie.ParamKind("COBie", ov));
            Assert.Equal("yesno", Cobie.ParamType("COBie", ov));
            Assert.Equal("type", Cobie.ParamKind("Classification.Uniclass.Ss.Number", ov));
            AssertSame(new JObj
            {
                { "COBie", new JObj { { "kind", "type" } } },
                { "Classification.Uniclass.Ss.Number", new JObj { { "kind", "type" }, { "type", "text" } } },
            }, Cobie.NormaliseParams(ov));
            Assert.Empty(Cobie.NormaliseParams(new JObj { { "x", new JObj { { "kind", "odd" } } } }));
        }

        [Fact]
        public void Parameters_guid_is_stable()
        {
            string a = Cobie.ParamGuid("COBie.Type.Name");
            Assert.Equal(a, Cobie.ParamGuid(" cobie.type.name "));
            Assert.NotEqual(a, Cobie.ParamGuid("COBie.Type.Category"));
            Assert.Equal(36, a.Length);
        }

        [Fact]
        public void Parameters_yesno()
        {
            Assert.Equal(1, Cobie.ToYesno("Yes"));
            Assert.Equal(0, Cobie.ToYesno("no"));
            Assert.Equal(1, Cobie.ToYesno("1"));
            Assert.Equal(1, Cobie.ToYesno("TRUE"));
            Assert.Null(Cobie.ToYesno("maybe"));
            Assert.Null(Cobie.ToYesno(""));
        }

        // =================================================================
        // class RuleFiles
        // =================================================================

        [Fact]
        public void RuleFiles_round_trip()
        {
            var rules = new List<JObj> { Cobie.StarterRule("Pipes", new[] { "Pipes" }) };
            string text = Cobie.RulesToJson(rules, new JObj { { "COBie", new JObj { { "kind", "type" } } } });
            var back = Cobie.RulesFromJson(text);
            AssertSame(rules, back.Rules);
            AssertSame(new JObj { { "COBie", new JObj { { "kind", "type" } } } }, back.Params);
            Assert.Contains("\"kind\": \"pymep-cobie-rules\"", text);
        }

        [Fact]
        public void RuleFiles_rejects_other_files()
        {
            Assert.Throws<ValueError>(() => Cobie.RulesFromJson("{not json"));
            Assert.Throws<ValueError>(() => Cobie.RulesFromJson("{\"kind\": \"pymep-drainage-edits\"}"));
        }

        // =================================================================
        // class UniclassTables
        // =================================================================

        internal static readonly string CSV =
            BOM + "Code,Group,Sub group,Section,Object,Title,NBS Code\n"
            + "Pr,,,,,Products,\n"
            + "Pr_65,65,,,,\"Pipes, ducts and cables\",\n"
            + "Pr_65_52,65,52,,,Pipework,\n"
            + "Pr_65_52_63,65,52,63,,Polyethylene pipes,\n"
            + "junk,,,,,Not a code,\n";

        [Fact]
        public void UniclassTables_parse()
        {
            var got = Cobie.ParseTableCsv(CSV);
            Assert.Equal(new[]
            {
                ("Pr_65", "Pipes, ducts and cables"),
                ("Pr_65_52", "Pipework"),
                ("Pr_65_52_63", "Polyethylene pipes"),
            }, got);
            Assert.Equal(got, Cobie.ParseTableCsv(Encoding.UTF8.GetBytes(CSV)));
            Assert.Empty(Cobie.ParseTableCsv("a,b\n1,2\n"));
            // a header further down, lower-case, still found
            string late = "Uniclass 2015 - Pr\n\ncode,title\nSs_50,Drainage systems\n";
            Assert.Equal(new[] { ("Ss_50", "Drainage systems") }, Cobie.ParseTableCsv(late));
        }

        [Fact]
        public void UniclassTables_table_of_and_search()
        {
            Assert.Equal("Pr", Cobie.TableOf("Pr_65_52_63"));
            Assert.Equal("Ss", Cobie.TableOf("ss_50"));
            Assert.Equal("EF", Cobie.TableOf("EF_50_30"));
            Assert.Equal("", Cobie.TableOf("junk"));
            var table = Cobie.MergeTables(new IEnumerable<(string, string)>[]
            {
                Cobie.ParseTableCsv(CSV),
                new[] { ("Ss_50", "Drainage systems"), ("Pr_65", "older title") },
            });
            Assert.Equal("Pipes, ducts and cables", table["Pr_65"]);
            Assert.Equal(new[] { ("Ss_50", "Drainage systems") }, Cobie.CodesForAxis(table, "Ss"));
            var entries = Cobie.CodesForAxis(table, "Pr");
            Assert.Equal(new[] { "Pr_65_52", "Pr_65_52_63" }, Cobie.SearchCodes(entries, "pr_65_52").Select(e => e.Code));
            Assert.Equal(new[] { "Pr_65_52_63" }, Cobie.SearchCodes(entries, "polyethylene pipes").Select(e => e.Code));
            Assert.Equal(3, Cobie.SearchCodes(entries, "").Count);
            Assert.Equal(2, Cobie.SearchCodes(entries, "", limit: 2).Count);
            Assert.Equal("Pipework", Cobie.TitleFor(table, "Pr_65_52"));
            Assert.Equal("", Cobie.TitleFor(table, "nope"));
        }

        // =================================================================
        // class Checks
        // =================================================================

        [Fact]
        public void Checks_issues()
        {
            var rows = new List<JObj>
            {
                new JObj { { "id", 1L }, { "mark", "A" }, { "cobie", true }, { "pr", "Pr_1" }, { "ss", "Ss_1" } },
                new JObj { { "id", 2L }, { "mark", "A" }, { "cobie", true }, { "pr", "Pr_1" }, { "ss", "Ss_1" } },
                new JObj { { "id", 3L }, { "mark", "" }, { "cobie", true }, { "pr", "" }, { "ss", "Ss_1" } },
                new JObj { { "id", 4L }, { "mark", "B" }, { "cobie", false }, { "pr", "" }, { "ss", "" } },
                new JObj { { "id", 5L }, { "mark", "C" }, { "cobie", null }, { "pr", "" }, { "ss", "" } },
            };
            var res = Cobie.CheckRows(rows);
            List<string> texts = res.Issues.Select(i => i.Text).ToList();
            AssertSame(new JObj
            {
                { "elements", 5 }, { "cobie_yes", 3 }, { "cobie_no", 1 }, { "cobie_unset", 1 }, { "issues", 4 },
            }, res.Summary);
            Assert.Equal(2, texts.Count(t => t.Contains("shared by 2")));
            Assert.Contains(((object)3L, "COBie element without a Mark"), res.Issues);
            Assert.Contains(((object)3L, "COBie element without a Uniclass Pr code"), res.Issues);
            var none = Cobie.CheckRows(new List<JObj>());
            Assert.Empty(none.Issues);
            AssertSame(new JObj
            {
                { "elements", 0 }, { "cobie_yes", 0 }, { "cobie_no", 0 }, { "cobie_unset", 0 }, { "issues", 0 },
            }, none.Summary);
        }

        // =================================================================
        // differential checks against the Python original
        // =================================================================

        /// <summary>One replayed case: what to call, and what its golden line starts with.</summary>
        internal sealed class Step
        {
            public string Label;
            public Func<object> Fn;
            /// <summary>An error whose text is the runtime's own: compare its kind only.</summary>
            public bool Loose;
            /// <summary>A comparison other than "the same text" (golden outcome, outcome here).</summary>
            public Action<string, string> Check;
        }

        internal static Step S(string label, Func<object> fn, bool loose = false, Action<string, string> check = null)
        {
            return new Step { Label = label, Fn = fn, Loose = loose, Check = check };
        }

        private static string Esc(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char ch in s)
            {
                if (ch == '"') sb.Append("\\\"");
                else if (ch == '\\') sb.Append("\\\\");
                else if (ch == '\n') sb.Append("\\n");
                else if (ch == '\r') sb.Append("\\r");
                else if (ch == '\t') sb.Append("\\t");
                else if (ch < 0x20 || ch >= 0x7f) sb.Append('\\').Append('u').Append(((int)ch).ToString("x4", Py.Inv));
                else sb.Append(ch);
            }
            return sb.Append('"').ToString();
        }

        /// <summary>A value printed the way the golden file prints it (dictionaries with sorted keys, tuples as lists).</summary>
        internal static string Dump(object o)
        {
            if (o == null) return "null";
            if (o is bool) return (bool)o ? "true" : "false";
            var s = o as string;
            if (s != null) return Esc(s);
            if (o is int || o is long) return Convert.ToInt64(o, Py.Inv).ToString(Py.Inv);
            if (o is double) return Py.ReprFloat((double)o);
            var sd = o as IDictionary<string, object>;
            if (sd != null)
                return "{" + string.Join(", ", sd.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                                                 .Select(kv => Esc(kv.Key) + ": " + Dump(kv.Value))) + "}";
            var d = o as IDictionary;
            if (d != null)
            {
                var parts = new List<KeyValuePair<string, string>>();
                foreach (DictionaryEntry e in d) parts.Add(new KeyValuePair<string, string>(Py.Str(e.Key), Dump(e.Value)));
                return "{" + string.Join(", ", parts.OrderBy(p => p.Key, StringComparer.Ordinal)
                                                    .Select(p => Esc(p.Key) + ": " + p.Value)) + "}";
            }
            var tuple = o as ITuple;
            if (tuple != null)
            {
                var items = new List<string>();
                for (int i = 0; i < tuple.Length; i++) items.Add(Dump(tuple[i]));
                return "[" + string.Join(", ", items) + "]";
            }
            var en = o as IEnumerable;
            if (en != null) return "[" + string.Join(", ", en.Cast<object>().Select(Dump)) + "]";
            throw new InvalidOperationException("cannot print a " + o.GetType().Name);
        }

        /// <summary>"=> result" or "!! Error: message", as in the golden file.</summary>
        private static string Outcome(Func<object> fn)
        {
            try
            {
                return "=> " + Dump(fn());
            }
            catch (ValueError ex)
            {
                return "!! ValueError: " + Dump(ex.Message);
            }
            catch (InvalidCastException ex)        // what the port raises where Python raised TypeError / AttributeError
            {
                return "!! TypeError: " + Dump(ex.Message);
            }
        }

        private static string ErrorKind(string outcome)
        {
            int colon = outcome.IndexOf(':');
            return colon < 0 ? outcome : outcome.Substring(0, colon);
        }

        /// <summary>
        /// Run the steps against the golden lines of a section, from line
        /// <paramref name="first"/> on; every line of the section must be used.
        /// </summary>
        internal static void Replay(string section, IList<Step> steps, int first = 0)
        {
            string[] gold = GOLD[section];
            Assert.Equal(gold.Length - first, steps.Count);
            for (int i = 0; i < steps.Count; i++)
            {
                Step step = steps[i];
                string line = gold[first + i];
                int a = line.IndexOf(" => ", StringComparison.Ordinal), b = line.IndexOf(" !! ", StringComparison.Ordinal);
                int at = (a >= 0 && (b < 0 || a < b)) ? a : b;
                Assert.True(at >= 0, "golden line without an outcome: " + line);
                string label = line.Substring(0, at);
                // the case replayed here must be the case the golden line was made from
                if (step.Label != null)
                    Assert.True(step.Label == label, section + " #" + i + ": replaying [" + step.Label + "] against [" + label + "]");
                string want = line.Substring(at + 1)
                    .Replace("!! UnicodeEncodeError:", "!! ValueError:")       // a ValueError in Python too
                    .Replace("!! AttributeError:", "!! TypeError:");
                string got = Outcome(step.Fn);
                if (step.Check != null)
                {
                    step.Check(want, got);
                    continue;
                }
                if (step.Loose)
                {
                    Assert.StartsWith("!! ", want);
                    want = ErrorKind(want);
                    got = ErrorKind(got);
                }
                Assert.True(want == got, section + " #" + i + " [" + label + "]\n  Python: " + want + "\n  here:   " + got);
            }
        }

        private static JArr Pairs(IEnumerable<(string Code, string Title)> entries)
        {
            var a = new JArr();
            foreach (var e in entries) a.Add(new JArr { e.Code, e.Title });
            return a;
        }

        private static JObj Plan(Dictionary<string, (string Value, string Rule)> plan)
        {
            var o = new JObj();
            foreach (var kv in plan) o[kv.Key] = new JArr { kv.Value.Value, kv.Value.Rule };
            return o;
        }

        [Fact]
        public void Gold_to_yesno()
        {
            object[] cases =
            {
                "Yes", "no", "1", "TRUE", "maybe", "", " y ", "N", "0", "false", "OFF", "on", "x", "X", "  ",
                null, true, false, 1L, 0L, 1.0, "2", "yes please",
            };
            Replay("A", cases.Select(v => S(Dump(v), () => Cobie.ToYesno(v))).ToList());
        }

        [Fact]
        public void Gold_kinds_and_overrides()
        {
            object[] names =
            {
                "COBie", "cobie", "COBie.", "COBie.Type", "COBie.Type.", "cobie.type.x", "COBie.Component",
                "COBie.Component.Name", "COBieX", "Classification", "Classification.", "Classification.Uniclass",
                "Classification.Uniclass.", "Classification.Uniclass.Ss", "Classification.Uniclass.Ss.",
                "Classification.Uniclass.Ss.Number", "Classification.Uniclass.Pr.Number",
                "Classification.Uniclass.EF.Number", "Classification.Other.X", "Anything Else", "", " COBie ", null, 5L,
            };
            var steps = new List<Step>();
            foreach (object name in names)
            {
                object n = name;
                steps.Add(S(Dump(n), () => new JArr
                {
                    Cobie.LookupKind(n).Kind, Cobie.LookupKind(n).Type, Cobie.ParamKind(n), Cobie.ParamType(n),
                }));
            }
            var ov = new JObj
            {
                { "COBie", new JObj { { "kind", "type" }, { "type", "text" } } },
                { "A", new JObj { { "kind", "odd" }, { "type", "yesno" } } },
                { "B", new JObj() },
                { "C", null },
                { "D", new JObj { { "kind", "instance" } } },
            };
            foreach (string name in new[] { "COBie", " COBie ", "A", "B", "C", "D", "E" })
            {
                string n = name;
                steps.Add(S("ov " + Dump(n), () => new JArr { Cobie.ParamKind(n, ov), Cobie.ParamType(n, ov) }));
            }
            steps.Add(S("ov junk", () => Cobie.ParamKind("junk", new JObj { { "junk", "no" } })));
            // any .NET dictionary counts as a dict, whatever its key type
            steps.Add(S("normalise_params", () => Cobie.NormaliseParams(new Dictionary<object, object>
            {
                { " COBie ", new JObj { { "kind", "type" }, { "type", "odd" }, { "x", 1L } } },
                { "", new JObj { { "kind", "type" } } },
                { "A", "no" },
                { "B", new Dictionary<string, string> { { "type", "yesno" } } },
                { "C", new JObj() },
                { 5L, new JObj { { "kind", "instance" } } },
            })));
            steps.Add(S("normalise_params none", () => Cobie.NormaliseParams(null)));
            steps.Add(S("normalise_params list", () => Cobie.NormaliseParams(new JArr { 1L, 2L })));
            Replay("B", steps);
        }

        [Fact]
        public void Gold_param_guid()
        {
            var names = new List<object>();
            foreach (var pair in Cobie.DEFAULT_VALUES) names.Add(pair.Name);
            names.Add("");
            names.Add("x");
            names.Add(" COBie.Type.Name ");
            names.Add((char)0xC5 + "BC caf" + (char)0xE9);                                   // Latin-1 letters hash as one byte each
            string wide = new string(new[] { (char)0x17C, (char)0xF3, (char)0x142, 'w' });
            names.Add(wide);                                                                  // above U+00FF
            names.Add(null);
            names.Add(5L);
            // pyMEP refused a name above U+00FF (the golden line is its UnicodeEncodeError);
            // here it is hashed as UTF-8 in the second namespace
            Replay("C", names.Select(n => ReferenceEquals(n, wide)
                ? S(Dump(n), () => Cobie.ParamGuid(n), check: (want, got) =>
                    {
                        Assert.StartsWith("!! ", want);
                        Assert.Equal("=> \"71af72f4-9b39-50a3-bce1-d0905a12e59f\"", got);
                    })
                : S(Dump(n), () => Cobie.ParamGuid(n))).ToList());
        }

        [Fact]
        public void Param_guid_of_a_name_above_latin1_is_utf8_in_its_own_namespace()
        {
            // str(uuid.uuid5(uuid.uuid5(ns, "utf-8"), name)) in CPython 3, which hashes the name as UTF-8
            string zolw = new string(new[] { (char)0x17C, (char)0xF3, (char)0x142, 'w' });
            string water = new string(new[] { (char)0x6C34, (char)0x7BA1 });
            Assert.Equal("71af72f4-9b39-50a3-bce1-d0905a12e59f", Cobie.ParamGuid(zolw));
            Assert.Equal("1cee8d5b-d9f2-5a04-89fd-f16122425b2f", Cobie.ParamGuid(zolw + "2"));
            Assert.Equal("bf4090dd-af09-5fb9-8f53-4ab9bc2fae98", Cobie.ParamGuid(water));
            Assert.Equal("fb86675a-19e2-5e1c-a0ac-0dafdd9dd975", Cobie.ParamGuid((char)0x3B4 + "t"));
            // case-insensitive and trimmed as every other name
            Assert.Equal(Cobie.ParamGuid((char)0x3B4 + "t"), Cobie.ParamGuid(" " + (char)0x394 + "T "));
            // the second namespace is uuid5(ns, "utf-8"): the GUID a name "utf-8" gets
            Assert.Equal("e7874c1a-a8ab-53f5-b617-6737a10bcffb", Cobie.ParamGuid("utf-8"));
            // a name whose UTF-8 bytes read as Latin-1 characters is another name and another GUID
            string asLatin1 = new string(Encoding.UTF8.GetBytes(zolw).Select(b => (char)b).ToArray());
            Assert.NotEqual(Cobie.ParamGuid(zolw), Cobie.ParamGuid(asLatin1));
            // Latin-1 names keep their one-byte-per-character GUIDs
            Assert.Equal("8a7fc0f8-9420-55d9-91a6-3342e533e6a5", Cobie.ParamGuid((char)0xC5 + "BC caf" + (char)0xE9));
        }

        [Fact]
        public void Gold_normalise_rule()
        {
            object[] cases =
            {
                new JObj(),
                new JObj
                {
                    { "name", 5L }, { "categories", "ab" }, { "family", null }, { "regex", 1L }, { "uniclass", "Pr_1" },
                    { "values", new JObj { { " b ", null } } }, { "enabled", 0L },
                },
                new JObj { { "categories", new JObj { { "k1", 1L } } } },
                new JObj
                {
                    {
                        "uniclass", new JObj
                        {
                            { "Pr", 5L }, { "Ss", new JObj { { "code", " Ss_1 " }, { "title", null } } }, { "EF", new JArr { "x" } },
                        }
                    },
                },
                new JObj
                {
                    {
                        "values", new JArr
                        {
                            new JArr { "a", "b" }, ("c", 1.5), new JArr { "d", true }, new JArr { "e", null },
                            new JArr { " a ", "again" }, new JArr { "", "blank" },
                        }
                    },
                },
                new JObj { { "values", "ab" } },
                new JObj { { "values", 5L } },
                new JObj { { "values", new JArr { new JArr { "a" } } } },
                new JObj { { "values", new JArr { new JArr { "a", "b", "c" } } } },
                new JObj { { "values", new JArr { "ab", "cd" } } },
                new JObj { { "values", new JArr { 5L } } },
                new JObj { { "categories", 5L } },
                new JObj { { "categories", new JArr { "Pipes", " pipes ", "Pipes", null, 7L, "" } } },
                new JObj { { "family", "(" }, { "regex", true } },
                new JObj { { "family", "(" }, { "regex", false } },
                new JObj { { "type", "[a-" }, { "regex", "yes" } },
                new JObj { { "system", "a{2,1}" }, { "regex", true } },
                new JObj { { "name", "" }, { "family", "x" } },
                new JObj { { "name", "  " } },
                new JObj { { "categories", new JArr { "", " " } } },
                new JObj { { "enabled", null } },
                new JObj { { "enabled", "no" } },
                new JObj { { "regex", "false" } },
                new JObj { { "uniclass", new JArr { "Pr_1" } } },
                new JObj { { "uniclass", new JObj { { "pr", "Pr_1" }, { "Pr", null } } } },
                null, "nope", 5L, new JArr(),
            };
            var steps = new List<Step>();
            for (int i = 0; i < cases.Length; i++)
            {
                object c = cases[i];
                steps.Add(S(i + " " + Dump(c), () => Cobie.NormaliseRule(c)));
            }
            steps.Add(S("starter", () => Cobie.StarterRule()));
            steps.Add(S("starter2", () => Cobie.StarterRule(" Chambers ", new[] { "Plumbing Fixtures", "Pipes" })));
            Replay("D", steps);
        }

        [Fact]
        public void Gold_rule_label()
        {
            object[] cases =
            {
                new JObj(),
                new JObj { { "name", "A" }, { "categories", new JArr { "c1", "c2", "c3" } } },
                new JObj
                {
                    { "name", "A" }, { "categories", new JArr { "c1", "c2", "c3", "c4", "c5" } },
                    { "family", "fam" }, { "type", "ty" }, { "system", "sy" },
                },
                new JObj
                {
                    { "name", "B" },
                    { "uniclass", new JObj { { "Pr", "Pr_1" }, { "EF", new JObj { { "code", "EF_2" }, { "title", "t" } } } } },
                    { "values", new JObj { { "x", "y" } } }, { "enabled", false },
                },
                new JObj { { "family", "(" }, { "regex", true } },
                new JObj { { "type", "t" } },
                null,
            };
            var steps = new List<Step>();
            for (int i = 0; i < cases.Length; i++)
            {
                object c = cases[i];
                steps.Add(S(i.ToString(Py.Inv), () => Cobie.RuleLabel(c)));
            }
            steps.Add(S("starter", () => Cobie.RuleLabel(Cobie.StarterRule("Chambers", new[] { "Plumbing Fixtures" }))));
            Replay("E", steps);
        }

        [Fact]
        public void Gold_matches()
        {
            var ms = new (string P, object T, bool Rx)[]
            {
                ("", "anything", false), ("", null, true), ("pipe", "Pipe Types", false), ("PIPE", "pipe types", false),
                ("x", null, false), ("12", 4712L, false), (@"^PE\s+SDR\d+$", "PE SDR11", true), ("^pe", "PE SDR11", true),
                ("^PVC", "PE SDR11", true), ("(", "a(b", true), ("(", "a(b", false), ("a.c", "ABC", true),
                ("a.c", "a.c", false), ("a.c", "abc", false), ("SDR(11|17)$", " PE SDR17 ", true),
                (@"\bMH\b", "MH_1200", true), ("MH.1200", "mh_1200", true), ("[0-9]{4}", "MH_1200", true),
            };
            var steps = new List<Step>();
            foreach (var m in ms)
            {
                var c = m;
                steps.Add(S(Dump(new JArr { c.P, c.T, c.Rx }), () => Cobie.Matches(c.P, c.T, c.Rx)));
            }
            var pipes = new JObj { { "categories", new JArr { "Pipes" } }, { "family", "pipe" }, { "system", "storm" } };
            var rms = new (object R, JObj F)[]
            {
                (pipes, PIPE), (pipes, CHAMBER),
                (new JObj { { "categories", new JArr { " PIPES " } } }, PIPE), (new JObj(), PIPE), (new JObj(), null),
                (new JObj { { "enabled", false } }, PIPE), (new JObj { { "categories", new JArr { "Pipes" } } }, new JObj()),
                (new JObj { { "categories", new JArr { "Pipes" } } }, new JObj { { "category", " pipes " } }),
                (new JObj { { "family", "(" }, { "regex", true } }, PIPE), (null, PIPE), ("x", PIPE),
                (new JObj { { "type", "sdr" } }, new JObj { { "type", null } }),
                (new JObj { { "system", "47" } }, new JObj { { "system", 4711L } }),
            };
            for (int i = 0; i < rms.Length; i++)
            {
                var c = rms[i];
                steps.Add(S("rm " + i, () => Cobie.RuleMatches(c.R, c.F)));
            }
            Replay("F", steps);
        }

        [Fact]
        public void Gold_expand()
        {
            var r1 = new JObj
            {
                {
                    "uniclass", new JObj
                    {
                        { "Pr", new JObj { { "code", "Pr_65_52" }, { "title", "Pipes" } } },
                        { "Ss", "Ss_50" },
                        { "EF", new JObj { { "code", "EF_1" }, { "title", " Ef title " } } },
                    }
                },
            };
            var ex = new (object T, JObj F, object R)[]
            {
                ("{family} : {type}", PIPE, r1), ("{uniclass}", PIPE, r1), ("{pr}/{ss}/{mark}/{id}", PIPE, r1),
                ("{unknown}", PIPE, r1),
                ("{uniclass}", PIPE, new JObj { { "uniclass", new JObj { { "Pr", "Pr_1" } } } }),
                ("  Fixed ", PIPE, null), ("{ss_title}|{ef}|{ef_title}|{pr_title}", PIPE, r1),
                ("{category}-{system}-{level}", PIPE, null),
                ("{family}", new JObj { { "family", "{type}" }, { "type", "T" } }, null),
                ("{type}", new JObj { { "family", "F" }, { "type", "{family}" } }, null),
                ("{id}", new JObj { { "id", 1.5 } }, null), ("{id}", new JObj { { "id", null } }, null),
                ("{mark}", null, null), (null, PIPE, r1), (5L, PIPE, r1), ("{uniclass}", PIPE, new JObj()),
                ("{uniclass}", PIPE, new JObj { { "family", "(" }, { "regex", true }, { "uniclass", new JObj { { "Pr", "Pr_9" } } } }),
                (" {mark} ", new JObj { { "mark", "  " } }, null), ("{Family}{FAMILY}", PIPE, null), ("{{family}}", PIPE, null),
                ("{pr} : {pr_title}", PIPE,
                 new JObj { { "uniclass", new JObj { { "Pr", new JObj { { "code", "" }, { "title", "T" } } } } } }),
            };
            var steps = new List<Step>();
            for (int i = 0; i < ex.Length; i++)
            {
                var c = ex[i];
                steps.Add(S(i + " " + Dump(c.T), () => Cobie.Expand(c.T, c.F, c.R)));
            }
            Replay("G", steps);
        }

        [Fact]
        public void Gold_plan()
        {
            var @base = new JObj
            {
                { "name", "all pipes" }, { "categories", new JArr { "Pipes" } },
                { "uniclass", new JObj { { "Ss", new JObj { { "code", "Ss_50" }, { "title", "Drain" } } } } },
                {
                    "values", new JArr
                    {
                        new JArr { "COBie", "Yes" }, new JArr { "Classification.Uniclass.Ss.Number", "{ss}" },
                        new JArr { "Classification.Uniclass.Pr.Number", "{pr}" },
                    }
                },
            };
            var pe = new JObj
            {
                { "name", "PE pipes" }, { "family", "Pipe" }, { "type", "PE" },
                { "uniclass", new JObj { { "Pr", "Pr_65_52_63" } } },
                {
                    "values", new JArr
                    {
                        new JArr { "Classification.Uniclass.Pr.Number", "{pr}" },
                        new JArr { "COBie.Type.Name", "{family} : {type}" },
                    }
                },
            };
            JObj off = With(pe, "enabled", false);
            var bad = new JObj { { "family", "(" }, { "regex", true }, { "values", new JArr { new JArr { "X", "1" } } } };
            string[] order =
            {
                "COBie", "Classification.Uniclass.Ss.Number", "Classification.Uniclass.Pr.Number", "COBie.Type.Name",
            };
            var steps = new List<Step>
            {
                S("1", () => Plan(Cobie.PlanElement(PIPE, new[] { @base, pe }))),
                S("2", () => Plan(Cobie.PlanElement(CHAMBER, new[] { @base, pe }))),
                S("3", () => Plan(Cobie.PlanElement(PIPE, new[] { @base }))),
                S("4", () => Plan(Cobie.PlanElement(PIPE, new[] { @base }, true))),
                S("5", () => Plan(Cobie.PlanElement(PIPE, new object[] { @base, off, bad, null, "x" }))),
                S("6", () => Plan(Cobie.PlanElement(PIPE, null))),
                S("7", () => Plan(Cobie.PlanElement(null, new[]
                {
                    new JObj { { "values", new JArr { new JArr { "A", "{mark}" }, new JArr { "B", "b" } } } },
                }))),
                S("8", () => Plan(Cobie.PlanElement(PIPE, new[] { pe, @base }))),
                // IronPython listed a dictionary in its hash order; the port keeps the order the
                // values were written in (docs/PORTING.md, "Dictionaries") - the same names
                S("parameters_in", () => Cobie.ParametersIn(new[] { Cobie.NormaliseRule(@base), Cobie.NormaliseRule(pe) }),
                  check: (want, got) =>
                  {
                      Assert.Equal("=> " + Dump(order), got);
                      Assert.Equal(string.Concat(want.OrderBy(ch => ch)), string.Concat(got.OrderBy(ch => ch)));
                  }),
                S("parameters_in none", () => Cobie.ParametersIn(null)),
                S("parameters_in novalues", () => Cobie.ParametersIn(new[]
                {
                    new JObj { { "name", "x" } }, new JObj { { "values", null } },
                })),
                S("clean_rules", () => Cobie.CleanRules(new JArr { @base, null, "x", bad, pe, new JObj() })
                                            .Select(r => (string)r["name"]).ToList()),
                S("clean_rules none", () => Cobie.CleanRules(null)),
            };
            Replay("H", steps);
            // and a plan lists its parameters in the order the rules wrote them
            Assert.Equal(order, Cobie.PlanElement(PIPE, new[] { @base, pe }).Keys);
        }

        [Fact]
        public void Gold_rule_files()
        {
            var rules = new JArr
            {
                new JObj
                {
                    { "name", "Pipes" }, { "categories", new JArr { "Pipes" } },
                    { "uniclass", new JObj { { "Pr", new JObj { { "code", "Pr_65" }, { "title", "Pipes \"x\"" } } } } },
                    { "values", new JArr { new JArr { "COBie", "Yes" } } },
                },
                new JObj { { "family", "a\\b" }, { "regex", true }, { "enabled", false } },
            };
            string txt = Cobie.RulesToJson(rules, new JObj
            {
                { "COBie", new JObj { { "kind", "type" } } },
                { "X", new JObj { { "type", "yesno" }, { "kind", "instance" } } },
            });
            // the file text, byte for byte - Python 2's ", " before every line break included
            Assert.Equal(GOLD["I"][0], "TEXT " + Dump(txt));
            var back = Cobie.RulesFromJson(txt);
            Assert.Equal(GOLD["I"][1], "BACK " + Dump(new JArr { back.Rules, back.Params }));

            Func<string, Func<object>> from = t => () =>
            {
                var res = Cobie.RulesFromJson(t);
                return new JArr { res.Rules, res.Params };
            };
            string[] texts =
            {
                "{not json", "{\"kind\": \"pymep-drainage-edits\"}", "[]", "5", "", "{\"kind\": \"pymep-cobie-rules\"}",
                "{\"kind\": \"pymep-cobie-rules\", \"rules\": {\"a\": 1}, \"params\": [1]}",
                "{\"kind\": \"pymep-cobie-rules\", \"rules\": 5}",
                "{\"kind\": \"pymep-cobie-rules\", \"rules\": [{\"name\": \"n\", \"values\": {\"a\": 1, \"b\": 2.5, \"c\": true, \"d\": null}}], \"params\": {\"a\": {\"kind\": \"type\"}}}",
            };
            var steps = new List<Step>
            {
                S("empty", () => Cobie.RulesToJson(new JArr(), null)),
                S("none", () => Cobie.RulesToJson(null)),
            };
            foreach (string text in texts)
            {
                string t = text;
                // what the JSON reader says about broken JSON is the reader's own wording
                bool loose = t == "{not json" || t == "";
                steps.Add(S("from " + Dump(t), from(t), loose));
            }
            Replay("I", steps, 2);
            Assert.StartsWith("not JSON: ", Assert.Throws<ValueError>(() => Cobie.RulesFromJson("{not json")).Message);
            Assert.StartsWith("not JSON: ", Assert.Throws<ValueError>(() => Cobie.RulesFromJson("")).Message);
        }

        internal static readonly string[] CSVS =
        {
            CSV,
            "a,b\n1,2\n",
            "Uniclass 2015 - Pr\n\ncode,title\nSs_50,Drainage systems\n",
            "Code,Title\r\nPr_1,One\r\nPr_2,\"Two \"\"quoted\"\"\"\r\n\r\nPr_3\r\nPr_4,Four,extra\r\n",
            " CODE , TITLE \n Pr_65 , Pipes \n",
            "Title,Code\nPipes,Pr_65\nNo code,\n,Ss_1\n",
            "Code,Title,Code\nPr_1,One,Pr_2\n",
            "x\nCode,Title\nPr,a\npr_1,b\nP1_2,c\nPr_,d\nPrx_1,e\nPr_1 2,f\nEF_3_,g\nss_50,h\nZz_1,i\nPr_1-2,j\n",
            "Code,Title\nPr_1,\"multi\nline\"\nPr_2,Two",
            "",
            "\n\n",
            "Code;Title\nPr_1;One\n",
            "code\ntitle\n",
            BOM + BOM + "Code,Title\nPr_1,One\n",
            "Code,Title\n\"Pr_9\",\"a,b\"\nPr_10,  spaced  \n",
        };

        [Fact]
        public void Gold_parse_table_csv()
        {
            var steps = new List<Step>();
            for (int i = 0; i < CSVS.Length; i++)
            {
                string t = CSVS[i];
                steps.Add(S(i.ToString(Py.Inv), () => Pairs(Cobie.ParseTableCsv(t))));
            }
            Replay("J", steps);
        }

        [Fact]
        public void Parse_table_csv_bytes_are_utf8_with_or_without_a_mark()
        {
            // the bytes are decoded as UTF-8, a byte-order mark dropped
            var first = Pairs(Cobie.ParseTableCsv(CSVS[0]));
            Assert.Equal(Dump(first), Dump(Pairs(Cobie.ParseTableCsv(Encoding.UTF8.GetBytes(CSVS[0])))));
            string cafe = "Caf" + (char)0xE9, dash = ((char)0x2013).ToString();
            Assert.Equal(new[] { ("Pr_1", cafe + " " + dash + " x") },
                         Cobie.ParseTableCsv(Encoding.UTF8.GetBytes("Code,Title\nPr_1," + cafe + " " + dash + " x\n")));
            Assert.Equal(new[] { ("Pr_1", cafe) },
                         Cobie.ParseTableCsv(new UTF8Encoding(true).GetPreamble()
                             .Concat(Encoding.UTF8.GetBytes("Code,Title\nPr_1," + cafe + "\n")).ToArray()));
            // a file that is not UTF-8 (a Windows code page) is read one character per byte
            byte[] latin = Encoding.ASCII.GetBytes("Code,Title\nPr_1,Caf?\n");
            latin[Array.IndexOf(latin, (byte)'?')] = 0xE9;
            Assert.Equal(new[] { ("Pr_1", cafe) }, Cobie.ParseTableCsv(latin));
            byte[] marked = new UTF8Encoding(true).GetPreamble().Concat(latin).ToArray();
            Assert.Equal(new[] { ("Pr_1", cafe) }, Cobie.ParseTableCsv(marked));
        }

        [Fact]
        public void Gold_tables_and_search()
        {
            var table = Cobie.MergeTables(new IEnumerable<(string, string)>[]
            {
                Cobie.ParseTableCsv(CSVS[0]),
                new[]
                {
                    ("Ss_50", "Drainage systems"), ("Pr_65", "older title"), ("EF_50_30", "Drainage functions"),
                    ("ef_1", "lower ef"), ("ss_2", "lower ss"), ("Pr_20", "Structural PIPE products"),
                },
            });
            var steps = new List<Step> { S("table", () => table) };
            foreach (string axis in new[] { "Pr", "Ss", "EF", "Ef", "pr", "" })
            {
                string ax = axis;
                steps.Add(S("axis " + ax, () => Pairs(Cobie.CodesForAxis(table, ax))));
            }
            steps.Add(S("axis none", () => Pairs(Cobie.CodesForAxis(null, "Pr"))));
            var entries = Cobie.CodesForAxis(table, "Pr");
            var searches = new (string Q, int Lim)[]
            {
                ("", 60), ("pr_65_52", 60), ("polyethylene pipes", 60), ("  PIPE  duct ", 60), ("65 52", 60), ("zzz", 60),
                ("", 2), ("", 1), ("", 0), ("pipe", 1), (null, 60), ("Pr_65 pipe", 60), ("pr_20 x", 60), ("PR_", 60),
            };
            foreach (var search in searches)
            {
                var c = search;
                steps.Add(S("search " + Dump(c.Q) + " " + c.Lim, () => Pairs(Cobie.SearchCodes(entries, c.Q, c.Lim))));
            }
            steps.Add(S("search none", () => Pairs(Cobie.SearchCodes(null, "x"))));
            steps.Add(S("search unsorted", () => Pairs(Cobie.SearchCodes(new[] { ("Pr_2", "b"), ("Pr_1", "a"), ("Pr_1", "A") }, ""))));
            foreach (string code in new[] { "Pr_65_52", " Pr_65_52 ", "nope", null, "" })
            {
                string c = code;
                steps.Add(S("title " + Dump(c), () => Cobie.TitleFor(table, c)));
            }
            steps.Add(S("title none", () => Cobie.TitleFor(null, "Pr_65")));
            object[] codes =
            {
                "Pr_65_52_63", "ss_50", "EF_50_30", "junk", "ef_1", "eF_1", " Pr_1 ", "Pr", "Pr_", "P_1", "Pr_1\n", null, 5L, "PR_1",
            };
            foreach (object code in codes)
            {
                object c = code;
                steps.Add(S("table_of " + Dump(c), () => Cobie.TableOf(c)));
            }
            Replay("K", steps);
        }

        [Fact]
        public void Gold_check_rows()
        {
            var rows = new List<JObj>
            {
                new JObj { { "id", 1L }, { "mark", "A" }, { "cobie", true }, { "pr", "Pr_1" }, { "ss", "Ss_1" } },
                new JObj { { "id", 2L }, { "mark", "A" }, { "cobie", true }, { "pr", "Pr_1" }, { "ss", "Ss_1" } },
                new JObj { { "id", 3L }, { "mark", "" }, { "cobie", true }, { "pr", "" }, { "ss", "Ss_1" } },
                new JObj { { "id", 4L }, { "mark", "B" }, { "cobie", false }, { "pr", "" }, { "ss", "" } },
                new JObj { { "id", 5L }, { "mark", "C" }, { "cobie", null }, { "pr", "" }, { "ss", "" } },
                new JObj { { "id", 6L }, { "mark", " A " }, { "cobie", true }, { "pr", " " }, { "ss", null } },
                new JObj { { "id", 7L }, { "mark", "a" }, { "cobie", true }, { "pr", "Pr_2" }, { "ss", "Ss_2" } },
                new JObj { { "id", 8L }, { "mark", "Z" }, { "cobie", 1L }, { "pr", "" }, { "ss", "" } },      // 1 is not True
                new JObj { { "id", 9L }, { "mark", "B" }, { "cobie", true } },
                new JObj { { "id", 10L }, { "mark", "B" }, { "cobie", true }, { "pr", "x" }, { "ss", "y" } },
            };
            Func<IEnumerable<JObj>, object> check = r =>
            {
                var res = Cobie.CheckRows(r);
                var issues = new JArr();
                foreach (var issue in res.Issues) issues.Add(new JArr { issue.Id, issue.Text });
                return new JArr { issues, res.Summary };
            };
            Replay("L", new List<Step>
            {
                S("rows", () => check(rows)),
                S("empty", () => check(new List<JObj>())),
                S("none", () => check(null)),
            });
        }

        [Fact]
        public void Search_and_patterns_keep_working_past_the_pattern_cache()
        {
            // more distinct patterns than the cache holds: valid ones still match, broken ones are still refused
            for (int i = 0; i < 250; i++)
            {
                string p = "^X" + i.ToString(Py.Inv) + "$";
                Assert.True(Cobie.Matches(p, "x" + i.ToString(Py.Inv), true));
                Assert.False(Cobie.Matches(p, "x" + (i + 1).ToString(Py.Inv), true));
                Assert.False(Cobie.PatternOk("(" + i.ToString(Py.Inv), true));
                Assert.True(Cobie.PatternOk("(" + i.ToString(Py.Inv), false));
            }
            Assert.True(Cobie.PatternOk("", true));
            Assert.True(Cobie.PatternOk(null, true));
        }
    }
}
