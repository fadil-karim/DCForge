using System.Collections.Generic;
using DCAccelerate.UI;

using P2 = (double x, double y);

namespace DCAccelerate.Lib
{
    /// <summary>
    /// lib/pymep_lines_custom_ui.py - the clickable custom-slope plan window,
    /// shared by Lines to Pipes and Update Pipes. The window class itself is
    /// DCAccelerate.UI.LinesCustomWindow (the Python's CustomSlopeWindow, given the
    /// XAML path by its caller - the markup is compiled in here).
    /// </summary>
    public static class LinesCustomUi
    {
        /// <summary>
        /// Show the plan, return {line_index: slope_n} or null on cancel.
        /// <paramref name="preset"/> pre-fills already-known slopes (an update
        /// run re-asks only what it does not know).
        /// </summary>
        public static Dictionary<int, double> AskCustomSlopes(IList<(P2 a, P2 b)> linesMm, IEnumerable<int> customIdx,
                                                              IDictionary<int, double> preset = null)
        {
            var win = new LinesCustomWindow(linesMm, customIdx, preset);
            win.ShowDialog();
            return win.Result;
        }
    }
}
