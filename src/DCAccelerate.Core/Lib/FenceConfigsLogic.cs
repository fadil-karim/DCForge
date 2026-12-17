using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure parts of Fencing > Fence Configs (port of the module-level
    /// helpers and the plain-data logic of the two windows in
    /// 03_Fencing.panel/00_FenceConfigs.pushbutton/script.py): the list row
    /// text, the info line, the editor's Save checks and result, and what
    /// the list does with that result. The windows
    /// (src/DCAccelerate/UI/FenceConfigsWindow, FenceConfigEditWindow) call these.
    /// </summary>
    public static class FenceConfigsLogic
    {
        public const string NONE_LABEL = "(none)";

        /// <summary>RED tool tip of a family / size / style pick that is not in this model.</summary>
        public const string NOT_IN_MODEL_REPICK = "NOT in this model (renamed or deleted?) - re-pick";

        /// <summary>RED tool tip of a stored terrain name that is not in this model.</summary>
        public const string NOT_IN_MODEL = "NOT in this model (renamed or deleted?)";

        private static object Get(IDictionary<string, object> d, string key, object dflt = null)
        {
            object v;
            if (d != null && key != null && d.TryGetValue(key, out v)) return v;
            return dflt;
        }

        /// <summary>d[key] - KeyError when missing, like the Python subscripts.</summary>
        private static object Item(IDictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v)) return v;
            throw new KeyError(key);
        }

        /// <summary>v or dflt, as text.</summary>
        private static string OrText(object v, string dflt)
        {
            return Py.Truthy(v) ? Py.Str(v) : dflt;
        }

        /// <summary>Python int(v) of a stored number (long, float, bool or digit text).</summary>
        private static long IntObj(object v)
        {
            if (v is bool) return (bool)v ? 1L : 0L;
            if (v is long) return (long)v;
            if (v is int) return (int)v;
            if (v is double) return checked((long)Math.Truncate((double)v));
            if (v is float) return checked((long)Math.Truncate((float)v));
            var s = v as string;
            if (s != null) return Py.Int(s);
            return Convert.ToInt64(v, Py.Inv);
        }

        // =================================================================
        // the list window
        // =================================================================

        /// <summary>
        /// _row_text: one configuration as a list row. <paramref name="styleNames"/>
        /// = the line styles of this model (null = do not check); a NET line
        /// style missing from it is flagged.
        /// </summary>
        public static string RowText(string name, IDictionary<string, object> cfg, ICollection<string> styleNames = null)
        {
            string txt = Py.Fmt("{}  \u2014  {:g} mm, ends {}, rot {:+g}\u00b0  |  post: {}  |  fnd: {}",
                                 name, Item(cfg, "spacing_mm"),
                                 Py.Truthy(Item(cfg, "endpoints")) ? "ON" : "off",
                                 Item(cfg, "rotation_deg"),
                                 OrText(Item(cfg, "post"), "none"),
                                 OrText(Item(cfg, "foundation"), "none"));
            if (!Py.Truthy(Get(cfg, "same_end_posts", Get(cfg, "same_ends", true))))
                txt += Py.Fmt("  |  END post: {}", OrText(Item(cfg, "end_post"), "none"));
            if (!Py.Truthy(Get(cfg, "same_end_foundations", Get(cfg, "same_ends", true))))
                txt += Py.Fmt("  |  END fnd: {}", OrText(Item(cfg, "end_foundation"), "none"));
            if (Py.Truthy(Get(cfg, "panel")))
                txt += Py.Fmt("  |  panel: {}", Get(cfg, "panel"));
            if (Get(cfg, "align_to") as string == Fence.ALIGN_FLOORS)
            {
                txt += Py.Fmt("  |  align: floors '{}'", OrText(Get(cfg, "floor_type"), "?"));
            }
            else if (Get(cfg, "terrain_mode") as string == Fence.TERRAIN_PICK)
            {
                txt += "  |  topo: pick at run";
            }
            else if (Get(cfg, "terrain_mode") as string == Fence.TERRAIN_NAMED)
            {
                var names = new List<string>();
                object terr = Get(cfg, "terrains");
                if (Py.Truthy(terr))
                {
                    foreach (object t in (IEnumerable)terr) names.Add(Py.Str(t));
                }
                string joined = string.Join(", ", names);
                txt += Py.Fmt("  |  topo: {}", joined.Length > 0 ? joined : "?");
            }
            if (Py.Truthy(Get(cfg, "link_terrain")))
                txt += " +links";
            if (Py.Truthy(Get(cfg, "line_style")))
            {
                string style = Py.Str(Item(cfg, "line_style"));
                bool stale = styleNames != null && !styleNames.Contains(style);
                txt += Py.Fmt("  |  NET: '{}'{}{}", style,
                              Py.Truthy(Get(cfg, "end_priority")) ? " END-PRIORITY" : "",
                              stale ? "  !! style NOT in the model (renamed?) - Edit and re-pick" : "");
            }
            return txt;
        }

        /// <summary>One list row: "1.  &lt;row text&gt;" for index 0.</summary>
        public static string ListRow(int index, string rowText)
        {
            return Py.Fmt("{}.  {}", index + 1, rowText);
        }

        /// <summary>The info line above the list (count + the MARK numbering state).</summary>
        public static string InfoText(int count, bool markOn, string prefix)
        {
            string mark = "";
            if (markOn)
                mark = Py.Fmt("  MARK numbering ON{}.",
                              !string.IsNullOrEmpty(prefix) ? Py.Fmt(" - prefix '{}'", prefix) : "");
            return Py.Fmt("{} configuration(s), top wins corner posts in Fence Network.{}", count, mark);
        }

        /// <summary>The name the list should select after a refill: the wanted one when it exists, else the first.</summary>
        public static string PickAfterFill(IDictionary<string, object> cfgs, IList<string> names, string want)
        {
            return want != null && cfgs.ContainsKey(want) ? want : names[0];
        }

        /// <summary>Add new: "New config", else "New config 2", "New config 3" ... - the first free name.</summary>
        public static string NewConfigName(IDictionary<string, object> cfgs)
        {
            int n = 2;
            string name = "New config";
            while (cfgs.ContainsKey(name))
            {
                name = Py.Fmt("New config {}", n);
                n += 1;
            }
            return name;
        }

        /// <summary>An edit keeps its place in the list: int(cfg.get("priority") or 99).</summary>
        public static long EditPriority(IDictionary<string, object> cfg)
        {
            object p = Get(cfg, "priority");
            return Py.Truthy(p) ? IntObj(p) : 99L;
        }

        /// <summary>A new configuration joins at the bottom: 1 + the largest priority there is (0 when none).</summary>
        public static long NewPriority(IDictionary<string, object> cfgsNow)
        {
            long best = 0;
            foreach (var kv in cfgsNow)
            {
                object p = Get(kv.Value as IDictionary<string, object>, "priority");
                long v = Py.Truthy(p) ? IntObj(p) : 0L;
                if (v > best) best = v;
            }
            return 1 + best;
        }

        /// <summary>
        /// Move up / Move down: the list order with rows i and i + delta
        /// swapped, or null when the move would leave the list (or nothing is
        /// selected).
        /// </summary>
        public static List<string> MovedOrder(IList<string> names, int i, int delta)
        {
            int j = i + delta;
            if (i < 0 || j < 0 || j >= names.Count) return null;
            var order = new List<string>(names);
            string tmp = order[i];
            order[i] = order[j];
            order[j] = tmp;
            return order;
        }

        /// <summary>
        /// _run_editor after Save: store the editor's result (renaming when
        /// the name changed on an edit). The priority comes from the LIST: an
        /// edit keeps its place, a new configuration joins at the bottom.
        /// Returns the ValueError text the list shows, or null when stored.
        /// </summary>
        public static string StoreResult(IDictionary<string, object> settings, EditResult r, string name,
                                         IDictionary<string, object> cfg, bool editing)
        {
            long prio = editing ? EditPriority(cfg) : NewPriority(Fence.GetConfigs(settings));
            try
            {
                Fence.UpsertConfig(settings, r.Name, r.Spacing, r.Endpoints, r.Rotation, r.Foundation, r.Post,
                                   r.SameEnds, r.EndPost, r.EndFoundation, r.LineStyle, prio, r.EndPriority,
                                   r.Panel, r.PanelWidthParam, r.EastingParam, r.NorthingParam, r.TerrainMode,
                                   r.Terrains, r.SameEndPosts, r.SameEndFoundations, r.Dims,
                                   alignTo: r.AlignTo, floorType: r.FloorType, linkTerrain: r.LinkTerrain);
            }
            catch (ValueError ex)
            {
                return ex.Message;
            }
            if (editing && !string.IsNullOrEmpty(name) && r.Name != name)
                Fence.DeleteConfig(settings, name);
            return null;
        }

        // =================================================================
        // the editor: pickers
        // =================================================================

        /// <summary>_picked: the combo's label, "" for '(none)' or no pick.</summary>
        public static string Picked(object selectedItem)
        {
            string lbl = Py.Truthy(selectedItem) ? Py.Str(selectedItem) : NONE_LABEL;
            return lbl == NONE_LABEL ? "" : lbl;
        }

        /// <summary>_fill_pick's items: '(none)' first, then the labels containing the needle (case-insensitive).</summary>
        public static List<string> PickItems(IEnumerable<string> labels, string needle)
        {
            var items = new List<string> { NONE_LABEL };
            needle = Py.Strip(needle ?? "").ToLowerInvariant();
            foreach (string lbl in labels)
            {
                if (needle.Length > 0 && !Py.In(needle, lbl.ToLowerInvariant())) continue;
                items.Add(lbl);
            }
            return items;
        }

        /// <summary>
        /// _apply_search's new pick in the filtered items: the previous pick
        /// wins whenever it still matches, then the last real pick, then the
        /// first real match ('(none)' sits at index 0) - or '(none)' for an
        /// empty filter.
        /// </summary>
        public static int SearchIndex(IList<string> items, string current, string last, string needle)
        {
            foreach (string cand in new[] { current, last })
            {
                if (string.IsNullOrEmpty(cand)) continue;
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i] == cand) return i;
                }
            }
            return (!string.IsNullOrEmpty(needle) && items.Count > 1) ? 1 : 0;
        }

        /// <summary>_tint_known: true (RED) when the pick is a real label that is not in this model.</summary>
        public static bool IsUnknownPick(object selectedItem, ICollection<string> labels)
        {
            return selectedItem != null && Py.Str(selectedItem) != NONE_LABEL
                   && !labels.Contains(Py.Str(selectedItem));
        }

        // =================================================================
        // the editor: terrain + floor type lists
        // =================================================================

        /// <summary>The terrain names listed: the model's, then stored names the model lacks (kept, shown RED).</summary>
        public static List<string> TerrainLabels(IList<string> modelLabels, IEnumerable<string> stored)
        {
            var outList = new List<string>(modelLabels);
            foreach (string n in stored)
            {
                if (!modelLabels.Contains(n)) outList.Add(n);
            }
            return outList;
        }

        /// <summary>The stored terrain names of a configuration: list(cfg.get("terrains") or []).</summary>
        public static List<string> StoredTerrains(IDictionary<string, object> cfg)
        {
            var outList = new List<string>();
            object terr = Get(cfg, "terrains");
            if (Py.Truthy(terr))
            {
                foreach (object t in (IEnumerable)terr) outList.Add(Py.Str(t));
            }
            return outList;
        }

        /// <summary>The terrain labels a filter shows (case-insensitive substring; empty = all).</summary>
        public static List<string> TerrainItems(IEnumerable<string> labels, string needle)
        {
            needle = Py.Strip(needle ?? "").ToLowerInvariant();
            var outList = new List<string>();
            foreach (string lbl in labels)
            {
                if (needle.Length > 0 && !Py.In(needle, lbl.ToLowerInvariant())) continue;
                outList.Add(lbl);
            }
            return outList;
        }

        /// <summary>
        /// on_terrain_pick: ticks made through any filter accumulate,
        /// unticking only drops what is visible - (sel - visible) | picked.
        /// </summary>
        public static HashSet<string> TerrainSelection(IEnumerable<string> sel, IEnumerable<string> visible,
                                                       IEnumerable<string> picked)
        {
            var outSet = new HashSet<string>(sel);
            outSet.ExceptWith(visible);
            outSet.UnionWith(picked);
            return outSet;
        }

        /// <summary>The ALIGN TO FLOORS dropdown: the model's floor types, plus the stored one when the model lacks it.</summary>
        public static List<string> FloorTypeItems(IEnumerable<string> floorLabels, string stored)
        {
            var all = new List<string>(floorLabels);
            if (!string.IsNullOrEmpty(stored) && !all.Contains(stored)) all.Add(stored);
            return all;
        }

        /// <summary>The terrain mode the editor opens on (anything but pick / named is AUTO).</summary>
        public static string EditorTerrainMode(IDictionary<string, object> cfg)
        {
            object m = Get(cfg, "terrain_mode");
            return Py.Truthy(m) ? Py.Str(m) : Fence.TERRAIN_AUTO;
        }

        /// <summary>str(cfg.get("align_to") or "") == ALIGN_FLOORS.</summary>
        public static bool EditorAlignFloors(IDictionary<string, object> cfg)
        {
            return OrText(Get(cfg, "align_to"), "") == Fence.ALIGN_FLOORS;
        }

        // =================================================================
        // the editor: Save
        // =================================================================

        /// <summary>What the editor's fields hold when Save is pressed (texts raw, picks as labels).</summary>
        public sealed class EditFields
        {
            public string Name = "";
            public string SpacingText = "";
            public string RotationText = "";
            public bool Endpoints;
            public string Post = "";
            public string Foundation = "";
            public bool SamePosts;
            public bool SameFnds;
            public string EndPost = "";
            public string EndFoundation = "";
            public bool TerrainAuto;
            public bool TerrainNamed;
            public IList<string> TerrainLabels = new List<string>();
            public ICollection<string> TerrainSelection = new HashSet<string>();
            public bool AlignFloors;
            public object FloorTypeItem;
            public string LineStyle = "";
            public bool EndPriority;
            public string Panel = "";
            public string PanelParamText = "";
            public string EastParamText = "";
            public string NorthParamText = "";
            public bool LinkTerrain;
            public string PostColSize = "";
            public string PostFndDepthText = "";
            public string PostHeightText = "";
            public string EndPostColSize = "";
            public string EndPostFndDepthText = "";
            public string EndPostHeightText = "";
            public string FndEmbedText = "";
            public string FndDiaText = "";
            public string FndDepthText = "";
            public string EndFndEmbedText = "";
            public string EndFndDiaText = "";
            public string EndFndDepthText = "";
        }

        /// <summary>The editor's result (the Python's result dict).</summary>
        public sealed class EditResult
        {
            public string Name;
            public double Spacing;
            public bool Endpoints;
            public double Rotation;
            public string Post;
            public string Foundation;
            public bool SameEnds;
            public bool SameEndPosts;
            public bool SameEndFoundations;
            public string EndPost;
            public string EndFoundation;
            public string LineStyle;
            public bool EndPriority;
            public string Panel;
            public string PanelWidthParam;
            public string EastingParam;
            public string NorthingParam;
            public string TerrainMode;
            public List<string> Terrains;
            public string AlignTo;
            public string FloorType;
            public bool LinkTerrain;
            public JObj Dims;
        }

        private static string StripText(string s)
        {
            return Py.Strip(s ?? "");
        }

        /// <summary>
        /// on_save: the checks in the Python's order. Returns (status text,
        /// null) when Save must not close, else (null, result).
        /// </summary>
        public static (string Error, EditResult Result) Save(EditFields f)
        {
            string name = StripText(f.Name);
            if (name.Length == 0) return ("The configuration needs a name.", null);
            double spacing;
            if (!Py.TryFloat(f.SpacingText, out spacing)) spacing = 0.0;
            if (spacing <= 0) return ("Spacing must be a positive number (mm).", null);
            double rotation;
            if (string.IsNullOrEmpty(f.RotationText)) rotation = 0.0;    // float(text or 0.0)
            else if (!Py.TryFloat(f.RotationText, out rotation))
                return ("Rotation must be a number (degrees).", null);
            bool sameEnds = f.SamePosts && f.SameFnds;
            var probe = new JObj
            {
                ["post"] = f.Post,
                ["foundation"] = f.Foundation,
                ["endpoints"] = f.Endpoints,
                ["same_end_posts"] = f.SamePosts,
                ["same_end_foundations"] = f.SameFnds,
                ["end_post"] = f.EndPost,
                ["end_foundation"] = f.EndFoundation,
            };
            if (!Fence.PlacesSomething(probe))
                return ("This configuration would place NOTHING - every family is '(none)'.", null);
            string terrainMode;
            if (f.TerrainAuto) terrainMode = Fence.TERRAIN_AUTO;
            else if (f.TerrainNamed) terrainMode = Fence.TERRAIN_NAMED;
            else terrainMode = Fence.TERRAIN_PICK;
            var terrains = f.TerrainLabels.Where(n => f.TerrainSelection.Contains(n)).ToList();
            string alignTo = f.AlignFloors ? Fence.ALIGN_FLOORS : Fence.ALIGN_TOPO;
            string floorType = Py.Strip(Py.Truthy(f.FloorTypeItem) ? Py.Str(f.FloorTypeItem) : "");
            if (alignTo == Fence.ALIGN_FLOORS && floorType.Length == 0)
                return ("ALIGN TO FLOORS needs a floor type - pick one, or align to topo.", null);
            if (alignTo != Fence.ALIGN_FLOORS && terrainMode == Fence.TERRAIN_NAMED && terrains.Count == 0)
                return ("Tick at least one terrain element - or choose another terrain option.", null);

            var r = new EditResult
            {
                Name = name,
                Spacing = spacing,
                Endpoints = f.Endpoints,
                Rotation = rotation,
                Post = f.Post,
                Foundation = f.Foundation,
                SameEnds = sameEnds,
                SameEndPosts = f.SamePosts,
                SameEndFoundations = f.SameFnds,
                EndPost = f.EndPost,
                EndFoundation = f.EndFoundation,
                LineStyle = f.LineStyle,
                EndPriority = f.EndPriority,
                Panel = f.Panel,
                PanelWidthParam = StripText(f.PanelParamText),
                EastingParam = StripText(f.EastParamText),
                NorthingParam = StripText(f.NorthParamText),
                TerrainMode = terrainMode,
                Terrains = terrains,
                AlignTo = alignTo,
                FloorType = floorType,
                LinkTerrain = f.LinkTerrain,
                Dims = new JObj
                {
                    ["post_col_size"] = f.PostColSize,
                    ["post_fnd_depth"] = StripText(f.PostFndDepthText),
                    ["post_height"] = StripText(f.PostHeightText),
                    ["end_post_col_size"] = f.EndPostColSize,
                    ["end_post_fnd_depth"] = StripText(f.EndPostFndDepthText),
                    ["end_post_height"] = StripText(f.EndPostHeightText),
                    ["fnd_embedment"] = StripText(f.FndEmbedText),
                    ["fnd_diameter"] = StripText(f.FndDiaText),
                    ["fnd_depth"] = StripText(f.FndDepthText),
                    ["end_fnd_embedment"] = StripText(f.EndFndEmbedText),
                    ["end_fnd_diameter"] = StripText(f.EndFndDiaText),
                    ["end_fnd_depth"] = StripText(f.EndFndDepthText),
                },
            };
            return (null, r);
        }
    }
}
