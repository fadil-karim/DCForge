using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure part of 03_Fencing.panel/01_PlaceNewFence.pushbutton/script.py:
    /// the dialog's texts and result, the report lines, the messages and the
    /// registry record.
    /// </summary>
    public static class PlaceNewFenceLogic
    {
        /// <summary>sorted(cfgs.keys(), key=lambda s: s.lower()) - the dialog's list.</summary>
        public static List<string> ConfigNames(IDictionary<string, object> cfgs)
        {
            return Py.Sorted(cfgs.Keys.ToList(), s => s.ToLowerInvariant());
        }

        /// <summary>The index the dialog selects: the wanted name when it is a config, else the first.</summary>
        public static int PickIndex(IList<string> names, IDictionary<string, object> cfgs, object want)
        {
            string pick = want is string w && cfgs.ContainsKey(w) ? w : names[0];
            return names.IndexOf(pick);
        }

        /// <summary>The dialog's summary of the picked configuration (on_config_pick).</summary>
        public static string ConfigSummary(IDictionary<string, object> cfg)
        {
            string txt = Py.Fmt("post: {}  |  foundation: {}\n" +
                                "{:g} mm spacing, endpoints {}, rotation " +
                                "{:+g}\u00b0",
                                FenceTools.Or(cfg["post"], "none"),
                                FenceTools.Or(cfg["foundation"], "none"),
                                cfg["spacing_mm"],
                                Py.Truthy(cfg["endpoints"]) ? "ON" : "off",
                                cfg["rotation_deg"]);
            if (Py.Truthy(cfg["panel"]))
                txt += Py.Fmt("\npanel: {}", cfg["panel"]);
            if (!Py.Truthy(cfg["same_end_posts"]))
                txt += Py.Fmt("\nENDPOINTS get post: {}", FenceTools.Or(cfg["end_post"], "none"));
            if (!Py.Truthy(cfg["same_end_foundations"]))
                txt += Py.Fmt("\nENDPOINTS get foundation: {}", FenceTools.Or(cfg["end_foundation"], "none"));
            return txt;
        }

        public const string PICK_CONFIG = "Pick a configuration.";

        public const string PLACES_NOTHING =
            "This configuration places NOTHING - give it a post " +
            "or a foundation with the Fence Configs button.";

        /// <summary>The dialog's result dict (on_go) for the picked configuration.</summary>
        public static JObj DialogResult(IDictionary<string, object> cfg, string justify, string configName)
        {
            var dims = new JObj();
            foreach (string k in Fence.DIM_KEYS) dims[k] = cfg[k];
            return new JObj
            {
                ["spacing_mm"] = cfg["spacing_mm"],
                ["endpoints"] = cfg["endpoints"],
                ["rotation_deg"] = cfg["rotation_deg"],
                ["post"] = cfg["post"],
                ["foundation"] = cfg["foundation"],
                ["same_ends"] = cfg["same_ends"],
                ["same_end_posts"] = cfg["same_end_posts"],
                ["same_end_foundations"] = cfg["same_end_foundations"],
                ["end_post"] = cfg["end_post"],
                ["end_foundation"] = cfg["end_foundation"],
                ["panel"] = cfg["panel"],
                ["panel_width_param"] = cfg["panel_width_param"],
                ["easting_param"] = cfg["easting_param"],
                ["northing_param"] = cfg["northing_param"],
                ["terrain_mode"] = cfg["terrain_mode"],
                ["terrains"] = cfg["terrains"],
                ["align_to"] = FenceTools.Or(Py.Get(cfg, "align_to"), Fence.ALIGN_TOPO),
                ["floor_type"] = FenceTools.Or(Py.Get(cfg, "floor_type"), ""),
                ["link_terrain"] = Py.Truthy(Py.Get(cfg, "link_terrain")),
                ["justify"] = justify,
                ["dims"] = dims,
                ["config"] = configName,
            };
        }

        /// <summary>The "Config ..." report line after the dialog.</summary>
        public static string ConfigLine(IDictionary<string, object> opt)
        {
            bool sameAll = Py.Truthy(opt["same_end_posts"]) && Py.Truthy(opt["same_end_foundations"]);
            return Py.Fmt("Config **{}**: post **{}**, foundation **{}**, spacing " +
                          "**{:g} mm**, justification **{}**, endpoints **{}**, " +
                          "rotation **{:+g} deg**{}.",
                          opt["config"], FenceTools.Or(opt["post"], "none"),
                          FenceTools.Or(opt["foundation"], "none"), opt["spacing_mm"],
                          opt["justify"], Py.Truthy(opt["endpoints"]) ? "on" : "off",
                          opt["rotation_deg"],
                          sameAll ? "" : Py.Fmt("; ENDPOINTS: post {} / foundation {}",
                                                FenceTools.Or(opt["end_post"], "none"),
                                                FenceTools.Or(opt["end_foundation"], "none")));
        }

        /// <summary>The 'family not in this model' report line and alert of _resolve.</summary>
        public static (string Log, string Alert) MissingFamily(string what, string label)
        {
            return (Py.Fmt("! {} family **{}** is NOT in this model.", what, label),
                    Py.Fmt("The {} family '{}' is not in this model - " +
                           "load it or edit the configuration.", what, label));
        }

        public static string MissingPanel(object panel)
        {
            return Py.Fmt("! panel family **{}** is NOT in this model - no panels.", panel);
        }

        public static string LineLine(long lineId, double length, bool closed)
        {
            return Py.Fmt("Line **{}**: **{:.3f} m** along its length{}.",
                          lineId, length * 0.3048, closed ? ", CLOSED loop" : "");
        }

        public static string NoStations(object spacingMm, double length)
        {
            return Py.Fmt("No stations to place - spacing {} mm on a " +
                          "{:.3f} m line with endpoints off leaves " +
                          "nothing.", spacingMm, length * 0.3048);
        }

        public static string OverCap(int n, object spacingMm, double length)
        {
            return Py.Fmt("{} instances would be placed - more than the " +
                          "{} sanity cap. Check the spacing ({} mm on a " +
                          "{:.1f} m line).", n, Fence.MAX_INSTANCES, spacingMm, length * 0.3048);
        }

        public static string MissedLine(IList<double> missed)
        {
            string shown = string.Join(", ", Py.Slice(missed, null, 12).Select(d => Py.Fmt("{:.1f} m", d * 0.3048)));
            return Py.Fmt("! **{}** station(s) had NO terrain hit (the line runs " +
                          "off the terrain?): {}", missed.Count, shown + (missed.Count > 12 ? " ..." : ""));
        }

        public static string FailedLine(int failed, string why)
        {
            return Py.Fmt("! **{}** placement(s) failed ({})",
                          failed, string.IsNullOrEmpty(why) ? "family not placeable by point + level?" : why);
        }

        /// <summary>
        /// The registry record of a placed fence. <paramref name="hasPost"/>,
        /// <paramref name="hasFoundation"/>, <paramref name="hasPanel"/>: whether
        /// that family was found in the model (an unfound one records "").
        /// </summary>
        public static JObj Record(IDictionary<string, object> opt, string lineUid, IList<string> terrainUids,
                                  bool hasPost, bool hasFoundation, bool hasPanel, bool markOn, string markPrefix,
                                  IEnumerable<JObj> instances, string stamp)
        {
            var rec = new JObj
            {
                ["line_uid"] = lineUid,
                ["terrain_uid"] = terrainUids[0],
                ["terrain_uids"] = new JArr(terrainUids.Cast<object>()),
                ["family"] = hasPost ? opt["post"] : "",
                ["spacing_mm"] = opt["spacing_mm"],
                ["endpoints"] = opt["endpoints"],
                ["rotation_deg"] = opt["rotation_deg"],
                ["post"] = hasPost ? opt["post"] : "",
                ["foundation"] = hasFoundation ? opt["foundation"] : "",
                ["same_ends"] = opt["same_ends"],
                ["same_end_posts"] = opt["same_end_posts"],
                ["same_end_foundations"] = opt["same_end_foundations"],
                ["end_post"] = opt["end_post"],
                ["end_foundation"] = opt["end_foundation"],
                ["panel"] = hasPanel ? opt["panel"] : "",
                ["panel_width_param"] = opt["panel_width_param"],
                ["easting_param"] = opt["easting_param"],
                ["northing_param"] = opt["northing_param"],
                ["mark"] = markOn,
                ["mark_prefix"] = markPrefix,
                ["justify"] = opt["justify"],
                ["config"] = opt["config"],
                ["instances"] = new JArr(instances.Cast<object>()),
                ["updated"] = stamp,
            };
            object dimsObj = Py.Get(opt, "dims");
            var dims = Py.Truthy(dimsObj) ? (IDictionary<string, object>)dimsObj : new Dictionary<string, object>();
            foreach (string k in Fence.DIM_KEYS) rec[k] = Py.Get(dims, k, (object)"");
            return rec;
        }

        public static string Recorded(long fenceId)
        {
            return Py.Fmt("Recorded as **fence {}** - move the line, reshape " +
                          "the terrain or edit the config, then run **Update " +
                          "Fence**.", fenceId);
        }

        public static string NothingPlaced(string viewName)
        {
            return Py.Fmt("Nothing placed - no terrain hits under the " +
                          "line. Check the terrain is visible in the 3D " +
                          "view used for ray-casting ('{}') and the line " +
                          "runs above it.", viewName);
        }

        public static string Done(int placed, int missed, int failed, long? fenceId)
        {
            return Py.Fmt("Fence done: {} instance(s) placed{}{}{}.",
                          placed,
                          missed != 0 ? Py.Fmt(", {} station(s) missed the terrain", missed) : "",
                          failed != 0 ? Py.Fmt(", {} failed", failed) : "",
                          fenceId.HasValue && fenceId.Value != 0
                              ? Py.Fmt(" - recorded as fence {} for Update Fence", fenceId.Value)
                              : "");
        }
    }
}
