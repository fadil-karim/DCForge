using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_gully_connect.py (the pure decisions live in
    // src/DCAccelerate.Core/Lib/GullyConnect.cs).
    //
    // Geometry (normal case):
    //     gully outlet  ->  vertical downpipe  ->  90 deg elbow  ->  horizontal pipe
    //                                                               ->  manhole centre
    //
    // * The downpipe starts at the gully's outlet CONNECTOR (its real outlet point
    //   and size). The pipe size is snapped to the chosen pipe type's routing sizes
    //   so Revit never aborts with the "protect from corruption" diameter error.
    // * The horizontal run sits at the manhole's invert (its geometry bottom) and
    //   ends at the manhole's plan centre.
    // * Two edge cases are handled: gully sitting (almost) directly above the manhole
    //   centre -> a single vertical pipe, no bend; gully outlet at (almost) the same
    //   level as the manhole invert -> a single horizontal pipe, no bend.
    public static partial class GullyConnect
    {
        // --------------------------------------------------------------------------
        // diameter snapping
        // --------------------------------------------------------------------------

        /// <summary>
        /// The nominal diameters (ft) the pipe type can be routed in: the
        /// sizes of its routing-preference segments, else of every pipe
        /// segment in the model. Empty when the type has no routing
        /// preferences to read. The Python collected the segment ids and the
        /// sizes in sets; both are walked in the order IronPython iterated
        /// those sets (LandXmlPlace2.SetOrder), which decides a tie in
        /// SnapDiaFt.
        /// </summary>
        public static List<double> RoutingSizesFt(Document doc, Element pipeType)
        {
            var sizes = new List<double>();   // set.add order; SetOrder makes the set of it
            try
            {
                // any MEP curve type carries the routing preferences (the Python read the attribute off whatever it was given)
                RoutingPreferenceManager rpm = ((MEPCurveType)pipeType).RoutingPreferenceManager;
                var segIds = new List<long>();   // set.add order
                int nrules;
                try
                {
                    nrules = rpm.GetNumberOfRules(RoutingPreferenceRuleGroupType.Segments);
                }
                catch (Exception) { nrules = 0; }
                for (int i = 0; i < nrules; i++)
                {
                    try
                    {
                        RoutingPreferenceRule rule = rpm.GetRule(RoutingPreferenceRuleGroupType.Segments, i);
                        ElementId mid = rule.MEPPartId;
                        if (mid != null && mid != ElementId.InvalidElementId)
                            segIds.Add(RevitUtil.IdValue(mid));
                    }
                    catch (Exception) { }
                }
                var segs = new List<Element>();
                foreach (long sid in LandXmlPlace2.SetOrder(segIds))
                {
                    Element el = doc.GetElement(RevitUtil.MakeId(sid));
                    if (el != null) segs.Add(el);
                }
                if (segs.Count == 0)
                    foreach (Element el in new FilteredElementCollector(doc).OfClass(typeof(PipeSegment))) segs.Add(el);
                foreach (Element seg in segs)
                {
                    try
                    {
                        foreach (MEPSize s in ((Segment)seg).GetSizes())
                            sizes.Add(s.NominalDiameter);
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            return LandXmlPlace2.SetOrder(sizes);
        }

        /// <summary>dia_ft snapped to the nearest routing size of the pipe type (unchanged when it has none).</summary>
        public static double SnapDiaFt(Document doc, Element pt, double diaFt)
        {
            return SnapDiaFt(RoutingSizesFt(doc, pt), diaFt);
        }

        // --------------------------------------------------------------------------
        // element identification (gully vs manhole)
        // --------------------------------------------------------------------------

        public static bool HasPipeConnector(Element e)
        {
            try
            {
                return RevitUtil.GetConnectors(e).Count > 0;
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// The element's name (for a placed family that is its type's name) and its family's name,
        /// lower-cased, for the keyword tests.
        /// </summary>
        public static string NameBlob(Element e)
        {
            var parts = new List<string> { RevitUtil.SafeName(e) ?? "" };
            try
            {
                parts.Add(((FamilyInstance)e).Symbol.Family.Name);
            }
            catch (Exception) { }
            // The Python also asks for e.Symbol.Name, which IronPython could not read (AttributeError,
            // swallowed there). Nothing is missing for it: a placed family's own name, the first part,
            // is its type's name. A second copy would only make new matches across the joins.
            return NameBlob(parts);
        }

        public static bool LooksLikeGully(Element e)
        {
            return BlobLooksLikeGully(NameBlob(e));
        }

        public static bool LooksLikeManhole(Element e)
        {
            return BlobLooksLikeManhole(NameBlob(e));
        }

        /// <summary>
        /// Return (gully, manhole), or (null, null) if it can't be decided.
        ///
        /// Primary signal: the gully has a pipe connector (its outlet), the
        /// manhole doesn't. Secondary: name keywords.
        /// </summary>
        public static (Element gully, Element manhole) IdentifyPair(Element a, Element b)
        {
            bool ca = HasPipeConnector(a), cb = HasPipeConnector(b);
            if (ca && !cb) return (a, b);
            if (cb && !ca) return (b, a);
            bool ga = LooksLikeGully(a), gb = LooksLikeGully(b);
            if (ga && !gb) return (a, b);
            if (gb && !ga) return (b, a);
            bool ma = LooksLikeManhole(a), mb = LooksLikeManhole(b);
            if (ma && !mb) return (b, a);
            if (mb && !ma) return (a, b);
            return (null, null);
        }

        // --------------------------------------------------------------------------
        // geometry
        // --------------------------------------------------------------------------

        public static XYZ LocPoint(Element e)
        {
            try
            {
                return ((LocationPoint)e.Location).Point;
            }
            catch (Exception) { return null; }
        }

        public static double? BboxMinZ(Element e)
        {
            try
            {
                BoundingBoxXYZ bb = e.get_BoundingBox(null);
                if (bb != null) return bb.Min.Z;
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>
        /// Return (origin XYZ, dia_mm) for the gully's outlet.
        ///
        /// Prefers the connector pointing most downward (then the lowest one).
        /// Falls back to the location point + bounding-box bottom if there's
        /// no connector.
        /// </summary>
        public static (XYZ origin, double? diaMm) GullyOutlet(Element g)
        {
            Connector best = null;
            double bestDown = 0.0, bestLow = 0.0;
            foreach (Connector c in RevitUtil.GetConnectors(g))
            {
                double down, low;
                try
                {
                    XYZ o = c.Origin;
                    double dz;
                    try
                    {
                        dz = c.CoordinateSystem.BasisZ.Z;
                    }
                    catch (Exception) { dz = 0.0; }
                    down = -dz;        // most downward, then lowest
                    low = -o.Z;
                }
                catch (Exception) { continue; }
                if (best == null || down > bestDown || (down == bestDown && low > bestLow))
                {
                    best = c; bestDown = down; bestLow = low;
                }
            }
            if (best != null)
            {
                double? diaMm;
                try
                {
                    diaMm = RevitUtil.Ft2Mm(best.Radius * 2.0);
                }
                catch (Exception) { diaMm = null; }
                return (best.Origin, diaMm);
            }
            XYZ p = LocPoint(g);
            if (p == null) return (null, null);
            double? bz = BboxMinZ(g);
            return (new XYZ(p.X, p.Y, bz ?? p.Z), null);
        }

        // --------------------------------------------------------------------------
        // type / system / level
        // --------------------------------------------------------------------------

        public static PipeType FindPipeType(Document doc, string preferred)
        {
            var types = new List<PipeType>();
            foreach (Element t in new FilteredElementCollector(doc).OfClass(typeof(PipeType))) types.Add((PipeType)t);
            if (!string.IsNullOrEmpty(preferred))
                foreach (PipeType t in types)
                    if (Py.Strip(RevitUtil.SafeName(t)) == Py.Strip(preferred)) return t;
            foreach (string kw in new[] { "pe sdr11", "drainage", "pe " })
                foreach (PipeType t in types)
                    if (Py.In(kw, RevitUtil.SafeName(t).ToLowerInvariant())) return t;
            return types.Count > 0 ? types[0] : null;
        }

        public static PipingSystemType FindSystemType(Document doc, string preferred)
        {
            var types = new List<PipingSystemType>();
            foreach (Element t in new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType))) types.Add((PipingSystemType)t);
            if (!string.IsNullOrEmpty(preferred))
                foreach (PipingSystemType t in types)
                    if (Py.Strip(RevitUtil.SafeName(t)) == Py.Strip(preferred)) return t;
            foreach (string kw in new[] { "storm", "sanitary", "drain", "waste" })
                foreach (PipingSystemType t in types)
                    if (Py.In(kw, RevitUtil.SafeName(t).ToLowerInvariant())) return t;
            return types.Count > 0 ? types[0] : null;
        }

        /// <summary>The instance's own level, else the lowest level of the model (null when it has none).</summary>
        public static Element HostLevel(Document doc, Element inst)
        {
            try
            {
                ElementId lid = inst.LevelId;
                if (lid != null && lid != ElementId.InvalidElementId)
                {
                    Element lv = doc.GetElement(lid);
                    if (lv != null) return lv;
                }
            }
            catch (Exception) { }
            var lvls = new List<Level>();
            foreach (Element l in new FilteredElementCollector(doc).OfClass(typeof(Level))) lvls.Add((Level)l);
            return lvls.Count > 0 ? Py.MinBy(lvls, l => l.Elevation) : null;
        }

        /// <summary>The element's connector nearest to a point (null when it has none).</summary>
        public static Connector ConnNear(Element pipe, XYZ pt)
        {
            Connector best = null;
            double bestd = 0.0;
            foreach (Connector c in RevitUtil.GetConnectors(pipe))
            {
                double d;
                try
                {
                    d = c.Origin.DistanceTo(pt);
                }
                catch (Exception) { continue; }
                if (best == null || d < bestd) { best = c; bestd = d; }
            }
            return best;
        }

        public static void SetDia(Element pipe, double diaFt)
        {
            try
            {
                Parameter dp = pipe.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
                if (dp != null && !dp.IsReadOnly) dp.Set(diaFt);
            }
            catch (Exception) { }
        }

        /// <summary>Best-effort: physically connect the downpipe top to the gully outlet.</summary>
        private static void HookToOutlet(Element gully, Pipe down, XYZ outlet, Action<string> say)
        {
            try
            {
                Connector gconn = null;
                foreach (Connector c in RevitUtil.GetConnectors(gully))
                {
                    if (c.Origin.DistanceTo(outlet) < RevitUtil.Mm2Ft(10.0))
                    {
                        gconn = c;
                        break;
                    }
                }
                if (gconn != null && !gconn.IsConnected)
                {
                    Connector cUp = ConnNear(down, outlet);
                    if (cUp != null && !cUp.IsConnected)
                    {
                        gconn.ConnectTo(cUp);
                        say("Connected the downpipe to the gully outlet.");
                    }
                }
            }
            catch (Exception) { }
        }

        // --------------------------------------------------------------------------
        // main
        // --------------------------------------------------------------------------

        public static (Pipe down, Pipe horiz, FamilyInstance elbow) ConnectGullyToManhole(
            Document doc, Element gully, Element manhole, Action<string> log = null,
            string pipeTypeName = null, string systemTypeName = null,
            double defaultDiaMm = 100.0, double invertOffsetMm = 0.0, double slopeRatio = 0.0)
        {
            Action<string> say = m => { if (log != null) log(m); };

            (XYZ outlet, double? gdiaMm) = GullyOutlet(gully);
            if (outlet == null) throw new RuntimeError("Couldn't find the gully's outlet point.");
            XYZ mp = LocPoint(manhole);
            if (mp == null) throw new RuntimeError("The manhole has no location point.");
            double mx = mp.X, my = mp.Y;
            double bottomZ = BboxMinZ(manhole) ?? mp.Z;
            double invZ = bottomZ + RevitUtil.Mm2Ft(invertOffsetMm);   // entry = bottom + user offset

            PipeType pt = FindPipeType(doc, pipeTypeName);
            PipingSystemType st = FindSystemType(doc, systemTypeName);
            if (pt == null || st == null) throw new RuntimeError("No pipe type / piping system type in this model.");
            Element lvl = HostLevel(doc, gully);
            if (lvl == null) throw new RuntimeError("No level found in this model.");

            double diaMm = (gdiaMm.HasValue && gdiaMm.Value != 0.0) ? gdiaMm.Value : defaultDiaMm;
            double diaFt = SnapDiaFt(doc, pt, RevitUtil.Mm2Ft(diaMm));

            say(Py.Fmt("Gully outlet ~{:.0f} mm -> pipe nominal **{:.0f} mm**.",
                       diaMm, RevitUtil.Ft2Mm(diaFt)));
            say(Py.Fmt("Pipe type **{}**, system **{}**, level **{}**.",
                       RevitUtil.SafeName(pt), RevitUtil.SafeName(st), RevitUtil.SafeName(lvl)));
            say(Py.Fmt("Manhole bottom {:.3f} m + offset {:.0f} mm -> entry level **{:.3f} m**.",
                       RevitUtil.Ft2Mm(bottomZ) / 1000.0, invertOffsetMm,
                       RevitUtil.Ft2Mm(invZ) / 1000.0));
            say(Py.Fmt("Gully outlet Z {:.3f} m.", RevitUtil.Ft2Mm(outlet.Z) / 1000.0));

            double MIN = RevitUtil.Mm2Ft(50.0);
            double runXy = new XYZ(outlet.X, outlet.Y, 0.0).DistanceTo(new XYZ(mx, my, 0.0));
            // Fall over the run for a 1:slope_ratio gradient. The manhole entry is the
            // FIXED low point (bottom + offset); the bend is raised by the fall so the
            // run slopes down toward the manhole.
            double fall = (slopeRatio != 0.0 && slopeRatio > 0) ? (runXy / slopeRatio) : 0.0;
            double bendZ = invZ + fall;
            if (fall > 0)
                say(Py.Fmt("Run {:.3f} m at 1:{:g} -> fall {:.0f} mm (manhole end is the low " +
                           "end).", RevitUtil.Ft2Mm(runXy) / 1000.0, slopeRatio, RevitUtil.Ft2Mm(fall)));

            var t = new Transaction(doc, Brand.Text("Gully -> Manhole connection"));
            t.Start();
            Pipe down = null, horiz = null;
            FamilyInstance elbow = null;
            try
            {
                if (runXy < MIN)
                {
                    // gully essentially above the manhole centre -> single vertical pipe
                    down = Pipe.Create(doc, st.Id, pt.Id, lvl.Id,
                                       outlet, new XYZ(mx, my, invZ));
                    doc.Regenerate(); SetDia(down, diaFt);
                    say("Gully sits above the manhole centre - single vertical drop, " +
                        "no bend or slope.");
                }
                else
                {
                    var bend = new XYZ(outlet.X, outlet.Y, bendZ);
                    if (outlet.Z - bendZ < MIN)
                        say(Py.Fmt("NOTE: the slope/offset raises the bend to {:.3f} m, at or " +
                                   "above the gully outlet {:.3f} m, so the downpipe is short " +
                                   "or rises. Lower the offset, ease the slope, or check the " +
                                   "gully level.", RevitUtil.Ft2Mm(bendZ) / 1000.0,
                                   RevitUtil.Ft2Mm(outlet.Z) / 1000.0));
                    down = Pipe.Create(doc, st.Id, pt.Id, lvl.Id, outlet, bend);
                    horiz = Pipe.Create(doc, st.Id, pt.Id, lvl.Id, bend,
                                        new XYZ(mx, my, invZ));
                    doc.Regenerate();
                    SetDia(down, diaFt); SetDia(horiz, diaFt);
                    doc.Regenerate();
                    Connector cDown = ConnNear(down, bend);
                    Connector cHoriz = ConnNear(horiz, bend);
                    if (cDown != null && cHoriz != null)
                    {
                        try
                        {
                            elbow = doc.Create.NewElbowFitting(cDown, cHoriz);
                            say("Bend placed at the top of the downpipe.");
                        }
                        catch (Exception ex)
                        {
                            say(Py.Fmt("Couldn't auto-place the elbow ({}); the two pipes " +
                                       "still meet at the bend point.", ex.Message));
                        }
                    }
                }

                // best-effort: physically connect the downpipe top to the gully outlet
                if (down != null) HookToOutlet(gully, down, outlet, say);

                t.Commit();
            }
            catch (Exception)
            {
                t.RollBack();
                throw;
            }

            say("### Done.");
            return (down, horiz, elbow);
        }

        // ===========================================================================
        // single-element modes
        // ===========================================================================

        /// <summary>
        /// Only the gully selected: drop a vertical downpipe of
        /// <paramref name="lengthMm"/> from the gully's outlet (size from the
        /// outlet connector, snapped to the type).
        /// </summary>
        public static Pipe DrawGullyDownpipe(Document doc, Element gully, double lengthMm = 300.0,
                                             Action<string> log = null, string pipeTypeName = null,
                                             string systemTypeName = null, double defaultDiaMm = 100.0)
        {
            Action<string> say = m => { if (log != null) log(m); };

            (XYZ outlet, double? gdiaMm) = GullyOutlet(gully);
            if (outlet == null) throw new RuntimeError("Couldn't find the gully's outlet point.");
            PipeType pt = FindPipeType(doc, pipeTypeName);
            PipingSystemType st = FindSystemType(doc, systemTypeName);
            if (pt == null || st == null) throw new RuntimeError("No pipe type / piping system type in this model.");
            Element lvl = HostLevel(doc, gully);
            if (lvl == null) throw new RuntimeError("No level found in this model.");

            double diaMm = (gdiaMm.HasValue && gdiaMm.Value != 0.0) ? gdiaMm.Value : defaultDiaMm;
            double diaFt = SnapDiaFt(doc, pt, RevitUtil.Mm2Ft(diaMm));
            var end = new XYZ(outlet.X, outlet.Y, outlet.Z - RevitUtil.Mm2Ft(lengthMm));

            say(Py.Fmt("Downpipe: **{:.0f} mm** long, **{:.0f} mm** dia, straight down from " +
                       "the gully outlet (Z {:.3f} m).",
                       lengthMm, RevitUtil.Ft2Mm(diaFt), RevitUtil.Ft2Mm(outlet.Z) / 1000.0));

            var t = new Transaction(doc, Brand.Text("Gully downpipe"));
            t.Start();
            Pipe down = null;
            try
            {
                down = Pipe.Create(doc, st.Id, pt.Id, lvl.Id, outlet, end);
                doc.Regenerate();
                SetDia(down, diaFt);
                HookToOutlet(gully, down, outlet, say);
                t.Commit();
            }
            catch (Exception)
            {
                t.RollBack();
                throw;
            }

            say("### Done.");
            return down;
        }

        /// <summary>
        /// Only the manhole selected: a single pipe from the manhole centre to
        /// the picked point's plan position. The manhole end sits at (bottom +
        /// offset) and is the LOW end; the far end rises at 1:slope_ratio.
        /// </summary>
        public static Pipe DrawManholeRun(Document doc, Element manhole, XYZ endPt, double invertOffsetMm = 0.0,
                                          double slopeRatio = 0.0, Action<string> log = null,
                                          string pipeTypeName = null, string systemTypeName = null,
                                          double defaultDiaMm = 100.0)
        {
            Action<string> say = m => { if (log != null) log(m); };

            XYZ mp = LocPoint(manhole);
            if (mp == null) throw new RuntimeError("The manhole has no location point.");
            double mx = mp.X, my = mp.Y;
            double bottomZ = BboxMinZ(manhole) ?? mp.Z;
            double invZ = bottomZ + RevitUtil.Mm2Ft(invertOffsetMm);

            PipeType pt = FindPipeType(doc, pipeTypeName);
            PipingSystemType st = FindSystemType(doc, systemTypeName);
            if (pt == null || st == null) throw new RuntimeError("No pipe type / piping system type in this model.");
            Element lvl = HostLevel(doc, manhole);
            if (lvl == null) throw new RuntimeError("No level found in this model.");
            double diaFt = SnapDiaFt(doc, pt, RevitUtil.Mm2Ft(defaultDiaMm));

            double run = new XYZ(mx, my, 0.0).DistanceTo(new XYZ(endPt.X, endPt.Y, 0.0));
            if (run < RevitUtil.Mm2Ft(50.0))
                throw new RuntimeError("Pick a point away from the manhole centre to set " +
                                       "the pipe's direction and length.");
            double fall = (slopeRatio != 0.0 && slopeRatio > 0) ? (run / slopeRatio) : 0.0;
            double farZ = invZ + fall;
            var start = new XYZ(mx, my, invZ);
            var end = new XYZ(endPt.X, endPt.Y, farZ);

            say(Py.Fmt("Manhole bottom {:.3f} m + offset {:.0f} mm -> entry **{:.3f} m** " +
                       "(low end).", RevitUtil.Ft2Mm(bottomZ) / 1000.0, invertOffsetMm,
                       RevitUtil.Ft2Mm(invZ) / 1000.0));
            say(Py.Fmt("Run {:.3f} m, dia {:.0f} mm.",
                       RevitUtil.Ft2Mm(run) / 1000.0, RevitUtil.Ft2Mm(diaFt)));
            if (fall > 0)
                say(Py.Fmt("Slope 1:{:g} -> far end rises {:.0f} mm above the manhole entry.",
                           slopeRatio, RevitUtil.Ft2Mm(fall)));

            var t = new Transaction(doc, Brand.Text("Manhole run"));
            t.Start();
            Pipe pipe = null;
            try
            {
                pipe = Pipe.Create(doc, st.Id, pt.Id, lvl.Id, start, end);
                doc.Regenerate();
                SetDia(pipe, diaFt);
                t.Commit();
            }
            catch (Exception)
            {
                t.RollBack();
                throw;
            }

            say("### Done.");
            return pipe;
        }
    }
}
