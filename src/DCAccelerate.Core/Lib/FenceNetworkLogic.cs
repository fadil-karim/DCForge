using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure part of 03_Fencing.panel/03_FenceNetwork.pushbutton/script.py:
    /// the style-to-config mapping, the terrain config, the preview texts, the
    /// confirmation, the messages and the network record.
    /// </summary>
    public static class FenceNetworkLogic
    {
        public const string NOT_BOUND_LOG = "No configuration is bound to a line style.";

        public const string NOT_BOUND =
            "No fence configuration is bound to a LINE " +
            "STYLE yet - open Fence Configs and set the " +
            "line style, spacing and priority on the " +
            "configurations first.";

        public const string PICK_PROMPT =
            "Pick the fence LINES - click them or drag a " +
            "selection box, then press ENTER (or hit FINISH)";

        /// <summary>
        /// dict((c["line_style"], n) for n, c in cfgs.items() if c.get("line_style")):
        /// line style -> config name. Two configs on one style: the later one in
        /// the configs' order wins.
        /// </summary>
        public static Dictionary<string, string> Bound(IDictionary<string, object> cfgs)
        {
            var bound = new Dictionary<string, string>();
            foreach (var kv in cfgs)
            {
                var c = (IDictionary<string, object>)kv.Value;
                if (Py.Truthy(Py.Get(c, "line_style"))) bound[Py.Str(c["line_style"])] = kv.Key;
            }
            return bound;
        }

        private static IDictionary<string, object> Cfg(IDictionary<string, object> cfgs, string name)
        {
            return (IDictionary<string, object>)cfgs[name];
        }

        private static bool StyleIn(object style, IDictionary<string, int> styles)
        {
            return style is string s && styles.ContainsKey(s);
        }

        /// <summary>The highest-priority config bound to a style some picked line carries (it decides the terrain), or null.</summary>
        public static string TerrainConfig(IDictionary<string, object> cfgs, IDictionary<string, int> styles)
        {
            foreach (string n in Fence.PriorityOrder(cfgs))
            {
                if (StyleIn(Py.Get(Cfg(cfgs, n), "line_style"), styles)) return n;
            }
            return null;
        }

        public static string TerrainNote(string cfgName, string note)
        {
            return Py.Fmt("- terrain from config '{}': {}", cfgName, note);
        }

        /// <summary>any(bool(c.get("link_terrain")) for c in cfgs.values())</summary>
        public static bool LinksOk(IDictionary<string, object> cfgs)
        {
            return cfgs.Values.Any(c => Py.Truthy(Py.Get((IDictionary<string, object>)c, "link_terrain")));
        }

        /// <summary>The mapping preview: one line per picked style, sorted.</summary>
        public static List<string> PreviewLines(IDictionary<string, int> styles, IDictionary<string, string> bound,
                                                IDictionary<string, object> cfgs)
        {
            var linesTxt = new List<string>();
            foreach (string st in Py.Sorted(styles.Keys.ToList()))
            {
                string cfgName = Py.Get(bound, st);
                object shown = FenceTools.Or(st, "?");
                if (!string.IsNullOrEmpty(cfgName))
                {
                    var c = Cfg(cfgs, cfgName);
                    linesTxt.Add(Py.Fmt("'{}' x{} -> {} ({:g} mm spacing, prio {}, end " +
                                        "fnd: {})",
                                        shown, styles[st], cfgName, c["spacing_mm"],
                                        c["priority"], FenceTools.Or(Fence.EndFamilies(c).Foundation, "none")));
                }
                else
                {
                    linesTxt.Add(Py.Fmt("'{}' x{} -> NO CONFIG - will be " +
                                        "skipped", shown, styles[st]));
                }
            }
            return linesTxt;
        }

        /// <summary>
        /// A skipped style next to a config bound to a style NO picked line
        /// carries is almost always a RENAMED line style: the hint, or null.
        /// </summary>
        public static string Hint(IDictionary<string, int> styles, IDictionary<string, string> bound,
                                  IDictionary<string, object> cfgs)
        {
            if (!styles.Keys.Any(st => !bound.ContainsKey(st))) return null;
            var idle = new List<(string Name, object Style)>();
            foreach (string n in Py.Sorted(cfgs.Keys.ToList()))
            {
                object ls = Py.Get(Cfg(cfgs, n), "line_style");
                if (Py.Truthy(ls) && !StyleIn(ls, styles)) idle.Add((n, ls));
            }
            if (idle.Count == 0) return null;
            return Py.Fmt("{} - if a line style was RENAMED in the " +
                          "model, open Fence Configs, Edit the " +
                          "configuration and re-pick its line " +
                          "style.",
                          string.Join("; ", idle.Select(i => Py.Fmt("config '{}' is bound to '{}', which " +
                                                                     "NO picked line uses", i.Name, i.Style))));
        }

        /// <summary>The priority order of the bound configs, top first: "A > B [END-PRIORITY] > ...".</summary>
        public static string PriorityText(IDictionary<string, object> cfgs)
        {
            var order = Fence.PriorityOrder(cfgs).Where(n => Py.Truthy(Py.Get(Cfg(cfgs, n), "line_style")));
            return string.Join(" > ", order.Select(
                n => Py.Fmt("{}{}", n, Py.Truthy(Py.Get(Cfg(cfgs, n), "end_priority")) ? " [END-PRIORITY]" : "")));
        }

        public static string PriorityLine(string prioTxt)
        {
            return Py.Fmt("Priority (top wins corners): **{}**", prioTxt);
        }

        /// <summary>The Yes / No question before anything is modelled.</summary>
        public static string Confirm(IList<string> linesTxt, string hint, string prioTxt)
        {
            return Py.Fmt("Model the fence network?\n\n{}{}\n\nPriority (first " +
                          "wins corners): {}\n\nEvery intersection of the lines " +
                          "is a corner - the winner's END post stands there; " +
                          "END-PRIORITY configs make other terminating lines set " +
                          "their own end post right next to it (touching " +
                          "circles).",
                          string.Join("\n", linesTxt),
                          hint != null ? Py.Fmt("\n\n! {}", hint) : "",
                          prioTxt);
        }

        public static string Superseding(object id, int gone)
        {
            return Py.Fmt("Superseding **fence network {}** - {} old " +
                          "instance(s) removed.", id, gone);
        }

        public static string Stopped(string why)
        {
            return Py.Fmt("Fence Network stopped:\n\n{}", why);
        }

        /// <summary>The network's registry record.</summary>
        public static JObj Record(string terrainUid, IEnumerable<string> terrainUids,
                                  IEnumerable<(string Uid, string Style)> lines, IEnumerable<JObj> records, string stamp)
        {
            return new JObj
            {
                ["kind"] = "network",
                ["terrain_uid"] = terrainUid,
                ["terrain_uids"] = new JArr(terrainUids.Cast<object>()),
                ["lines"] = new JArr(lines.Select(l => (object)new JObj { ["uid"] = l.Uid, ["style"] = l.Style })),
                ["instances"] = new JArr(records.Cast<object>()),
                ["updated"] = stamp,
            };
        }

        public static string Recorded(long netId)
        {
            return Py.Fmt("Recorded as **fence network {}** - change the " +
                          "lines, terrain or configs, then run **Update " +
                          "Fence**.", netId);
        }

        public const string NOTHING_PLACED =
            "Nothing placed - see the pyMEP report (line " +
            "styles unmapped, families missing, or no " +
            "terrain hits).";

        public static string Done(int placed, int missed, long? netId)
        {
            return Py.Fmt("Fence network done: {} instance(s) placed{}" +
                          "{}.",
                          placed,
                          missed != 0 ? Py.Fmt(", {} point(s) missed the terrain", missed) : "",
                          netId.HasValue && netId.Value != 0
                              ? Py.Fmt(" - recorded as network {} for Update Fence", netId.Value)
                              : "");
        }
    }
}
