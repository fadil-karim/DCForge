using System;
using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure helpers of Modelling > Gully to MH
    /// (02_Modelling.panel/01_GullyToManhole.pushbutton/script.py): the
    /// remembered-number prompt's text handling and the "which mode does
    /// this selection mean" decision. The Revit tests (outlet connector,
    /// name keywords) come in as predicates so the decision can be tested
    /// with plain objects.
    /// </summary>
    public static class GullyToManholeLogic
    {
        public const string TITLE = "Gully to MH";

        public const string MODE_BOTH = "both";
        public const string MODE_MULTI = "multi";
        public const string MODE_GULLY = "gully";
        public const string MODE_MANHOLE = "manhole";

        // ---- _ask_num --------------------------------------------------------

        /// <summary>
        /// The prompt's prefilled text: str(s.get(key, default)) - a stored
        /// float reads "300.0", the int default "300".
        /// </summary>
        public static string AskDefaultText(JObj settings, string key, int @default)
        {
            return Py.Str(settings.Get(key, @default));
        }

        /// <summary>
        /// The typed answer as a number. Empty (or blank) input -> float(blank);
        /// text that isn't a number -> float(blank) with <paramref name="notANumber"/>
        /// set, so the caller shows <see cref="BadNumberMessage"/>.
        /// </summary>
        public static double ParseAnswer(string ans, int blank, out bool notANumber)
        {
            notANumber = false;
            if (Py.Strip(ans).Length == 0) return (double)blank;
            double v;
            if (Py.TryFloat(ans, out v)) return v;
            notANumber = true;
            return (double)blank;
        }

        /// <summary>"'{}' isn't a number - using {}." (blank is the int the script passed).</summary>
        public static string BadNumberMessage(string ans, int blank)
        {
            return Py.Fmt("'{}' isn't a number - using {}.", ans, blank);
        }

        // ---- the mode from the selection ---------------------------------------

        /// <summary>What the selection means; Mode is null when it means nothing yet.</summary>
        public sealed class ModeResult<T> where T : class
        {
            public string Mode { get; set; }
            public T Gully { get; set; }
            public T Manhole { get; set; }
            /// <summary>The multi-gully mode's gullies (also filled when one gully made it "both").</summary>
            public List<T> Gullies { get; set; }
        }

        /// <summary>
        /// The "len(sel) >= 2" block: split the selection into manholes vs
        /// gullies. A manhole is the structure with no pipe outlet (name
        /// keywords as a fallback); everything else with a pipe connector (or
        /// a gully-ish name) is treated as a gully. Exactly one manhole
        /// candidate plus 2+ gullies -> "multi", plus one gully -> "both";
        /// anything else leaves Mode null. (The Python compares element ids;
        /// a selection holds each element once, so identity is the same test.)
        /// </summary>
        public static ModeResult<T> SplitSelection<T>(IList<T> sel, Func<T, bool> looksLikeManhole,
                                                      Func<T, bool> hasPipeConnector,
                                                      Func<T, bool> looksLikeGully) where T : class
        {
            var res = new ModeResult<T> { Gullies = new List<T>() };
            if (sel.Count < 2) return res;
            var mhCandidates = new List<T>();
            foreach (T e in sel)
                if (looksLikeManhole(e) && !hasPipeConnector(e)) mhCandidates.Add(e);
            if (mhCandidates.Count == 1)
            {
                res.Manhole = mhCandidates[0];
                foreach (T e in sel)
                    if (!ReferenceEquals(e, res.Manhole) && (hasPipeConnector(e) || looksLikeGully(e)))
                        res.Gullies.Add(e);
                if (res.Gullies.Count >= 2)
                    res.Mode = MODE_MULTI;
                else if (res.Gullies.Count == 1)
                {
                    res.Gully = res.Gullies[0];
                    res.Mode = MODE_BOTH;
                }
            }
            return res;
        }

        /// <summary>
        /// One element selected: "gully" when it has a pipe connector or a
        /// gully-ish name, else "manhole" when it looks like one, else null
        /// (the script then asks what it is).
        /// </summary>
        public static string SingleMode<T>(T e, Func<T, bool> looksLikeManhole, Func<T, bool> hasPipeConnector,
                                           Func<T, bool> looksLikeGully)
        {
            if (hasPipeConnector(e) || looksLikeGully(e)) return MODE_GULLY;
            if (looksLikeManhole(e)) return MODE_MANHOLE;
            return null;
        }

        // ---- messages ----------------------------------------------------------

        /// <summary>The multi mode's closing alert.</summary>
        public static string MultiSummary(int done, int total, string manholeName, int failed)
        {
            return Py.Fmt("Connected {} of {} gullies into {}.{}\n\n" +
                          "See the output window for the levels and sizes used.",
                          done, total, manholeName,
                          failed == 0 ? "" : Py.Fmt("\n{} failed - see the output.", failed));
        }
    }
}
