using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure part of 03_Fencing.panel/02_UpdateFence.pushbutton/script.py:
    /// what changed in a configuration, whether a fence must be rebuilt, the
    /// per-fence plan, the superseding of stacked network records, the
    /// adoption of new lines, the updated records and the summary.
    /// </summary>
    public static class UpdateFenceLogic
    {
        // ------------------------------------------------------------ record vs config

        /// <summary>_rec_post: the record's post (older records called it 'family').</summary>
        public static string RecPost(IDictionary<string, object> rec)
        {
            object p = Py.Get(rec, "post");
            if (!Py.Truthy(p)) p = Py.Get(rec, "family");
            return Py.Truthy(p) ? Py.Str(p) : "";
        }

        /// <summary>str(rec.get(key) or "")</summary>
        private static string RecStr(IDictionary<string, object> rec, string key)
        {
            object v = Py.Get(rec, key);
            return Py.Truthy(v) ? Py.Str(v) : "";
        }

        /// <summary>_rec_cfg: the record's snapshot in config shape, for Fence.EndFamilies.</summary>
        public static JObj RecCfg(IDictionary<string, object> rec)
        {
            object sameEnds = Py.Get(rec, "same_ends", (object)true);
            return new JObj
            {
                ["post"] = RecPost(rec),
                ["foundation"] = RecStr(rec, "foundation"),
                ["same_ends"] = Py.Truthy(sameEnds),
                ["same_end_posts"] = Py.Get(rec, "same_end_posts", sameEnds),
                ["same_end_foundations"] = Py.Get(rec, "same_end_foundations", sameEnds),
                ["end_post"] = RecStr(rec, "end_post"),
                ["end_foundation"] = RecStr(rec, "end_foundation"),
            };
        }

        private static string EffStr(IDictionary<string, object> eff, string key)
        {
            return Py.Str(eff[key]);
        }

        /// <summary>float(rec.get(key) or 0.0) - raises like float() on text that is no number.</summary>
        private static double RecFloat(IDictionary<string, object> rec, string key)
        {
            object v = Py.Get(rec, key);
            return Py.Float(Py.Truthy(v) ? v : (object)0.0);
        }

        /// <summary>_config_notes: what changed in the config since this fence was placed.</summary>
        public static List<string> ConfigNotes(IDictionary<string, object> rec, IDictionary<string, object> eff,
                                               bool markOn, string markPrefix)
        {
            var notes = new List<string>();
            double effSpacing = Py.Float(eff["spacing_mm"]);
            try
            {
                if (Math.Abs(RecFloat(rec, "spacing_mm") - effSpacing) > 1e-6)
                    notes.Add(Py.Fmt("spacing {:g} -> {:g} mm", RecFloat(rec, "spacing_mm"), effSpacing));
            }
            catch (Exception) { }
            object recEnds = Py.Get(rec, "endpoints", (object)true);
            bool effEnds = Py.Truthy(eff["endpoints"]);
            if (Py.Truthy(recEnds) != effEnds)
                notes.Add(Py.Fmt("endpoints {} -> {}", Py.Truthy(recEnds) ? "on" : "off", effEnds ? "on" : "off"));
            double effRot = Py.Float(eff["rotation_deg"]);
            try
            {
                if (Math.Abs(RecFloat(rec, "rotation_deg") - effRot) > 1e-6)
                    notes.Add(Py.Fmt("rotation {:+g} -> {:+g} deg", RecFloat(rec, "rotation_deg"), effRot));
            }
            catch (Exception) { }
            if (RecPost(rec) != EffStr(eff, "post"))
                notes.Add(Py.Fmt("post '{}' -> '{}'", FenceTools.Or(RecPost(rec), "none"),
                                 FenceTools.Or(eff["post"], "none")));
            if (RecStr(rec, "foundation") != EffStr(eff, "foundation"))
                notes.Add(Py.Fmt("foundation '{}' -> '{}'", FenceTools.Or(Py.Get(rec, "foundation"), "none"),
                                 FenceTools.Or(eff["foundation"], "none")));
            if (RecStr(rec, "panel") != EffStr(eff, "panel"))
                notes.Add(Py.Fmt("panel '{}' -> '{}'", FenceTools.Or(Py.Get(rec, "panel"), "none"),
                                 FenceTools.Or(eff["panel"], "none")));
            if (Py.Truthy(Py.Get(rec, "mark", (object)false)) != markOn || RecStr(rec, "mark_prefix") != markPrefix)
                notes.Add(Py.Fmt("MARK numbering {}{}", markOn ? "on" : "off",
                                 markOn && !string.IsNullOrEmpty(markPrefix) ? Py.Fmt(" (prefix '{}')", markPrefix) : ""));
            if (!Fence.EndFamilies(RecCfg(rec)).Equals(Fence.EndFamilies(eff)))
            {
                var ef = Fence.EndFamilies(eff);
                notes.Add(Py.Fmt("endpoint families -> post '{}' / foundation " +
                                 "'{}'", FenceTools.Or(ef.Post, "none"), FenceTools.Or(ef.Foundation, "none")));
            }
            return notes;
        }

        /// <summary>
        /// _families_changed: a post or foundation swap / add / remove - in-between
        /// OR at the endpoints - always REBUILDS: moving cannot change what stands
        /// at the stations.
        /// </summary>
        public static bool FamiliesChanged(IDictionary<string, object> rec, IDictionary<string, object> eff,
                                           bool markOn, string markPrefix)
        {
            return RecPost(rec) != EffStr(eff, "post") ||
                   RecStr(rec, "foundation") != EffStr(eff, "foundation") ||
                   RecStr(rec, "panel") != EffStr(eff, "panel") ||
                   RecStr(rec, "panel_width_param") != EffStr(eff, "panel_width_param") ||
                   Py.Truthy(Py.Get(rec, "mark", (object)false)) != markOn ||
                   RecStr(rec, "mark_prefix") != markPrefix ||
                   !Fence.EndFamilies(RecCfg(rec)).Equals(Fence.EndFamilies(eff));
        }

        // ------------------------------------------------------------ new lines

        /// <summary>The line styles some configuration is bound to (_bound_styles).</summary>
        public static HashSet<string> BoundStyles(IDictionary<string, object> cfgs)
        {
            var outSet = new HashSet<string>();
            foreach (object c in cfgs.Values)
            {
                object ls = Py.Get((IDictionary<string, object>)c, "line_style");
                if (Py.Truthy(ls)) outSet.Add(Py.Str(ls));
            }
            return outSet;
        }

        /// <summary>The line uids some record already owns (_recorded_uids).</summary>
        public static HashSet<object> RecordedUids(IEnumerable<object> fences)
        {
            var outSet = new HashSet<object>();
            foreach (object o in fences)
            {
                var r0 = (IDictionary<string, object>)o;
                if (PyEq(Py.Get(r0, "kind"), "network"))
                {
                    foreach (var l in FenceTools.Dicts(Py.Get(r0, "lines"))) outSet.Add(Py.Get(l, "uid"));
                }
                else
                {
                    outSet.Add(Py.Get(r0, "line_uid"));
                }
            }
            return outSet;
        }

        /// <summary>
        /// Adopt the free styled lines that TOUCH a network (chains of new lines
        /// join transitively): walks the free lines again and again until a
        /// pass adopts nothing. A line adopted here is added to
        /// <paramref name="claimed"/> and to <paramref name="memberPolys"/>.
        /// Returns the indexes into <paramref name="free"/> in adoption order.
        /// </summary>
        public static List<int> AdoptTouching(IList<(long Id, IList<(double X, double Y, double Z)> Poly)> free,
                                              HashSet<long> claimed,
                                              List<IList<(double X, double Y, double Z)>> memberPolys, double tol)
        {
            var adopted = new List<int>();
            bool changed = true;
            while (changed)
            {
                changed = false;
                for (int i = 0; i < free.Count; i++)
                {
                    if (claimed.Contains(free[i].Id)) continue;
                    foreach (var mp in memberPolys)
                    {
                        if (Fence.PolysTouch(free[i].Poly, mp, tol))
                        {
                            adopted.Add(i);
                            memberPolys.Add(free[i].Poly);
                            claimed.Add(free[i].Id);
                            changed = true;
                            break;
                        }
                    }
                }
            }
            return adopted;
        }

        // ------------------------------------------------------------ plans

        public static string WithNotes(string plan, IList<string> notes)
        {
            return plan + (notes.Count > 0 ? "; " + string.Join("; ", notes) : "");
        }

        public static string GoneLines(int n)
        {
            return Py.Fmt("{} line(s) deleted", n);
        }

        public static string Joining(int n)
        {
            return Py.Fmt("{} NEW line(s) touching the network will JOIN it", n);
        }

        public static string GonePosts(int n)
        {
            return Py.Fmt("{} post(s) deleted by hand", n);
        }

        /// <summary>The plan of a NETWORK record (before its notes).</summary>
        public static string NetworkPlan(bool hasTerrains, int netLines, int survivors)
        {
            if (!hasTerrains)
                return survivors == 0 ? "record will be DROPPED (terrain gone, no posts left)"
                                      : "SKIP - the terrain was deleted";
            if (netLines == 0)
                return survivors == 0 ? "record will be DROPPED (all lines gone, no posts left)"
                                      : "SKIP - every line was deleted";
            if (survivors == 0)
                return "record will be DROPPED - every post was deleted by hand (re-model with Fence Network)";
            return Py.Fmt("REBUILD network: {} line(s), currently {} " +
                          "post(s) - re-solved against the lines, " +
                          "terrain and configs as they are now", netLines, survivors);
        }

        /// <summary>
        /// The plan of a single-line fence (before its notes).
        /// <paramref name="stations"/> is null when the line has no length any
        /// more (the count of the stations otherwise).
        /// </summary>
        public static string FencePlan(bool lineExists, bool hasTerrains, int? stations, int survivors,
                                       bool recHasInstances, bool familiesChanged)
        {
            if (!lineExists)
                return survivors == 0 ? "record will be DROPPED (line gone, no posts left)"
                                      : "SKIP - the line was deleted; re-place with Place New Fence";
            if (!hasTerrains)
                return survivors == 0 ? "record will be DROPPED (terrain gone, no posts left)"
                                      : "SKIP - the terrain was deleted";
            if (stations == null) return "SKIP - the line has no length any more";
            if (survivors == 0 && recHasInstances) return "record will be DROPPED - every post was deleted by hand";
            if (stations.Value == survivors && survivors != 0 && !familiesChanged)
                return Py.Fmt("MOVE {} post(s) onto the current line + terrain", survivors);
            return Py.Fmt("REBUILD: {} post(s) -> {} station(s)", survivors, stations.Value);
        }

        /// <summary>One superseded network row: its index, the index of the row kept, the group's size.</summary>
        public struct Supersede
        {
            public int Row;
            public int Keep;
            public int GroupSize;
        }

        /// <summary>
        /// Overlapping network records = the SAME fence stacked: records sharing
        /// a line uid (transitively) form a group; the NEWEST (largest id - the
        /// first of equals) is kept, the rest are superseded.
        /// <paramref name="netRecs"/> = the network records in row order.
        /// </summary>
        public static List<Supersede> Superseded(IList<IDictionary<string, object>> netRecs)
        {
            var groups = new List<(List<int> Rows, HashSet<object> Uids)>();
            for (int i = 0; i < netRecs.Count; i++)
            {
                var uids = new HashSet<object>(FenceTools.Dicts(Py.Get(netRecs[i], "lines")).Select(l => Py.Get(l, "uid")));
                groups.Add((new List<int> { i }, uids));
            }
            bool changed = true;
            while (changed)
            {
                changed = false;
                for (int i = 0; i < groups.Count; i++)
                {
                    for (int j = i + 1; j < groups.Count; j++)
                    {
                        if (groups[i].Uids.Overlaps(groups[j].Uids))
                        {
                            groups[i].Rows.AddRange(groups[j].Rows);
                            groups[i].Uids.UnionWith(groups[j].Uids);
                            groups.RemoveAt(j);
                            changed = true;
                            break;
                        }
                    }
                    if (changed) break;
                }
            }
            var outList = new List<Supersede>();
            foreach (var g in groups)
            {
                if (g.Rows.Count < 2) continue;
                int keep = Py.MaxBy(g.Rows, r => IdInt(Py.Get(netRecs[r], "id")));
                foreach (int r in g.Rows)
                {
                    if (r == keep) continue;
                    outList.Add(new Supersede { Row = r, Keep = keep, GroupSize = g.Rows.Count });
                }
            }
            return outList;
        }

        /// <summary>int(id or 0)</summary>
        private static long IdInt(object id)
        {
            if (!Py.Truthy(id)) return 0;
            switch (id)
            {
                case long l: return l;
                case int i: return i;
                case double d: return Py.Int(d);
                case bool b: return b ? 1 : 0;
                case string s: return Py.Int(s);
            }
            return Convert.ToInt64(id, Py.Inv);
        }

        /// <summary>
        /// Whether a superseded record can be dropped by its id: not when the
        /// kept record carries the same id (both missing, or both 0), as
        /// dropping that id would take the kept record with it. When the kept
        /// record is rebuilt, its update replaces every record of its id.
        /// </summary>
        public static bool DropSuperseded(object fid, object keepId)
        {
            return !Fence.PyEq(fid, keepId);
        }

        public static string SupersededPlan(object keepId, int groupSize, int survivors)
        {
            return Py.Fmt("SUPERSEDED by fence network {} - the same " +
                          "lines stacked {} time(s); its {} post(s) " +
                          "are removed and the record dropped", keepId, groupSize, survivors);
        }

        // ------------------------------------------------------------ results

        public static string SupersededNote(object keepId, int survivors)
        {
            return Py.Fmt("same lines as fence network {} - " +
                          "{} stacked post(s) removed, record " +
                          "dropped", keepId, survivors);
        }

        public const string NET_DROPPED = "terrain / lines gone and no posts left - record removed";
        public const string NET_SKIPPED = "terrain or every line deleted - re-model with Fence Network";
        public const string NET_POSTS_GONE =
            "every post was deleted by hand - record removed (re-model with Fence Network)";
        public const string FENCE_DROPPED = "line / terrain gone and no posts left - record removed";
        public const string FENCE_SKIPPED = "line / terrain deleted - re-place with Place New Fence";
        public const string NO_LENGTH = "the line has no length any more";
        public const string NO_STATIONS = "no stations on the line as it is now";
        public const string FENCE_POSTS_GONE =
            "every post was deleted by hand - record removed (re-place with Place New Fence)";
        public const string PLACES_NOTHING = "the config places nothing (every family is none)";

        public static string NetworkRebuilt(int survivors, int placed, int missed)
        {
            return Py.Fmt("{} -> {} post(s){}", survivors, placed,
                          missed != 0 ? Py.Fmt("; {} point(s) missed the terrain", missed) : "");
        }

        public static string OverCap(int n)
        {
            return Py.Fmt("{} stations - over the {} sanity cap", n, Fence.MAX_INSTANCES);
        }

        public static string NotInModel(string what, string label)
        {
            return Py.Fmt("{} family '{}' not in the model", what, label);
        }

        public static string MissingPanel(object fid, object panel)
        {
            return Py.Fmt("! fence {}: panel family **{}** is NOT in this model - no panels.", fid, panel);
        }

        public static string MovedNote(int records, int missed, int failed)
        {
            return Py.Fmt("{} post(s) re-draped", records - missed - failed);
        }

        public static string RebuiltNote(int survivors, int records, string why)
        {
            string note = Py.Fmt("{} -> {} post(s)", survivors, records);
            if (!string.IsNullOrEmpty(why)) note += Py.Fmt("; first failure: {}", why);
            return note;
        }

        /// <summary>The tail every moved / rebuilt fence's note gets.</summary>
        public static string FinishNote(string note, IList<string> cfgNotes, int missed, int failed)
        {
            if (cfgNotes.Count > 0) note += "; config change applied: " + string.Join(", ", cfgNotes);
            if (missed != 0) note += Py.Fmt("; {} station(s) missed the terrain", missed);
            if (failed != 0) note += Py.Fmt("; {} failed", failed);
            return note;
        }

        /// <summary>The single-fence record written back after the update.</summary>
        public static JObj UpdatedRecord(IDictionary<string, object> rec, IDictionary<string, object> eff,
                                         IEnumerable<JObj> records, bool markOn, string markPrefix, string stamp)
        {
            var o = new JObj(rec);
            o["instances"] = new JArr(records.Cast<object>());
            o["spacing_mm"] = eff["spacing_mm"];
            o["endpoints"] = eff["endpoints"];
            o["rotation_deg"] = eff["rotation_deg"];
            o["post"] = eff["post"];
            o["family"] = eff["post"];
            o["foundation"] = eff["foundation"];
            // eff["same_end_posts"] and eff["same_end_foundations"]
            o["same_ends"] = Py.Truthy(eff["same_end_posts"]) ? eff["same_end_foundations"] : eff["same_end_posts"];
            o["same_end_posts"] = eff["same_end_posts"];
            o["same_end_foundations"] = eff["same_end_foundations"];
            o["end_post"] = eff["end_post"];
            o["end_foundation"] = eff["end_foundation"];
            o["panel"] = eff["panel"];
            o["panel_width_param"] = eff["panel_width_param"];
            o["easting_param"] = eff["easting_param"];
            o["northing_param"] = eff["northing_param"];
            foreach (string k in Fence.DIM_KEYS) o[k] = eff[k];
            o["mark"] = markOn;
            o["mark_prefix"] = markPrefix;
            o["updated"] = stamp;
            return o;
        }

        /// <summary>The network record written back after a rebuild.</summary>
        public static JObj UpdatedNetwork(IDictionary<string, object> rec, IEnumerable<JObj> records,
                                          IEnumerable<(string Uid, string Style)> lines, string stamp)
        {
            var o = new JObj(rec);
            o["instances"] = new JArr(records.Cast<object>());
            o["lines"] = new JArr(lines.Select(l => (object)new JObj { ["uid"] = l.Uid, ["style"] = l.Style }));
            o["updated"] = stamp;
            return o;
        }

        // ------------------------------------------------------------ summary

        /// <summary>sorted(counts.items()) of the actions.</summary>
        private static List<KeyValuePair<string, int>> Counts(IEnumerable<(string Label, string Action, string Note)> results)
        {
            var counts = new Dictionary<string, int>();
            foreach (var r in results) counts[r.Action] = (counts.TryGetValue(r.Action, out int c) ? c : 0) + 1;
            return Py.Sorted(counts.ToList(), kv => kv.Key);
        }

        /// <summary>The report's summary table and count line.</summary>
        public static List<string> SummaryLines(IList<(string Label, string Action, string Note)> results)
        {
            var lines = new List<string> { "#### Summary", "| fence | action | notes |", "|---|---|---|" };
            foreach (var r in results)
                lines.Add(Py.Fmt("| {} | **{}** | {} |", r.Label, r.Action, string.IsNullOrEmpty(r.Note) ? "-" : r.Note));
            lines.Add("- " + string.Join(", ", Counts(results).Select(kv => Py.Fmt("{}: **{}**", kv.Key, kv.Value))));
            return lines;
        }

        /// <summary>The closing alert's text (titled "Fences updated").</summary>
        public static string FinishedMessage(IList<(string Label, string Action, string Note)> results)
        {
            return "Update Fence finished:\n" +
                   string.Join("\n", Counts(results).Select(kv => Py.Fmt("  {}: {}", kv.Key, kv.Value))) +
                   "\n\nDetails are in the pyMEP report.";
        }

        public const string NONE_RECORDED_LOG = "No fences recorded for this model yet.";
        public const string NONE_RECORDED =
            "No fences recorded for this model yet - place one with Place New Fence first.";

        /// <summary>Python == on two JSON values (a string never equals a number).</summary>
        private static bool PyEq(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            return a.Equals(b);
        }
    }
}
