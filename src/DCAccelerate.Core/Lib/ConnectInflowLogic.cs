using System;
using System.Collections.Generic;
using DCAccelerate.Core;

using P3 = (double x, double y, double z);

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure helpers of Pipe Networks > Connect Inflow to Collector
    /// (07_PipeNetworks.panel/03_ConnectInflow.pushbutton/script.py and its
    /// NodesWindow class): the dialog's texts, the 'Dia from' preselection,
    /// the Connect button's validation and the log lines. The geometry and
    /// the Revit work are DCAccelerate.Lib.ConnectFixtures / NodesTrack / NetParam.
    /// </summary>
    public static class ConnectInflowLogic
    {
        public const string ANY_PIPES_WS = "(any workset)";
        public const string SAME_AS_MAIN = "(same as the main)";

        public const string KEY_LABEL = "nodes_label";
        public const string KEY_SLOPE = "nodes_slope";
        public const string KEY_DIA_PARAM = "nodes_dia_param";
        public const string KEY_MAIN_KEEP = "nodes_main_keep";
        public const string KEY_PIPE_TYPE = "nodes_pipe_type";
        public const string KEY_SYS_TYPE = "nodes_sys_type";
        public const string KEY_PIPES_WORKSET = "nodes_pipes_workset";
        public const string KEY_NODE_WORKSET = "nodes_node_workset";

        // ---- the aim-mode candidates ---------------------------------------------------

        /// <summary>
        /// True when a pipe is too short in plan to catch a ray (a drop pipe,
        /// tee debris): ((ax - bx) ** 2 + (ay - by) ** 2) ** 0.5 &lt; 1.5 ft.
        /// </summary>
        public static bool TooShortInPlan(P3 a, P3 b)
        {
            // Python's ** on floats is Math.Pow under IronPython
            return Math.Pow(Math.Pow(a.x - b.x, 2.0) + Math.Pow(a.y - b.y, 2.0), 0.5) < 1.5;
        }

        /// <summary>
        /// CmbPipesWorkset's entries after "(any workset)":
        /// sorted(set(w for w in cand_ws if w), key=lambda x: x.lower()).
        /// The set is taken in first-seen order before the stable sort.
        /// </summary>
        public static List<string> PipesWorksetItems(IEnumerable<string> candWs)
        {
            var seen = new HashSet<string>();
            var names = new List<string>();
            foreach (string w in candWs)
            {
                if (string.IsNullOrEmpty(w) || seen.Contains(w)) continue;
                seen.Add(w);
                names.Add(w);
            }
            return Py.Sorted(names, x => x.ToLowerInvariant());
        }

        // ---- the dialog's texts --------------------------------------------------------

        /// <summary>"{:g}".format(float(settings.get("nodes_slope", 100.0))) - raises on a stored non-number.</summary>
        public static string SlopeText(JObj settings)
        {
            object v = settings.ContainsKey(KEY_SLOPE) ? settings[KEY_SLOPE] : (object)100.0;
            return Py.Fmt("{:g}", Py.Float(v));
        }

        public static string MainDiaText(double mainDiaFt)
        {
            return Py.Fmt("{:.0f}", RevitUtil.Ft2Mm(mainDiaFt));
        }

        public static string MainInfoText(string mainName, double mainDiaFt)
        {
            return Py.Fmt("Main: '{}' ({:.0f} mm), tee junctions", mainName, RevitUtil.Ft2Mm(mainDiaFt));
        }

        /// <summary>(TxtMainSlope.Text, TxtMainHint.Text) for a forced main; curGrad null = level.</summary>
        public static (string slope, string hint) MainSlopeTexts(double? curGrad, JObj settings)
        {
            if (curGrad != null)
                return (Py.Fmt("{:.0f}", curGrad.Value),
                        Py.Fmt("The main currently falls at about 1:{:.0f}. Tick " +
                               "to re-grade it BEFORE the branches are drawn - " +
                               "the chosen end stays put, the other " +
                               "moves.", curGrad.Value));
            return (SlopeText(settings),
                    "The main is currently LEVEL. Tick to re-grade it " +
                    "before the branches are drawn - the chosen end " +
                    "stays put, the other moves.");
        }

        public const string AIM_INFO = "No pipe selected - each node tees into the pipe its ROTATION finds";

        public const string AIM_HINT = "Resize / re-grade apply only when ONE collector pipe " +
                                       "is pre-selected together with the nodes.";

        public static string SelectionTypeItem(int count)
        {
            return Py.Fmt("({} node(s) chosen by selection)", count);
        }

        public static string SelectionStatus(int count)
        {
            return Py.Fmt("Connecting the {} SELECTED node(s).", count);
        }

        /// <summary>_type_label: "{type}   ({n} placed, {m} to connect)" (the search list uses the full label instead).</summary>
        public static string RowLabel(string text, int placed, int todo)
        {
            return Py.Fmt("{}   ({} placed, {} to connect)", text, placed, todo);
        }

        public static string NoMatch(string query)
        {
            return Py.Fmt("Nothing matches '{}'.", query);
        }

        /// <summary>The outlet connector entry of 'Dia from'.</summary>
        public static string ConnOptionText(double connDiaMm)
        {
            return Py.Fmt("{}   ({:.0f} mm)", ConnectFixtures.CONNECTOR_DIA, connDiaMm);
        }

        /// <summary>A parameter entry of 'Dia from': with its sample value when it has one.</summary>
        public static string ParamOptionText(string name, double? sampleMm)
        {
            return sampleMm != null ? Py.Fmt("{}   ({:.0f} mm)", name, sampleMm.Value) : name;
        }

        /// <summary>
        /// Which 'Dia from' entry to preselect: the remembered choice, else
        /// the connector, else the first DIA-style name, else the first entry.
        /// <paramref name="opts"/> holds (mode, name) per entry: ("conn", null)
        /// or ("param", name).
        /// </summary>
        public static int DiaParamIndex(IList<(string mode, string name)> opts, object want)
        {
            int Index(string mode, string name)
            {
                for (int i = 0; i < opts.Count; i++)
                    if (opts[i].mode == mode && opts[i].name == name) return i;
                return -1;
            }

            int idx = 0;
            var wantText = want as string;     // a stored non-text value never equals a name
            int conn = Index("conn", null);
            if (wantText == ConnectFixtures.CONNECTOR_DIA && conn >= 0)
                idx = conn;
            else if (Py.Truthy(want) && wantText != null && Index("param", wantText) >= 0)
                idx = Index("param", wantText);
            else if (conn < 0)
            {
                foreach (string dn in ConnectFixtures.DIA_PARAM_NAMES)
                {
                    int j = Index("param", dn);
                    if (j >= 0)
                    {
                        idx = j;
                        break;
                    }
                }
            }
            return idx;
        }

        // ---- on_connect ----------------------------------------------------------------

        public const string ERR_PICK_TYPE = "Pick a node type.";
        public const string ERR_SLOPE = "The gradient must be a positive number (the n of 1:n).";
        public const string ERR_MAIN_SLOPE = "The main's gradient must be a positive number (the n of 1:n).";
        public const string ERR_FIXED_DIA = "Fixed dia must be a positive number of mm (or left empty).";
        public const string ERR_MAIN_DIA = "The main's diameter must be a positive number of mm.";
        public const string ERR_INVERT = "Type the upstream invert level in metres, or tick 'keep it " +
                                         "where it currently is'.";

        /// <summary>The typed numbers on_connect reads (the rest of the result is the window's).</summary>
        public sealed class Inputs
        {
            public double Slope { get; set; }
            /// <summary>null = don't re-grade the main.</summary>
            public double? MainSlope { get; set; }
            /// <summary>null = no fixed diameter.</summary>
            public double? FixedDia { get; set; }
            /// <summary>null = leave the main's size be.</summary>
            public double? MainDia { get; set; }
            /// <summary>null = keep the invert as it lies.</summary>
            public double? InvertM { get; set; }
        }

        /// <summary>
        /// on_connect's number checks in the Python's order. Returns null with
        /// <paramref name="error"/> set to the status line on the first bad
        /// value. NaN passes the "&lt;= 0" tests, as it did in Python.
        /// <paramref name="mainDiaFt"/> is the forced main's current size
        /// (only read when a main diameter is typed).
        /// </summary>
        public static Inputs Validate(string slopeText, bool regrade, string mainSlopeText, string fixedDiaText,
                                      string mainDiaText, double? mainDiaFt, bool keepInvert, string invertText,
                                      out string error)
        {
            error = null;
            double slope;
            if (!Py.TryFloat(slopeText, out slope) || slope <= 0)
            {
                error = ERR_SLOPE;
                return null;
            }
            double? mainSlope = null;
            if (regrade)
            {
                double ms;
                if (!Py.TryFloat(mainSlopeText, out ms) || ms <= 0)
                {
                    error = ERR_MAIN_SLOPE;
                    return null;
                }
                mainSlope = ms;
            }
            double? fixedDia = null;
            string txt = Py.Strip(fixedDiaText ?? "");
            if (txt.Length > 0)
            {
                double fd;
                if (!Py.TryFloat(txt, out fd) || fd <= 0)
                {
                    error = ERR_FIXED_DIA;
                    return null;
                }
                fixedDia = fd;
            }
            double? mainDia = null;
            txt = Py.Strip(mainDiaText ?? "");
            if (txt.Length > 0)
            {
                double md;
                if (!Py.TryFloat(txt, out md) || md <= 0)
                {
                    error = ERR_MAIN_DIA;
                    return null;
                }
                mainDia = md;
                // ft2mm(None) raised TypeError in the Python: .Value throws here
                if (Math.Abs(md - RevitUtil.Ft2Mm(mainDiaFt.Value)) < 0.5)
                    mainDia = null;          // unchanged - leave the main be
            }
            double? invertM = null;
            if (!keepInvert)
            {
                double iv;
                if (!Py.TryFloat(invertText, out iv))
                {
                    error = ERR_INVERT;
                    return null;
                }
                invertM = iv;
            }
            return new Inputs { Slope = slope, MainSlope = mainSlope, FixedDia = fixedDia, MainDia = mainDia,
                                InvertM = invertM };
        }

        /// <summary>settings["nodes_dia_param"]: the connector marker, else the parameter name or "".</summary>
        public static string DiaParamSetting(string diaMode, string diaParam)
        {
            return diaMode == "conn" ? ConnectFixtures.CONNECTOR_DIA : (diaParam ?? "");
        }

        // ---- log lines -----------------------------------------------------------------

        /// <summary>The "in scope / unconnected / gradient / dia from" line.</summary>
        public static string ScopeLine(string label, int inScope, int todo, double slope, double? fixedDia,
                                       string diaMode, string diaParam)
        {
            string src;
            if (fixedDia != null && fixedDia.Value != 0.0)
                src = Py.Fmt("fixed {:.0f} mm", fixedDia.Value);
            else if (diaMode == "conn")
                src = ConnectFixtures.CONNECTOR_DIA;
            else
                src = string.IsNullOrEmpty(diaParam) ? "auto (connector, then DIA)" : diaParam;
            return Py.Fmt("**{}**: {} in scope, **{}** unconnected to pipe up; gradient " +
                          "**1:{:g}**; dia from **{}**.", label, inScope, todo, slope, src);
        }

        /// <summary>The "Branch pipe type / system / upstream invert" line; a null name = same as the main.</summary>
        public static string BranchLine(string pipeTypeName, string sysTypeName, double? invertM)
        {
            return Py.Fmt("Branch pipe type: **{}**; system: **{}**; upstream invert: {}.",
                          pipeTypeName ?? "same as the main",
                          sysTypeName ?? "same as the main",
                          invertM == null ? "keep as lies" : Py.Fmt("**{:.3f} m** (fixed)", invertM.Value));
        }

        /// <summary>The "#### Summary" block's lines after its heading.</summary>
        public static List<string> SummaryLines(bool forcedMain, int done, int todo, int segments, int collectors,
                                                int fittingNotes, IList<string> aimMissed, int failed)
        {
            var lines = new List<string>();
            if (forcedMain)
                lines.Add(Py.Fmt("- Nodes piped into the main: **{}** of {} in one go (tee " +
                                 "junctions; the main is now {} segment(s))", done, todo, segments));
            else
                lines.Add(Py.Fmt("- Nodes piped: **{}** of {} in one go, each into the pipe " +
                                 "its rotation found ({} collector network(s) touched)", done, todo, collectors));
            if (fittingNotes != 0)
                lines.Add(Py.Fmt("- Fitting notes: **{}** (see above)", fittingNotes));
            if (aimMissed.Count > 0)
            {
                var shown = new List<string>();
                for (int i = 0; i < aimMissed.Count && i < 12; i++) shown.Add(aimMissed[i]);
                lines.Add(Py.Fmt("- Nodes whose ARROW hits no collector pipe (skipped, NOT " +
                                 "connected): **{}** - {}. Rotate them to face the collector " +
                                 "(or pre-select a main pipe to force it) and run again.",
                                 aimMissed.Count,
                                 string.Join(", ", shown) + (aimMissed.Count > 12 ? " ..." : "")));
            }
            if (failed != 0)
                lines.Add(Py.Fmt("- Failed / skipped: **{}**", failed));
            return lines;
        }
    }
}
