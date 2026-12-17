using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.UI;

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_kerb_run.py: the picks, the ray-cast and the
    // placement (the unit layout is KerbRun.PlanEntries in the Core half).
    public static partial class KerbRun
    {
        private sealed class LineFilter : ISelectionFilter
        {
            public bool AllowElement(Element elem)
            {
                return elem is CurveElement;
            }

            public bool AllowReference(Reference reference, XYZ point)
            {
                return false;
            }
        }

        private sealed class TerrainFilter : ISelectionFilter
        {
            public bool AllowElement(Element elem)
            {
                try
                {
                    return FenceRevit.TerrainCatIds().Contains(RevitUtil.IdValue(elem.Category.Id));
                }
                catch (Exception)
                {
                    return false;
                }
            }

            public bool AllowReference(Reference reference, XYZ point)
            {
                return false;
            }
        }

        private static Element PickOne(UIDocument uidoc, Document doc, ISelectionFilter selFilter, string prompt)
        {
            try
            {
                Reference r = uidoc.Selection.PickObject(ObjectType.Element, selFilter, prompt);
                return doc.GetElement(r.ElementId);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Place kerb units along a picked line. <paramref name="mode"/> is
        /// ANGLED (units tilt onto the slope) or FLAT (units laid level).
        /// </summary>
        public static void Run(string mode)
        {
            bool angled = mode == ANGLED;
            string name = angled ? "Angled Kerb" : "Flat Kerb";
            Document doc = Session.Doc;
            UIDocument uidoc = Session.UiDoc;
            Output output = Script.GetOutput();
            var log = new Logger(output, angled ? "AngledKerb" : "FlatKerb");
            log.Log(Py.Fmt("### {}", name));

            JObj settings = Config.LoadSettings();
            List<string> labels = FenceRevit.PlaceableSymbols(doc, PathLib.KERB_CATEGORIES).Select(t => t.Label).ToList();
            if (labels.Count == 0)
            {
                log.Log("No placeable kerb families found.");
                log.Close();
                Forms.Alert("No placeable family found in Generic Models / Structural Framing / Site - load the kerb family first.",
                            exitscript: true);
                throw Script.Exit();
            }

            var win = new KerbWindow(doc, settings, labels, mode);
            win.ShowDialog();
            if (win.Result == null)
            {
                log.Log("Cancelled - nothing placed.");
                log.Close();
                throw Script.Exit();
            }
            KerbOptions opt = win.Result;

            if (angled)
            {
                settings[PathLib.SETTINGS_KERB_FAMILY] = opt.Family;
                settings[PathLib.SETTINGS_KERB_LENGTH] = opt.LengthMm;
                settings[PathLib.SETTINGS_KERB_ANGLE_PARAM] = opt.AngleParam;
                settings[PathLib.SETTINGS_KERB_LENGTH_PARAM] = opt.LengthParam;
                settings[PathLib.SETTINGS_KERB_SLOPE_FIT] = opt.SlopeFit;
            }
            else
            {
                settings[PathLib.SETTINGS_FLAT_KERB_FAMILY] = opt.Family;
                settings[PathLib.SETTINGS_FLAT_KERB_LENGTH] = opt.LengthMm;
                settings[PathLib.SETTINGS_FLAT_KERB_LENGTH_PARAM] = opt.LengthParam;
            }
            try
            {
                Config.SaveSettings(settings);
            }
            catch (Exception) { }

            FamilySymbol symbol = FenceRevit.SymbolByLabel(doc, opt.Family, PathLib.KERB_CATEGORIES);
            if (symbol == null)
            {
                log.Close();
                Forms.Alert(Py.Fmt("Family '{}' is not in this model.", opt.Family), exitscript: true);
                throw Script.Exit();
            }

            Element lineEl = PickOne(uidoc, doc, new LineFilter(), "Pick the LINE to kerb along");
            if (lineEl == null)
            {
                log.Log("No line picked - nothing placed.");
                log.Close();
                throw Script.Exit();
            }
            Element terrain = PickOne(uidoc, doc, new TerrainFilter(),
                                      "Pick the TERRAIN (toposolid / topography / floor / roof)");
            if (terrain == null)
            {
                log.Log("No terrain picked - nothing placed.");
                log.Close();
                throw Script.Exit();
            }

            List<(double X, double Y, double Z)> poly = FenceRevit.Tessellate((CurveElement)lineEl);
            if (poly == null || poly.Count == 0 || Fence.PolyLength(poly) <= 1e-9)
            {
                log.Close();
                Forms.Alert("That line has no length.", exitscript: true);
                throw Script.Exit();
            }
            double length = Fence.PolyLength(poly);
            bool closed = Fence.IsClosed(poly);
            log.Log(Py.Fmt("Line **{}**: **{:.3f} m**{}.", RevitUtil.IdValue(lineEl.Id), length * 0.3048,
                           closed ? ", CLOSED loop" : ""));

            double unitFt = FenceRevit.Mm2Ft(opt.LengthMm);
            double minFt = FenceRevit.Mm2Ft(PathLib.KERB_MIN_MM);

            View3D view3d = FenceRevit.FindView3d(doc);
            if (view3d == null)
            {
                log.Close();
                Forms.Alert("No 3D view found in the model - create one and re-run.", exitscript: true);
                throw Script.Exit();
            }
            ReferenceIntersector ri = FenceRevit.MakeIntersector(view3d);
            double rayZ = FenceRevit.RayStartZ(new TerrainItem[] { terrain, lineEl });
            long terrainId = RevitUtil.IdValue(terrain.Id);
            List<Level> levels = FenceRevit.SortedLevels(doc);

            double? ZAt(double st)
            {
                var pt = Fence.PointAt(poly, st).Point.Value;
                XYZ h = FenceRevit.TopmostHit(doc, ri, new XYZ(pt.X, pt.Y, rayZ), terrainId);
                return h != null ? h.Z : (double?)null;
            }

            // entries = (centre station, length for the LENGTH param, angle)
            List<KerbEntry> entries = PlanEntries(poly, length, closed, angled, opt.SlopeFit, unitFt, minFt,
                                                  FenceRevit.Mm2Ft(1.0), FenceRevit.Mm2Ft(500.0), ZAt);

            if (entries.Count == 0)
            {
                log.Close();
                Forms.Alert("No kerb units fit - the line is shorter than the unit length.", exitscript: true);
                throw Script.Exit();
            }
            if (entries.Count > Fence.MAX_INSTANCES)
            {
                log.Close();
                Forms.Alert(Py.Fmt("{} units would be placed - over the {} sanity cap. Check the unit length.",
                                   entries.Count, Fence.MAX_INSTANCES),
                            exitscript: true);
                throw Script.Exit();
            }
            log.Log(UnitsLine(entries.Count, opt.SlopeFit, angled));

            int placed = 0, missed = 0, noAngle = 0;
            var t = new Transaction(doc, Brand.Text(name));
            t.Start();
            try
            {
                try
                {
                    if (!symbol.IsActive)
                    {
                        symbol.Activate();
                        doc.Regenerate();
                    }
                }
                catch (Exception) { }
                foreach (KerbEntry en in entries)
                {
                    var pa = Fence.PointAt(poly, en.Mid);
                    var p = pa.Point.Value;
                    var tang = pa.Tangent;
                    XYZ hit = FenceRevit.TopmostHit(doc, ri, new XYZ(p.X, p.Y, rayZ), terrainId);
                    if (hit == null)
                    {
                        missed += 1;
                        continue;
                    }
                    Level lvl = FenceRevit.LevelFor(levels, hit.Z);
                    double rot = Math.Atan2(tang.Y, tang.X);
                    FamilyInstance inst;
                    try
                    {
                        inst = FenceRevit.PlaceOne(doc, symbol, hit, lvl, rot);
                    }
                    catch (Exception ex)
                    {
                        log.Log(Py.Fmt("! placement failed: {}", ex.Message));
                        continue;
                    }
                    placed += 1;
                    if (!string.IsNullOrEmpty(opt.AngleParam))
                    {
                        if (!FenceRevit.SetAngleParam(inst, opt.AngleParam, en.AngDeg)) noAngle += 1;
                    }
                    if (!string.IsNullOrEmpty(opt.LengthParam))
                        FenceRevit.SetPanelWidth(inst, en.Width, opt.LengthParam);
                }
                t.Commit();
            }
            catch (Exception)
            {
                try { t.RollBack(); }
                catch (Exception) { }
                throw;
            }
            finally
            {
                t.Dispose();
            }

            if (missed != 0) log.Log(Py.Fmt("! **{}** unit(s) had NO terrain hit.", missed));
            if (noAngle != 0) log.Log(Py.Fmt("! parameter '{}' missing on {} unit(s).", opt.AngleParam, noAngle));
            log.Log(Py.Fmt("**{}** kerb unit(s) placed. Kerbs are not tracked - re-run after the line or terrain changes.",
                           placed));
            log.Close();
            Forms.Alert(DoneMessage(name, placed, missed));
        }
    }
}
