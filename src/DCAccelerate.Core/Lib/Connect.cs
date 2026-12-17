using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Build elbow fittings between consecutive duct straights (port of
    /// lib/pymep_connect.py) - the pure half: the Mark pattern, the radius
    /// lookup from the plan_bend_outlines CSV and the texts. The Revit half
    /// (BuildConnections) is in src/DCAccelerate/Lib/Connect.Revit.cs.
    /// </summary>
    public static partial class Connect
    {
        public static readonly Regex MARK_RE = new Regex(@"^C(\d+)-O(\d+)$");

        // Elbow radius is exposed under several names depending on family. We try
        // each in order. "Throat Fixed Radius" is the Sheet Metal rectangular elbow
        // family; "Nominal Radius" is the generic one; "Radius" is a common custom
        // one.
        public static readonly string[] RADIUS_PARAM_NAMES =
        {
            "Throat Fixed Radius",
            "Nominal Radius",
            "Radius",
            "Bend Radius",
        };

        /// <summary>
        /// int(row[key]) inside the radius loop: KeyError and ValueError are
        /// skipped by the caller; int(None) of a short row raised IronPython's
        /// TypeError, which the loop did not catch.
        /// </summary>
        private static int IntCell(IDictionary<string, string> row, string key)
        {
            string v;
            if (!row.TryGetValue(key, out v)) throw new KeyError(key);
            if (v == null)
                throw new InvalidCastException("Multiple targets could match: int(type, Extensible[float]), int(type, IList[Byte]), int(type, object)");
            return Py.Int(v);
        }

        private static double FloatCell(IDictionary<string, string> row, string key)
        {
            string v;
            if (!row.TryGetValue(key, out v)) throw new KeyError(key);
            // float(None) raised IronPython's SystemError, which the loop did not catch
            if (v == null) throw new NullReferenceException();
            return Py.Float(v);
        }

        /// <summary>
        /// Step 1 of build_connections: one entry per (collection, bend_idx) -
        /// the pipe bend radius in mm, rows without usable numbers skipped.
        /// Raises ValueError when nothing is left.
        /// </summary>
        public static Dictionary<(int col, int bidx), double> LoadRadii(IEnumerable<Dictionary<string, string>> bendRows)
        {
            var radii = new Dictionary<(int col, int bidx), double>();
            foreach (var row in bendRows)
            {
                int col, bidx;
                double r;
                try
                {
                    col = IntCell(row, "Collection");
                    bidx = IntCell(row, "BendIdx");
                    r = FloatCell(row, "PipeBendRadius_mm");
                }
                catch (Exception ex) when (ex is KeyError || ex is ValueError)
                {
                    continue;
                }
                radii[(col, bidx)] = r;
            }
            if (radii.Count == 0)
                throw new ValueError(
                    "No PipeBendRadius_mm values found in the plan_bend_outlines CSV. "
                    + "Re-run Export Pipework Data so the column is written.");
            return radii;
        }

        /// <summary>"C{col}-O{order}" (after strip) as (col, order); null for an empty Mark or one that does not match.</summary>
        public static (int col, int order)? ParseMark(string mark)
        {
            if (string.IsNullOrEmpty(mark)) return null;
            Match m = MARK_RE.Match(Py.Strip(mark));
            if (!m.Success) return null;
            return (Py.Int(m.Groups[1].Value), Py.Int(m.Groups[2].Value));
        }

        /// <summary>The bend indices of one collection, ascending.</summary>
        public static List<int> ColBendIndices(Dictionary<(int col, int bidx), double> radii, int col)
        {
            return Py.Sorted(radii.Keys.Where(k => k.col == col).Select(k => k.bidx));
        }

        /// <summary>"C{col}-O{oa}@{ob}" - the elbow's Mark and log tag.</summary>
        public static string Tag(int col, int oa, int ob)
        {
            return Py.Fmt("C{}-O{}@{}", col, oa, ob);
        }

        /// <summary>The line logged after an elbow, by what happened to its radius.</summary>
        public static string RadiusLine(string tag, bool haveRadius, string setName, double rMm)
        {
            if (!haveRadius) return Py.Fmt("  {}: elbow OK, no bend radius available", tag);
            if (!string.IsNullOrEmpty(setName))
                return Py.Fmt("  {}: elbow OK, {} = {:.0f} mm", tag, setName, rMm);
            return Py.Fmt("  {}: elbow OK, **no radius param found** "
                          + "(tried {})", tag, string.Join(", ", RADIUS_PARAM_NAMES));
        }
    }
}
