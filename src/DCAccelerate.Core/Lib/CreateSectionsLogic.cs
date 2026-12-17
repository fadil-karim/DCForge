using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using CS = DCAccelerate.Lib.ChamberSections;
using Frame = ((double x, double y, double z) origin, (double x, double y, double z) right, (double x, double y, double z) up, (double x, double y, double z) look);
using Vec3 = (double x, double y, double z);

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure helpers of Create Chamber Sections (port of the Revit-free
    /// functions and report texts of
    /// 04_Chambers.panel/02_CreateSections.pushbutton/script.py). The command
    /// (DCAccelerate.Commands.CreateSectionsCommand) and its dialog
    /// (DCAccelerate.UI.ChamberSectionsWindow) call these; the tests compare them
    /// with the Python originals.
    /// </summary>
    public static class CreateSectionsLogic
    {
        public const double MM_PER_FOOT = 304.8;
        public static readonly string[] SIDE_LETTERS = { "A", "B", "C", "D" };

        // Local outward directions for the four sides, BEFORE the chamber's rotation is
        // applied. Index lines up with SIDE_LETTERS: A=+X, B=+Y, C=-X, D=-Y.
        public static readonly (double x, double y)[] SIDE_OUTWARD = { (1.0, 0.0), (0.0, 1.0), (-1.0, 0.0), (0.0, -1.0) };

        // Plan-view label of each local side, for the report.
        public static readonly string[] SIDE_LABELS = { "+X", "+Y", "-X", "-Y" };

        // Width margin each side of the chamber footprint (depth comes from the
        // dialog's section depth).
        public const double WIDTH_MARGIN_FT = 500.0 / MM_PER_FOOT;      // 500 mm each side

        // MEP runs tested against each section plane, and the fittings tested by
        // their connectors.
        public static readonly string[] RUN_CATS =
        {
            "OST_PipeCurves", "OST_Conduit", "OST_DuctCurves",
            "OST_FlexPipeCurves", "OST_FlexDuctCurves", "OST_CableTray",
        };
        public static readonly string[] FITTING_CATS =
        {
            "OST_PipeFitting", "OST_ConduitFitting", "OST_DuctFitting",
            "OST_CableTrayFitting", "OST_PipeAccessory", "OST_DuctAccessory",
        };
        public static readonly string[] RADIUS_PARAMS =
        {
            "RBS_PIPE_OUTER_DIAMETER", "RBS_CONDUIT_OUTER_DIAM_PARAM",
            "RBS_CURVE_DIAMETER_PARAM", "RBS_CURVE_WIDTH_PARAM",
            "RBS_CURVE_HEIGHT_PARAM", "RBS_CABLETRAY_WIDTH_PARAM",
            "RBS_CABLETRAY_HEIGHT_PARAM",
        };

        /// <summary>_chamber_plan_halfspan's answer when the chamber has no bounding box (~0.5 m each way).</summary>
        public const double HALFSPAN_FALLBACK_FT = 0.5 / 0.3048;

        // ------------------------------------------------------------------
        // small helpers
        // ------------------------------------------------------------------

        /// <summary>_mm0(text): a non-negative mm field, or null.</summary>
        public static double? Mm0(string text)
        {
            if (text == null) return null;
            string t = Py.Strip(text).ToLowerInvariant().Replace(",", ".");
            if (Py.EndsWith(t, "mm")) t = Py.Strip(Py.Slice(t, null, -2));
            if (t.Length == 0) return null;
            double v;
            if (!Py.TryFloat(t, out v)) return null;
            if (double.IsNaN(v) || double.IsInfinity(v) || v < 0) return null;   // v != v or v - v != 0 or v < 0
            return v;
        }

        /// <summary>_unique_name(base, used): base, else base_2, base_3 ... - the first not in used.</summary>
        public static string UniqueName(string baseName, ICollection<string> used)
        {
            if (!used.Contains(baseName)) return baseName;
            int i = 2;
            while (true)
            {
                string cand = baseName + "_" + Py.Str(i);
                if (!used.Contains(cand)) return cand;
                i += 1;
            }
        }

        /// <summary>_sanitize(name): Revit-forbidden view-name characters become '_', then strip.</summary>
        public static string Sanitize(string name)
        {
            const string bad = "\\:{}[]|;<>?`~";
            var sb = new System.Text.StringBuilder(name.Length);
            foreach (char ch in name) sb.Append(bad.IndexOf(ch) >= 0 ? '_' : ch);
            return Py.Strip(sb.ToString());
        }

        /// <summary>The section stem of a chamber: its sanitised Mark (chamber key), else 'Id&lt;id&gt;'.</summary>
        public static string Stem(string mark, long id)
        {
            return Py.Truthy(mark) ? Sanitize(CS.ChamberKey(mark)) : Py.Fmt("Id{0}", id);
        }

        /// <summary>
        /// The world centre of a bounding box: ((min + max) * 0.5) per axis,
        /// as _world_centre computes it.
        /// </summary>
        public static Vec3 BoxCentre(Vec3 bbMin, Vec3 bbMax)
        {
            return ((bbMin.x + bbMax.x) * 0.5, (bbMin.y + bbMax.y) * 0.5, (bbMin.z + bbMax.z) * 0.5);
        }

        /// <summary>
        /// _chamber_plan_halfspan: half-width / half-depth of the chamber
        /// footprint in the chamber's LOCAL XY frame, from the world AABB's 8
        /// corners projected around <paramref name="centre"/>. A null box gives
        /// the ~0.5 m fallback.
        /// </summary>
        public static (double halfX, double halfY) PlanHalfspan(Vec3? bbMin, Vec3? bbMax, Vec3 centre, double angle)
        {
            if (bbMin == null || bbMax == null) return (HALFSPAN_FALLBACK_FT, HALFSPAN_FALLBACK_FT);
            double ca = Math.Cos(-angle);
            double sa = Math.Sin(-angle);
            double maxLx = 0.0;
            double maxLy = 0.0;
            double[] xs = { bbMin.Value.x, bbMax.Value.x };
            double[] ys = { bbMin.Value.y, bbMax.Value.y };
            double[] zs = { bbMin.Value.z, bbMax.Value.z };
            foreach (double x in xs)
            {
                foreach (double y in ys)
                {
                    foreach (double _z in zs)
                    {
                        double dx = x - centre.x;
                        double dy = y - centre.y;
                        double lx = dx * ca - dy * sa;
                        double ly = dx * sa + dy * ca;
                        if (Math.Abs(lx) > maxLx) maxLx = Math.Abs(lx);
                        if (Math.Abs(ly) > maxLy) maxLy = Math.Abs(ly);
                    }
                }
            }
            return (maxLx, maxLy);
        }

        /// <summary>The (not yet normalised) outward direction of a side after the chamber's rotation.</summary>
        public static (double x, double y) SideOutward(int sideIdx, double angle)
        {
            (double ox, double oy) = SIDE_OUTWARD[sideIdx];
            double ca = Math.Cos(angle), sa = Math.Sin(angle);
            return (ox * ca - oy * sa, ox * sa + oy * ca);
        }

        /// <summary>
        /// The fixed-box crop half-width of a side: the chamber half-span
        /// across the look direction plus the margin (local Y for the +X / -X
        /// sides, local X for +Y / -Y).
        /// </summary>
        public static double FixedHalfWidth(int sideIdx, double halfLx, double halfLy)
        {
            return (sideIdx == 0 || sideIdx == 2 ? halfLy : halfLx) + WIDTH_MARGIN_FT;
        }

        /// <summary>_count_cuts: how many pipework runs (points + radius) this side's section plane cuts.</summary>
        public static int CountCuts(Frame frame, double halfW, double halfH,
                                    IEnumerable<(List<Vec3> pts, double radius)> runs)
        {
            int n = 0;
            foreach (var run in runs)
                if (SectionCut.PolylineCut(frame, run.pts, halfW, halfH, run.radius)) n += 1;
            return n;
        }

        /// <summary>
        /// _chamber_dims_ft without Revit: the parameter lengths found (null
        /// when missing), the box height (null without a box) and the
        /// half-spans give (dx, dy, dh, note).
        /// </summary>
        public static (double dx, double dy, double dh, string note) ChamberDims(
            double? px, double? py, double? ph, double? bbHeight, double halfLx, double halfLy,
            string paramX, string paramY, string paramH)
        {
            var missing = new List<string>();
            double dx;
            if (px == null)
            {
                dx = 2.0 * halfLx;
                missing.Add(paramX);
            }
            else dx = px.Value;
            double dy;
            if (py == null)
            {
                dy = 2.0 * halfLy;
                missing.Add(paramY);
            }
            else dy = py.Value;
            double dh;
            if (ph == null)
            {
                double? h = bbHeight;
                if (h == null || h.Value == 0.0) h = 2.0 * Math.Max(halfLx, halfLy);   // if not dh
                dh = h.Value;
                missing.Add(paramH);
            }
            else dh = ph.Value;
            string note = "";
            if (missing.Count > 0)
                note = Py.Fmt("parameter(s) {0} not found - bounding box used",
                              string.Join(", ", missing.Select(m => Py.Fmt("'{0}'", m))));
            return (dx, dy, dh, note);
        }

        // ------------------------------------------------------------------
        // dialog / pipeline choices
        // ------------------------------------------------------------------

        /// <summary>A family type's line in the dialog: "{type label}   ({n} placed)".</summary>
        public static string TypeOptionLabel(string typeLabel, int placed)
        {
            return Py.Fmt("{0}   ({1} placed)", typeLabel, placed);
        }

        /// <summary>A chamber's tick-box text: "{Mark or &lt;no mark&gt;}   (Id {id})".</summary>
        public static string ChamberRowLabel(string mark, long id)
        {
            return Py.Fmt("{0}   (Id {1})", Py.Truthy(mark) ? mark : "<no mark>", id);
        }

        /// <summary>
        /// The section type label per final letter when the pipeline runs the
        /// tool headless: the remembered type (or per-side type), else the
        /// first label.
        /// </summary>
        public static Dictionary<string, string> HeadlessTypes(JObj rem, IList<string> vftLabels)
        {
            var types = new Dictionary<string, string>();
            var sideTypes = rem.Get("side_types") as IDictionary<string, object>;
            foreach (string letter in SIDE_LETTERS)
            {
                object want;
                if (Py.Truthy(rem.Get("same"))) want = rem.Get("type");
                else
                {
                    object side = sideTypes != null && sideTypes.ContainsKey(letter) ? sideTypes[letter] : null;
                    want = Py.Truthy(side) ? side : rem.Get("type");
                }
                var s = want as string;
                types[letter] = s != null && vftLabels.Contains(s) ? s : vftLabels[0];
            }
            return types;
        }

        /// <summary>
        /// The dialog's choices written back into the settings (the body of the
        /// script's try block before save_settings).
        /// </summary>
        public static void StoreSettings(JObj settings, double? offsetMm, double? heightMm, double? depthMm,
                                         object sizeMode, string paramX, string paramY, string paramH, double? clearMm,
                                         bool sameType, bool cutOnly, IDictionary<string, string> types)
        {
            if (offsetMm != null)
            {
                settings[CS.SETTINGS_SECTION_OFFSET] = offsetMm.Value;
                settings[CS.SETTINGS_SECTION_HEIGHT] = (object)heightMm;
                settings[CS.SETTINGS_SECTION_DEPTH] = (object)depthMm;
            }
            settings[CS.SETTINGS_SIZE_MODE] = sizeMode;
            if (CS.SIZE_PARAMS.Equals(sizeMode))
            {
                settings[CS.SETTINGS_SIZE_PARAM_X] = paramX;
                settings[CS.SETTINGS_SIZE_PARAM_Y] = paramY;
                settings[CS.SETTINGS_SIZE_PARAM_H] = paramH;
                settings[CS.SETTINGS_SIZE_CLEAR] = (object)clearMm;
            }
            settings[CS.SETTINGS_SECTION_SAME_TYPE] = sameType;
            settings[CS.SETTINGS_SECTION_CUT_ONLY] = cutOnly;
            var sides = new JObj();
            foreach (var kv in types) sides[kv.Key] = kv.Value;
            settings[CS.SETTINGS_SECTION_SIDE_TYPES] = sides;
            if (sameType) settings[CS.SETTINGS_SECTION_TYPE] = types["A"];
        }

        // ------------------------------------------------------------------
        // report texts
        // ------------------------------------------------------------------

        /// <summary>
        /// The report's section type: one name when every needed letter shares
        /// it, else "A=name, B=name, ...".
        /// </summary>
        public static string SectionTypeSummary(IList<(string letter, string name)> perLetter)
        {
            var names = new HashSet<string>(perLetter.Select(p => p.name));
            if (names.Count == 1) return perLetter[0].name;
            return string.Join(", ", perLetter.Select(p => Py.Fmt("{0}={1}", p.letter, p.name)));
        }

        public static string SourceLine(string source, int chambers, string sectionTypeSummary)
        {
            return Py.Fmt("**Family / source:** {0}  |  **Chambers:** {1}  |  **Section type:** {2}",
                          source, chambers, sectionTypeSummary);
        }

        public static string BoxDescParams(string paramX, string paramY, string paramH, double clearMm)
        {
            return Py.Fmt("**Box:** from parameters '{0}' x '{1}' x '{2}' + {3:.0f} mm clearance each side",
                          paramX, paramY, paramH, clearMm);
        }

        public static string BoxDescFixed(double offsetMm, double heightMm, double depthMm)
        {
            return Py.Fmt("**Offset:** {0:.0f} mm  |  **Height:** {1:.0f} mm  |  **Depth:** {2:.0f} mm",
                          offsetMm, heightMm, depthMm);
        }

        public static string BoxLine(string boxDesc, int created, int planned, int assocStored)
        {
            return Py.Fmt("{0}  |  **Sections created:** {1} of {2} planned  |  **Associations stored:** {3}",
                          boxDesc, created, planned, assocStored);
        }

        /// <summary>One "- stem: X x Y x H m" line of the chamber sizes (feet in, metres out).</summary>
        public static string DimsLine(string stem, double dx, double dy, double dh, string note)
        {
            return Py.Fmt("- {0}: {1:.2f} x {2:.2f} x {3:.2f} m{4}", stem, dx * 0.3048, dy * 0.3048, dh * 0.3048,
                          Py.Truthy(note) ? "  -  " + note : "");
        }

        /// <summary>The "Pipework checked" paragraph.</summary>
        public static string MepNote(int runs, int fittings, int noConn, int excluded, int links, bool cutOnly,
                                     bool haveMep)
        {
            string note = Py.Fmt("**Pipework checked:** {0} run(s), {1} fitting(s) by their connectors", runs, fittings);
            if (noConn != 0) note += Py.Fmt(" ({0} without connectors ignored)", noConn);
            if (links != 0) note += Py.Fmt(", including {0} linked model(s)", links);
            if (excluded != 0)
                note += Py.Fmt("; {0} element(s) left out as chambers of the sectioned family type(s) or nested in them",
                               excluded);
            if (!cutOnly)
                note += "  -  the pipework check is OFF, so every side was created (counts shown for information).";
            else if (!haveMep)
                note += "  -  no pipes, conduits, ducts or cable trays found in the model or its loaded links, so the " +
                        "cut check was skipped and every side was kept.";
            return note;
        }

        public static string LinksUnreadableNote(string detail)
        {
            return Py.Fmt("**Links file unreadable - associations NOT saved** (sections were still created). The " +
                          "existing links file was left untouched. Fix or delete it, then run Match Sections " +
                          "(Associate only) to store the associations. Detail: {0}", detail);
        }

        public static string AssocFailedNote(string detail)
        {
            return Py.Fmt("**Association save FAILED:** {0}  (the sections were still created - run Match Sections " +
                          "to associate them).", detail);
        }

        /// <summary>One row of the created-sections table.</summary>
        public static object[] TableRow(string stem, int idx, string letter, int cuts, string typeName, string name)
        {
            return new object[]
            {
                stem, "SIDE " + letter, Py.Fmt("{0} ({1})", SIDE_LETTERS[idx], SIDE_LABELS[idx]),
                Py.Str(cuts), typeName, name,
            };
        }

        public static readonly string[] TABLE_COLUMNS =
        {
            "Chamber", "Section", "Chamber side", "Pipework cut", "Section type", "Section view",
        };

        /// <summary>"- stem: A (+X) = n, B (+Y) = n, ..." - the cuts on every side of one chamber.</summary>
        public static string CutsLine(string stem, IList<int> counts)
        {
            var parts = new List<string>();
            for (int i = 0; i < SIDE_LETTERS.Length; i++)
                parts.Add(Py.Fmt("{0} ({1}) = {2}", SIDE_LETTERS[i], SIDE_LABELS[i], counts[i]));
            return Py.Fmt("- {0}: {1}", stem, string.Join(", ", parts));
        }

        /// <summary>
        /// The sides not created and the chambers where no side cut anything
        /// (only with the pipework check on): (dropped (stem, side index),
        /// empty chamber stems).
        /// </summary>
        public static (List<(string stem, int side)> dropped, List<string> empty) DroppedSides(
            IEnumerable<(string stem, IEnumerable<int> keptSides, bool allKept)> jobs, bool cutOnly, bool haveMep)
        {
            var dropped = new List<(string stem, int side)>();
            var empty = new List<string>();
            if (!cutOnly) return (dropped, empty);
            foreach (var job in jobs)
            {
                if (job.allKept)
                {
                    if (haveMep) empty.Add(job.stem);
                    continue;
                }
                var kept = new HashSet<int>(job.keptSides);
                for (int i = 0; i < SIDE_LETTERS.Length; i++)
                    if (!kept.Contains(i)) dropped.Add((job.stem, i));
            }
            return (dropped, empty);
        }

        public static string DroppedHeader(int n)
        {
            return Py.Fmt("**{0} side(s) not created - no pipework crosses the section plane:**", n);
        }

        public static string DroppedLine(string stem, int side)
        {
            return Py.Fmt("- {0}: chamber side {1} ({2})", stem, SIDE_LETTERS[side], SIDE_LABELS[side]);
        }

        public static string EmptyChambersLine(IList<string> stems)
        {
            return Py.Fmt("**{0} chamber(s) where NO side cuts any pipework - all four sides kept:** {1}",
                          stems.Count, string.Join(", ", stems));
        }

        // ------------------------------------------------------------------
        // the whole report (section 5 of the script)
        // ------------------------------------------------------------------

        /// <summary>What the report needs of one resolved chamber.</summary>
        public sealed class ReportJob
        {
            public string Stem;
            /// <summary>(dx, dy, dh) in feet - only with the sizes from parameters.</summary>
            public (double dx, double dy, double dh)? Dims;
            public string DimsNote = "";
            public IList<int> Counts;
            public IList<(int sideIndex, string localLetter, string finalLetter)> Sides;
            public bool AllKept;
        }

        /// <summary>Everything section 5 of the script prints from.</summary>
        public sealed class ReportData
        {
            public string Source;
            /// <summary>(letter, section type name) for each needed final letter.</summary>
            public IList<(string letter, string name)> SideTypeNames;
            public bool ByParams;
            public string ParamX, ParamY, ParamH;
            public double? ClearMm, OffsetMm, HeightMm, DepthMm;
            public int Planned;
            public int AssocStored;
            public IList<ReportJob> Jobs;
            public int Runs, Fittings, NoConn, Excluded, Links;
            public bool CutOnly;
            public bool HaveMep;
            /// <summary>str() of the links-file read error, null when none.</summary>
            public string AssocReadError;
            /// <summary>str() of the association save error, null when none.</summary>
            public string AssocError;
            /// <summary>(stem, local side index, final letter, cuts, section type name, view name).</summary>
            public IList<(string stem, int idx, string letter, int cuts, string typeName, string name)> Created;
            public IList<(string ident, string msg)> Skipped;
            public IList<(string stem, string letter, string msg)> Errors;
        }

        /// <summary>
        /// Section 5 of the script: every print_md line and the table, in
        /// order, through <paramref name="printMd"/> and
        /// <paramref name="printTable"/> (rows, columns).
        /// </summary>
        public static void Report(ReportData r, Action<string> printMd, Action<List<object[]>, IList<string>> printTable)
        {
            printMd("### Create chamber sections");
            // Section type(s): collapse to one label if every side shares it, else list.
            printMd(SourceLine(r.Source, r.Jobs.Count, SectionTypeSummary(r.SideTypeNames)));
            string boxDesc = r.ByParams
                ? BoxDescParams(r.ParamX, r.ParamY, r.ParamH, r.ClearMm.Value)
                : BoxDescFixed(r.OffsetMm.Value, r.HeightMm.Value, r.DepthMm.Value);
            printMd(BoxLine(boxDesc, r.Created.Count, r.Planned, r.AssocStored));
            if (r.ByParams)
            {
                printMd("**Chamber sizes used** (X x Y x height):");
                foreach (ReportJob job in r.Jobs)
                {
                    var d = job.Dims.Value;
                    printMd(DimsLine(job.Stem, d.dx, d.dy, d.dh, job.DimsNote));
                }
            }
            printMd(MepNote(r.Runs, r.Fittings, r.NoConn, r.Excluded, r.Links, r.CutOnly, r.HaveMep));
            if (r.AssocReadError != null) printMd(LinksUnreadableNote(r.AssocReadError));
            if (r.AssocError != null) printMd(AssocFailedNote(r.AssocError));
            var rows = new List<object[]>();
            foreach (var c in r.Created) rows.Add(TableRow(c.stem, c.idx, c.letter, c.cuts, c.typeName, c.name));
            printTable(rows, TABLE_COLUMNS);

            // Cuts counted on EVERY side, created or not, so a wrong keep / drop can
            // be read straight off the report.
            if (r.HaveMep)
            {
                printMd("**Cuts per chamber side** (side letter = chamber side, before re-lettering):");
                foreach (ReportJob job in r.Jobs) printMd(CutsLine(job.Stem, job.Counts));
            }

            // Sides not created because nothing crosses their plane.
            var drop = DroppedSides(r.Jobs.Select(j => (j.Stem, j.Sides.Select(s => s.sideIndex), j.AllKept)),
                                    r.CutOnly, r.HaveMep);
            if (drop.dropped.Count > 0)
            {
                printMd(DroppedHeader(drop.dropped.Count));
                foreach (var dr in drop.dropped) printMd(DroppedLine(dr.stem, dr.side));
            }
            if (drop.empty.Count > 0) printMd(EmptyChambersLine(drop.empty));
            if (r.Skipped.Count > 0)
            {
                printMd(Py.Fmt("**{0} chamber(s) skipped:**", r.Skipped.Count));
                foreach (var s in r.Skipped) printMd(Py.Fmt("- {0}: {1}", s.ident, s.msg));
            }
            if (r.Errors.Count > 0)
            {
                printMd(Py.Fmt("**{0} section(s) failed:**", r.Errors.Count));
                foreach (var e in r.Errors) printMd(Py.Fmt("- {0} SIDE {1}: {2}", e.stem, e.letter, e.msg));
            }
        }
    }
}
