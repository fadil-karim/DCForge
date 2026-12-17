using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Kerb placement engine - shared by the Path panel's two kerb buttons so
    /// they can never drift apart (port of lib/pymep_kerb_run.py; this is the
    /// pure half: the constants, the dialog's result and the unit layout).
    ///
    /// ANGLED kerb: each unit is TILTED onto the ground - the terrain's slope
    /// along the line is written to the family's angle parameter (-90..+90
    /// degrees) and the optional SLOPE FIT shortens each unit's plan advance
    /// (Pythagoras) so tilted units still touch.
    ///
    /// FLAT kerb: each unit is laid LEVEL. Nothing is tilted, so there is no
    /// angle parameter and no slope fit - the units STEP with the ground
    /// instead of following it, which is how a flat-laid kerb actually sits.
    /// It keeps its OWN remembered family and unit length: a flat kerb is a
    /// different product from an angled one.
    ///
    /// Both drape the same way: units lay END-TO-END from the line's start,
    /// each at its bay's CENTRE, rotated to the line's plan tangent there and
    /// ray-cast straight down onto the picked terrain.
    /// </summary>
    public static partial class KerbRun
    {
        public const string NONE_LABEL = "(none)";

        public const string ANGLED = "angled";
        public const string FLAT = "flat";

        public const string FLAT_HINT =
            "Units lay END-TO-END from the line's start; the leftover " +
            "shortens the LAST unit. Each unit sits at its bay's " +
            "centre, rotated to the line (a curve gets the curve's " +
            "tangent there) and dropped onto the terrain below it. " +
            "Flat units are laid LEVEL - nothing is tilted to the " +
            "slope, so on falling ground they STEP down one unit at a " +
            "time. The LENGTH parameter (optional) receives each " +
            "unit's length; the last one comes up short. For units " +
            "that tilt onto the slope, use ANGLED KERB instead.";

        /// <summary>What the Kerb dialog hands back (the Python's result dict).</summary>
        public sealed class KerbOptions
        {
            public string Family;        // "family"
            public double LengthMm;      // "length_mm"
            public string AngleParam;    // "angle_param"
            public string LengthParam;   // "length_param"
            public bool SlopeFit;        // "slope_fit"
        }

        /// <summary>One kerb unit: its centre station, the length for the LENGTH parameter and the slope angle (degrees).</summary>
        public struct KerbEntry
        {
            public double Mid;
            public double Width;
            public double AngDeg;

            public KerbEntry(double mid, double width, double angDeg)
            {
                Mid = mid;
                Width = width;
                AngDeg = angDeg;
            }
        }

        /// <summary>
        /// The units along the line: (centre station, length for the LENGTH
        /// parameter, angle). <paramref name="zAt"/> is the terrain height
        /// under a station (null = no hit); <paramref name="unitFt"/>,
        /// <paramref name="minFt"/>, <paramref name="oneMmFt"/> and
        /// <paramref name="halfMetreFt"/> are mm2ft(unit length),
        /// mm2ft(KERB_MIN_MM), mm2ft(1.0) and mm2ft(500.0).
        /// </summary>
        public static List<KerbEntry> PlanEntries(IList<(double X, double Y, double Z)> poly, double length, bool closed,
                                                  bool angled, bool slopeFit, double unitFt, double minFt,
                                                  double oneMmFt, double halfMetreFt, Func<double, double?> zAt)
        {
            var entries = new List<KerbEntry>();
            if (slopeFit)
            {
                // PYTHAGORAS WALK: each unit is the hypotenuse lying on the
                // ground - its PLAN advance is sqrt(unit^2 - rise^2), so the
                // next unit starts exactly where this one ends and they TOUCH
                // on any slope
                double sPos = 0.0;
                while (entries.Count <= Fence.MAX_INSTANCES)
                {
                    double rem = length - sPos;
                    if (rem <= minFt) break;
                    double? z0 = zAt(sPos);
                    double adv = Math.Min(unitFt, rem);
                    double dz = 0.0;
                    for (int i = 0; i < 3; i++)     // settle the fit
                    {
                        double? z1i = zAt(Math.Min(sPos + adv, length));
                        dz = z0 != null && z1i != null ? z1i.Value - z0.Value : 0.0;
                        double adv2 = PathLib.SlopeFitAdvance(unitFt, dz);
                        if (Math.Abs(adv2 - adv) <= oneMmFt)
                        {
                            adv = adv2;
                            break;
                        }
                        adv = adv2;
                    }
                    if (adv + 1e-9 >= rem)
                    {
                        // the CUT closing piece spans what is left
                        double? z1 = zAt(length);
                        double dzr = z0 != null && z1 != null ? z1.Value - z0.Value : 0.0;
                        entries.Add(new KerbEntry(sPos + rem / 2.0,
                                                  Math.Pow(rem * rem + dzr * dzr, 0.5),
                                                  PathLib.SlopeAngleDeg(dzr, rem)));
                        break;
                    }
                    entries.Add(new KerbEntry(sPos + adv / 2.0, unitFt, PathLib.SlopeAngleDeg(dz, adv)));
                    sPos += adv;
                }
            }
            else
            {
                // flat PLAN spacing: FLAT units always walk this way (they are
                // level, so their footprint IS their length); an angled kerb
                // takes it whenever slope fit is off
                List<double> marks = Fence.Stations(length, unitFt, Fence.JUSTIFY_START, true, closed);
                if (closed && marks.Count > 0) marks = marks.Concat(new[] { length }).ToList();
                foreach (var bay in Fence.PanelBays(marks, minFt))
                {
                    double mid = bay.Centre, width = bay.Width;
                    double angDeg = 0.0;
                    if (angled)
                    {
                        double d = Math.Min(width / 2.0, halfMetreFt);
                        var pb = Fence.PointAt(poly, mid - d).Point.Value;
                        var pf = Fence.PointAt(poly, mid + d).Point.Value;
                        double? zb = zAt(mid - d), zf = zAt(mid + d);
                        if (zb != null && zf != null)
                        {
                            double runFt = Math.Pow(Math.Pow(pf.X - pb.X, 2) + Math.Pow(pf.Y - pb.Y, 2), 0.5);
                            angDeg = PathLib.SlopeAngleDeg(zf.Value - zb.Value, runFt);
                        }
                    }
                    entries.Add(new KerbEntry(mid, width, angDeg));
                }
            }
            return entries;
        }

        /// <summary>The "**n** unit(s) along the line..." log line.</summary>
        public static string UnitsLine(int count, bool slopeFit, bool angled)
        {
            return Py.Fmt("**{}** unit(s) along the line{}.", count,
                          slopeFit ? " (slope fit: units touch on the slope)"
                                   : (!angled ? " - laid LEVEL, stepping with the ground" : ""));
        }

        /// <summary>The closing alert: "Angled Kerb done: 12 unit(s) placed, 1 missed the terrain."</summary>
        public static string DoneMessage(string name, int placed, int missed)
        {
            return Py.Fmt("{} done: {} unit(s) placed{}.", name, placed,
                          missed != 0 ? Py.Fmt(", {} missed the terrain", missed) : "");
        }
    }
}
