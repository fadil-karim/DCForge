using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Place rectangular Revit ducts from a duct_centrelines CSV (port of
    /// lib/pymep_build.py).
    ///
    /// The CSV is the duct_centrelines_&lt;TS&gt;.csv produced by the
    /// analysis, so its schema is trusted - no detective work on unexpected
    /// inputs. One row per straight (horizontal + sloped); Revit's
    /// Duct.Create handles sloped endpoints natively so both kinds go
    /// through the same path.
    /// </summary>
    public static partial class Build
    {
        private static void Say(Action<string> log, string msg)
        {
            if (log != null) log(msg);
        }

        private static T FindByName<T>(Document doc, string name) where T : Element
        {
            foreach (Element el in new FilteredElementCollector(doc).OfClass(typeof(T)))
            {
                try
                {
                    if (RevitUtil.SafeName(el) == name) return (T)el;
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return null;
        }

        /// <summary>Place a duct per row in the CSV. Returns (created, failed).</summary>
        public static (int created, int failed) BuildDuctsFromCentrelines(Document doc, string csvPath,
                                                                          string ductTypeName, string systemTypeName,
                                                                          Action<string> log = null)
        {
            List<Dictionary<string, string>> rows = Csv.ReadCsvDicts(csvPath);
            if (rows.Count == 0)
                throw new ValueError("CSV has no data rows.");

            DuctType ductType = FindByName<DuctType>(doc, ductTypeName);
            if (ductType == null)
                throw new ValueError(Py.Fmt("DuctType '{}' not found in the active document.", ductTypeName));

            MechanicalSystemType sysType = FindByName<MechanicalSystemType>(doc, systemTypeName);
            if (sysType == null)
                throw new ValueError(Py.Fmt("MechanicalSystemType '{}' not found in the active "
                                            + "document.", systemTypeName));

            List<Level> levels = Py.Sorted(
                new FilteredElementCollector(doc).OfClass(typeof(Level)).ToElements().Cast<Level>(),
                lv => lv.Elevation);
            if (levels.Count == 0)
                throw new ValueError("No levels in the active document.");

            Say(log, Py.Fmt("Parsed **{}** centreline rows.", rows.Count));
            Say(log, Py.Fmt("Duct type:   **{}**", ductTypeName));
            Say(log, Py.Fmt("System type: **{}**", systemTypeName));

            int created = 0;
            int failed = 0;
            using (var t = new Transaction(doc, Brand.Text("Build Ducts From Centrelines")))
            {
                t.Start();

                for (int ri = 0; ri < rows.Count; ri++)
                {
                    Dictionary<string, string> row = rows[ri];
                    try
                    {
                        CentrelineRow r = ParseRow(row);
                        double widthMm = r.WidthMm;
                        double heightMm = r.HeightMm;

                        XYZ startPt = RevitUtil.XyzMm(r.Sx, r.Sy, r.Sz);
                        XYZ endPt = RevitUtil.XyzMm(r.Ex, r.Ey, r.Ez);
                        if (startPt.DistanceTo(endPt) < 1e-6)
                            throw new ValueError("coincident start/end");

                        double zMidFt = ZMidFt(r);
                        Level level = Py.MinBy(levels, lv => Math.Abs(lv.Elevation - zMidFt));

                        Duct duct = Duct.Create(doc, sysType.Id, ductType.Id, level.Id, startPt, endPt);

                        Parameter wParam = duct.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM);
                        Parameter hParam = duct.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM);
                        if (wParam == null || hParam == null)
                            throw new ValueError(Py.Fmt("duct type '{}' has no W/H params "
                                                        + "(is it rectangular?)", ductTypeName));

                        // If this duct type exposes a "Size Lock", clear it so our
                        // explicit width/height aren't resisted. (Visible as the
                        // "Size Lock" checkbox in the duct's Properties.)
                        Parameter sizeLock = duct.LookupParameter("Size Lock");
                        if (sizeLock != null && !sizeLock.IsReadOnly)
                        {
                            try
                            {
                                sizeLock.Set(0);
                            }
                            catch (Exception)
                            {
                            }
                        }

                        double wFt = RevitUtil.Mm2Ft(widthMm);
                        double hFt = RevitUtil.Mm2Ft(heightMm);

                        // IMPORTANT (two separate Revit gotchas, both fixed here):
                        //
                        // 1) Regeneration: Revit DROPS the first of two size edits when
                        //    both are set in one transaction with no regeneration
                        //    between them (The Building Coder, "Setting Duct Width and
                        //    Height Requires Regeneration"). Setting width then height
                        //    back-to-back lost the width edit, so the duct kept the
                        //    type's seed size. Fix: regenerate after EACH set.
                        //
                        // 2) Orientation swap: which physical dimension Revit calls
                        //    "Width" vs "Height" depends on the duct's run direction.
                        //    For a square encasement (W == H) this is irrelevant. For a
                        //    rectangular one we verify and, if needed, set them swapped.
                        wParam.Set(wFt);
                        doc.Regenerate();
                        hParam.Set(hFt);
                        doc.Regenerate();

                        double wNow = duct.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM).AsDouble();
                        double hNow = duct.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM).AsDouble();
                        if (OffSize(wNow, hNow, wFt, hFt))
                        {
                            // Re-assert each value with a regenerate between; handles the
                            // orientation swap and any stale mid-regeneration read.
                            duct.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM).Set(hFt);
                            doc.Regenerate();
                            duct.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM).Set(wFt);
                            doc.Regenerate();
                            wNow = duct.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM).AsDouble();
                            hNow = duct.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM).AsDouble();
                        }

                        // Accept either orientation: the SET {W, H} must match what we
                        // asked for. (For the square single-pipe case the two are
                        // identical, so this is just an exactness check.)
                        if (!SizeTook(wNow, hNow, widthMm, heightMm))
                            throw new ValueError(SizeError(widthMm, heightMm, wNow, hNow));

                        // Mark = "C{collection}-O{order}", e.g. C1-O3. Duct.Mark is
                        // the instance "Mark" parameter (RBS_MARK on MEP elements,
                        // ALL_MODEL_MARK as a fallback on some Revit versions).
                        string markStr = MarkFor(row);
                        Parameter markParam = duct.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)
                                              ?? duct.LookupParameter("Mark");
                        if (markParam != null && !markParam.IsReadOnly)
                            markParam.Set(markStr);

                        created += 1;
                        Say(log, OkLine(ri, markStr, widthMm, heightMm));
                    }
                    catch (Exception ex)
                    {
                        failed += 1;
                        Say(log, FailLine(ri, ex.Message));
                    }
                }

                t.Commit();
            }

            return (created, failed);
        }
    }
}
