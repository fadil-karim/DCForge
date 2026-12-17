using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DCAccelerate.Core;

using P2 = (double x, double y);
using P3 = (double x, double y, double z);

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_connect_fixtures.py (the pure geometry lives in
    // src/DCAccelerate.Core/Lib/ConnectFixtures.cs), reusing the gully-connect helpers.
    public static partial class ConnectFixtures
    {
        private static XYZ Xyz(P3 p)
        {
            return new XYZ(p.x, p.y, p.z);
        }

        // getattr(inst, "Symbol", None): only a family instance has one
        private static Element SymbolOf(Element inst)
        {
            var fi = inst as FamilyInstance;
            return fi != null ? fi.Symbol : null;
        }

        // pymep_lines_to_pipes takes these two from this module (it re-exports the gully-connect helpers)
        public static Connector ConnNear(Element pipe, XYZ pt)
        {
            return GullyConnect.ConnNear(pipe, pt);
        }

        public static void SetDia(Element pipe, double diaFt)
        {
            GullyConnect.SetDia(pipe, diaFt);
        }

        // ---------------------------------------------------------------------------
        // Revit API access
        // ---------------------------------------------------------------------------

        /// <summary>
        /// (a, b, type_id, system_id, level_id, dia_ft) of the main pipe -
        /// everything the branches inherit. Raises with a clear message when
        /// the main can't provide it.
        /// </summary>
        public static (P3 a, P3 b, ElementId typeId, ElementId sysId, ElementId lvlId, double diaFt) MainPipeInfo(Element main)
        {
            XYZ a, b;
            try
            {
                Curve crv = ((LocationCurve)main.Location).Curve;
                a = crv.GetEndPoint(0);
                b = crv.GetEndPoint(1);
            }
            catch (Exception)
            {
                throw new RuntimeError("The selected main pipe has no straight " +
                                       "location curve.");
            }
            ElementId typeId = main.GetTypeId();
            ElementId sysId = null;
            try
            {
                Parameter sp = main.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM);
                if (sp != null) sysId = sp.AsElementId();
            }
            catch (Exception) { }
            if (sysId == null || sysId == ElementId.InvalidElementId)
                throw new RuntimeError("The main pipe has no piping system type.");
            ElementId lvlId = null;
            try
            {
                Parameter lp = main.get_Parameter(BuiltInParameter.RBS_START_LEVEL_PARAM);
                if (lp != null) lvlId = lp.AsElementId();
            }
            catch (Exception) { }
            double diaFt = 0.0;
            try
            {
                Parameter dp = main.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
                if (dp != null) diaFt = dp.AsDouble();
            }
            catch (Exception) { }
            return ((a.X, a.Y, a.Z), (b.X, b.Y, b.Z), typeId, sysId, lvlId, diaFt);
        }

        /// <summary>
        /// ((x,y,z), dia_mm or null) - the outlet connector, most-downward
        /// then lowest (same rule as the gully button). A family with NO
        /// connector hangs its branch from its LOCATION POINT: the node
        /// families are spheres placed by their centre, and the gully-style
        /// bounding-box bottom (extension geometry and all) started the drop
        /// below the ball instead of at it.
        /// </summary>
        public static (P3? outlet, double? diaMm) FixtureOutletInfo(Element fixture)
        {
            (XYZ o, double? diaMm) = GullyConnect.GullyOutlet(fixture);
            if (o == null) return (null, null);
            if (RevitUtil.GetConnectors(fixture).Count == 0)
            {
                try
                {
                    XYZ p = ((LocationPoint)fixture.Location).Point;
                    if (p != null) return ((p.X, p.Y, p.Z), diaMm);
                }
                catch (Exception) { }
            }
            return ((o.X, o.Y, o.Z), diaMm);
        }

        /// <summary>
        /// Every placed, point-placed family type in the model - the NODES a
        /// main can be piped up from, ACROSS ALL CATEGORIES.
        ///
        /// A pipe connector is not required: families without one (Generic
        /// Model chambers, cylinders placed by Place Structures, ...) still
        /// work - the outlet falls back to the instance's location/bounding-box
        /// bottom and the diameter to the dialog's fallback. Only families with
        /// no usable origin at all (curve-based instances) are skipped.
        ///
        /// Returns [(label, [instances]), ...] sorted by label, label =
        /// 'Family : Type'.
        /// </summary>
        public static List<(string label, List<FamilyInstance> insts)> ListNodeTypes(Document doc)
        {
            var groups = new Dictionary<long, (string label, List<FamilyInstance> insts)>();
            foreach (Element e in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)))
            {
                try
                {
                    var inst = (FamilyInstance)e;
                    if (RevitUtil.GetConnectors(inst).Count == 0 && !HasPoint(inst)) continue;
                    FamilySymbol sym = inst.Symbol;
                    long key = RevitUtil.IdValue(sym.Id);
                    if (!groups.ContainsKey(key))
                    {
                        string fam;
                        try
                        {
                            fam = RevitUtil.SafeName(sym.Family);
                        }
                        catch (Exception) { fam = "?"; }
                        groups[key] = (Py.Fmt("{} : {}", fam, RevitUtil.SafeName(sym)), new List<FamilyInstance>());
                    }
                    groups[key].insts.Add(inst);
                }
                catch (Exception) { continue; }
            }
            return Py.Sorted(groups.Values, t => t.label.ToLowerInvariant());
        }

        // a placed family instance read as its two rotation axes
        private sealed class ElementAxes : INodeAxes
        {
            private readonly Element _inst;

            public ElementAxes(Element inst) { _inst = inst; }

            public P2? FacingOrientation
            {
                get
                {
                    XYZ v = ((FamilyInstance)_inst).FacingOrientation;
                    return (v.X, v.Y);
                }
            }

            public P2? HandOrientation
            {
                get
                {
                    XYZ v = ((FamilyInstance)_inst).HandOrientation;
                    return (v.X, v.Y);
                }
            }
        }

        /// <summary>The rotation axes of a placed instance, for the pure node functions.</summary>
        public static INodeAxes AxesOf(Element inst)
        {
            return new ElementAxes(inst);
        }

        /// <summary>
        /// The node's plan facing direction - its ROTATION aims the branch.
        /// null when the instance has no usable facing.
        /// </summary>
        public static P2? NodeDirection(Element inst)
        {
            return NodeDirection(AxesOf(inst));
        }

        /// <summary>
        /// Candidate plan directions from the node's ROTATION, in priority
        /// order: the FACING pair (facing, then its opposite), then the HAND
        /// pair.
        /// </summary>
        public static List<P2> NodeDirections(Element inst)
        {
            return NodeDirections(AxesOf(inst));
        }

        /// <summary>
        /// THE single direction the node's drawn ARROW points: -facing
        /// (falling back to -hand only when the family exposes no facing at
        /// all).
        /// </summary>
        public static List<P2> NodeAimDirections(Element inst)
        {
            return NodeAimDirections(AxesOf(inst));
        }

        /// <summary>
        /// The family's 'Drop Pipe' yes/no (instance first, then type):
        /// ticked (or absent) = classic drop-first geometry; unticked = grade
        /// from the outlet first, then drop onto the main.
        /// </summary>
        public static bool NodeDropPipe(Element inst)
        {
            foreach (Element el in new[] { inst, SymbolOf(inst) })
            {
                if (el == null) continue;
                try
                {
                    Parameter p = el.LookupParameter(DROP_PIPE_PARAM);
                    if (p != null && p.HasValue
                            && p.StorageType == StorageType.Integer)
                        return p.AsInteger() == 1;
                }
                catch (Exception) { }
            }
            return true;
        }

        /// <summary>
        /// The rotation + Drop Pipe signature Update Nodes watches: turning
        /// the node or toggling the family's 'Drop Pipe' yes/no changes it,
        /// and the branch gets rebuilt. JSON-stable (rounded floats / null /
        /// bool).
        /// </summary>
        public static JArr NodePose(Element inst)
        {
            return NodePose(AxesOf(inst), NodeDropPipe(inst));
        }

        /// <summary>
        /// The node's own pipe size in mm.
        ///
        /// <paramref name="paramName"/> set: read THAT parameter (instance
        /// first, then type) - the dialog asks which family parameter carries
        /// the diameter. null: the automatic chain - outlet connector, then
        /// the usual DIA-style names. Returns null when nothing
        /// readable/positive is found.
        /// </summary>
        public static double? NodeDiaMm(Element inst, string paramName = null)
        {
            if (!string.IsNullOrEmpty(paramName))
            {
                foreach (Element el in new[] { inst, SymbolOf(inst) })
                {
                    if (el == null) continue;
                    try
                    {
                        Parameter p = el.LookupParameter(paramName);
                        if (p != null && p.HasValue
                                && p.StorageType == StorageType.Double)
                        {
                            double v = RevitUtil.Ft2Mm(p.AsDouble());
                            if (v > 0) return v;
                        }
                    }
                    catch (Exception) { }
                }
                return null;
            }
            (_, double? dia) = FixtureOutletInfo(inst);
            if (dia.HasValue && dia.Value != 0.0) return dia;
            foreach (string nm in DIA_PARAM_NAMES)
            {
                double? v = NodeDiaMm(inst, nm);
                if (v.HasValue && v.Value != 0.0) return v;
            }
            return null;
        }

        /// <summary>
        /// The numeric (length-like) parameters a node offers for its
        /// diameter: [(name, sample_mm or null), ...] - instance parameters
        /// first, then its type's, deduped, sorted. The dialog shows these
        /// with the sample value so the right one is obvious.
        /// </summary>
        public static List<(string name, double? sampleMm)> NodeDiaParamOptions(Element inst)
        {
            var res = new List<(string name, double? sampleMm)>();
            var seen = new HashSet<string>();

            Action<Element> scan = el =>
            {
                if (el == null) return;
                ParameterSet ps;
                try
                {
                    ps = el.Parameters;
                }
                catch (Exception) { return; }
                foreach (Parameter p in ps)
                {
                    try
                    {
                        if (p.StorageType != StorageType.Double) continue;
                        string nm = p.Definition.Name;
                        if (seen.Contains(nm)) continue;
                        seen.Add(nm);
                        double? v = p.HasValue ? RevitUtil.Ft2Mm(p.AsDouble()) : (double?)null;
                        res.Add((nm, v));
                    }
                    catch (Exception) { continue; }
                }
            };

            scan(inst);
            scan(SymbolOf(inst));
            Py.Sort(res, t => t.name.ToLowerInvariant());
            return res;
        }

        /// <summary>
        /// True when the instance has a location point (or a bounding box) -
        /// i.e. an origin a drop pipe can start from.
        /// </summary>
        public static bool HasPoint(Element inst)
        {
            try
            {
                if (((LocationPoint)inst.Location).Point != null) return true;
            }
            catch (Exception) { }
            try
            {
                return inst.get_BoundingBox(null) != null;
            }
            catch (Exception) { return false; }
        }

        /// <summary>One row of the node picker with the placed instances of its type.</summary>
        public sealed class NodeRow : NodeTypeRow
        {
            /// <summary>The placed instances of this type.</summary>
            public List<FamilyInstance> Insts { get; set; }

            /// <summary>
            /// Room for the caller's own subset of Insts (Connect Inflow keeps
            /// the instances still to connect here - its r["todo"]). Not set
            /// by NodeTypeRows.
            /// </summary>
            public List<FamilyInstance> Todo { get; set; }
        }

        /// <summary>
        /// One row per placed node TYPE, for the category > family > type
        /// picker, sorted by category, family, type. Label is 'Category :
        /// Family : Type'.
        /// </summary>
        public static List<NodeRow> NodeTypeRows(Document doc)
        {
            var rows = new List<NodeRow>();
            foreach ((string label, List<FamilyInstance> insts) grp in ListNodeTypes(doc))
            {
                List<FamilyInstance> insts = grp.insts;
                string cat = "(no category)", fam = "?", typ = "?";
                try
                {
                    FamilySymbol sym = insts[0].Symbol;
                    typ = RevitUtil.SafeName(sym);
                    try
                    {
                        fam = RevitUtil.SafeName(sym.Family);
                    }
                    catch (Exception) { }
                    Category c = sym.Category;
                    if (c != null) cat = c.Name;
                }
                catch (Exception) { }
                rows.Add(new NodeRow
                {
                    Cat = cat,
                    Fam = fam,
                    Type = typ,
                    Label = Py.Fmt("{} : {} : {}", cat, fam, typ),
                    Insts = insts,
                });
            }
            Py.Sort(rows, r => (r.Cat.ToLowerInvariant(), r.Fam.ToLowerInvariant(),
                                r.Type.ToLowerInvariant()));
            return rows;
        }

        /// <summary>
        /// True when the fixture's outlet connector already has something on
        /// it - such nodes are left alone.
        /// </summary>
        public static bool OutletIsConnected(Element fixture)
        {
            (P3? o, _) = FixtureOutletInfo(fixture);
            if (o == null) return false;
            XYZ ox = Xyz(o.Value);
            foreach (Connector c in RevitUtil.GetConnectors(fixture))
            {
                try
                {
                    if (c.Origin.DistanceTo(ox) < RevitUtil.Mm2Ft(10.0)) return c.IsConnected;
                }
                catch (Exception) { continue; }
            }
            return false;
        }

        /// <summary>
        /// Re-grade the main pipe at 1:slope_n, keeping its
        /// <paramref name="keep"/> ("low"/"high") end where it is, in ONE
        /// transaction. Returns the new (a, b).
        /// </summary>
        public static (P3 a, P3 b) RegradeMain(Document doc, Element main, double? slopeN, string keep = "low",
                                               Action<string> log = null)
        {
            var info = MainPipeInfo(main);
            P3 a = info.a, b = info.b;
            (P3 a2, P3 b2) = RegradeMainEnds(a, b, slopeN, keep);
            var t = new Transaction(doc, Brand.Text("Re-grade main pipe"));
            t.Start();
            try
            {
                ((LocationCurve)main.Location).Curve = Line.CreateBound(Xyz(a2), Xyz(b2));
                t.Commit();
            }
            catch (Exception)
            {
                t.RollBack();
                throw;
            }
            if (log != null)
            {
                P3 moved = a2 != a ? a2 : b2;
                log(Py.Fmt("Main re-graded at **1:{:g}** ({} end kept): the moved end " +
                           "is now Z {:.3f} m.",
                           slopeN, keep == "low" ? "LOWER" : "UPPER",
                           RevitUtil.Ft2Mm(moved.z) / 1000.0));
            }
            return (a2, b2);
        }

        /// <summary>
        /// Split <paramref name="mainSeg"/> at the branch point and join the
        /// two halves + the branch with a TEE fitting. Returns (other, tee) -
        /// the new second half (so the caller can keep tracking every piece of
        /// the main) and the tee instance; either may be null. Failures
        /// degrade: tee -> takeoff -> note.
        ///
        /// The split point is PROJECTED onto the piece's actual curve and kept
        /// OFF its ends: the solved branch point can sit a hair off the curve
        /// (a fixed-invert end derives down the slope) or land exactly on a
        /// boundary an EARLIER branch's tee created this run - BreakCurve
        /// cannot split at an endpoint and the connection degraded to a
        /// takeoff/elbow instead of a T-junction.
        /// </summary>
        public static (Element other, FamilyInstance tee) TeeIntoMain(Document doc, Connector cEnd, Element mainSeg,
                                                                      XYZ endXyz, List<string> fitNotes)
        {
            Element other = null;
            try
            {
                Curve crv = ((LocationCurve)mainSeg.Location).Curve;
                IntersectionResult pr = crv.Project(endXyz);
                if (pr != null)
                {
                    XYZ pOn = pr.XYZPoint;
                    XYZ p0 = crv.GetEndPoint(0);
                    XYZ p1 = crv.GetEndPoint(1);
                    double length = p0.DistanceTo(p1);
                    double margin = Min2(300.0 / 304.8, 0.45 * length);
                    if (length > 1e-6 && margin > 1e-6)
                    {
                        XYZ v = p1.Subtract(p0).Normalize();
                        if (pOn.DistanceTo(p0) < margin)
                            pOn = p0.Add(v.Multiply(margin));
                        else if (pOn.DistanceTo(p1) < margin)
                            pOn = p1.Subtract(v.Multiply(margin));
                    }
                    endXyz = pOn;
                }
            }
            catch (Exception) { }
            try
            {
                ElementId newId = PlumbingUtils.BreakCurve(doc, mainSeg.Id, endXyz);
                other = doc.GetElement(newId);
            }
            catch (Exception ex)
            {
                fitNotes.Add(Py.Fmt("couldn't split the main at the branch point " +
                                    "({}) - trying a takeoff instead", ex.Message));
            }
            if (other != null)
            {
                Connector c1 = GullyConnect.ConnNear(mainSeg, endXyz);
                Connector c2 = GullyConnect.ConnNear(other, endXyz);
                if (c1 != null && c2 != null)
                {
                    try
                    {
                        FamilyInstance tee = doc.Create.NewTeeFitting(c1, c2, cEnd);
                        return (other, tee);
                    }
                    catch (Exception ex)
                    {
                        fitNotes.Add(Py.Fmt("tee junction not placed ({}) - trying " +
                                            "a takeoff instead", ex.Message));
                    }
                }
                else
                {
                    fitNotes.Add("split the main but couldn't find its " +
                                 "connectors - trying a takeoff instead");
                }
            }
            try
            {
                doc.Create.NewTakeoffFitting(cEnd, (MEPCurve)mainSeg);
                fitNotes.Add("connected with a TAKEOFF, not a tee");
            }
            catch (Exception ex)
            {
                fitNotes.Add(Py.Fmt("takeoff fallback also failed ({}) - the branch " +
                                    "ends on the main's centreline, join it " +
                                    "manually", ex.Message));
            }
            return (other, null);
        }

        /// <summary>[(name, ElementId), ...] of the model's pipe types, sorted.</summary>
        public static List<(string name, ElementId id)> ListPipeTypeOptions(Document doc)
        {
            var res = new List<(string name, ElementId id)>();
            foreach (Element t in new FilteredElementCollector(doc).OfClass(typeof(PipeType)))
            {
                try
                {
                    res.Add((RevitUtil.SafeName(t), t.Id));
                }
                catch (Exception) { continue; }
            }
            Py.Sort(res, x => x.name.ToLowerInvariant());
            return res;
        }

        /// <summary>[(name, ElementId), ...] of the model's piping system types.</summary>
        public static List<(string name, ElementId id)> ListSystemTypeOptions(Document doc)
        {
            var res = new List<(string name, ElementId id)>();
            foreach (Element t in new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType)))
            {
                try
                {
                    res.Add((RevitUtil.SafeName(t), t.Id));
                }
                catch (Exception) { continue; }
            }
            Py.Sort(res, x => x.name.ToLowerInvariant());
            return res;
        }

        /// <summary>
        /// Resize a pipe (the main) to <paramref name="diaMm"/>, snapped to its
        /// own type's routing sizes, in ONE transaction. Returns the new dia
        /// in feet.
        /// </summary>
        public static double SetPipeDia(Document doc, Element pipe, double diaMm, Action<string> log = null)
        {
            Element pipeType = doc.GetElement(pipe.GetTypeId());
            double diaFt = GullyConnect.SnapDiaFt(doc, pipeType, RevitUtil.Mm2Ft(diaMm));
            var t = new Transaction(doc, Brand.Text("Resize main pipe"));
            t.Start();
            try
            {
                GullyConnect.SetDia(pipe, diaFt);
                t.Commit();
            }
            catch (Exception)
            {
                t.RollBack();
                throw;
            }
            if (log != null)
                log(Py.Fmt("Main resized to **{:.0f} mm**.", RevitUtil.Ft2Mm(diaFt)));
            return diaFt;
        }

        /// <summary>What ConnectFixtureToMain built for one fixture.</summary>
        public sealed class BranchSummary
        {
            /// <summary>The vertical piece (null when there is none).</summary>
            public Pipe Down { get; set; }
            /// <summary>The first graded run.</summary>
            public Pipe Sloped { get; set; }
            /// <summary>The squared last bit (oblique aims only).</summary>
            public Pipe Stub { get; set; }
            public FamilyInstance Elbow { get; set; }
            public FamilyInstance Elbow2 { get; set; }
            public FamilyInstance Tee { get; set; }
            /// <summary>The branch end at the main (x, y, z), internal feet.</summary>
            public P3 End { get; set; }
            /// <summary>"drop_first" | "drop_last".</summary>
            public string Mode { get; set; }
            public double UpstreamInvertM { get; set; }
            /// <summary>How many fittings could not be placed as intended (each one was reported).</summary>
            public int FittingMisses { get; set; }
            /// <summary>The second half of the main after the tee split it (null when it was not split).</summary>
            public Element NewMainSegment { get; set; }
        }

        /// <summary>
        /// Build one fixture's branch, in ONE transaction. Returns a summary;
        /// raises with everything rolled back when the pipes can't be created
        /// (a failed FITTING never fails the branch - the pipes stay and the
        /// miss is reported).
        ///
        /// <paramref name="useRotation"/> (the node flow): the branch leaves
        /// along the node's FACING direction (its rotation) when that ray
        /// meets the main, and the family's 'Drop Pipe' yes/no picks
        /// drop-first vs grade-first geometry.
        /// </summary>
        public static BranchSummary ConnectFixtureToMain(Document doc, Element fixture, Element main, double? slopeN,
                                                         double diaMm, double? invertM = null,
                                                         Action<string> log = null,
                                                         ElementId pipeTypeId = null, ElementId systemTypeId = null,
                                                         bool useRotation = false)
        {
            Action<string> say = m => { if (log != null) log(m); };

            (P3? outletOrNone, _) = FixtureOutletInfo(fixture);
            if (outletOrNone == null)
                throw new RuntimeError(Py.Fmt("'{}' has no outlet connector.",
                                              RevitUtil.SafeName(fixture)));
            P3 outlet = outletOrNone.Value;

            var info = MainPipeInfo(main);
            P3 a = info.a, b = info.b;
            ElementId typeId = info.typeId, sysId = info.sysId, lvlId = info.lvlId;
            double mdia = info.diaFt;
            if (pipeTypeId != null) typeId = pipeTypeId;
            if (systemTypeId != null) sysId = systemTypeId;
            if (lvlId == null || lvlId == ElementId.InvalidElementId)
            {
                Element lvl = GullyConnect.HostLevel(doc, fixture);
                if (lvl == null) throw new RuntimeError("No level available for the new pipes.");
                lvlId = lvl.Id;
            }

            Element pipeType = doc.GetElement(typeId);
            double diaFt = GullyConnect.SnapDiaFt(doc, pipeType, RevitUtil.Mm2Ft(diaMm));
            // Revit compares connector sizes EXACTLY: a branch that differs from
            // the main by a rounding hair (235.0 vs 234.9998856 - a feet value
            // rounded somewhere upstream) reads as a size change and buys a
            // 'reducing' coupling at the tee. Same-within-a-millimetre means
            // same: take the main's exact diameter.
            if (mdia != 0.0 && Math.Abs(diaFt - mdia) <= RevitUtil.Mm2Ft(1.0))
                diaFt = mdia;

            P2? direction = null;
            if (useRotation)
            {
                // the node's rotation aims the branch: try facing, hand, then
                // their opposites - the first axis whose ray meets the main is
                // the one the modeller pointed at it
                foreach (P2 cand in NodeDirections(fixture))
                {
                    if (RayHitsMain(outlet, cand, a, b) != null)
                    {
                        direction = cand;
                        break;
                    }
                }
            }
            bool dropFirst = useRotation ? NodeDropPipe(fixture) : true;
            if (!dropFirst && invertM != null)
            {
                say("  (Drop Pipe is OFF - the run starts AT the outlet, the " +
                    "typed invert doesn't apply)");
                invertM = null;
            }
            BranchGeometry pts = BranchPoints(outlet, a, b, slopeN, diaFt, invertM,
                                              direction: direction, dropPipe: dropFirst);
            if (useRotation)
            {
                if (pts.Aimed)
                    say("  branch aimed along the node's rotation");
                else
                    say("  (no rotation axis of the node points at the main - " +
                        "branch takes the plan-nearest route)");
                if (!dropFirst)
                    say("  Drop Pipe OFF: graded run from the outlet, then a " +
                        "drop onto the main");
            }
            _ = Xyz(pts.Bend);   // the Python builds the bend point too and never uses it
            XYZ end = Xyz(pts.End);
            XYZ oXyz = Xyz(outlet);

            say(Py.Fmt("  outlet Z {:.3f} m, run {:.2f} m -> upstream invert " +
                       "**{:.3f} m**, drop {:.0f} mm",
                       RevitUtil.Ft2Mm(outlet.z) / 1000.0, RevitUtil.Ft2Mm(pts.RunXyFt) / 1000.0,
                       pts.UpstreamInvertM, RevitUtil.Ft2Mm(Max2(pts.DropFt, 0.0))));
            if (pts.Mode == "drop_first" && pts.DropFt < MIN_LEN_FT)
                say("  ! the elbow level sits at/above the outlet - no downpipe " +
                    "(check the invert/slope)");
            if (pts.Mode == "drop_last" && pts.DropFt < MIN_LEN_FT)
                say("  ! the graded run bottoms out at/below the main - no " +
                    "drop piece");

            var t = new Transaction(doc, Brand.Text("Connect fixture to main"));
            t.Start();
            var fitNotes = new List<string>();
            var built = new List<(int leg, Pipe pipe)>();                       // (leg index, pipe)
            var elbows = new List<FamilyInstance>();
            int dropLeg;
            Element newSeg = null;
            FamilyInstance tee = null;
            try
            {
                // the centreline polyline: outlet -> ... -> end. The vertical
                // leg only exists when it actually drops DOWN far enough;
                // skipped (degenerate) legs let the next one carry on from the
                // last built point.
                List<P3> pline = pts.Points;
                dropLeg = pts.Mode == "drop_first" ? 0 : pline.Count - 2;
                XYZ cur = Xyz(pline[0]);
                for (int i = 0; i < pline.Count - 1; i++)
                {
                    XYZ tgt = Xyz(pline[i + 1]);
                    bool ok;
                    if (i == dropLeg)
                        ok = pts.DropFt >= MIN_LEN_FT;
                    else
                        ok = cur.DistanceTo(tgt) >= MIN_LEN_FT;
                    if (ok)
                    {
                        built.Add((i, Pipe.Create(doc, sysId, typeId,
                                                  lvlId, cur, tgt)));
                        cur = tgt;
                    }
                }
                if (built.Count == 0)
                {
                    // fixture directly on the main: single vertical drop
                    built.Add((0, Pipe.Create(doc, sysId, typeId, lvlId,
                                              oXyz, end)));
                }
                doc.Regenerate();
                foreach ((int leg, Pipe pipe) bp in built)
                    GullyConnect.SetDia(bp.pipe, diaFt);
                doc.Regenerate();

                for (int k = 0; k < built.Count - 1; k++)
                {
                    Pipe pa = built[k].pipe, pb = built[k + 1].pipe;
                    XYZ joint = Xyz(pline[built[k].leg + 1]);   // where the legs meet
                    Connector c1 = GullyConnect.ConnNear(pa, joint);
                    Connector c2 = GullyConnect.ConnNear(pb, joint);
                    if (c1 != null && c2 != null)
                    {
                        try
                        {
                            elbows.Add(doc.Create.NewElbowFitting(c1, c2));
                        }
                        catch (Exception ex)
                        {
                            fitNotes.Add(Py.Fmt("elbow not placed ({})", ex.Message));
                        }
                    }
                }

                // hook the top of the branch to the fixture's outlet connector -
                // but NOT in grade-first mode: the outlet faces DOWN, and
                // force-connecting a graded run to it makes Revit yank the pipe
                // into a kink to align. The run starts AT the outlet and stays
                // physically unconnected instead (tracking covers it).
                if (pts.Mode != "drop_last")
                {
                    Pipe topPipe = built[0].pipe;
                    try
                    {
                        Connector fconn = null;
                        foreach (Connector c in RevitUtil.GetConnectors(fixture))
                        {
                            if (c.Origin.DistanceTo(oXyz) < RevitUtil.Mm2Ft(10.0))
                            {
                                fconn = c;
                                break;
                            }
                        }
                        if (fconn != null && !fconn.IsConnected)
                        {
                            Connector cUp = GullyConnect.ConnNear(topPipe, oXyz);
                            if (cUp != null && !cUp.IsConnected)
                                fconn.ConnectTo(cUp);
                        }
                    }
                    catch (Exception) { }
                }

                // a TEE joins the branch into the main: split the main at the
                // branch point, tee the two halves + the branch together
                Pipe endPipe = built[built.Count - 1].pipe;
                Connector cEnd = GullyConnect.ConnNear(endPipe, end);
                if (cEnd != null)
                    (newSeg, tee) = TeeIntoMain(doc, cEnd, main, end, fitNotes);
                t.Commit();
            }
            catch (Exception)
            {
                t.RollBack();
                throw;
            }

            foreach (string n in fitNotes)
                say(Py.Fmt("  ! {}", n));
            // tracking keys: "down" = the vertical piece, "sloped" = the first
            // graded run, "stub" = the squared last bit (oblique aims only)
            Pipe down = null, sloped = null, stubPipe = null;
            foreach ((int leg, Pipe pipe) bp in built)
            {
                if (bp.leg == dropLeg)
                    down = bp.pipe;
                else if (sloped == null)
                    sloped = bp.pipe;
                else
                    stubPipe = bp.pipe;
            }
            return new BranchSummary
            {
                Down = down,
                Sloped = sloped,
                Stub = stubPipe,
                Elbow = elbows.Count > 0 ? elbows[0] : null,
                Elbow2 = elbows.Count > 1 ? elbows[1] : null,
                Tee = tee,
                End = pts.End,
                Mode = pts.Mode,
                UpstreamInvertM = pts.UpstreamInvertM,
                FittingMisses = fitNotes.Count,
                NewMainSegment = newSeg,
            };
        }
    }
}
