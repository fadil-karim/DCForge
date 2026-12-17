using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using CS = DCAccelerate.Lib.ChamberSections;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure helpers of 04_Chambers.panel/01_ChamberPlans.pushbutton/script.py
    /// (Chamber Plans): mm fields, names, the preview text, the scope box
    /// height / plan footprint maths and the report's formatted notes. The
    /// Revit side lives in DCAccelerate.Commands.ChamberPlansCommand.
    /// </summary>
    public static class ChamberPlansLogic
    {
        public const double FT = 304.8;
        /// <summary>Box bottom this far under the chamber.</summary>
        public const double CHAMBER_MARGIN_FT = 500.0 / FT;
        /// <summary>Box top at least this far above the cut.</summary>
        public const double CUT_MARGIN_FT = 300.0 / FT;
        /// <summary>100 mm slack on the box edge.</summary>
        public const double PLACE_TOL_FT = 100.0 / 304.8;

        /// <summary>_mm0: a non-negative mm field, or null.</summary>
        public static double? Mm0(string text)
        {
            if (text == null) return null;
            string t = Py.Strip(text).ToLowerInvariant().Replace(",", ".");
            if (Py.EndsWith(t, "mm")) t = Py.Strip(t.Substring(0, t.Length - 2));
            if (t.Length == 0) return null;
            double v;
            if (!Py.TryFloat(t, out v)) return null;
            if (double.IsNaN(v) || v - v != 0 || v < 0) return null;     // v != v: nan; v - v != 0: inf
            return v;
        }

        /// <summary>_sanitize: the characters a Revit name cannot hold become '_', then strip().</summary>
        public static string Sanitize(string name)
        {
            const string bad = "\\:{}[]|;<>?`~";
            var sb = new System.Text.StringBuilder();
            foreach (char ch in name) sb.Append(bad.IndexOf(ch) >= 0 ? '_' : ch);
            return Py.Strip(sb.ToString());
        }

        /// <summary>The job key of a Mark: _sanitize(chamber_key(mark)).</summary>
        public static string JobBase(string mark)
        {
            return Sanitize(CS.ChamberKey(mark));
        }

        /// <summary>_name_list: '  - name' lines, at most <paramref name="cap"/>, then '  ... and N more'.</summary>
        public static List<string> NameList(IList<string> names, int cap = 8)
        {
            var lines = new List<string>();
            for (int i = 0; i < names.Count && i < cap; i++) lines.Add("  - " + names[i]);
            if (names.Count > cap) lines.Add(Py.Fmt("  ... and {0} more", names.Count - cap));
            return lines;
        }

        /// <summary>
        /// _chamber_plan_halfspan: half-size of the chamber footprint along its
        /// LOCAL X and Y, from its world bounding box (minX, minY, maxX, maxY)
        /// projected into the chamber frame about <paramref name="centre"/>.
        /// ~0.5 m each when either is missing.
        /// </summary>
        public static (double hx, double hy) ChamberPlanHalfspan(
            (double minX, double minY, double maxX, double maxY)? bb, (double x, double y)? centre, double angle)
        {
            if (bb == null || centre == null) return (0.5 / 0.3048, 0.5 / 0.3048);
            double ca = Math.Cos(-angle), sa = Math.Sin(-angle);
            double maxLx = 0.0, maxLy = 0.0;
            foreach (double x in new[] { bb.Value.minX, bb.Value.maxX })
            {
                foreach (double y in new[] { bb.Value.minY, bb.Value.maxY })
                {
                    double dx = x - centre.Value.x, dy = y - centre.Value.y;
                    double lx = dx * ca - dy * sa;
                    double ly = dx * sa + dy * ca;
                    // max(a, b) keeps a unless b is greater
                    if (Math.Abs(lx) > maxLx) maxLx = Math.Abs(lx);
                    if (Math.Abs(ly) > maxLy) maxLy = Math.Abs(ly);
                }
            }
            return (maxLx, maxLy);
        }

        /// <summary>
        /// _drop: the vertical move for a box of <paramref name="height"/> whose
        /// bottom is at <paramref name="bottomNow"/>, and a note. (0, note)
        /// when the cut plane is unknown.
        /// </summary>
        public static (double dz, string note) Drop(double? cutZ, double? bottomNow, double? height, double? chamberBottom)
        {
            if (cutZ == null || height == null || height.Value == 0.0 || chamberBottom == null)
                return (0.0, "height kept (cut plane unknown)");
            var res = CS.BoxBottom(chamberBottom.Value, height.Value, cutZ.Value, CHAMBER_MARGIN_FT, CUT_MARGIN_FT);
            string note;
            if (res.reaches)
            {
                note = "box wraps the chamber";
            }
            else
            {
                double need = (cutZ.Value + CUT_MARGIN_FT) - (chamberBottom.Value - CHAMBER_MARGIN_FT);
                note = Py.Fmt("box as low as this plan's cut plane allows - a {0:.1f} m " +
                              "tall seed would reach the chamber", need * 0.3048);
            }
            // bottom_now is never None here in the script (it is None only with the height); .Value raises like Python's TypeError would
            return (res.bottom - bottomNow.Value, note);
        }

        /// <summary>
        /// One edge of the seed box for _scopebox_plan_angle: its plan angle
        /// folded to (-45, 45] degrees, or null for an edge that is not
        /// horizontal or has no length in plan.
        /// </summary>
        public static double? EdgePlanAngle(double dx, double dy, double dz)
        {
            if (Math.Abs(dz) > 1.0e-6 || (dx * dx + dy * dy) < 1.0e-9) return null;
            return CS.WrapAngle(Math.Atan2(dy, dx), CS.RIGHT_ANGLE);
        }

        /// <summary>
        /// _box_over_point: true when the plan footprint of a box (its world
        /// AABB) contains the point, 100 mm slack; null when either is missing.
        /// </summary>
        public static bool? BoxOverPoint((double minX, double minY, double maxX, double maxY)? bb, (double x, double y)? pt)
        {
            if (bb == null || pt == null) return null;
            var b = bb.Value;
            var p = pt.Value;
            return b.minX - PLACE_TOL_FT <= p.x && p.x <= b.maxX + PLACE_TOL_FT &&
                   b.minY - PLACE_TOL_FT <= p.y && p.y <= b.maxY + PLACE_TOL_FT;
        }

        /// <summary>
        /// The crop frame of _make_plan_crop: the rotation phi (chamber face
        /// nearest 'up' on top) and the halves along the crop's own X / Y,
        /// swapped when phi is a quarter turn away from the chamber angle.
        /// </summary>
        public static (double phi, double halfA, double halfB) CropFrame(double angle, double upRef, double halfX, double halfY)
        {
            double phi = CS.UprightRotation(angle, upRef);
            bool quarter = Math.Abs(CS.WrapAngle(phi - angle, Math.PI)) > Math.PI / 4.0;
            return quarter ? (phi, halfY, halfX) : (phi, halfX, halfY);
        }

        /// <summary>The turn _set_crop gives the crop region: phi less the frame's current X direction, folded to (-pi, pi].</summary>
        public static double CropTurn(double phi, double basisXx, double basisXy)
        {
            double current = Math.Atan2(basisXy, basisXx);
            return CS.WrapAngle(phi - current, 2.0 * Math.PI);
        }

        /// <summary>_set_crop's check of the crop the view kept: the message, or null when it is within 0.01 ft.</summary>
        public static string CropMismatch(double gw, double gh, double halfA, double halfB)
        {
            if (Math.Abs(gw - 2.0 * halfA) > 0.01 || Math.Abs(gh - 2.0 * halfB) > 0.01)
                return Py.Fmt("the view kept a {0:.2f} x {1:.2f} m crop instead of " +
                              "{2:.2f} x {3:.2f} m", gw * 0.3048, gh * 0.3048, 2.0 * halfA * 0.3048,
                              2.0 * halfB * 0.3048);
            return null;
        }

        /// <summary>The note of _crop_halves when parameters were missing ('' when none).</summary>
        public static string MissingParamsNote(IList<string> missing)
        {
            if (missing.Count == 0) return "";
            return Py.Fmt("parameter(s) {0} not found - bounding box used",
                          string.Join(", ", missing.Select(m => Py.Fmt("'{0}'", m))));
        }

        /// <summary>The 'up' label: True North with its angle, or Project North.</summary>
        public static string UpLabel(bool useTrueNorth, double upRef)
        {
            if (useTrueNorth)
                return Py.Fmt("True North ({0:.2f} deg from Project North)", Py.Mod(Py.Degrees(upRef), 360.0));
            return "Project North";
        }

        /// <summary>A scope box job's note after it was moved onto its chamber.</summary>
        public static string MovedNote(double moveX, double moveY, string @base, string znote)
        {
            return Py.Fmt("moved onto chamber ({0:.1f} m): {1}  ({2})",
                          Math.Pow(Math.Pow(moveX, 2) + Math.Pow(moveY, 2), 0.5) * 0.3048, @base, znote);
        }

        /// <summary>A new box's rotation note.</summary>
        public static string RotationNote(double phi, double angle)
        {
            return Py.Fmt("box at {0:.1f} deg, chamber at {1:.1f} deg", Py.Degrees(phi), Py.Degrees(angle));
        }

        /// <summary>An exact-crop job's 'Scope box' column.</summary>
        public static string CropNote(double halfX, double halfY, double phiDeg, string dnote)
        {
            return Py.Fmt("exact crop {0:.2f} x {1:.2f} m, turned {2:.1f} deg{3}",
                          2.0 * halfX * 0.3048, 2.0 * halfY * 0.3048, phiDeg,
                          !string.IsNullOrEmpty(dnote) ? "  -  " + dnote : "");
        }

        /// <summary>A created view's 'Plan view' column: 'created', plus how unless it was a plain duplicate.</summary>
        public static string CreatedNote(string how)
        {
            return "created" + (!string.IsNullOrEmpty(how) && how != "duplicate" ? Py.Fmt(" ({0})", how) : "");
        }

        /// <summary>The run's extents state: what the dialog (or the pipeline) chose.</summary>
        public sealed class Extents
        {
            public string Mode = CS.EXTENTS_CROP;          // extents
            public string CropSizeMode = CS.SIZE_FIXED;    // crop_size_mode
            public double CropWFt;                         // crop_w_ft
            public double CropDFt;                         // crop_d_ft
            public string CropParamX = "";                 // crop_param_x
            public string CropParamY = "";                 // crop_param_y
            public double CropClearFt;                     // crop_clear_ft
        }

        /// <summary>The report's 'Plan extents' text for the exact-crop route.</summary>
        public static string CropExtentsDesc(Extents e)
        {
            if (e.CropSizeMode == CS.SIZE_PARAMS)
                return Py.Fmt("exact crop from parameters '{0}' x '{1}' + {2:.0f} mm " +
                              "clearance each side, no scope boxes", e.CropParamX, e.CropParamY, e.CropClearFt * FT);
            return Py.Fmt("exact crop {0:.0f} x {1:.0f} mm, no scope boxes", e.CropWFt * FT, e.CropDFt * FT);
        }

        /// <summary>
        /// _plan_text: the dialog's 'What will happen' preview. jobs are
        /// (base, box_state, view_state); noMark the skipped chambers' idents,
        /// dupMarks the Marks of the duplicates (in job order, repeats kept);
        /// levelName the active plan's level name ('?' when it has none).
        /// </summary>
        public static string PlanText(IList<(string @base, string boxState, string viewState)> jobs,
                                      IList<string> noMark, IList<string> dupMarks, Extents e,
                                      bool cutKnown, bool preferFresh, string levelName, string srcKind)
        {
            var creating = jobs.Where(j => j.boxState == "create").Select(j => j.@base).ToList();
            var moving = jobs.Where(j => j.boxState == "misplaced").Select(j => j.@base).ToList();
            var views = jobs.Where(j => j.viewState == "create").Select(j => j.@base).ToList();
            var lines = new List<string>();
            if (e.Mode == CS.EXTENTS_CROP)
            {
                if (views.Count == 0)
                    lines.Add("Nothing to do: every chamber with a Mark already " +
                              "has a plan view of that name.");
                lines.Add(Py.Fmt("Plan views to create: {0}", views.Count));
                lines.AddRange(NameList(views));
                if (e.CropSizeMode == CS.SIZE_PARAMS)
                    lines.Add(Py.Fmt("Exact crop: '{0}' x '{1}' from each chamber + " +
                                     "{2:.0f} mm clearance each side, turned to the " +
                                     "chamber. No scope boxes.", e.CropParamX, e.CropParamY,
                                     e.CropClearFt * 304.8));
                else
                    lines.Add(Py.Fmt("Exact crop: {0:.0f} x {1:.0f} mm along each " +
                                     "chamber's X and Y, turned to the chamber. No " +
                                     "scope boxes.", e.CropWFt * 304.8, e.CropDFt * 304.8));
            }
            else
            {
                if (creating.Count == 0 && moving.Count == 0 && views.Count == 0)
                    lines.Add("Nothing to do: every chamber with a Mark already " +
                              "has a scope box over it and a plan view of that " +
                              "name.");
                lines.Add(Py.Fmt("Scope boxes to create: {0}", creating.Count));
                lines.AddRange(NameList(creating));
                if (moving.Count > 0)
                {
                    lines.Add(Py.Fmt("Existing scope boxes moved onto their chamber: {0}", moving.Count));
                    lines.AddRange(NameList(moving));
                }
                lines.Add(Py.Fmt("Plan views to create: {0}", views.Count));
                lines.AddRange(NameList(views));
                if (!cutKnown)
                    lines.Add("This plan's cut plane could not be read: boxes " +
                              "keep the seed's height.");
                else
                    lines.Add("Boxes go as low as this plan's cut plane allows: " +
                              "500 mm under the chamber when the seed is tall " +
                              "enough, else the report says how tall the seed " +
                              "must be.");
            }
            if (preferFresh)
                lines.Add(Py.Fmt("Plans are created FRESH on level '{0}' - the active " +
                                 "view is a {1}, whose duplicates cannot carry a scope " +
                                 "box.", levelName, srcKind));
            if (noMark.Count > 0)
            {
                lines.Add(Py.Fmt("SKIPPED - blank Mark (populate it and re-run): {0}", noMark.Count));
                lines.AddRange(NameList(noMark));
            }
            if (dupMarks.Count > 0)
            {
                lines.Add(Py.Fmt("Duplicate Marks (one box + plan per Mark): {0}", dupMarks.Count));
                // sorted(set(...))
                lines.AddRange(NameList(Py.Sorted(new HashSet<string>(dupMarks, StringComparer.Ordinal))));
            }
            return string.Join("\n", lines);
        }
    }
}
