using System;
using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure helpers of Modelling > Connect Fixtures
    /// (02_Modelling.panel/03_ConnectFixtures.pushbutton/script.py and its
    /// ConnectWindow class): the dialog's defaults and texts, the Connect
    /// button's validation, the log lines and the nearest-main-segment pick.
    /// The geometry itself is DCAccelerate.Lib.ConnectFixtures.
    /// </summary>
    public static class ConnectFixturesLogic
    {
        public const string KEY_DIA = "fixture_branch_dia_mm";
        public const string KEY_SLOPE = "fixture_branch_slope";

        /// <summary>What the dialog hands back (the Python result dict).</summary>
        public sealed class Inputs
        {
            public double DiaMm { get; set; }
            public double Slope { get; set; }
            /// <summary>null = keep the invert where the model puts it.</summary>
            public double? InvertM { get; set; }
            /// <summary>null = don't re-grade the main.</summary>
            public double? MainSlope { get; set; }
        }

        // ---- defaults -------------------------------------------------------------

        /// <summary>settings.get("fixture_branch_dia_mm") or first_dia_mm or 100.0 (the script then takes float() of it).</summary>
        public static object DefaultDia(JObj settings, double? firstDiaMm)
        {
            object stored = settings.Get(KEY_DIA);
            if (Py.Truthy(stored)) return stored;
            if (firstDiaMm.HasValue && firstDiaMm.Value != 0.0) return firstDiaMm.Value;
            return 100.0;
        }

        /// <summary>settings.get("fixture_branch_slope") or 100.0.</summary>
        public static object DefaultSlope(JObj settings)
        {
            object stored = settings.Get(KEY_SLOPE);
            if (Py.Truthy(stored)) return stored;
            return 100.0;
        }

        // ---- the dialog's texts -----------------------------------------------------

        public static string InfoText(int fixtureCount, string mainName, double mainDiaFt)
        {
            return Py.Fmt("{} fixture(s) -> main '{}' ({:.0f} mm), tee junctions",
                          fixtureCount, mainName, RevitUtil.Ft2Mm(mainDiaFt));
        }

        public static string DiaText(double defDia) { return Py.Fmt("{:.0f}", defDia); }

        public static string SlopeText(double defSlope) { return Py.Fmt("{:g}", defSlope); }

        public static string InvertText(double defInvert) { return Py.Fmt("{:.3f}", defInvert); }

        /// <summary>(TxtMainSlope.Text, TxtMainHint.Text) from the main's current gradient (null = level).</summary>
        public static (string slope, string hint) MainSlopeTexts(double? curGrad, double defSlope)
        {
            if (curGrad != null)
                return (Py.Fmt("{:.0f}", curGrad.Value),
                        Py.Fmt("The main currently falls at about 1:{:.0f}. Tick to " +
                               "re-grade it at the ratio above BEFORE the branches are " +
                               "drawn - its low end stays put, the high end moves.", curGrad.Value));
            return (Py.Fmt("{:g}", defSlope),
                    "The main is currently LEVEL. Tick to re-grade it at the " +
                    "ratio above before the branches are drawn - its low end " +
                    "stays put, the high end moves.");
        }

        public const string ERR_DIA_SLOPE = "Diameter and slope must be positive numbers.";
        public const string ERR_MAIN_SLOPE = "The main's slope must be a positive number (the n of 1:n).";
        public const string ERR_INVERT = "Type the upstream invert level in metres, or tick 'keep it where it " +
                                         "currently is'.";

        /// <summary>
        /// on_connect: the typed values as <see cref="Inputs"/>, or null with
        /// <paramref name="error"/> set to the status line to show.
        /// (NaN passes the "&lt;= 0" tests, as it did in Python.)
        /// </summary>
        public static Inputs Validate(string diaText, string slopeText, bool regrade, string mainSlopeText,
                                      bool keepInvert, string invertText, out string error)
        {
            error = null;
            double dia, slope;
            if (!Py.TryFloat(diaText, out dia) || !Py.TryFloat(slopeText, out slope) || dia <= 0 || slope <= 0)
            {
                error = ERR_DIA_SLOPE;
                return null;
            }
            double? mainSlope = null;
            if (regrade)
            {
                double ms;
                if (!Py.TryFloat(mainSlopeText, out ms) || ms <= 0)
                {
                    error = ERR_MAIN_SLOPE;
                    return null;
                }
                mainSlope = ms;
            }
            double? inv = null;
            if (!keepInvert)
            {
                double iv;
                if (!Py.TryFloat(invertText, out iv))
                {
                    error = ERR_INVERT;
                    return null;
                }
                inv = iv;
            }
            return new Inputs { DiaMm = dia, Slope = slope, InvertM = inv, MainSlope = mainSlope };
        }

        // ---- log lines --------------------------------------------------------------

        public static string MainLine(string mainName, double mainDiaFt, int fixtureCount)
        {
            return Py.Fmt("Main: **{}** ({:.0f} mm), fixtures: **{}**",
                          mainName, RevitUtil.Ft2Mm(mainDiaFt), fixtureCount);
        }

        public static string SettingsLine(Inputs res)
        {
            return Py.Fmt("Branch dia **{:.0f} mm**, slope **1:{:g}**, upstream invert: {}",
                          res.DiaMm, res.Slope,
                          res.InvertM == null
                              ? "keep current (meet the main as it lies)"
                              : Py.Fmt("**{:.3f} m** (fixed)", res.InvertM.Value));
        }

        /// <summary>The "#### Summary" block's lines after its heading.</summary>
        public static List<string> SummaryLines(int done, int segments, int fittingNotes, int failed)
        {
            var lines = new List<string>
            {
                Py.Fmt("- Fixtures connected: **{}** (tee junctions; the main is now {} " +
                       "segment(s))", done, segments)
            };
            if (fittingNotes != 0)
                lines.Add(Py.Fmt("- Fitting notes: **{}** (see above - a takeoff fallback or a " +
                                 "join to finish by hand)", fittingNotes));
            if (failed != 0)
                lines.Add(Py.Fmt("- Failed (nothing created for them): **{}**", failed));
            return lines;
        }

        // ---- _nearest_seg -----------------------------------------------------------

        /// <summary>
        /// Index of the main segment nearest in plan: the first strictly
        /// smallest distance; a null distance (segment info unreadable) is
        /// skipped; 0 when none can be read.
        /// </summary>
        public static int NearestIndex(IList<double?> distances)
        {
            int best = 0;
            double? bestd = null;
            for (int i = 0; i < distances.Count; i++)
            {
                double? d = distances[i];
                if (d == null) continue;
                if (bestd == null || d.Value < bestd.Value)
                {
                    best = i;
                    bestd = d;
                }
            }
            return best;
        }
    }
}
