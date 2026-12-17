using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The pure logic of the three Fencing tools (FenceTools, PlaceNewFenceLogic,
    /// UpdateFenceLogic, FenceNetworkLogic) against the scripts' own source lines
    /// run under IronPython 2.7 (FenceToolsGolden.cs).
    /// </summary>
    public class FenceToolsTests
    {
        private static readonly Lazy<JObj> Gold = new Lazy<JObj>(() => (JObj)Json.Parse(FenceToolsGolden.Data));

        private static IEnumerable<JObj> Cases(string key)
        {
            return ((JArr)Gold.Value[key]).Cast<JObj>();
        }

        /// <summary>The golden text with its &lt;U+XXXX&gt; escapes turned back into characters.</summary>
        private static string U(object s)
        {
            if (s == null) return null;
            string t = (string)s;
            var sb = new System.Text.StringBuilder();
            int i = 0;
            while (i < t.Length)
            {
                if (string.CompareOrdinal(t, i, "<U+", 0, 3) == 0 && i + 8 <= t.Length && t[i + 7] == '>')
                {
                    sb.Append((char)Convert.ToInt32(t.Substring(i + 3, 4), 16));
                    i += 8;
                }
                else
                {
                    sb.Append(t[i]);
                    i++;
                }
            }
            return sb.ToString();
        }

        private static List<string> Strs(object arr)
        {
            return ((JArr)arr).Select(U).ToList();
        }

        private static string Dump(object o)
        {
            return Json.Dumps(o, sortKeys: true);
        }

        private static List<(double X, double Y, double Z)> Poly(object pts)
        {
            return ((JArr)pts).Cast<JArr>().Select(p => (Py.Float(p[0]), Py.Float(p[1]), Py.Float(p[2]))).ToList();
        }

        // ------------------------------------------------------------------ shared

        [Fact]
        public void StampIsStrftimeIsoSeconds()
        {
            Assert.Equal("2026-03-04T05:06:07", FenceTools.Stamp(new DateTime(2026, 3, 4, 5, 6, 7, 890)));
            Assert.Equal("1999-12-31T23:59:59", FenceTools.Stamp(new DateTime(1999, 12, 31, 23, 59, 59)));
        }

        [Fact]
        public void MarksCountFromOne()
        {
            Assert.Null(FenceTools.Marks(false, "F-", 3));
            Assert.Equal(new[] { "F-1", "F-2", "F-3" }, FenceTools.Marks(true, "F-", 3));
            Assert.Equal(new[] { "1", "2" }, FenceTools.Marks(true, "", 2));
            Assert.Empty(FenceTools.Marks(true, "x", 0));
        }

        [Fact]
        public void PromoteMovesALoneFoundationUp()
        {
            Assert.Equal(("P", "F"), FenceTools.Promote("P", "F"));
            Assert.Equal(("P", (string)null), FenceTools.Promote("P", (string)null));
            Assert.Equal(("F", (string)null), FenceTools.Promote((string)null, "F"));
            Assert.Equal(((string)null, (string)null), FenceTools.Promote((string)null, (string)null));
        }

        [Fact]
        public void EndSymbolsResolveOnlyWhatIsNotKept()
        {
            var calls = new List<string>();
            Func<string> ep = () => { calls.Add("ep"); return "EP"; };
            Func<string> ef = () => { calls.Add("ef"); return "EF"; };
            Assert.Equal(("P", "F"), FenceTools.EndSymbols(true, true, "P", "F", ep, ef));
            Assert.Empty(calls);
            Assert.Equal(("EP", "F"), FenceTools.EndSymbols(false, true, "P", "F", ep, ef));
            Assert.Equal(new[] { "ep" }, calls);
            calls.Clear();
            Assert.Equal(("P", "EF"), FenceTools.EndSymbols(true, false, "P", "F", ep, ef));
            Assert.Equal(new[] { "ef" }, calls);
            calls.Clear();
            Assert.Equal(("EP", "EF"), FenceTools.EndSymbols(false, false, "P", "F", ep, ef));
            Assert.Equal(new[] { "ep", "ef" }, calls);
        }

        // ------------------------------------------------------------------ Place New Fence

        [Fact]
        public void PlaceNewFenceMatchesPython()
        {
            int n = 0;
            foreach (JObj c in Cases("place"))
            {
                var cfg = (JObj)c["cfg"];
                Assert.Equal(U(c["summary"]), PlaceNewFenceLogic.ConfigSummary(cfg));

                var cfgs = new JObj();
                foreach (object k in (JArr)c["cfg_names"]) cfgs[(string)k] = new JObj();
                List<string> names = PlaceNewFenceLogic.ConfigNames(cfgs);
                Assert.Equal(c.GetLong("idx"), PlaceNewFenceLogic.PickIndex(names, cfgs, c["want"]));

                var opt = (JObj)c["opt"];
                Assert.Equal(Dump(opt), Dump(PlaceNewFenceLogic.DialogResult(cfg, (string)c["justify"], (string)c["name"])));
                Assert.Equal(U(c["config_line"]), PlaceNewFenceLogic.ConfigLine(opt));

                double length = Py.Float(c["length"]);
                Assert.Equal(U(c["no_stations"]), PlaceNewFenceLogic.NoStations(opt["spacing_mm"], length));
                Assert.Equal(U(c["over_cap"]), PlaceNewFenceLogic.OverCap(c.GetInt("cap_n"), opt["spacing_mm"], length));

                var missed = ((JArr)c["missed"]).Select(Py.Float).ToList();
                int failed = c.GetInt("failed");
                string why = (string)c["why"];
                var records = ((JArr)c["records"]).Cast<JObj>().ToList();
                var report = new List<string>();
                var toc = (JArr)c["toc_probs"];
                if (toc.Count > 0) report.Add(Py.Fmt("! TOC: {}", toc[0]));
                if (missed.Count > 0) report.Add(PlaceNewFenceLogic.MissedLine(missed));
                if (failed != 0) report.Add(PlaceNewFenceLogic.FailedLine(failed, why));
                report.Add(Py.Fmt("**{}** instance(s) placed.", records.Count));
                Assert.Equal(Strs(c["report"]), report);

                long? fenceId = c["fence_id"] == null ? (long?)null : c.GetLong("fence_id");
                string done = records.Count == 0
                    ? PlaceNewFenceLogic.NothingPlaced("{3D} - test")
                    : PlaceNewFenceLogic.Done(records.Count, missed.Count, failed, fenceId);
                Assert.Equal(U(c["done"]), done);

                var has = ((JArr)c["has"]).Cast<bool>().ToList();
                var terrains = ((JArr)c["terrains"]).Cast<string>().ToList();
                bool markOn = (bool)c["mark_on"];
                string prefix = (string)c["mark_prefix"];
                JObj rec = PlaceNewFenceLogic.Record(opt, "line-uid", terrains, has[0], has[1], has[2], markOn, prefix,
                                                     records, "STAMP");
                Assert.Equal(Dump(c["rec"]), Dump(rec));
                List<string> marks = FenceTools.Marks(markOn, prefix, missed.Count);
                if (c["marks"] == null) Assert.Null(marks);
                else Assert.Equal(Strs(c["marks"]), marks);
                n++;
            }
            Assert.True(n >= 20);
        }

        [Fact]
        public void PlaceNewFenceMessages()
        {
            Assert.Equal("Line **123**: **3.048 m** along its length, CLOSED loop.",
                         PlaceNewFenceLogic.LineLine(123, 10.0, true));
            Assert.Equal("Line **7**: **0.305 m** along its length.", PlaceNewFenceLogic.LineLine(7, 1.0, false));
            var m = PlaceNewFenceLogic.MissingFamily("end post", "Post : A");
            Assert.Equal("! end post family **Post : A** is NOT in this model.", m.Log);
            Assert.Equal("The end post family 'Post : A' is not in this model - load it or edit the configuration.", m.Alert);
            Assert.Equal("! panel family **P : 2m** is NOT in this model - no panels.", PlaceNewFenceLogic.MissingPanel("P : 2m"));
            Assert.Equal("Recorded as **fence 3** - move the line, reshape the terrain or edit the config, then run **Update Fence**.",
                         PlaceNewFenceLogic.Recorded(3));
        }

        // ------------------------------------------------------------------ Update Fence

        [Fact]
        public void ConfigNotesAndFamiliesChangedMatchPython()
        {
            int n = 0;
            foreach (JObj c in Cases("config_notes"))
            {
                var rec = (JObj)c["rec"];
                var eff = (JObj)c["eff"];
                bool markOn = (bool)c["mark_on"];
                string prefix = (string)c["mark_prefix"];
                Assert.Equal(Strs(c["notes"]), UpdateFenceLogic.ConfigNotes(rec, eff, markOn, prefix));
                Assert.Equal((bool)c["changed"], UpdateFenceLogic.FamiliesChanged(rec, eff, markOn, prefix));
                Assert.Equal(U(c["rec_post"]), UpdateFenceLogic.RecPost(rec));
                Assert.Equal(Dump(c["rec_cfg"]), Dump(UpdateFenceLogic.RecCfg(rec)));
                n++;
            }
            Assert.True(n >= 100);
        }

        [Fact]
        public void FencePlansMatchPython()
        {
            foreach (JObj c in Cases("fence_plans"))
            {
                int? stations = c["n"] == null ? (int?)null : c.GetInt("n");
                string plan = UpdateFenceLogic.FencePlan((bool)c["line"], (bool)c["terrains"], stations,
                                                         c.GetInt("survivors"), (bool)c["has_inst"], (bool)c["fam"]);
                Assert.Equal(U(c["plan"]), UpdateFenceLogic.WithNotes(plan, Strs(c["notes"])));
            }
        }

        [Fact]
        public void NetworkPlansMatchPython()
        {
            foreach (JObj c in Cases("network_plans"))
            {
                var notes = Strs(c["notes"]);
                int adopted = c.GetInt("adopted");
                if (adopted != 0) notes.Add(UpdateFenceLogic.Joining(adopted));
                string plan = UpdateFenceLogic.NetworkPlan((bool)c["terrains"], c.GetInt("lines"), c.GetInt("survivors"));
                Assert.Equal(U(c["plan"]), UpdateFenceLogic.WithNotes(plan, notes));
            }
            Assert.Equal("2 line(s) deleted", UpdateFenceLogic.GoneLines(2));
            Assert.Equal("3 post(s) deleted by hand", UpdateFenceLogic.GonePosts(3));
        }

        [Fact]
        public void AdoptionMatchesPython()
        {
            int adoptedAny = 0;
            foreach (JObj c in Cases("adopt"))
            {
                var members = ((JArr)c["members"]).Where(p => p != null)
                                                  .Select(p => (IList<(double X, double Y, double Z)>)Poly(p)).ToList();
                var free = ((JArr)c["free"]).Cast<JArr>()
                                            .Select(f => (Convert.ToInt64(f[0]), (IList<(double X, double Y, double Z)>)Poly(f[1])))
                                            .ToList();
                var claimed = new HashSet<long>(((JArr)c["claimed"]).Select(Convert.ToInt64));
                List<int> got = UpdateFenceLogic.AdoptTouching(free, claimed, members, Py.Float(c["tol"]));
                Assert.Equal(((JArr)c["adopted"]).Select(Convert.ToInt64).ToList(), got.Select(i => free[i].Item1).ToList());
                Assert.Equal(((JArr)c["claimed_after"]).Select(Convert.ToInt64).ToList(), claimed.OrderBy(x => x).ToList());
                if (got.Count > 0) adoptedAny++;
            }
            Assert.True(adoptedAny >= 5);
        }

        [Fact]
        public void SupersededMatchesPython()
        {
            int superseded = 0;
            foreach (JObj c in Cases("superseded"))
            {
                var recs = ((JArr)c["recs"]).Cast<JObj>().ToList();
                var surv = ((JArr)c["survivors"]).Select(Convert.ToInt32).ToList();
                var plans = Enumerable.Range(0, recs.Count).Select(k => "P" + Py.Str(k)).ToList();   // the plans before
                var by = recs.Select(r => (object)"-").ToList();
                var netIdx = Enumerable.Range(0, recs.Count).Where(i => Equals(recs[i].Get("kind"), "network")).ToList();
                foreach (var s in UpdateFenceLogic.Superseded(netIdx.Select(i => (IDictionary<string, object>)recs[i]).ToList()))
                {
                    int row = netIdx[s.Row];
                    object keepId = recs[netIdx[s.Keep]].Get("id");
                    by[row] = keepId;
                    plans[row] = UpdateFenceLogic.SupersededPlan(keepId, s.GroupSize, surv[row]);
                    superseded++;
                }
                Assert.Equal(Dump(c["by"]), Dump(new JArr(by)));
                Assert.Equal(Dump(c["plans"]), Dump(new JArr(plans.Cast<object>())));
            }
            Assert.True(superseded >= 10);
        }

        [Fact]
        public void SupersededWithoutKeeperId()
        {
            // a stacked group whose newest record has no id (or id 0) is still
            // superseded: the plan says so, and the processing follows the plan
            var a = new JObj { ["kind"] = "network", ["lines"] = new JArr(new object[] { new JObj { ["uid"] = "l1" } }) };
            var b = new JObj { ["kind"] = "network", ["lines"] = new JArr(new object[] { new JObj { ["uid"] = "l1" } }) };
            var got = UpdateFenceLogic.Superseded(new List<IDictionary<string, object>> { a, b });
            Assert.Single(got);
            Assert.Equal(1, got[0].Row);
            Assert.Equal(0, got[0].Keep);
            Assert.Equal(2, got[0].GroupSize);
            Assert.Equal("SUPERSEDED by fence network None - the same lines stacked 2 time(s); its 3 post(s) are removed and the record dropped",
                         UpdateFenceLogic.SupersededPlan(a.Get("id"), 2, 3));

            a["id"] = 0L;
            b["id"] = 0L;
            got = UpdateFenceLogic.Superseded(new List<IDictionary<string, object>> { a, b });
            Assert.Single(got);
            Assert.Equal(1, got[0].Row);
        }

        [Fact]
        public void DropSupersededOnlyByItsOwnId()
        {
            Assert.True(UpdateFenceLogic.DropSuperseded(3L, 7L));
            Assert.True(UpdateFenceLogic.DropSuperseded(null, 0L));
            Assert.True(UpdateFenceLogic.DropSuperseded(-1L, 0L));
            Assert.False(UpdateFenceLogic.DropSuperseded(null, null));
            Assert.False(UpdateFenceLogic.DropSuperseded(0L, 0L));
            Assert.False(UpdateFenceLogic.DropSuperseded(0L, 0.0));
        }

        [Fact]
        public void UpdatedRecordMatchesPython()
        {
            foreach (JObj c in Cases("updated"))
            {
                JObj o = UpdateFenceLogic.UpdatedRecord((JObj)c["rec"], (JObj)c["eff"],
                                                        ((JArr)c["records"]).Cast<JObj>(), (bool)c["mark_on"], "F-", "STAMP");
                Assert.Equal(Dump(c["out"]), Dump(o));
            }
        }

        [Fact]
        public void ResultNotesMatchPython()
        {
            foreach (JObj c in Cases("tails"))
            {
                int records = c.GetInt("records"), missed = c.GetInt("missed"), failed = c.GetInt("failed");
                string moved = UpdateFenceLogic.MovedNote(records, missed, failed);
                Assert.Equal(U(c["moved"]), moved);
                Assert.Equal(U(c["rebuilt"]), UpdateFenceLogic.RebuiltNote(c.GetInt("survivors"), records, (string)c["why"]));
                Assert.Equal(U(c["moved_tail"]), UpdateFenceLogic.FinishNote(moved, Strs(c["cfg_notes"]), missed, failed));
            }
        }

        [Fact]
        public void SummaryMatchesPython()
        {
            foreach (JObj c in Cases("summary"))
            {
                var results = ((JArr)c["results"]).Cast<JArr>()
                                                  .Select(r => (U(r[0]), U(r[1]), U(r[2]))).ToList();
                Assert.Equal(Strs(c["lines"]), UpdateFenceLogic.SummaryLines(results));
                var alert = (JArr)c["alert"];
                Assert.Equal(U(alert[0]), UpdateFenceLogic.FinishedMessage(results));
                Assert.Equal("Fences updated", alert[1]);
            }
        }

        [Fact]
        public void UpdateFenceMessages()
        {
            Assert.Equal("SUPERSEDED by fence network 7 - the same lines stacked 3 time(s); its 2 post(s) are removed and the record dropped",
                         UpdateFenceLogic.SupersededPlan(7L, 3, 2));
            Assert.Equal("same lines as fence network 7 - 4 stacked post(s) removed, record dropped",
                         UpdateFenceLogic.SupersededNote(7L, 4));
            Assert.Equal("5 -> 6 post(s)", UpdateFenceLogic.NetworkRebuilt(5, 6, 0));
            Assert.Equal("5 -> 6 post(s); 2 point(s) missed the terrain", UpdateFenceLogic.NetworkRebuilt(5, 6, 2));
            Assert.Equal("2001 stations - over the 2000 sanity cap", UpdateFenceLogic.OverCap(2001));
            Assert.Equal("end foundation family 'F : 1' not in the model", UpdateFenceLogic.NotInModel("end foundation", "F : 1"));
            Assert.Equal("! fence 4: panel family **P** is NOT in this model - no panels.", UpdateFenceLogic.MissingPanel(4L, "P"));
        }

        [Fact]
        public void UpdatedNetworkRecord()
        {
            var rec = new JObj { ["id"] = 3L, ["kind"] = "network", ["instances"] = new JArr(), ["x"] = 1L };
            JObj o = UpdateFenceLogic.UpdatedNetwork(rec, new[] { new JObj { ["uid"] = "a" } },
                                                     new[] { ("l1", "Fence A"), ("l2", "") }, "STAMP");
            Assert.Equal("{\"id\": 3, \"instances\": [{\"uid\": \"a\"}], \"kind\": \"network\", " +
                         "\"lines\": [{\"style\": \"Fence A\", \"uid\": \"l1\"}, {\"style\": \"\", \"uid\": \"l2\"}], " +
                         "\"updated\": \"STAMP\", \"x\": 1}", Dump(o));
            Assert.Empty((JArr)rec["instances"]);      // a copy - the old record is untouched
        }

        [Fact]
        public void BoundStylesAndRecordedUids()
        {
            var cfgs = new JObj
            {
                ["A"] = new JObj { ["line_style"] = "Fence A" },
                ["B"] = new JObj { ["line_style"] = "" },
                ["C"] = new JObj { ["line_style"] = "Fence A" },
                ["D"] = new JObj { ["line_style"] = "Impact" },
            };
            Assert.Equal(new[] { "Fence A", "Impact" }, UpdateFenceLogic.BoundStyles(cfgs).OrderBy(s => s, StringComparer.Ordinal));
            var fences = new JArr
            {
                new JObj { ["kind"] = "network", ["lines"] = new JArr { new JObj { ["uid"] = "n1" }, new JObj { ["uid"] = "n2" } } },
                new JObj { ["kind"] = "network" },
                new JObj { ["line_uid"] = "s1" },
                new JObj { ["kind"] = "other" },
            };
            var uids = UpdateFenceLogic.RecordedUids(fences);
            Assert.Equal(4, uids.Count);
            Assert.Contains("n1", uids);
            Assert.Contains("n2", uids);
            Assert.Contains("s1", uids);
            Assert.Contains(null, uids);               // a record without line_uid adds None
        }

        // ------------------------------------------------------------------ Fence Network

        [Fact]
        public void FenceNetworkMatchesPython()
        {
            int hints = 0;
            foreach (JObj c in Cases("network"))
            {
                var raw = (JObj)c["cfgs"];
                var cfgs = new JObj();
                foreach (object k in (JArr)c["cfg_order"]) cfgs[(string)k] = raw[(string)k];
                Dictionary<string, string> bound = FenceNetworkLogic.Bound(cfgs);
                var expBound = (JObj)c["bound"];
                Assert.Equal(expBound.Count, bound.Count);
                foreach (var kv in expBound) Assert.Equal(kv.Value, bound[kv.Key]);

                var styles = new Dictionary<string, int>();
                foreach (var kv in (JObj)c["styles"]) styles[kv.Key] = Convert.ToInt32(kv.Value);
                Assert.Equal((string)c["t_cfg"], FenceNetworkLogic.TerrainConfig(cfgs, styles));
                Assert.Equal((bool)c["links_ok"], FenceNetworkLogic.LinksOk(cfgs));

                List<string> linesTxt = FenceNetworkLogic.PreviewLines(styles, bound, cfgs);
                Assert.Equal(Strs(c["lines_txt"]), linesTxt);
                string hint = FenceNetworkLogic.Hint(styles, bound, cfgs);
                Assert.Equal(U(c["hint"]), hint);
                string prio = FenceNetworkLogic.PriorityText(cfgs);
                Assert.Equal(U(c["prio"]), prio);
                var log = linesTxt.Select(l => "- " + l).ToList();
                if (hint != null)
                {
                    log.Add("! " + hint);
                    hints++;
                }
                log.Add(FenceNetworkLogic.PriorityLine(prio));
                Assert.Equal(Strs(c["log"]), log);
                Assert.Equal(U(c["confirm"]), FenceNetworkLogic.Confirm(linesTxt, hint, prio));

                int placed = c.GetInt("placed");
                long? netId = c["net_id"] == null ? (long?)null : c.GetLong("net_id");
                string done = placed == 0 ? FenceNetworkLogic.NOTHING_PLACED
                                          : FenceNetworkLogic.Done(placed, c.GetInt("missed"), netId);
                Assert.Equal(U(c["done"]), done);
            }
            Assert.True(hints >= 5);
        }

        [Fact]
        public void FenceNetworkRecordAndMessages()
        {
            JObj rec = FenceNetworkLogic.Record("t1", new[] { "t1", "L::t2" }, new[] { ("u1", "Fence A") },
                                                new[] { new JObj { ["uid"] = "p1" } }, "STAMP");
            Assert.Equal("{\"instances\": [{\"uid\": \"p1\"}], \"kind\": \"network\", " +
                         "\"lines\": [{\"style\": \"Fence A\", \"uid\": \"u1\"}], \"terrain_uid\": \"t1\", " +
                         "\"terrain_uids\": [\"t1\", \"L::t2\"], \"updated\": \"STAMP\"}", Dump(rec));
            Assert.Equal("Superseding **fence network 2** - 5 old instance(s) removed.", FenceNetworkLogic.Superseding(2L, 5));
            Assert.Equal("Fence Network stopped:\n\nnothing to model", FenceNetworkLogic.Stopped("nothing to model"));
            Assert.Equal("- terrain from config 'A': AUTO terrain: Topo", FenceNetworkLogic.TerrainNote("A", "AUTO terrain: Topo"));
            Assert.Equal("Recorded as **fence network 9** - change the lines, terrain or configs, then run **Update Fence**.",
                         FenceNetworkLogic.Recorded(9));
        }
    }
}
