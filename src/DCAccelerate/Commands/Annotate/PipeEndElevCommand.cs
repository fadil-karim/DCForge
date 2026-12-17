using System;
using System.Collections.Generic;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Pipe End Elev - place a Revit spot elevation at both ends of every
    /// selected pipe in the active plan view (port of
    /// 06_Annotate.panel/02_PipeEndElev.pushbutton/script.py). Each spot
    /// displays the INVERT (bottom) elevation of the pipe at that point,
    /// regardless of the SpotDimensionType's 'Display Elevations'
    /// configuration.
    ///
    /// How it gets the invert value:
    ///
    ///   1. The spot is created at the pipe centreline (Revit projects any
    ///      shifted origin back onto the reference geometry, so we can't move
    ///      the read-point via the API alone).
    ///   2. The auto-computed value is read from spot.ValueString (Revit's
    ///      formatted display string, in the project's elevation units).
    ///   3. The pipe Outside Diameter is read via the shared GetOd helper;
    ///      half of it (the outside radius in mm) is subtracted from the
    ///      parsed number. The elevation-base offset (project base, shared
    ///      coords, level) is identical on both sides so it cancels out.
    ///   4. The result is written back via Dimension.ValueOverride, replacing
    ///      the number in-place while preserving any sign, prefix or suffix
    ///      in the original display string.
    ///
    /// Trade-off worth knowing: ValueOverride is STATIC. If the pipe's
    /// diameter or invert elevation changes later, the override stays at the
    /// old number. Re-run the button to refresh after any geometry edit.
    ///
    /// If the OD is unreadable, or ValueOverride is unsupported in this
    /// Revit build, the spot is left showing the auto-computed centreline
    /// value rather than being skipped.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class PipeEndElevCommand : DcaCommand
    {
        private static readonly ViewType[] PLAN_VIEW_TYPES =
        {
            ViewType.FloorPlan,
            ViewType.CeilingPlan,
            ViewType.EngineeringPlan,
            ViewType.AreaPlan,
        };

        // ---------------------------------------------------------------------------
        // Invert override - the displayed number lowered by the outside radius
        // ---------------------------------------------------------------------------

        /// <summary>
        /// The FormatOptions the spot's own type formats its value with, or
        /// null when it follows the project units.
        /// </summary>
        private static FormatOptions SpotFormat(Document doc, SpotDimension spot)
        {
            try
            {
                var st = doc.GetElement(spot.GetTypeId()) as DimensionType;
                FormatOptions fo = st.GetUnitsFormatOptions();
                if (fo != null && !fo.UseDefault)
                    return fo;
            }
            catch (Exception)
            {
            }
            return null;
        }

        /// <summary>Display text -> internal feet through Revit's own parser, or null.</summary>
        private static double? ParseLength(Units units, string text)
        {
            // The Python also tried the pre-2021 UnitType API as a second spec; that API
            // is gone from Revit 2022 on, so SpecTypeId.Length is the only one left.
            try
            {
                double value;
                if (UnitFormatUtils.TryParse(units, SpecTypeId.Length, text, out value))
                    return value;
            }
            catch (Exception)
            {
            }
            return null;
        }

        /// <summary>
        /// Internal feet -> display text, honouring the spot type's own
        /// format when it has one. null when no overload works.
        /// </summary>
        private static string FormatLength(Units units, FormatOptions fmt, double valueFt)
        {
            FormatValueOptions fvo = null;
            if (fmt != null)
            {
                try
                {
                    fvo = new FormatValueOptions();
                    fvo.SetFormatOptions(fmt);
                }
                catch (Exception)
                {
                    fvo = null;
                }
            }
            try
            {
                if (fvo != null)
                    return UnitFormatUtils.Format(units, SpecTypeId.Length, valueFt,
                                                  false, fvo);
                return UnitFormatUtils.Format(units, SpecTypeId.Length, valueFt, false);
            }
            catch (Exception)
            {
            }
            // (the pre-2021 UnitType overloads the Python fell back to do not exist from Revit 2022 on)
            return null;
        }

        /// <summary>
        /// A plain number in the spot type's own display unit -> internal
        /// feet, for spot types formatted in a unit other than the project's.
        /// </summary>
        private static double? NumberInUnit(Document doc, string text, FormatOptions fmt)
        {
            if (fmt == null)
                return null;
            ForgeTypeId unit;
            try
            {
                unit = fmt.GetUnitTypeId();
            }
            catch (Exception)
            {
                // the Python's second try, fmt.DisplayUnits, is the pre-2021 API: gone, so None
                return null;
            }
            char dec = '.';
            try
            {
                if (Py.In("Comma", Py.Str(doc.GetUnits().DecimalSymbol)))
                    dec = ',';
            }
            catch (Exception)
            {
            }
            string kept = PipeEndElevLogic.NumberText(text, dec);
            if (kept == null)
                return null;
            try
            {
                return UnitUtils.ConvertToInternalUnits(Py.Float(kept), unit);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// The spot's display text with its number lowered by the outside
        /// radius, or (null, reason) - see PipeEndElevLogic.InvertText for
        /// the rules.
        /// </summary>
        private static (string text, string why) InvertText(Document doc, SpotDimension spot, double radiusFt)
        {
            string current;
            try
            {
                current = spot.ValueString;
            }
            catch (Exception)
            {
                current = null;
            }
            if (string.IsNullOrEmpty(current))
                return (null, "no value text");
            Units units = doc.GetUnits();
            FormatOptions fmt = SpotFormat(doc, spot);
            return PipeEndElevLogic.InvertText(
                current, radiusFt,
                text => ParseLength(units, text),
                text => NumberInUnit(doc, text, fmt),
                valueFt => FormatLength(units, fmt, valueFt));
        }

        /// <summary>Element category id as int, on every Revit (.Value from 2024, .IntegerValue before).</summary>
        private static long? CatInt(Element elem)
        {
            if (elem == null || elem.Category == null)
                return null;
            return RevitUtil.IdValue(elem.Category.Id);
        }

        // ---------------------------------------------------------------------------
        // 1. HELPERS
        // ---------------------------------------------------------------------------

        /// <summary>Return (XYZ, XYZ) endpoints of the pipe centreline in Revit ft.</summary>
        private static (XYZ p0, XYZ p1) PipeEndpoints(Element pipe)
        {
            var loc = pipe.Location as LocationCurve;
            Curve c = null;
            if (loc != null)
            {
                // hasattr(loc, "Curve") is False when reading the curve fails
                try
                {
                    c = loc.Curve;
                }
                catch (Exception)
                {
                    c = null;
                }
            }
            if (c != null)
                return (c.GetEndPoint(0), c.GetEndPoint(1));
            List<Connector> conns = RevitUtil.GetConnectors(pipe);
            if (conns.Count >= 2)
                return (conns[0].Origin, conns[1].Origin);
            return (null, null);
        }

        /// <summary>getattr(obj, "Reference", None): only curves, edges, faces and points carry one.</summary>
        private static Reference ReferenceOf(GeometryObject obj)
        {
            if (obj is Curve curve) return curve.Reference;
            if (obj is Edge edge) return edge.Reference;
            if (obj is Face face) return face.Reference;
            if (obj is Point point) return point.Reference;
            return null;
        }

        /// <summary>
        /// Try multiple strategies to find a Reference suitable for
        /// NewSpotElevation on a pipe. Pipes typically have their centreline
        /// curve in non-visible geometry; some are wrapped in a
        /// GeometryInstance. Returns null only after all strategies fail.
        /// </summary>
        private static Reference GetCentrelineRef(Element pipe, View view)
        {
            // Each strategy is an (include_non_visible, use_view) combination.
            // Non-visible-first because that's where the pipe centreline lives.
            var strategies = new (bool includeNonVis, View optsView)[]
            {
                (true, null),     // everything except view-clipping
                (true, view),     // everything including view geometry
                (false, null),    // only the visible solid - faces / edges
                (false, view),
            };
            foreach ((bool includeNonVis, View optsView) in strategies)
            {
                var opts = new Options();
                opts.ComputeReferences = true;
                opts.IncludeNonVisibleObjects = includeNonVis;
                if (optsView != null)
                {
                    try
                    {
                        opts.View = optsView;
                    }
                    catch (Exception)
                    {
                    }
                }
                GeometryElement geom;
                try
                {
                    geom = pipe.get_Geometry(opts);
                }
                catch (Exception)
                {
                    continue;
                }
                if (ReferenceEquals(geom, null))
                    continue;

                // Pass 1: a Curve at the top level (this is the centreline if
                // IncludeNonVisibleObjects gave it to us). Strongly preferred.
                foreach (GeometryObject obj in geom)
                {
                    if (ReferenceEquals(obj, null))
                        continue;
                    if (obj is Curve curve)
                    {
                        Reference rf = curve.Reference;
                        if (rf != null)
                            return rf;
                    }
                }

                // Pass 2: walk into any GeometryInstance for nested curves.
                foreach (GeometryObject obj in geom)
                {
                    var inst = obj as GeometryInstance;
                    if (ReferenceEquals(inst, null))
                        continue;
                    GeometryElement instGeom;
                    try
                    {
                        instGeom = inst.GetInstanceGeometry();
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    if (ReferenceEquals(instGeom, null))
                        continue;
                    foreach (GeometryObject inner in instGeom)
                    {
                        if (inner is Curve curve)
                        {
                            Reference rf = curve.Reference;
                            if (rf != null)
                                return rf;
                        }
                    }
                }

                // Pass 3: any top-level object with a Reference (last resort).
                foreach (GeometryObject obj in geom)
                {
                    if (ReferenceEquals(obj, null))
                        continue;
                    Reference rf = ReferenceOf(obj);
                    if (rf != null)
                        return rf;
                }
            }

            return null;
        }

        protected override void Run()
        {
            Document doc = Doc;
            UIDocument uidoc = UiDoc;
            View view = doc.ActiveView;

            // ---------------------------------------------------------------------------
            // 0. PRE-FLIGHT
            // ---------------------------------------------------------------------------
            if (view == null || Array.IndexOf(PLAN_VIEW_TYPES, view.ViewType) < 0)
            {
                Forms.Alert("Open a plan view (Floor / Ceiling / Structural / Area) " +
                            "and try again.",
                            exitscript: true);
                throw Script.Exit();
            }

            long PIPE_CAT = RevitUtil.CatValue(BuiltInCategory.OST_PipeCurves);

            var selIds = new List<ElementId>(uidoc.Selection.GetElementIds());
            var pipes = new List<Element>();
            foreach (ElementId eid in selIds)
            {
                Element e = doc.GetElement(eid);
                if (CatInt(e) == PIPE_CAT)
                    pipes.Add(e);
            }

            if (pipes.Count == 0)
            {
                Forms.Alert(Py.Fmt("Select one or more pipes (OST_PipeCurves) in the view " +
                                   "first, then click the button.\n\n" +
                                   "({} element(s) selected, none of them pipes.)",
                                   selIds.Count),
                            exitscript: true);
                throw Script.Exit();
            }

            // ---------------------------------------------------------------------------
            // 2. MAIN: place a spot elevation at each end of each pipe
            // ---------------------------------------------------------------------------
            double offsetMm = Config.GetAnnotatePipeOffsetMm();
            double offsetFt = RevitUtil.Mm2Ft(offsetMm);

            // Per-reason skip counters so the final alert tells the user WHY rather
            // than guessing between "no reference" and "incompatible type".
            int skipNoEndpoints = 0;
            int skipNoReference = 0;
            int skipApiReturnedNone = 0;
            int skipApiException = 0;
            int overrideOk = 0;          // invert value written
            int overrideSkipped = 0;     // spot left showing the centreline level
            var overrideReasons = new Dictionary<string, int>();
            int verticalPipes = 0;       // not a skip - we still try, with a default dir

            int placed = 0;
            string lastExceptionMsg = "";
            using (var t = new Transaction(doc, Brand.Text(Py.Fmt("pyMEP: Spot Elev at Pipe Ends ({} pipes)",
                                                                  pipes.Count))))
            {
                RevitUtil.Quiet(t);
                t.Start();
                try
                {
                    foreach (Element pipe in pipes)
                    {
                        (XYZ p0, XYZ p1) = PipeEndpoints(pipe);
                        if (p0 == null || p1 == null)
                        {
                            skipNoEndpoints += 1;
                            continue;
                        }

                        // Sign-normalised XY direction. For vertical pipes (drainage
                        // stacks) dx and dy are both 0; use a default +Y perpendicular
                        // so the label still places (both ends will overlap in plan -
                        // the user can drag them apart).
                        double dx = p1.X - p0.X;
                        double dy = p1.Y - p0.Y;
                        if (dx < 0 || (dx == 0.0 && dy < 0))
                        {
                            dx = -dx;
                            dy = -dy;
                        }
                        double mag = Math.Sqrt(dx * dx + dy * dy);
                        double px, py;
                        if (mag < 1e-9)
                        {
                            verticalPipes += 1;
                            px = 0.0;
                            py = 1.0;    // default +Y offset
                        }
                        else
                        {
                            double ux = dx / mag;
                            double uy = dy / mag;
                            px = -uy;
                            py = ux;
                        }

                        Reference rf = GetCentrelineRef(pipe, view);
                        if (rf == null)
                        {
                            skipNoReference += 1;
                            continue;
                        }

                        // Pipe outside radius in Revit feet - used to shift the spot
                        // from the centreline down to the INVERT (bottom of pipe).
                        // If we can't read the OD, fall back to no shift (centreline).
                        double odMm = RevitUtil.GetOd(pipe, RevitUtil.GetConnectors(pipe)) ?? 0.0;
                        double radiusFt = RevitUtil.Mm2Ft(odMm * 0.5);

                        foreach (XYZ endPt in new[] { p0, p1 })
                        {
                            // Invert point: same XY as the centreline endpoint, Z
                            // lowered by the outside radius. Used as both the spot
                            // origin (where Revit reads the elevation) and the refPt
                            // (where the dot/indicator is drawn). The reference still
                            // points to the pipe centreline curve so Revit knows what
                            // element the spot is hosted on.
                            var invertPt = new XYZ(endPt.X,
                                                   endPt.Y,
                                                   endPt.Z - radiusFt);
                            var textPos = new XYZ(invertPt.X + px * offsetFt,
                                                  invertPt.Y + py * offsetFt,
                                                  invertPt.Z);
                            try
                            {
                                SpotDimension spot = doc.Create.NewSpotElevation(
                                    view,        // active plan view
                                    rf,          // reference to pipe centreline
                                    invertPt,    // origin (snap to invert, not centreline)
                                    textPos,     // bend (= text for a straight leader)
                                    textPos,     // end (text position)
                                    invertPt,    // refPt (dot on the pipe invert)
                                    true);       // hasLeader
                                if (spot != null)
                                {
                                    placed += 1;
                                    // Revit reads the elevation off the centreline
                                    // reference even with an invert-shifted origin, so
                                    // the auto value is the CENTRELINE level. The
                                    // displayed number is lowered by the outside radius
                                    // through Revit's own unit parser and formatter; when
                                    // the text cannot be understood the spot is left
                                    // showing the centreline level and reported - never
                                    // a guessed number. ValueOverride is STATIC: re-run
                                    // after a diameter or level change.
                                    if (odMm > 0)
                                    {
                                        (string newStr, string why) = InvertText(doc, spot, radiusFt);
                                        if (newStr == null)
                                        {
                                            overrideSkipped += 1;
                                            overrideReasons[why] =
                                                Py.Get(overrideReasons, why, 0) + 1;
                                        }
                                        else
                                        {
                                            try
                                            {
                                                spot.ValueOverride = newStr;
                                                overrideOk += 1;
                                            }
                                            catch (Exception ex)
                                            {
                                                overrideSkipped += 1;
                                                why = Py.Fmt("ValueOverride refused ({})",
                                                             Py.ExcName(ex));
                                                overrideReasons[why] =
                                                    Py.Get(overrideReasons, why, 0) + 1;
                                            }
                                        }
                                    }
                                }
                                else
                                {
                                    skipApiReturnedNone += 1;
                                }
                            }
                            catch (Exception ex)
                            {
                                skipApiException += 1;
                                lastExceptionMsg = Py.Fmt("{}: {}", Py.ExcName(ex), ex.Message);
                            }
                        }
                    }

                    t.Commit();
                }
                catch (Exception ex)
                {
                    t.RollBack();
                    Forms.Alert(Py.Fmt("Failed mid-batch (placed {} so far):\n\n{}: {}",
                                       placed, Py.ExcName(ex), ex.Message),
                                exitscript: true);
                    throw Script.Exit();
                }
            }

            // ---------------------------------------------------------------------------
            // 3. REPORT
            // ---------------------------------------------------------------------------
            string report = PipeEndElevLogic.Report(
                placed, pipes.Count, overrideSkipped, overrideReasons, verticalPipes,
                skipNoEndpoints, skipNoReference, skipApiReturnedNone, skipApiException,
                lastExceptionMsg);
            if (report != null)
                Forms.Alert(report);

            // Close the output window if anything opened it.
            try
            {
                Script.GetOutput().Close();
            }
            catch (Exception)
            {
            }
        }
    }
}
