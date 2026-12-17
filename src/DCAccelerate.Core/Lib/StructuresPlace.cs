using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Place a Revit family instance at every LandXML structure of a chosen
    /// network + type (port of lib/pymep_structures_place.py). This half is
    /// pure: the candidate parameter names and the report text. The Revit
    /// half lives in src/DCAccelerate/Lib/StructuresPlace.Revit.cs.
    ///
    /// Uses the SAME survey->internal transform as the pipe placer
    /// (LandXmlPlace2.ChooseSurveyTransform): the explicit Settings
    /// transform first, then the model's own survey position
    /// (GetProjectPosition) as an automatic fallback - so structures land in
    /// exactly the same coordinate frame as the pipes.
    ///
    /// Each instance is placed at the structure's plan position (E, N) and at
    /// its rim elevation (falling back to the lowest invert, then 0). The
    /// structure name is written to the instance Mark; rim and invert levels
    /// are written to instance parameters when matching ones exist.
    /// </summary>
    public static partial class StructuresPlace
    {
        /// <summary>Candidate instance-parameter names for the rim/cover level.</summary>
        public static readonly string[] RIM_PARAM_NAMES =
        {
            "Rim Level", "Cover Level", "Rim Elevation", "Cover Elevation",
            "Top Elevation", "Top Level", "Lid Level", "Elevation",
            "Level", "MH Cover Level",
        };

        /// <summary>Candidate instance-parameter names for the invert.</summary>
        public static readonly string[] INVERT_PARAM_NAMES =
        {
            "Invert Level", "Invert Elevation", "Base Level",
            "Sump Level", "Bottom Level", "Channel Invert Level",
        };

        /// <summary>log(msg) when there is a log (_say).</summary>
        public static void Say(System.Action<string> log, string m)
        {
            if (log != null) log(m);
        }

        /// <summary>
        /// The parameter-hit tally as place_structures reports it (_fmt_hits):
        /// "'Name' xN, ..." most hits first (ties keep their first-hit
        /// order), or "(no matching parameter found)".
        /// </summary>
        public static string FmtHits(IEnumerable<KeyValuePair<string, int>> d)
        {
            List<KeyValuePair<string, int>> items = d == null ? new List<KeyValuePair<string, int>>() : d.ToList();
            if (items.Count == 0) return "(no matching parameter found)";
            return string.Join(", ", Py.Sorted(items, kv => -kv.Value)
                                        .Select(kv => Py.Pct("'%s' x%d", kv.Key, kv.Value)));
        }

        /// <summary>
        /// The closing report lines of place_structures, in order, from its
        /// counters (everything it says after the parameter pass).
        /// </summary>
        public static List<string> ParamReport(int created, int failed, string mode, int markSet, int offsetSet,
                                               int rimSet, int invSet,
                                               IEnumerable<KeyValuePair<string, int>> rimParamHits,
                                               IEnumerable<KeyValuePair<string, int>> invParamHits)
        {
            var lines = new List<string>
            {
                Py.Fmt("Inserted at Z=0; Mark set on **{}**.", markSet),
                Py.Fmt("Offset from Host set to the rim level on **{}** of {}.", offsetSet, created),
            };
            if (offsetSet == 0 && created > 0)
                lines.Add("NOTE: couldn't write 'Offset from Host' / 'Elevation from " +
                          "Level' on this family - tell me the parameter that controls " +
                          "its height and I'll target it.");
            if (rimSet != 0 || invSet != 0)
                lines.Add(Py.Fmt("Also wrote named rim/invert params (rim {}, invert {}).",
                                 FmtHits(rimParamHits), FmtHits(invParamHits)));
            lines.Add(Py.Fmt("### Placed **{}** structures, failed **{}** (transform: {})", created, failed, mode));
            return lines;
        }
    }
}
