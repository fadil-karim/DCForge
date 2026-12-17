using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure helpers of the Update Pipes button script
    /// (07_PipeNetworks.panel/02_UpdatePipes.pushbutton/script.py): which
    /// recorded lines and fittings the chosen scope covers, which old pipes
    /// are stale, and how the record is merged afterwards. The dialog and
    /// the helpers it shares with Lines to Pipes are in LinesToPipesLogic.
    /// </summary>
    public static class UpdatePipesLogic
    {
        /// <summary>in_scope: the recorded line UniqueIds inside the scope, sorted.</summary>
        public static List<string> InScope(JObj prevLinePipes, ICollection<string> scopeUids)
        {
            return Py.Sorted(prevLinePipes.Keys.Where(u => scopeUids.Contains(u)));
        }

        /// <summary>fresh: the scope's line UniqueIds the record does not know yet.</summary>
        public static List<string> Fresh(IEnumerable<string> scopeUids, JObj prevLinePipes)
        {
            return scopeUids.Where(u => !prevLinePipes.ContainsKey(u)).ToList();
        }

        /// <summary>
        /// del_fits: only the fittings that belong ENTIRELY to the scope are
        /// removed - fittings bridging out of the scope stay. An older record
        /// (fittings not mapped to their lines) drops them all only when the
        /// scope covers every recorded line; otherwise none, and
        /// <c>legacyKept</c> asks the caller to say so.
        /// </summary>
        public static (List<string> delFits, bool legacyKept) FittingsToDelete(
            JObj prevFittingLines, JArr prevFittingUids, ICollection<string> scopeUids, JObj prevLinePipes)
        {
            var delFits = new List<string>();
            foreach (var kv in prevFittingLines)
            {
                // `lus and all(u in scope_uids for u in lus)`
                if (kv.Value is JArr lus && lus.Count > 0 &&
                        lus.All(u => u is string s && scopeUids.Contains(s)))
                    delFits.Add(kv.Key);
            }
            bool legacyKept = false;
            if (prevFittingLines.Count == 0 && prevFittingUids.Count > 0)
            {
                if (prevLinePipes.Keys.All(u => scopeUids.Contains(u)))
                    delFits = prevFittingUids.OfType<string>().ToList();
                else
                    legacyKept = true;
            }
            return (delFits, legacyKept);
        }

        /// <summary>stale: the old pool pipes no run reused (their line is gone or now splits differently).</summary>
        public static List<string> Stale(IEnumerable<string> reusableUids, ICollection<string> keptUids)
        {
            return reusableUids.Distinct().Where(u => !keptUids.Contains(u)).ToList();
        }

        /// <summary>
        /// line_pipes after an update: the earlier map, each line that got
        /// pipes this run set to them, and every scoped line that got
        /// NOTHING dropped (its old pipes were swept).
        /// </summary>
        public static JObj MergeLinePipes(JObj prevLinePipes, IList<(string line, List<string> pieces)> built,
                                          ICollection<string> scopeUids)
        {
            var linePipes = new JObj();
            foreach (var kv in prevLinePipes)
                linePipes[kv.Key] = kv.Value;
            var builtUids = new HashSet<string>();
            foreach (var (line, pieces) in built)
            {
                if (pieces.Count > 0)
                {
                    linePipes[line] = new JArr(pieces.Cast<object>());
                    builtUids.Add(line);
                }
            }
            foreach (string lu in linePipes.Keys.ToList())
            {
                if (scopeUids.Contains(lu) && !builtUids.Contains(lu))
                    linePipes.Pop(lu);
            }
            return linePipes;
        }

        /// <summary>
        /// fitting_lines after an update: the earlier map without the
        /// fittings removed in scope, plus each fitting placed this run with
        /// the sorted distinct UniqueIds of the lines it joins.
        /// </summary>
        public static JObj MergeFittingLines(JObj prevFittingLines, IList<string> delFits,
                                             IList<(string fitting, List<string> lineUids)> fittings)
        {
            var rec = new JObj();
            foreach (var kv in prevFittingLines)
                rec[kv.Key] = kv.Value;
            foreach (string fu in delFits)
                rec.Pop(fu);
            foreach (var (fitting, lineUids) in fittings)
                rec[fitting] = new JArr(Py.Sorted(lineUids.Distinct()).Cast<object>());
            return rec;
        }
    }
}
