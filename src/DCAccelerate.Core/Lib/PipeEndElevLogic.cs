using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure half of Pipe End Elev
    /// (06_Annotate.panel/02_PipeEndElev.pushbutton/script.py): picking the
    /// number out of a spot elevation's text, deciding whether the text can
    /// be rewritten with the invert level, and the closing report.
    /// PipeEndElevCommand supplies Revit's own unit parser and formatter.
    /// </summary>
    public static class PipeEndElevLogic
    {
        private static readonly Regex NumberRe = new Regex(@"-?\d[\d\s,.']*", RegexOptions.CultureInvariant);

        /// <summary>
        /// The text half of _number_in_unit(): the first number in
        /// <paramref name="text"/> with only its digits, a minus sign and
        /// the decimal separator <paramref name="dec"/> (turned into '.')
        /// kept - what the script hands to float(). null when the text
        /// holds no number at all.
        /// </summary>
        public static string NumberText(string text, char dec)
        {
            Match m = NumberRe.Match(text);
            if (!m.Success)
                return null;
            var kept = new StringBuilder();
            foreach (char ch in m.Value)
            {
                if (char.IsDigit(ch) || ch == '-')
                    kept.Append(ch);
                else if (ch == dec)
                    kept.Append('.');
            }
            return kept.ToString();
        }

        /// <summary>
        /// The decision half of _invert_text(): the spot's display text
        /// <paramref name="current"/> with its number lowered by the outside
        /// radius, or (null, reason). The number is read with Revit's own
        /// unit parser and written back with Revit's own formatter, and the
        /// rewrite only goes ahead when the formatted current value is found
        /// verbatim in the current text and the new text parses back to the
        /// new value - so prefixes, suffixes, thousands separators and
        /// metre-formatted spots either work or are left alone, never
        /// silently wrong.
        ///
        /// The three callbacks are the script's helpers with their Revit
        /// arguments already bound: _parse_length(units, text),
        /// _number_in_unit(text, fmt) and _format_length(units, fmt, value).
        /// </summary>
        public static (string text, string why) InvertText(
            string current, double radiusFt,
            Func<string, double?> parseLength,
            Func<string, double?> numberInUnit,
            Func<double, string> formatLength)
        {
            var candidates = new List<double>();
            double?[] found = { parseLength(current), numberInUnit(current) };
            foreach (double? v in found)
            {
                if (v != null && !candidates.Any(c => c == v.Value))
                    candidates.Add(v.Value);
            }
            if (candidates.Count == 0)
                return (null, "value text not understood");
            foreach (double valueFt in candidates)
            {
                string oldTxt = formatLength(valueFt);
                if (string.IsNullOrEmpty(oldTxt) || !Py.In(oldTxt, current))
                    continue;
                double target = valueFt - radiusFt;
                string newTxt = formatLength(target);
                if (string.IsNullOrEmpty(newTxt))
                    continue;
                double? back = parseLength(newTxt);
                if (back == null)
                    back = numberInUnit(newTxt);
                double? backOld = parseLength(oldTxt);
                if (backOld == null)
                    backOld = numberInUnit(oldTxt);
                // allow the display rounding seen on the current value, at least 5 mm
                double tol = RevitUtil.Mm2Ft(5.0);
                if (backOld != null)
                {
                    double rounding = 2.0 * Math.Abs(backOld.Value - valueFt);
                    tol = rounding > tol ? rounding : tol;      // max(tol, ...): the first unless the second is larger
                }
                if (back == null || Math.Abs(back.Value - target) > tol)
                    continue;
                return (ReplaceFirst(current, oldTxt, newTxt), "");
            }
            return (null, "formatted value not found in the text");
        }

        /// <summary>text.replace(old, new, 1)</summary>
        private static string ReplaceFirst(string text, string oldValue, string newValue)
        {
            int i = text.IndexOf(oldValue, StringComparison.Ordinal);
            if (i < 0) return text;
            return text.Substring(0, i) + newValue + text.Substring(i + oldValue.Length);
        }

        /// <summary>
        /// The closing alert - or null when every pipe got both of its spots
        /// with the invert value written, which the script does not report.
        /// </summary>
        public static string Report(int placed, int pipes, int overrideSkipped,
                                    IDictionary<string, int> overrideReasons, int verticalPipes,
                                    int skipNoEndpoints, int skipNoReference, int skipApiReturnedNone,
                                    int skipApiException, string lastExceptionMsg)
        {
            if (!(placed == 0 || (skipNoReference + skipApiReturnedNone
                                  + skipApiException + skipNoEndpoints
                                  + overrideSkipped) > 0))
                return null;
            var lines = new List<string> { Py.Fmt("Placed: {}    Pipes selected: {}", placed, pipes) };
            if (overrideSkipped != 0)
                lines.Add(Py.Fmt("Invert value NOT written on {} spot(s) - they show " +
                                 "the CENTRELINE level: {}",
                                 overrideSkipped,
                                 string.Join("; ", Py.Sorted(overrideReasons, kv => (kv.Key, kv.Value))
                                                     .Select(kv => Py.Fmt("{} x {}", kv.Value, kv.Key)))));
            if (verticalPipes != 0)
                lines.Add(Py.Fmt("Vertical pipes (placed with default +Y offset): {}",
                                 verticalPipes));
            if (skipNoEndpoints != 0)
                lines.Add(Py.Fmt("Skipped (no usable centreline): {}",
                                 skipNoEndpoints));
            if (skipNoReference != 0)
                lines.Add(Py.Fmt("Skipped (no Reference could be built for the pipe " +
                                 "centreline - try a different view): {}",
                                 skipNoReference));
            if (skipApiReturnedNone != 0)
                lines.Add(Py.Fmt("NewSpotElevation returned null: {}  (often means " +
                                 "the active SpotDimensionType isn't valid for pipes)",
                                 skipApiReturnedNone));
            if (skipApiException != 0)
                lines.Add(Py.Fmt("NewSpotElevation threw an exception: {}  (last: {})",
                                 skipApiException, lastExceptionMsg));
            return string.Join("\n\n", lines);
        }
    }
}
