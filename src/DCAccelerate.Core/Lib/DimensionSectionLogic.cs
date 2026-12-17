using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure helpers of Chambers > Dimension Section
    /// (04_Chambers.panel/06_DimensionSection.pushbutton/script.py): the
    /// vector sums, the clustering of runs into columns / rows, the extent
    /// taken from the chamber's planes and the texts of the report rows.
    /// Points and directions are (x, y, z) tuples here; the command turns
    /// its XYZs into them.
    /// </summary>
    public static class DimensionSectionLogic
    {
        public const double MM_PER_FOOT = 304.8;

        public const double DUCT_MARGIN_MM = 300.0;      // allow ducts just outside the chamber shell
        public const double COL_TOL_MM = 50.0;           // ducts within this are the same column
        public const double ROW_TOL_MM = 50.0;           // ducts within this are the same row

        /// <summary>pt . dir, summed x, y, z in that order (along_right / along_up).</summary>
        public static double Along((double x, double y, double z) pt, (double x, double y, double z) dir)
        {
            return pt.x * dir.x + pt.y * dir.y + pt.z * dir.z;
        }

        /// <summary>
        /// _section_cross_point: where the segment p0-p1 crosses the plane
        /// (origin, normal), clamped to the segment; its midpoint when it runs
        /// parallel to the plane.
        /// </summary>
        public static (double x, double y, double z) SectionCrossPoint(
            (double x, double y, double z) p0, (double x, double y, double z) p1,
            (double x, double y, double z) planeOrigin, (double x, double y, double z) planeNormal)
        {
            double dx = p1.x - p0.x;
            double dy = p1.y - p0.y;
            double dz = p1.z - p0.z;
            double denom = dx * planeNormal.x + dy * planeNormal.y + dz * planeNormal.z;
            if (Math.Abs(denom) < 1.0e-9)
            {
                // Parallel to the cut plane - it does not cross. Use the midpoint.
                return ((p0.x + p1.x) * 0.5, (p0.y + p1.y) * 0.5, (p0.z + p1.z) * 0.5);
            }
            double num = (planeOrigin.x - p0.x) * planeNormal.x +
                         (planeOrigin.y - p0.y) * planeNormal.y +
                         (planeOrigin.z - p0.z) * planeNormal.z;
            double t = num / denom;
            if (t < 0.0) t = 0.0;
            else if (t > 1.0) t = 1.0;
            return (p0.x + dx * t, p0.y + dy * t, p0.z + dz * t);
        }

        /// <summary>
        /// The at(r, u) of _frame_at / _dimension_pipes: the model point
        /// whose coordinates across / up the view are (r, u), on the plane
        /// through anchor (whose own coordinates are (aR, aU)).
        /// </summary>
        public static (double x, double y, double z) At(
            (double x, double y, double z) anchor, (double x, double y, double z) right,
            (double x, double y, double z) up, double aR, double aU, double r, double u)
        {
            double dr = r - aR;
            double du = u - aU;
            return (anchor.x + right.x * dr + up.x * du,
                    anchor.y + right.y * dr + up.y * du,
                    anchor.z + right.z * dr + up.z * du);
        }

        /// <summary>The 8 corners of a box, in the Python's x, y, z loop order.</summary>
        public static List<(double x, double y, double z)> BoxCorners(
            (double x, double y, double z) min, (double x, double y, double z) max)
        {
            var res = new List<(double x, double y, double z)>();
            foreach (double x in new[] { min.x, max.x })
                foreach (double y in new[] { min.y, max.y })
                    foreach (double z in new[] { min.z, max.z })
                        res.Add((x, y, z));
            return res;
        }

        /// <summary>(min_r, max_r, min_u, max_u) of points in the view's frame.</summary>
        public static (double minR, double maxR, double minU, double maxU) Extent(
            IEnumerable<(double x, double y, double z)> points,
            Func<(double x, double y, double z), double> alongRight,
            Func<(double x, double y, double z), double> alongUp)
        {
            var rs = new List<double>();
            var us = new List<double>();
            foreach (var p in points)
            {
                rs.Add(alongRight(p));
                us.Add(alongUp(p));
            }
            return (PyMin(rs), PyMax(rs), PyMin(us), PyMax(us));
        }

        // min() / max() of a list of floats: the first value that nothing beats
        private static double PyMin(List<double> xs)
        {
            if (xs.Count == 0) throw new ValueError("min() arg is an empty sequence");
            double best = xs[0];
            for (int i = 1; i < xs.Count; i++) if (xs[i] < best) best = xs[i];
            return best;
        }

        private static double PyMax(List<double> xs)
        {
            if (xs.Count == 0) throw new ValueError("max() arg is an empty sequence");
            double best = xs[0];
            for (int i = 1; i < xs.Count; i++) if (xs[i] > best) best = xs[i];
            return best;
        }

        /// <summary>_inside_model_bb for a box that exists: the point within min - margin .. max + margin.</summary>
        public static bool InsideBox((double x, double y, double z) min, (double x, double y, double z) max,
                                     (double x, double y, double z) pt, double marginFt)
        {
            return min.x - marginFt <= pt.x && pt.x <= max.x + marginFt &&
                   min.y - marginFt <= pt.y && pt.y <= max.y + marginFt &&
                   min.z - marginFt <= pt.z && pt.z <= max.z + marginFt;
        }

        /// <summary>One cluster of _group: the first member's key and the members.</summary>
        public sealed class Cluster<T>
        {
            public double K;
            public List<T> Items = new List<T>();
        }

        /// <summary>
        /// _group: cluster items whose key lies within tol of a cluster's
        /// first member (the first such cluster wins). Clusters sorted by key
        /// (stable).
        /// </summary>
        public static List<Cluster<T>> Group<T>(IEnumerable<T> items, Func<T, double> key, double tol)
        {
            var clusters = new List<Cluster<T>>();
            foreach (T it in items)
            {
                double k = key(it);
                bool placed = false;
                foreach (Cluster<T> cl in clusters)
                {
                    if (Math.Abs(cl.K - k) <= tol)
                    {
                        cl.Items.Add(it);
                        placed = true;
                        break;
                    }
                }
                if (!placed)
                {
                    var c = new Cluster<T> { K = k };
                    c.Items.Add(it);
                    clusters.Add(c);
                }
            }
            Py.Sort(clusters, cl => cl.K);
            return clusters;
        }

        /// <summary>
        /// The first half of _plane_extent: the box extent, replaced across
        /// / up by the outermost plane positions where a direction has at
        /// least two. how is "planes" or "box".
        /// </summary>
        public static (double minR, double maxR, double minU, double maxU, string howR, string howU) ExtentFromPlanes(
            (double minR, double maxR, double minU, double maxU) box, IList<double> across, IList<double> upward)
        {
            double minR = box.minR, maxR = box.maxR, minU = box.minU, maxU = box.maxU;
            string howR = "box", howU = "box";
            if (across.Count >= 2)
            {
                minR = PyMin(across.ToList());
                maxR = PyMax(across.ToList());
                howR = "planes";
            }
            if (upward.Count >= 2)
            {
                minU = PyMin(upward.ToList());
                maxU = PyMax(upward.ToList());
                howU = "planes";
            }
            return (minR, maxR, minU, maxU, howR, howU);
        }

        /// <summary>
        /// The planes of a string that lie beyond the chamber's visible box:
        /// indexes into the string's planes (in plane-number order), given the
        /// reference positions read off the string (any order) and the box
        /// span [low, high] widened by tol. Positions are matched to planes by
        /// rank: the lowest position is the first plane, unless firstAt /
        /// lastAt (where the first and last plane sit on the same axis, when
        /// known) show the numbers falling along it - a section looking the
        /// other way - and then it is the last plane. Empty when the count of
        /// positions is not the count of planes.
        /// </summary>
        public static List<int> OutsidePlanes(IList<double> positions, int planes, double low, double high,
                                              double tol, double? firstAt, double? lastAt)
        {
            var res = new List<int>();
            if (positions.Count != planes) return res;
            bool falling = firstAt.HasValue && lastAt.HasValue && firstAt.Value > lastAt.Value;
            foreach (int rank in ChamberSections.OutsideSpan(positions, low, high, tol))
                res.Add(falling ? planes - 1 - rank : rank);
            return res;
        }

        /// <summary>The note dimension_view adds when the extent is not both ways from the planes.</summary>
        public static string ExtentNote(string howR, string howU)
        {
            return Py.Fmt("extent across: {0}, up: {1}", howR, howU);
        }

        /// <summary>
        /// The string sides _dimension_rule tries, in order: a z string to the
        /// right (vertical) first, an x / y string below (horizontal) first.
        /// </summary>
        public static string[] StringOrder(string axis)
        {
            string natural = axis == "z" ? "vertical" : "horizontal";
            return new[] { natural, natural == "vertical" ? "horizontal" : "vertical" };
        }

        // ------------------------------------------------------------------
        // Texts
        // ------------------------------------------------------------------

        /// <summary>'pipes + conduits' - the label of a centreline rule.</summary>
        public static string PipesLabel(IEnumerable<object> cats)
        {
            return string.Join(" + ", cats.Select(c => Py.Str(c) + "s"));
        }

        /// <summary>The label of a reference-plane rule: '&lt;axis&gt; &lt;spec&gt;'.</summary>
        public static string RuleLabel(object axis, object spec)
        {
            return Py.Fmt("{0} {1}", axis, spec);
        }

        /// <summary>"{n} {label} outside the chamber ignored"</summary>
        public static string RejectedNote(int rejected, string label)
        {
            return Py.Fmt("{0} {1} outside the chamber ignored", rejected, label);
        }

        /// <summary>"{n} run(s), {c} column(s) x {r} row(s)"</summary>
        public static string BankText(int runs, int columns, int rows)
        {
            return Py.Fmt("{0} run(s), {1} column(s) x {2} row(s)", runs, columns, rows);
        }

        /// <summary>chain(): "columns skipped (single column)".</summary>
        public static string ChainSkippedText(string what)
        {
            return Py.Fmt("{0} skipped (single {1})", what, Py.RStrip(what, "s"));
        }

        /// <summary>chain(): "{n} column(s) gave no centreline reference".</summary>
        public static string NoCentrelineNote(int missing, string what)
        {
            return Py.Fmt("{0} {1} gave no centreline reference", missing, Py.RStrip(what, "s") + "(s)");
        }

        /// <summary>
        /// The report row of one reference-plane string that was made:
        /// "z 1-: created z1 to z5 (chain of 5, vertical), skipped ...".
        /// </summary>
        public static string RuleCreatedText(string label, IList<string> used, bool chain, string how,
                                             IList<string> skipped, IList<string> dropped, IList<string> missing)
        {
            string text = Py.Fmt("{0}: created {1} to {2} ({3}, {4})",
                                 label, used[0], used[used.Count - 1],
                                 chain ? Py.Fmt("chain of {0}", used.Count) : "direct", how);
            if (skipped.Count > 0) text += ", skipped " + string.Join(", ", skipped);
            if (dropped.Count > 0) text += ", outside the outline: " + string.Join(", ", dropped);
            if (missing.Count > 0) text += ", not in family: " + string.Join(", ", missing);
            return text;
        }

        /// <summary>"{label}: only {n} usable plane(s)" with the missing names when there are any.</summary>
        public static string UsablePlanesText(string label, int count, IList<string> missing)
        {
            return Py.Fmt("{0}: only {1} usable plane(s){2}", label, count,
                          missing.Count > 0 ? " (missing " + string.Join(", ", missing) + ")" : "");
        }

        /// <summary>_make_string's error when fewer than two planes can be dimensioned.</summary>
        public static string TooFewUsableText(IList<string> usable)
        {
            return usable.Count > 0
                ? Py.Fmt("only {0} can be dimensioned here", usable[0])
                : "none of the planes can be dimensioned here";
        }

        /// <summary>setting_out(): the text when no plane gave a dimension.</summary>
        public static string SettingOutNotCreatedText(string spec, IList<string> tried)
        {
            string why = string.Join("; ", tried);
            return Py.Fmt("setting-out {0} NOT created ({1})", spec, why.Length > 0 ? why : "no plane given");
        }

        /// <summary>
        /// The 'x1', 'z3' ... names a spec asks for that the chamber lacks,
        /// and the numbers it has, lowest first.
        /// </summary>
        public static (List<string> missing, List<long> present) SplitWanted(string axis, IEnumerable<long> wanted,
                                                                             ICollection<long> found)
        {
            var missing = new List<string>();
            var present = new List<long>();
            foreach (long n in wanted)
            {
                if (found.Contains(n)) present.Add(n);
                else missing.Add(Py.Fmt("{0}{1}", axis, n));
            }
            return (missing, Py.Sorted(present));
        }

        /// <summary>The report's second line.</summary>
        public static string SummaryLine(int sections, string dimName, int made, IEnumerable<string> ruleLabels)
        {
            string rules = string.Join("; ", ruleLabels);
            return Py.Fmt("**Sections:** {0}  |  **Dimension type:** {1}  |  " +
                          "**Strings created:** {2}  |  **Rules:** {3}",
                          sections, string.IsNullOrEmpty(dimName) ? "(view default)" : dimName, made,
                          rules.Length > 0 ? rules : "none");
        }

        /// <summary>The note printed when the remembered / given dimension type is not in the project.</summary>
        public static string MissingTypeLine(string dimName)
        {
            return Py.Fmt("- Dimension type '{0}' was not found; the view default was used.", dimName);
        }

        /// <summary>One row of the report table: Section, Chamber, Strings, Notes.</summary>
        public static object[] ReportRow(string view, string chamber, IList<string> strings, IList<string> notes)
        {
            string s = strings == null ? "" : string.Join(" | ", strings);
            return new object[]
            {
                view,
                string.IsNullOrEmpty(chamber) ? "-" : chamber,
                s.Length > 0 ? s : "-",
                notes != null && notes.Count > 0 ? string.Join("; ", notes) : "",
            };
        }
    }
}
