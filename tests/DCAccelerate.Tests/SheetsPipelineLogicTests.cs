using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;
using SPL = DCAccelerate.Lib.SheetsPipelineLogic;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// SheetsPipelineLogic against the original script.py of Sheets Full
    /// Pipeline. Golden/SheetsPipeline/gold.json was written by IronPython 2.7
    /// executing the script's own source (_int_field, _mm0, the on_go method
    /// with stand-in controls, the settings write-through block, _run_step
    /// with stand-in step scripts and the summary block) and its format
    /// expressions copied verbatim. Floats are carried as their 64 bits.
    /// </summary>
    public class SheetsPipelineLogicTests
    {
        private static JObj _gold;

        private static JObj Gold
        {
            get
            {
                if (_gold == null)
                    _gold = Json.ParseObj(File.ReadAllText(Path.Combine(FrameworkCoreTests.RepoRoot(), "tests",
                        "DCAccelerate.Tests", "Golden", "SheetsPipeline", "gold.json")));
                return _gold;
            }
        }

        // ["kind", value] from the generator -> an assertion on actual
        private static void AssertEnc(JArr enc, object actual, string what)
        {
            string kind = (string)enc[0];
            object v = enc[1];
            switch (kind)
            {
                case "none":
                    Assert.True(actual == null, what + ": expected None, got " + actual);
                    break;
                case "bool":
                    Assert.True(actual is bool, what + ": not a bool");
                    Assert.Equal((bool)v, (bool)actual);
                    break;
                case "int":
                    Assert.True(actual is long || actual is int, what + ": not an int");
                    Assert.Equal(Convert.ToInt64(v), Convert.ToInt64(actual));
                    break;
                case "float":
                    Assert.True(actual is double, what + ": not a float");
                    Ulp.Same(long.Parse((string)v), (double)actual, what);
                    break;
                case "str":
                    Assert.Equal((string)v, (string)actual);
                    break;
                case "dict":
                    var d = (IDictionary<string, object>)actual;
                    var pairs = (JArr)v;
                    Assert.Equal(pairs.Cast<JArr>().Select(p => (string)p[0]).ToList(),
                                 Py.Sorted(d.Keys, k => k));
                    foreach (JArr p in pairs) AssertEnc((JArr)p[1], d[(string)p[0]], what + "." + p[0]);
                    break;
                case "list":
                    Assert.Equal(Convert.ToInt32(v), ((ICollection)actual).Count);
                    break;
                default:
                    throw new InvalidOperationException(kind);
            }
        }

        [Fact]
        public void IntField()
        {
            foreach (JArr c in Gold.GetArr("int_field"))
            {
                long? got = SPL.IntField((string)c[0], Convert.ToInt64(c[1]));
                if (c[2] == null) Assert.True(got == null, "int_field(" + c[0] + ")");
                else Assert.Equal(Convert.ToInt64(c[2]), got);
            }
        }

        [Fact]
        public void Mm0()
        {
            foreach (JArr c in Gold.GetArr("mm0"))
            {
                double? got = SPL.Mm0((string)c[0]);
                AssertEnc((JArr)c[1], got.HasValue ? (object)got.Value : null, "_mm0(" + c[0] + ")");
            }
        }

        // ---------------------------------------------------------------------
        // on_go
        // ---------------------------------------------------------------------
        private static JObj Settings()
        {
            return new JObj(Gold.GetObj("base_settings"));
        }

        private static string S(JObj cfg, string key)
        {
            return cfg[key] as string;
        }

        private static bool B(JObj cfg, string key)
        {
            return (bool)cfg[key];
        }

        private static List<string> L(JObj cfg, string key)
        {
            return ((JArr)cfg[key]).Select(x => (string)x).ToList();
        }

        private static JObj CaseConfig(JObj entry)
        {
            var cfg = new JObj(Gold.GetObj("base"));
            foreach (var kv in entry.GetObj("over")) cfg[kv.Key] = kv.Value;
            return cfg;
        }

        private static SPL.Form FormOf(JObj cfg)
        {
            JObj settings = Settings();
            string source = S(cfg, "source");
            return new SPL.Form
            {
                HaveChambers = B(cfg, "chambers"),
                SourceFound = source != null && source == "Level 1",      // plan_by_name = {"Level 1": ...}
                ExtScope = B(cfg, "ExtScope"),
                CropParams = B(cfg, "CropParams"),
                TxtW = S(cfg, "TxtW"),
                TxtD = S(cfg, "TxtD"),
                HaveSeedNames = L(cfg, "seed_names").Count > 0,
                Seed = S(cfg, "Seed"),
                Workset = S(cfg, "Workset"),
                WorksetNames = L(cfg, "workset_names"),
                PlanTemplate = S(cfg, "PlanTemplate"),
                SizeParams = B(cfg, "SizeParams"),
                TxtParamX = S(cfg, "TxtParamX"),
                TxtParamY = S(cfg, "TxtParamY"),
                TxtParamH = S(cfg, "TxtParamH"),
                TxtClear = S(cfg, "TxtClear"),
                TxtOffset = S(cfg, "TxtOffset"),
                TxtHeight = S(cfg, "TxtHeight"),
                TxtDepth = S(cfg, "TxtDepth"),
                Same = B(cfg, "Same"),
                TypeAll = S(cfg, "TypeAll"),
                SideTypes = ((JArr)cfg["Sides"]).Select(x => x as string).ToArray(),
                CutOnly = B(cfg, "CutOnly"),
                Titleblock = S(cfg, "Titleblock"),
                TxtNumber = S(cfg, "TxtNumber"),
                TxtName = S(cfg, "TxtName"),
                TxtStart = S(cfg, "TxtStart"),
                TxtPerSheet = S(cfg, "TxtPerSheet"),
                ScaleText = S(cfg, "Scale"),
                TxtGap = S(cfg, "TxtGap"),
                TxtLeft = S(cfg, "TxtLeft"),
                TxtTop = S(cfg, "TxtTop"),
                TxtLabel = S(cfg, "TxtLabel"),
                SheetPlanTemplate = S(cfg, "SheetPlanTemplate"),
                SheetSectionTemplate = S(cfg, "SheetSectionTemplate"),
                ViewportType = S(cfg, "ViewportType"),
                Dims = B(cfg, "Dims"),
                DimType = S(cfg, "DimType"),
                HaveDimNames = L(cfg, "dim_names").Count > 0,
                Rules = Convert.ToInt64(cfg["rules"]) != 0
                    ? ChamberSections.DefaultRules().Cast<JObj>().ToList()
                    : new List<JObj>(),
                RemPlans = ChamberSections.PlansSettings(settings),
                RemSize = ChamberSections.SizeSettings(settings),
                RemSec = ChamberSections.SectionSettings(settings),
            };
        }

        // the Python dict o's keys -> the Options fields
        private static object Field(SPL.Options o, string key)
        {
            switch (key)
            {
                case "extents": return o.Extents;
                case "crop_mode": return o.CropMode;
                case "crop_w": return o.CropW;
                case "crop_d": return o.CropD;
                case "seed": return o.Seed;
                case "workset": return o.Workset;
                case "plan_template": return o.PlanTemplate;
                case "size_mode": return o.SizeMode;
                case "px": return o.ParamX;
                case "py": return o.ParamY;
                case "ph": return o.ParamH;
                case "clear": return o.Clear;
                case "offset": return o.Offset;
                case "height": return o.Height;
                case "depth": return o.Depth;
                case "same": return o.Same;
                case "types": return o.Types;
                case "cut_only": return o.CutOnly;
                case "titleblock": return o.Titleblock;
                case "number": return o.Number;
                case "name": return o.Name;
                case "start": return o.Start;
                case "per": return o.Per;
                case "scale": return o.Scale;
                case "gap": return o.Gap;
                case "left": return o.Left;
                case "top": return o.Top;
                case "label": return o.Label;
                case "sheet_plan_template": return o.SheetPlanTemplate;
                case "sheet_section_template": return o.SheetSectionTemplate;
                case "viewport_type": return o.ViewportType;
                case "dims": return o.Dims;
                case "dim_type": return o.DimType;
                case "rules": return o.Rules;
                default: throw new KeyNotFoundException(key);
            }
        }

        public static IEnumerable<object[]> OnGoCases()
        {
            int n = Gold.GetArr("on_go").Count;
            for (int i = 0; i < n; i++) yield return new object[] { i };
        }

        [Theory]
        [MemberData(nameof(OnGoCases))]
        public void OnGo(int index)
        {
            var entry = (JObj)Gold.GetArr("on_go")[index];
            string error;
            SPL.Options o = SPL.Validate(FormOf(CaseConfig(entry)), out error);
            string name = (string)entry["name"];
            if (entry.ContainsKey("error"))
            {
                Assert.True(o == null, name);
                Assert.Equal((string)entry["error"], error);
                return;
            }
            Assert.True(o != null, name + ": " + error);
            Assert.Null(error);
            foreach (JArr kv in entry.GetArr("opt"))
                AssertEnc((JArr)kv[1], Field(o, (string)kv[0]), name + "." + kv[0]);
        }

        [Fact]
        public void StoreSettings()
        {
            var byName = Gold.GetArr("on_go").Cast<JObj>().ToDictionary(e => (string)e["name"]);
            foreach (JObj st in Gold.GetArr("store"))
            {
                string name = (string)st["name"];
                string error;
                SPL.Options o = SPL.Validate(FormOf(CaseConfig(byName[name])), out error);
                JObj s = Settings();
                s["other_key"] = "kept";
                s["chamber_plans_seed"] = "old seed";
                s["dimension_section_dim_type"] = "old type";
                SPL.StoreSettings(s, o);
                JArr expected = st.GetArr("S");
                Assert.Equal(expected.Cast<JArr>().Select(p => (string)p[0]).ToList(), Py.Sorted(s.Keys, k => k));
                foreach (JArr p in expected)
                    AssertEnc((JArr)p[1], s[(string)p[0]], name + ": " + p[0]);
                // the rules are copies, not the dialog's own dicts
                var stored = (JArr)s[ChamberSections.SETTINGS_DIM_RULES];
                for (int i = 0; i < stored.Count; i++)
                {
                    Assert.NotSame(o.Rules[i], stored[i]);
                    Assert.Equal(Json.Dumps(o.Rules[i]), Json.Dumps(stored[i]));
                }
            }
        }

        // ---------------------------------------------------------------------
        // texts
        // ---------------------------------------------------------------------
        [Fact]
        public void CountText()
        {
            foreach (JArr c in Gold.GetArr("count"))
                Assert.Equal((string)c[3], SPL.CountText(Convert.ToInt32(c[0]), Convert.ToInt32(c[1]), (string)c[2]));
        }

        [Fact]
        public void StepNotes()
        {
            JArr res = Gold.GetArr("res");
            foreach (JArr c in Gold.GetArr("notes"))
            {
                bool ok = (bool)c[0];
                string why = (string)c[1];
                var r = (JObj)res[Convert.ToInt32(c[2])];
                Assert.Equal((string)c[3], SPL.PlansNote(ok, why, r));
                Assert.Equal((string)c[4], SPL.SectionsNote(ok, why, r));
                Assert.Equal((string)c[5], SPL.SheetNote(ok, why, r));
                Assert.Equal((string)c[6], SPL.DimsNote(ok, why, r));
            }
        }

        [Fact]
        public void HeaderAndLabels()
        {
            foreach (JArr c in Gold.GetArr("header"))
            {
                Assert.Equal((string)c[2], SPL.Header(Convert.ToInt32(c[0]), Convert.ToInt64(c[1])));
                Assert.Equal((string)c[3], SPL.GroupName(Convert.ToInt32(c[0])));
            }
            foreach (JArr c in Gold.GetArr("labels"))
                Assert.Equal((string)c[2], SPL.SheetProgressLabel(Convert.ToInt32(c[0]), Convert.ToInt32(c[1])));
            foreach (JArr c in Gold.GetArr("sheet_step"))
            {
                var chunk = ((JArr)c[1]).Select(x => (string)x).ToList();
                Assert.Equal((string)c[2], SPL.SheetStepLabel((string)c[0], chunk));
                Assert.Equal((string)c[3], SPL.SheetTransactionName((string)c[0]));
            }
            Assert.Equal("sheet NOT created: x", SPL.SheetNotCreated("x"));
            Assert.Equal("Sheets Full Pipeline - Step 1 of 4: Chamber Plans",
                         SPL.ProgressTitle("Step 1 of 4: Chamber Plans"));
        }

        [Fact]
        public void FreeNumber()
        {
            foreach (JArr c in Gold.GetArr("free"))
            {
                var existing = new HashSet<string>(((JArr)c[2]).Select(x => (string)x));
                Assert.Equal(Convert.ToInt64(c[3]), SPL.FreeNumber((string)c[0], Convert.ToInt64(c[1]), existing));
            }
        }

        [Fact]
        public void ChamberMarksAndTicks()
        {
            foreach (JArr c in Gold.GetArr("marks"))
            {
                var raw = ((JArr)c[0]).Select(x => x as string).ToList();
                Assert.Equal(((JArr)c[1]).Select(x => (string)x).ToList(), SPL.ChamberMarks(raw));
            }
            foreach (JArr c in Gold.GetArr("ticks"))
                Assert.Equal(Convert.ToInt32(c[2]), SPL.TotalTicks(Convert.ToInt32(c[0]), (bool)c[1]));
        }

        [Fact]
        public void RunStepBookkeeping()
        {
            JObj rs = Gold.GetObj("run_step");
            var pipe = new Dictionary<string, object>
            {
                { "stale", 1L }, { "plans", new Dictionary<string, object> { { "x", 1L } } },
                { "out_sheet", new Dictionary<string, object> { { "old", 1L } } },
            };
            Assert.Equal(((JArr)rs["start"]).Select(x => (string)x).ToList(), pipe.Keys.ToList());
            foreach (JObj run in rs.GetArr("runs"))
            {
                string key = (string)run["key"];
                string folder = (string)run["folder"];
                SPL.PrepareStep(pipe, key, new Dictionary<string, object> { { "opt", key } });
                Assert.Equal(((JArr)run["seen"]).Select(x => (string)x).ToList(), Py.Sorted(pipe.Keys, k => k));
                // what the stand-in step scripts did
                if (folder == "ok_step") pipe["out_" + key] = new Dictionary<string, object> { { "n", 1L } };
                else if (folder == "empty_step") pipe["out_" + key] = new Dictionary<string, object>();
                IDictionary<string, object> res = SPL.FinishStep(pipe, key);
                Assert.Equal(((JArr)run["res"]).Select(x => (string)x).ToList(), Py.Sorted(res.Keys, k => k));
                Assert.Equal(((JArr)run["after"]).Select(x => (string)x).ToList(), Py.Sorted(pipe.Keys, k => k));
                if (!(bool)run["ok"] && (string)run["folder"] == "exit_step")
                    Assert.Equal(SPL.STOPPED_EARLY, (string)run["why"]);
            }
        }

        [Fact]
        public void Summary()
        {
            foreach (JObj c in Gold.GetArr("summary"))
            {
                var summary = c.GetArr("summary").Cast<JArr>().Select(p => ((string)p[0], (string)p[1])).ToList();
                List<string> lines = SPL.SummaryLines((bool)c["cancelled"], (string)c["undo"],
                    c.GetArr("marks").Select(x => (string)x), "Level 1", "TB : A1", Convert.ToInt64(c["scale"]),
                    summary);
                Assert.Equal(c.GetArr("md").Select(x => (string)x).ToList(), lines);
                foreach (JArr t in c.GetArr("tables"))
                    Assert.Equal(((JArr)t[1]).Select(x => (string)x).ToList(), SPL.TABLE_COLUMNS.ToList());
            }
            Assert.Equal("skipped - no new sections to dimension",
                         Gold.GetArr("summary").Cast<JObj>().Last().GetArr("summary").Cast<JArr>().First()[1]);
            Assert.Equal(SPL.DIMS_SKIPPED,
                         Gold.GetArr("summary").Cast<JObj>().Last().GetArr("summary").Cast<JArr>().First()[1]);
        }
    }
}
