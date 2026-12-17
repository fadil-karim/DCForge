using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Port of lib/pymep_pipe_to_family.py - place a family instance at the
    /// top of each selected element and, optionally, delete that element
    /// afterwards.
    ///
    /// The inverse of Structure to Pipe: where that turns a placeholder
    /// cylinder into a real pipe, this drops a real family (a chamber, a
    /// gully, a cover, a node) onto the top of pipes, conduits and other
    /// families that came in from a Civil 3D conversion.
    ///
    /// 'Top' depends on what was selected. Anything drawn as a line - pipe,
    /// conduit, duct, cable tray - gives the higher of its two endpoints, so
    /// a vertical riser gets the family on its head and a graded run gets it
    /// on its upstream end. A placed family gives its own XY with the top of
    /// its bounding box, so the family lands on its lid whatever its origin.
    ///
    /// The instance lands at that exact XYZ: it is placed on the host's own
    /// level and then nudged vertically to the point, which works whatever
    /// vertical origin the family uses.
    ///
    /// This file is the pure half (geometry and picker list shaping, tested
    /// by PipeToFamilyTests); the Revit access is in
    /// src/DCAccelerate/Lib/PipeToFamily.Revit.cs.
    /// </summary>
    public static partial class PipeToFamily
    {
        /// <summary>A nudge smaller than this is not worth a move.</summary>
        public const double MOVE_TOL_FT = 1e-9;

        /// <summary>
        /// One loaded, placeable family type as the picker lists it (the
        /// Python's {"cat", "fam", "type", "label", "id"} dict). Id is the
        /// FamilySymbol's ElementId in the add-in.
        /// </summary>
        public sealed class SymbolRow
        {
            public string Cat;
            public string Fam;
            public string Type;
            /// <summary>'Category : Family : Type'.</summary>
            public string Label;
            public object Id;

            public SymbolRow() { }

            public SymbolRow(string cat, string fam, string type, object id)
            {
                Cat = cat;
                Fam = fam;
                Type = type;
                Label = Py.Fmt("{} : {} : {}", cat, fam, type);
                Id = id;
            }
        }

        // ---------------------------------------------------------------------
        // pure geometry / list shaping
        // ---------------------------------------------------------------------

        /// <summary>
        /// The higher of two (x, y, z) endpoints - a line element's top.
        /// Ties go to the first, so a flat pipe keeps its start end.
        /// </summary>
        public static (double X, double Y, double Z) TopPoint((double X, double Y, double Z) p0,
                                                              (double X, double Y, double Z) p1)
        {
            return p0.Z >= p1.Z ? p0 : p1;
        }

        /// <summary>
        /// The top of a placed family: its own XY at the highest point of
        /// its bounding box. A zero-height box (an origin-only family) gives
        /// the point itself, never something below it.
        /// </summary>
        public static (double X, double Y, double Z) BoxTop(double x, double y, double minZ, double maxZ)
        {
            return (x, y, maxZ >= minZ ? maxZ : minZ);
        }

        /// <summary>
        /// The distinct values of a set built from <paramref name="items"/>,
        /// sorted case-insensitively. (Python sorted a set; two names that
        /// differ only in case keep their first-seen order here.)
        /// </summary>
        private static List<string> SortedLowerSet(IEnumerable<string> items)
        {
            var seen = new HashSet<string>();
            var distinct = new List<string>();
            foreach (string s in items)
                if (seen.Add(s)) distinct.Add(s);
            return Py.Sorted(distinct, s => s.ToLowerInvariant());
        }

        /// <summary>Sorted category names present in the picker rows.</summary>
        public static List<string> SymbolCategories(IEnumerable<SymbolRow> rows)
        {
            return SortedLowerSet(rows.Select(r => r.Cat));
        }

        /// <summary>Sorted family names inside one category.</summary>
        public static List<string> SymbolFamilies(IEnumerable<SymbolRow> rows, string cat)
        {
            return SortedLowerSet(rows.Where(r => r.Cat == cat).Select(r => r.Fam));
        }

        /// <summary>The rows of one category + family, in type order.</summary>
        public static List<SymbolRow> SymbolTypesIn(IEnumerable<SymbolRow> rows, string cat, string fam)
        {
            return rows.Where(r => r.Cat == cat && r.Fam == fam).ToList();
        }

        /// <summary>
        /// Rows whose 'Category : Family : Type' label contains EVERY
        /// whitespace-separated word of <paramref name="query"/>
        /// (case-insensitive). An empty query gives [] so the caller can fall
        /// back to the cascade.
        /// </summary>
        public static List<SymbolRow> SearchSymbolRows(IEnumerable<SymbolRow> rows, string query)
        {
            List<string> words = Py.Split((query ?? "").ToLowerInvariant());
            if (words.Count == 0) return new List<SymbolRow>();
            return rows.Where(r => words.All(w => Py.In(w, r.Label.ToLowerInvariant()))).ToList();
        }

        /// <summary>The one-line result sentence, built the same way everywhere.</summary>
        public static string PlacementSummary(int placed, int deleted, int failed)
        {
            string msg = Py.Fmt("Placed {} famil{} on top.", placed, placed == 1 ? "y" : "ies");
            if (deleted != 0)
                msg += Py.Fmt(" {} original(s) deleted.", deleted);
            if (failed != 0)
                msg += Py.Fmt(" {} failed - see the report.", failed);
            return msg;
        }

        /// <summary>
        /// The tuple sort key symbol_rows orders the rows by: category,
        /// family, type - each lower-cased.
        /// </summary>
        public static (string, string, string) RowSortKey(SymbolRow r)
        {
            return (r.Cat.ToLowerInvariant(), r.Fam.ToLowerInvariant(), r.Type.ToLowerInvariant());
        }
    }
}
