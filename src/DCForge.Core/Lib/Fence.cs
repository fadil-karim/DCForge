using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// Fence - place a family along a picked line, draped onto a picked
    /// terrain: the pure maths, the spacing-configuration store and the
    /// FENCE REGISTRY (port of lib/pymep_fence.py).
    ///
    /// PURE (no Revit): Stations() turns line length + spacing +
    /// justification + endpoints into distances along the line, PointAt()
    /// walks the tessellated polyline to a point and its plan tangent, and
    /// the config helpers edit the named spacing configurations kept in the
    /// pyMEP settings (so they survive updates with the rest of
    /// pyMEP_settings.json).
    ///
    /// Every placed fence is recorded in the project's file store
    /// (&lt;exports&gt;/&lt;model&gt;/project_files/fences.json): the LINE's
    /// UniqueId, the TERRAIN's UniqueId, the settings used, and each
    /// instance's UniqueId + station + rotation - so Update Fence can move
    /// the posts back onto the line and the ground after either changes.
    ///
    /// Data shapes stay the Python's: the settings are the JObj
    /// Config.LoadSettings() returns, a configuration is a JObj with the
    /// same keys and value kinds the Python stores (spacing_mm double,
    /// endpoints bool, priority long, terrains JArr of strings, ...), and
    /// fence records are JObj. Polylines are lists of (X, Y, Z) tuples.
    /// </summary>
    public static partial class Fence
    {
        public const string SETTINGS_CONFIGS = "fence_configs";   // {name: {spacing_mm, endpoints}}
        public const string SETTINGS_LAST = "fence_config";       // last used config name
        public const string SETTINGS_JUSTIFY = "fence_justify";   // start | centre | end
        public const string SETTINGS_FAMILY = "fence_family";     // last family label
        public const string SETTINGS_MARK = "fence_mark";         // MARK numbering on/off (global)
        public const string SETTINGS_MARK_PREFIX = "fence_mark_prefix";
        public const string SETTINGS_TOC = "fence_toc";           // TOC population on/off (global)
        public const string SETTINGS_TOC_PARAM = "fence_toc_param";
        public const string SETTINGS_TOC_FORMULA = "fence_toc_formula";

        public const string TOC_PARAM = "TOC";                    // default parameter name

        // the structured DIMENSION fields a config writes onto what it
        // places: posts get a nested COLUMN SIZE type + two lengths,
        // foundations three lengths; the end_* variants apply at endpoint
        // stations when the matching 'keep the same' tick is OFF
        public const string COL_SIZE_PARAM = "Column Size";
        public static readonly string[] DIM_KEYS =
        {
            "post_col_size", "post_fnd_depth", "post_height",
            "end_post_col_size", "end_post_fnd_depth",
            "end_post_height",
            "fnd_embedment", "fnd_diameter", "fnd_depth",
            "end_fnd_embedment", "end_fnd_diameter",
            "end_fnd_depth",
        };

        public const string DEFAULT_NAME = "Default";

        // foundations get the placement point's survey coordinates written
        // into instance parameters of these names (per-config overridable)
        public const string EASTING_PARAM = "EASTINGS";
        public const string NORTHING_PARAM = "NORTHINGS";

        // where the terrain comes from: AUTO (the default) - every topo
        // whose footprint the lines touch - the named element(s) stored in
        // the config, or picked when the button runs
        public const string TERRAIN_PICK = "pick";
        public const string TERRAIN_NAMED = "named";
        public const string TERRAIN_AUTO = "auto";

        // what the fence drapes onto: real TOPO (toposolid / topography -
        // the default) or every FLOOR of one chosen floor type
        public const string ALIGN_TOPO = "topo";
        public const string ALIGN_FLOORS = "floors";

        /// <summary>
        /// The seed configuration. Copies are SHALLOW (new JObj(DEFAULT_CONFIG)),
        /// exactly like the Python's dict(DEFAULT_CONFIG) - the 'terrains'
        /// list is shared between them.
        /// </summary>
        public static readonly JObj DEFAULT_CONFIG = BuildDefaultConfig();

        private static JObj BuildDefaultConfig()
        {
            var d = new JObj
            {
                ["spacing_mm"] = 2000.0,
                ["endpoints"] = true,
                ["rotation_deg"] = 0.0,
                ["post"] = "",
                ["foundation"] = "",
                ["same_ends"] = true,
                ["end_post"] = "",
                ["end_foundation"] = "",
                ["line_style"] = "",
                ["priority"] = 99L,
                ["end_priority"] = false,
                ["panel"] = "",
                ["panel_width_param"] = "",
                ["easting_param"] = EASTING_PARAM,
                ["northing_param"] = NORTHING_PARAM,
                ["terrain_mode"] = TERRAIN_AUTO,
                ["terrains"] = new JArr(),
                ["align_to"] = ALIGN_TOPO,
                ["floor_type"] = "",
                ["link_terrain"] = false,
                ["same_end_posts"] = true,
                ["same_end_foundations"] = true,
            };
            foreach (string k in DIM_KEYS) d[k] = "";
            return d;
        }

        // the categories a POST may come from / the FOUNDATION must come from
        public static readonly string[] POST_CATEGORIES = { "OST_GenericModel", "OST_Columns", "OST_StructuralColumns" };
        public static readonly string[] FOUNDATION_CATEGORIES = { "OST_StructuralFoundation" };
        public static readonly string[] PANEL_CATEGORIES = { "OST_GenericModel", "OST_StructuralFraming" };

        // bays shorter than this get no panel (touching double posts)
        public const double PANEL_MIN_MM = 100.0;

        public const string JUSTIFY_START = "start";
        public const string JUSTIFY_CENTRE = "centre";
        public const string JUSTIFY_END = "end";

        // hard stop for a typo'd spacing (1 mm on a 40 m line = 40k families)
        public const int MAX_INSTANCES = 2000;

        // =================================================================
        // Python helpers (str(x or ""), float(...), int(float), .get)
        // =================================================================

        /// <summary>d.get(key, dflt) on any string-keyed mapping (null mapping -> dflt).</summary>
        private static object Get(IDictionary<string, object> d, string key, object dflt = null)
        {
            object v;
            if (d != null && key != null && d.TryGetValue(key, out v)) return v;
            return dflt;
        }

        /// <summary>str(v or "").</summary>
        private static string S(object v)
        {
            return Py.Truthy(v) ? Py.Str(v) : "";
        }

        /// <summary>str(v or dflt).</summary>
        private static string S(object v, string dflt)
        {
            return Py.Truthy(v) ? Py.Str(v) : dflt;
        }

        /// <summary>A mapping (Python isinstance(x, dict)), or null.</summary>
        private static IDictionary<string, object> AsDict(object o)
        {
            return o as IDictionary<string, object>;
        }

        /// <summary>Python float(v): numbers, bools and numeric text; raises ValueError otherwise.</summary>
        private static double ToFloat(object v)
        {
            return Py.Float(v);
        }

        /// <summary>Python int(x) on a float: truncates; raises for inf / nan like Python.</summary>
        private static long IntOf(double x)
        {
            if (double.IsNaN(x)) throw new ValueError("cannot convert float NaN to integer");
            if (double.IsInfinity(x)) throw new OverflowException("cannot convert float infinity to integer");
            return checked((long)Math.Truncate(x));
        }

        /// <summary>Python int(v) for a stored value (number, bool or digit text).</summary>
        private static long IntOfObj(object v)
        {
            if (v is bool) return (bool)v ? 1L : 0L;
            if (v is long) return (long)v;
            if (v is int) return (int)v;
            if (v is double) return IntOf((double)v);
            if (v is float) return IntOf((float)v);
            var s = v as string;
            if (s != null)
            {
                long r;
                if (Py.TryInt(s, out r)) return r;
                throw new ValueError("invalid literal for int() with base 10: " + Py.ReprString(s));
            }
            if (v != null && v.GetType().IsPrimitive) return Convert.ToInt64(v, Py.Inv);
            throw new ValueError("int() argument must be a string or a number");
        }

        /// <summary>_num: float(v), or the default when that fails.</summary>
        private static double Num(object v, double dflt)
        {
            double d;
            return Py.TryFloat(v, out d) ? d : dflt;
        }

        /// <summary>Python a == b for the values these records hold (1 == 1.0, None == None).</summary>
        private static bool PyEq(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            bool an = a is long || a is int || a is double || a is float || a is bool;
            bool bn = b is long || b is int || b is double || b is float || b is bool;
            if (an && bn) return Py.Float(a) == Py.Float(b);
            if (an || bn) return false;
            return a.Equals(b);
        }

        /// <summary>len(v or []).</summary>
        private static int Len(object v)
        {
            if (!Py.Truthy(v)) return 0;
            var s = v as string;
            if (s != null) return s.Length;
            var c = v as ICollection;
            if (c != null) return c.Count;
            var e = v as IEnumerable;
            if (e != null) { int n = 0; foreach (var _ in e) n++; return n; }
            throw new ValueError("object of type '" + v.GetType().Name + "' has no len()");
        }

        // =================================================================
        // normalisers
        // =================================================================

        private static string TerrainMode(object v)
        {
            string s = Py.Strip(S(v)).ToLowerInvariant();
            return (s == TERRAIN_NAMED || s == TERRAIN_PICK) ? s : TERRAIN_AUTO;
        }

        private static string AlignTo(object v)
        {
            string s = Py.Strip(S(v)).ToLowerInvariant();
            return s == ALIGN_FLOORS ? ALIGN_FLOORS : ALIGN_TOPO;
        }

        private static JArr TerrainList(object v)
        {
            // isinstance(v, (list, tuple)) - a string or a mapping is not one
            if (!(v is IList) || v is string) return new JArr();
            var outList = new JArr();
            foreach (object item in (IList)v)
            {
                string n = Py.Strip(S(item));
                if (n.Length > 0 && !outList.Contains(n)) outList.Add(n);
            }
            return outList;
        }

        // =================================================================
        // settings export / import, MARK and TOC options
        // =================================================================

        /// <summary>
        /// The fence-scoped SLICE of the pyMEP settings - the configurations
        /// plus every global fence toggle (MARK, TOC, justification, last
        /// picks) - everything an Import on another machine or profile needs.
        /// </summary>
        public static JObj ExportSettings(IDictionary<string, object> settings)
        {
            var o = new JObj();
            foreach (var kv in settings)
            {
                if (Py.StartsWith(kv.Key, "fence")) o[kv.Key] = kv.Value;
            }
            o["_pymep"] = "fence settings export";
            return o;
        }

        /// <summary>
        /// Merge an exported slice back in: configurations merge BY NAME (the
        /// file's version wins), every other fence key replaces the stored
        /// one. Returns (added, updated, other_keys) for the report. Raises
        /// ValueError when the file is not a settings export.
        /// </summary>
        public static (int Added, int Updated, int Others) MergeSettings(IDictionary<string, object> settings, object data)
        {
            var d = AsDict(data);
            if (d == null || !d.Keys.Any(k => Py.StartsWith(k, "fence")))
                throw new ValueError("this is not a pyMEP fence settings export");
            int added = 0, updated = 0, others = 0;
            var incoming = AsDict(Get(d, SETTINGS_CONFIGS));
            if (incoming != null)
            {
                var curRaw = AsDict(Get(settings, SETTINGS_CONFIGS));
                var cur = curRaw != null ? new JObj(curRaw) : new JObj();
                foreach (var kv in incoming.ToList())
                {
                    if (cur.ContainsKey(kv.Key)) updated++;
                    else added++;
                    cur[kv.Key] = kv.Value;
                }
                settings[SETTINGS_CONFIGS] = cur;
            }
            foreach (var kv in d.ToList())
            {
                if (kv.Key == SETTINGS_CONFIGS || !Py.StartsWith(kv.Key, "fence")) continue;
                settings[kv.Key] = kv.Value;
                others++;
            }
            return (added, updated, others);
        }

        /// <summary>
        /// (enabled, prefix) for MARK numbering - GLOBAL, ticked on the Fence
        /// Configurations window; the prefix lands in front of every number
        /// (FF -> FF1, FF2, corners FF7A1...).
        /// </summary>
        public static (bool Enabled, string Prefix) MarkSettings(IDictionary<string, object> settings)
        {
            return (Py.Truthy(Get(settings, SETTINGS_MARK, false)),
                    Py.Strip(S(Get(settings, SETTINGS_MARK_PREFIX))));
        }

        /// <summary>
        /// (enabled, parameter name, equation) for TOC population - GLOBAL,
        /// set on the Fence Configurations window. The equation is evaluated
        /// per foundation with EvalToc().
        /// </summary>
        public static (bool Enabled, string Param, string Formula) TocSettings(IDictionary<string, object> settings)
        {
            string param = Py.Strip(S(Get(settings, SETTINGS_TOC_PARAM), TOC_PARAM));
            if (param.Length == 0) param = TOC_PARAM;
            return (Py.Truthy(Get(settings, SETTINGS_TOC, false)),
                    param,
                    Py.Strip(S(Get(settings, SETTINGS_TOC_FORMULA))));
        }

        // =================================================================
        // configuration store (operates on the pyMEP settings dict)
        // =================================================================

        /// <summary>The saved configs as {name: {spacing_mm, endpoints, ...}} - ALWAYS at least 'Default'.</summary>
        public static JObj GetConfigs(IDictionary<string, object> settings)
        {
            var raw = AsDict(Get(settings, SETTINGS_CONFIGS));
            var outCfgs = new JObj();
            if (raw != null)
            {
                foreach (var kv in raw.ToList())
                {
                    try
                    {
                        // c.get(...) on something that is not a dict raises -> skipped
                        var c = AsDict(kv.Value);
                        if (c == null) throw new ValueError("not a dict");
                        object spRaw = Get(c, "spacing_mm");
                        double sp = ToFloat(Py.Truthy(spRaw) ? spRaw : (object)0.0);
                        if (sp <= 0) continue;
                        double rot;
                        try
                        {
                            object rRaw = Get(c, "rotation_deg");
                            rot = ToFloat(Py.Truthy(rRaw) ? rRaw : (object)0.0);
                        }
                        catch (Exception)
                        {
                            rot = 0.0;
                        }
                        object legacySame = Get(c, "same_ends", true);
                        var cfg = new JObj
                        {
                            ["spacing_mm"] = sp,
                            ["endpoints"] = Py.Truthy(Get(c, "endpoints", true)),
                            ["rotation_deg"] = rot,
                            ["post"] = S(Get(c, "post")),
                            ["foundation"] = S(Get(c, "foundation")),
                            ["same_ends"] = Py.Truthy(legacySame),
                            ["end_post"] = S(Get(c, "end_post")),
                            ["end_foundation"] = S(Get(c, "end_foundation")),
                            ["line_style"] = S(Get(c, "line_style")),
                            ["priority"] = IntOf(Num(Get(c, "priority"), 99)),
                            ["end_priority"] = Py.Truthy(Get(c, "end_priority", false)),
                            ["panel"] = S(Get(c, "panel")),
                            ["panel_width_param"] = S(Get(c, "panel_width_param")),
                            ["easting_param"] = S(Get(c, "easting_param"), EASTING_PARAM),
                            ["northing_param"] = S(Get(c, "northing_param"), NORTHING_PARAM),
                            ["terrain_mode"] = TerrainMode(Get(c, "terrain_mode")),
                            ["terrains"] = TerrainList(Get(c, "terrains")),
                            ["align_to"] = AlignTo(Get(c, "align_to")),
                            ["floor_type"] = S(Get(c, "floor_type")),
                            ["link_terrain"] = Py.Truthy(Get(c, "link_terrain", false)),
                            ["same_end_posts"] = Py.Truthy(Get(c, "same_end_posts", Get(c, "same_ends", true))),
                            ["same_end_foundations"] = Py.Truthy(Get(c, "same_end_foundations", Get(c, "same_ends", true))),
                        };
                        foreach (string k in DIM_KEYS) cfg[k] = S(Get(c, k));
                        outCfgs[Py.Str(kv.Key)] = cfg;
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
            }
            if (outCfgs.Count == 0) outCfgs[DEFAULT_NAME] = new JObj(DEFAULT_CONFIG);
            return outCfgs;
        }

        /// <summary>
        /// Create or update config <paramref name="name"/> from the dialog
        /// fields; returns the configs dict. Raises ValueError with the reason
        /// the dialog should show. <paramref name="rotationDeg"/> is the EXTRA
        /// rotation on top of line-aligned (90 = across the line); any number,
        /// also negative. <paramref name="post"/> and <paramref name="foundation"/>
        /// are family labels ('Family : Type') - the post from Generic Models /
        /// Columns / Structural Columns, the foundation from Structural
        /// Foundations; either may be empty ('none').
        /// Number arguments take what the dialog has (text or a number), like
        /// the Python; null stands for the Python default where one exists
        /// (rotation 0, priority 99, same_end_* = follow sameEnds).
        /// </summary>
        public static JObj UpsertConfig(IDictionary<string, object> settings, string name, object spacingMm, bool endpoints,
                                        object rotationDeg = null, string foundation = "", string post = "",
                                        bool sameEnds = true, string endPost = "", string endFoundation = "",
                                        string lineStyle = "", object priority = null, bool endPriority = false,
                                        string panel = "", string panelWidthParam = "",
                                        string eastingParam = "", string northingParam = "",
                                        string terrainMode = TERRAIN_AUTO, object terrains = null,
                                        bool? sameEndPosts = null, bool? sameEndFoundations = null,
                                        IDictionary<string, object> dims = null, string alignTo = ALIGN_TOPO,
                                        string floorType = "", bool linkTerrain = false)
        {
            name = Py.Strip(name ?? "");
            if (name.Length == 0) throw new ValueError("the configuration needs a name");
            double spacing;
            if (!Py.TryFloat(spacingMm, out spacing))
                throw new ValueError("spacing must be a positive number (mm)");
            if (spacing <= 0) throw new ValueError("spacing must be a positive number (mm)");
            double rotation;
            if (!Py.TryFloat(Py.Truthy(rotationDeg) ? rotationDeg : (object)0.0, out rotation))
                throw new ValueError("rotation must be a number (degrees)");
            long prio;
            try
            {
                // int(float(priority if priority not in (None, "") else 99))
                object p = (priority == null || (priority as string) == "") ? (object)99L : priority;
                prio = IntOf(ToFloat(p));
            }
            catch (Exception)
            {
                throw new ValueError("priority must be a whole number (1 = highest)");
            }
            JObj cfgs = GetConfigs(settings);
            var cfg = new JObj
            {
                ["spacing_mm"] = spacing,
                ["endpoints"] = endpoints,
                ["rotation_deg"] = rotation,
                ["post"] = Py.Strip(post ?? ""),
                ["foundation"] = Py.Strip(foundation ?? ""),
                ["same_ends"] = sameEnds,
                ["end_post"] = Py.Strip(endPost ?? ""),
                ["end_foundation"] = Py.Strip(endFoundation ?? ""),
                ["line_style"] = Py.Strip(lineStyle ?? ""),
                ["priority"] = prio,
                ["end_priority"] = endPriority,
                ["panel"] = Py.Strip(panel ?? ""),
                ["panel_width_param"] = Py.Strip(panelWidthParam ?? ""),
                ["easting_param"] = OrDefault(Py.Strip(eastingParam ?? ""), EASTING_PARAM),
                ["northing_param"] = OrDefault(Py.Strip(northingParam ?? ""), NORTHING_PARAM),
                ["terrain_mode"] = TerrainMode(terrainMode),
                ["terrains"] = TerrainList(terrains),
                ["align_to"] = AlignTo(alignTo),
                ["floor_type"] = Py.Strip(floorType ?? ""),
                ["link_terrain"] = linkTerrain,
                ["same_end_posts"] = sameEndPosts ?? sameEnds,
                ["same_end_foundations"] = sameEndFoundations ?? sameEnds,
            };
            foreach (string k in DIM_KEYS) cfg[k] = Py.Strip(S(Get(dims, k)));
            cfgs[name] = cfg;
            settings[SETTINGS_CONFIGS] = cfgs;
            return cfgs;
        }

        private static string OrDefault(string s, string dflt)
        {
            return s.Length > 0 ? s : dflt;
        }

        /// <summary>
        /// (post, foundation) labels for the line's ENDPOINT stations. The
        /// POST and the FOUNDATION each have their OWN 'keep the same' tick
        /// (same_end_posts / same_end_foundations - the legacy same_ends
        /// stands in for either when missing), so the ends can mix a
        /// different foundation under the same post and vice versa.
        /// </summary>
        public static (string Post, string Foundation) EndFamilies(IDictionary<string, object> cfg)
        {
            object legacy = Get(cfg, "same_ends", true);
            object sameP = Get(cfg, "same_end_posts", legacy);
            object sameF = Get(cfg, "same_end_foundations", legacy);
            return (S(Py.Truthy(sameP) ? Get(cfg, "post") : Get(cfg, "end_post")),
                    S(Py.Truthy(sameF) ? Get(cfg, "foundation") : Get(cfg, "end_foundation")));
        }

        /// <summary>
        /// False when the configuration would put NOTHING on the line - no
        /// in-between families and (same ends, endpoints off, or no end
        /// families either).
        /// </summary>
        public static bool PlacesSomething(IDictionary<string, object> cfg)
        {
            if (Py.Truthy(Get(cfg, "post")) || Py.Truthy(Get(cfg, "foundation"))) return true;
            var ends = EndFamilies(cfg);
            return Py.Truthy(Get(cfg, "endpoints", true))
                   && (ends.Post.Length > 0 || ends.Foundation.Length > 0);
        }

        /// <summary>
        /// The values an update should USE: the CURRENT saved config of that
        /// name when it still exists (so edits made with Fence Configurations
        /// flow into Update Fence), else the record's stored snapshot. A
        /// config saved before posts joined configs (no 'post' key stored)
        /// keeps the record's placed family.
        /// </summary>
        public static JObj EffectiveConfig(IDictionary<string, object> settings, string name, IDictionary<string, object> snapshot)
        {
            object sp = Get(snapshot, "post");
            string snapPost = S(Py.Truthy(sp) ? sp : Get(snapshot, "family"));
            var raw = AsDict(Get(settings, SETTINGS_CONFIGS));
            if (raw != null && !string.IsNullOrEmpty(name) && raw.ContainsKey(name))
            {
                object cfgObj = Get(GetConfigs(settings), name);
                var cfg = cfgObj as JObj;
                if (cfg != null)
                {
                    var o = new JObj(cfg);
                    // "post" not in (raw.get(name) or {})
                    object stored = Get(raw, name);
                    var storedDict = Py.Truthy(stored) ? AsDict(stored) : null;
                    if (storedDict == null || !storedDict.ContainsKey("post")) o["post"] = snapPost;
                    return o;
                }
            }
            double rot;
            try
            {
                object r = Get(snapshot, "rotation_deg");
                rot = ToFloat(Py.Truthy(r) ? r : (object)0.0);
            }
            catch (Exception)
            {
                rot = 0.0;
            }
            object spc = Get(snapshot, "spacing_mm");
            var out2 = new JObj
            {
                ["spacing_mm"] = ToFloat(Py.Truthy(spc) ? spc : (object)0.0),
                ["endpoints"] = Py.Truthy(Get(snapshot, "endpoints", true)),
                ["rotation_deg"] = rot,
                ["post"] = snapPost,
                ["foundation"] = S(Get(snapshot, "foundation")),
                ["same_ends"] = Py.Truthy(Get(snapshot, "same_ends", true)),
                ["end_post"] = S(Get(snapshot, "end_post")),
                ["end_foundation"] = S(Get(snapshot, "end_foundation")),
                ["line_style"] = S(Get(snapshot, "line_style")),
                ["priority"] = IntOf(Num(Get(snapshot, "priority"), 99)),
                ["end_priority"] = Py.Truthy(Get(snapshot, "end_priority", false)),
                ["panel"] = S(Get(snapshot, "panel")),
                ["panel_width_param"] = S(Get(snapshot, "panel_width_param")),
                ["easting_param"] = S(Get(snapshot, "easting_param"), EASTING_PARAM),
                ["northing_param"] = S(Get(snapshot, "northing_param"), NORTHING_PARAM),
                ["terrain_mode"] = TerrainMode(Get(snapshot, "terrain_mode")),
                ["terrains"] = TerrainList(Get(snapshot, "terrains")),
                ["align_to"] = AlignTo(Get(snapshot, "align_to")),
                ["floor_type"] = S(Get(snapshot, "floor_type")),
                ["link_terrain"] = Py.Truthy(Get(snapshot, "link_terrain", false)),
                ["same_end_posts"] = Py.Truthy(Get(snapshot, "same_end_posts", Get(snapshot, "same_ends", true))),
                ["same_end_foundations"] = Py.Truthy(Get(snapshot, "same_end_foundations", Get(snapshot, "same_ends", true))),
            };
            foreach (string k in DIM_KEYS) out2[k] = S(Get(snapshot, k));
            return out2;
        }

        /// <summary>
        /// Remove config <paramref name="name"/>; the last one standing is
        /// never deleted - deleting it just resets the store to 'Default'.
        /// </summary>
        public static JObj DeleteConfig(IDictionary<string, object> settings, string name)
        {
            JObj cfgs = GetConfigs(settings);
            if (name != null && cfgs.ContainsKey(name)) cfgs.Remove(name);
            if (cfgs.Count == 0) cfgs[DEFAULT_NAME] = new JObj(DEFAULT_CONFIG);
            settings[SETTINGS_CONFIGS] = cfgs;
            return cfgs;
        }

        /// <summary>
        /// Rewrite every config's priority from its LIST position - the TOP
        /// one (index 0) becomes 1 and wins corner posts in Fence Network.
        /// Names missing from the list keep their old number.
        /// </summary>
        public static JObj RenumberPriorities(IDictionary<string, object> settings, IList<string> orderedNames)
        {
            JObj cfgs = GetConfigs(settings);
            for (int i = 0; i < orderedNames.Count; i++)
            {
                string nm = orderedNames[i];
                if (nm != null && cfgs.ContainsKey(nm)) ((JObj)cfgs[nm])["priority"] = (long)(i + 1);
            }
            settings[SETTINGS_CONFIGS] = cfgs;
            return cfgs;
        }

        /// <summary>Config names sorted for the list: priority first (smallest = top), name breaks ties.</summary>
        public static List<string> PriorityOrder(IDictionary<string, object> cfgs)
        {
            return Py.Sorted(cfgs.Keys.ToList(),
                             n => (IntOf(Num(Get(AsDict(cfgs[n]), "priority"), 99)), n.ToLowerInvariant()));
        }

        /// <summary>
        /// The winning (name, cfg) - SMALLEST priority number wins (1 =
        /// highest, e.g. impact rated); ties break on the config name so the
        /// answer is stable. Null for an empty list.
        /// </summary>
        public static (string Name, IDictionary<string, object> Cfg)? PickPriority(
            IEnumerable<(string Name, IDictionary<string, object> Cfg)> namedCfgs)
        {
            (string Name, IDictionary<string, object> Cfg)? best = null;
            foreach (var nc in namedCfgs)
            {
                long pr = IntOf(Num(Get(nc.Cfg, "priority"), 99));
                if (best == null) { best = nc; continue; }
                long bpr = IntOf(Num(Get(best.Value.Cfg, "priority"), 99));
                if (pr < bpr || (pr == bpr && string.CompareOrdinal(nc.Name, best.Value.Name) < 0)) best = nc;
            }
            return best;
        }

        /// <summary>(name, cfg) of the configuration bound to a line style name, or null. Exact match on the config's 'line_style'.</summary>
        public static (string Name, IDictionary<string, object> Cfg)? ConfigForStyle(IDictionary<string, object> cfgs, string style)
        {
            if (string.IsNullOrEmpty(style)) return null;
            foreach (string nm in Py.Sorted(cfgs.Keys.ToList()))
            {
                var c = AsDict(cfgs[nm]);
                if (PyEq(Get(c, "line_style"), style)) return (nm, c);
            }
            return null;
        }

        // =================================================================
        // fence registry (the project's file store folder is the ``base``)
        // =================================================================

        public const string REGISTRY = "fences.json";

        /// <summary>{"fences": [...]} - missing / corrupt -> fresh empty (never raises).</summary>
        public static JObj LoadFences(string @base)
        {
            try
            {
                var data = Json.Load(Path.Combine(@base, REGISTRY)) as JObj;
                if (data != null && Get(data, "fences") is JArr) return data;
            }
            catch (Exception)
            {
            }
            return new JObj { ["fences"] = new JArr() };
        }

        public static void SaveFences(string @base, JObj data)
        {
            if (!Directory.Exists(@base)) Directory.CreateDirectory(@base);
            Json.Dump(data, Path.Combine(@base, REGISTRY), indent: 2, sortKeys: true);
        }

        private static long RecId(object r)
        {
            object id = Get(AsDict(r) ?? throw new ValueError("'" + (r == null ? "NoneType" : r.GetType().Name) + "' object has no attribute 'get'"), "id");
            return IntOfObj(Py.Truthy(id) ? id : (object)0L);
        }

        /// <summary>Store a new fence record; assigns and returns its id.</summary>
        public static long AddFence(string @base, JObj record)
        {
            JObj data = LoadFences(@base);
            var fences = (JArr)data["fences"];
            long nextId = 1 + fences.Select(RecId).Concat(new[] { 0L }).Max();
            record["id"] = nextId;
            fences.Add(record);
            SaveFences(@base, data);
            return nextId;
        }

        /// <summary>Replace the record with the same id (appends when unknown).</summary>
        public static void UpdateFence(string @base, JObj record)
        {
            JObj data = LoadFences(@base);
            object rid = record.Get("id");
            var keep = ((JArr)data["fences"]).Where(r => !PyEq(Get(AsDict(r), "id"), rid)).ToList();
            keep.Add(record);
            data["fences"] = new JArr(Py.Sorted(keep, RecId));
            SaveFences(@base, data);
        }

        public static void DropFence(string @base, object fenceId)
        {
            JObj data = LoadFences(@base);
            data["fences"] = new JArr(((JArr)data["fences"]).Where(r => !PyEq(Get(AsDict(r), "id"), fenceId)));
            SaveFences(@base, data);
        }

        /// <summary>One-line description for pickers and reports.</summary>
        public static string FenceLabel(IDictionary<string, object> rec)
        {
            object id = Get(rec, "id");
            object idShown = Py.Truthy(id) ? id : "?";
            if (PyEq(Get(rec, "kind"), "network"))
            {
                return Py.Fmt("Fence network {} - {} line(s) ({} post(s))",
                              idShown, Len(Get(rec, "lines")), Len(Get(rec, "instances")));
            }
            object fam = Get(rec, "family");
            object what = Py.Truthy(fam) ? fam : Get(rec, "foundation");
            if (!Py.Truthy(what)) what = "?";
            object spc = Get(rec, "spacing_mm");
            object just = Get(rec, "justify");
            return Py.Fmt("Fence {} - {} @ {:g} mm, {} ({} post(s))",
                          idShown, what,
                          ToFloat(Py.Truthy(spc) ? spc : (object)0.0),
                          Py.Truthy(just) ? just : "start",
                          Len(Get(rec, "instances")));
        }
    }
}
