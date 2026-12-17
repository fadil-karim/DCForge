using System.Collections.Generic;
using DCAccelerate.UI;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The Bridges list dialog, shared by Bridge Builder (edit a built bridge,
    /// delete one, or build a new one), Update Bridges (which bridges to
    /// update) and Delete Bridges (which bridges to delete or forget) - port of
    /// lib/pymep_bridge_dialog.py. The window is DCAccelerate.UI.BridgesWindow.
    /// </summary>
    public static class BridgeDialog
    {
        /// <summary>
        /// What the dialog hands back: ("new", None), ("edit", name),
        /// ("update", [names]), ("delete", [names]) or ("forget", [names]).
        /// </summary>
        public sealed class Choice
        {
            /// <summary>choice[0]: "new", "edit", "update", "delete" or "forget".</summary>
            public readonly string Action;
            /// <summary>choice[1] for "edit": the bridge's name (null otherwise).</summary>
            public readonly string Name;
            /// <summary>choice[1] for "update", "delete" and "forget": the names (null otherwise).</summary>
            public readonly List<string> Names;

            public Choice(string action, string name, List<string> names)
            {
                Action = action;
                Name = name;
                Names = names;
            }
        }

        /// <summary>
        /// Show the dialog. ("new", None), ("edit", name), ("update", [names]),
        /// ("delete", [names]), ("forget", [names]) or null when cancelled.
        /// </summary>
        public static Choice Choose(IList<BridgeRevit.BridgeRow> rows, string mode, string intro = "", string hint = "")
        {
            var win = new BridgesWindow(rows, mode, intro, hint);
            win.ShowDialog();
            return win.Result;
        }
    }
}
