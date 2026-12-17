using System;
using System.Collections.Generic;

namespace DCAccelerate.Core
{
    /// <summary>
    /// Ribbon panel visibility rules (the pure half of pymep_ribbon.py).
    /// Settings > Ribbon Panels stores the hidden panels as their
    /// display-title prefixes ('hidden_panels': ["Networks", ...]) in the
    /// settings file, so the choice survives updates. The versioned Setup
    /// panel is never hidden - it carries Settings itself.
    /// </summary>
    public static class RibbonPanels
    {
        /// <summary>Display-title prefixes of every hideable panel, ribbon order.</summary>
        public static readonly string[] HIDEABLE_PANELS =
        {
            "Civil 3D Conversion", "Electrical", "Drainage",
            "Pipe Networks", "Networks", "Topography",
            "Fencing", "Path", "Chamber Drawing Setup",
            "Parameters", "Project Data Transfer",
            "Annotate", "Conduits", "Manhole Plan", "COBie",
            "Struct", "Site", "Bridges", "CAD Coordination"
        };

        /// <summary>
        /// The HIDEABLE_PANELS entry a panel title matches, or null.
        /// Longest prefix wins so 'Pipe Networks' never matches 'Networks'.
        /// </summary>
        public static string PanelKey(string title)
        {
            string best = null;
            if (title == null) return null;
            foreach (var prefix in HIDEABLE_PANELS)
            {
                if (title.StartsWith(prefix, StringComparison.Ordinal))
                {
                    if (best == null || prefix.Length > best.Length) best = prefix;
                }
            }
            return best;
        }

        /// <summary>The hidden-panel titles stored in settings ('hidden_panels'), as a set.</summary>
        public static HashSet<string> HiddenFromSettings(JObj settings)
        {
            var res = new HashSet<string>(StringComparer.Ordinal);
            var arr = settings == null ? null : settings.GetArr("hidden_panels");
            if (arr != null)
                foreach (var x in arr)
                    if (x is string) res.Add((string)x);
            return res;
        }
    }
}
