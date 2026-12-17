using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Build elbow fittings between consecutive duct straights (port of
    /// lib/pymep_connect.py).
    ///
    /// Finds all ducts in the active document whose Mark matches
    /// "C{col}-O{order}", groups them by collection, orders them by Order
    /// number, and for every consecutive pair inserts Revit's default elbow
    /// via NewElbowFitting. The elbow's radius parameter is then set from the
    /// plan_bend_outlines CSV (PipeBendRadius_mm), and its Mark becomes
    /// "C{col}-O{n}@{n+1}".
    ///
    /// Revit picks the elbow family / symbol itself via the duct type's
    /// routing preferences - no family name handling on our side.
    /// </summary>
    public static partial class Connect
    {
        private static void Say(Action<string> log, string msg)
        {
            if (log != null) log(msg);
        }

        private static string GetMark(Element el)
        {
            Parameter p = el.get_Parameter(BuiltInParameter.ALL_MODEL_MARK) ?? el.LookupParameter("Mark");
            if (p == null) return null;
            return p.AsString();
        }

        private static void SetMark(Element el, string value)
        {
            Parameter p = el.get_Parameter(BuiltInParameter.ALL_MODEL_MARK) ?? el.LookupParameter("Mark");
            if (p != null && !p.IsReadOnly) p.Set(value);
        }

        /// <summary>
        /// Set whichever radius parameter the elbow exposes. Returns the
        /// parameter name that was set, or null if none worked.
        /// </summary>
        private static string SetRadius(Element fitting, double radiusMm)
        {
            foreach (string name in RADIUS_PARAM_NAMES)
            {
                Parameter p = fitting.LookupParameter(name);
                if (p != null && !p.IsReadOnly)
                {
                    try
                    {
                        p.Set(RevitUtil.Mm2Ft(radiusMm));
                        return name;
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// The duct's END connectors. Skips any non-end connectors (e.g.
        /// mid-span taps).
        /// </summary>
        private static List<Connector> EndConnectors(Duct duct)
        {
            ConnectorManager cm = duct.ConnectorManager;
            var ends = new List<Connector>();
            ConnectorSetIterator it = cm.Connectors.ForwardIterator();
            while (it.MoveNext())
            {
                var c = (Connector)it.Current;
                if (c.ConnectorType == ConnectorType.End) ends.Add(c);
            }
            return ends;
        }

        /// <summary>
        /// (conn_a, conn_b) - the end connector of each duct that's closest
        /// to the other duct.
        /// </summary>
        private static (Connector a, Connector b) NearestConnectors(Duct ductA, Duct ductB)
        {
            List<Connector> ea = EndConnectors(ductA);
            List<Connector> eb = EndConnectors(ductB);
            if (ea.Count == 0 || eb.Count == 0)
                throw new ValueError("duct has no end connectors");

            double bestD = 0.0;
            Connector bestA = null, bestB = null;
            bool have = false;
            foreach (Connector ca in ea)
            {
                foreach (Connector cb in eb)
                {
                    double d = ca.Origin.DistanceTo(cb.Origin);
                    if (!have || d < bestD)
                    {
                        have = true;
                        bestD = d;
                        bestA = ca;
                        bestB = cb;
                    }
                }
            }
            return (bestA, bestB);
        }

        /// <summary>Connect consecutive ducts via elbows, per collection. Returns (created, failed).</summary>
        public static (int created, int failed) BuildConnections(Document doc, string bendCsvPath, Action<string> log = null)
        {
            // --- 1. Radius lookup ---------------------------------------------------
            // One entry per (collection, bend_idx): pipe bend radius in mm.
            Dictionary<(int col, int bidx), double> radii = LoadRadii(Csv.ReadCsvDicts(bendCsvPath));
            Say(log, Py.Fmt("Loaded **{}** bend radii from plan_bend_outlines CSV.", radii.Count));

            // --- 2. Collect ducts by Mark ------------------------------------------
            // Mark format: "C{col}-O{order}"
            var byCol = new Dictionary<int, List<(int order, Duct duct)>>();
            foreach (Element el in new FilteredElementCollector(doc).OfClass(typeof(Duct)))
            {
                var d = (Duct)el;
                var parsed = ParseMark(GetMark(d));
                if (parsed == null) continue;
                Py.SetDefault(byCol, parsed.Value.col, new List<(int order, Duct duct)>()).Add((parsed.Value.order, d));
            }
            if (byCol.Count == 0)
                throw new ValueError("No ducts with a 'C#-O#' Mark found. Run Build Ducts first.");
            int totalDucts = byCol.Values.Sum(v => v.Count);
            Say(log, Py.Fmt("Found **{}** pyMEP ducts across **{}** collection(s).", totalDucts, byCol.Count));

            // --- 3. Per collection, walk consecutive pairs -------------------------
            // Bends within a collection are ordered by bend_idx. Pair i (0-indexed)
            // connects Order i+1 to Order i+2, and uses bend radius at the
            // i-th bend_idx (sorted ascending).
            int created = 0;
            int failed = 0;

            using (var t = new Transaction(doc, Brand.Text("Build Connections")))
            {
                t.Start();
                foreach (int col in Py.Sorted(byCol.Keys))
                {
                    List<(int order, Duct duct)> segs = Py.Sorted(byCol[col], p => p.order);
                    // Bend radii for this collection, ordered by bend_idx ascending
                    List<int> colBendIndices = ColBendIndices(radii, col);
                    int nPairs = segs.Count - 1;
                    if (nPairs <= 0)
                    {
                        Say(log, Py.Fmt("Collection {} has only {} duct(s) - nothing to connect.", col, segs.Count));
                        continue;
                    }
                    if (colBendIndices.Count < nPairs)
                        Say(log, Py.Fmt("**Collection {}: warning** - {} pair(s) but only "
                                        + "{} bend radius entries.", col, nPairs, colBendIndices.Count));

                    for (int i = 0; i < nPairs; i++)
                    {
                        int oa = segs[i].order, ob = segs[i + 1].order;
                        Duct ductA = segs[i].duct, ductB = segs[i + 1].duct;
                        string tag = Tag(col, oa, ob);
                        try
                        {
                            var (ca, cb) = NearestConnectors(ductA, ductB);
                            FamilyInstance elbow = doc.Create.NewElbowFitting(ca, cb);
                            if (elbow == null)
                                throw new ValueError("NewElbowFitting returned None");
                            // Let the new fitting settle so its connectors inherit the
                            // ducts' width/height before we touch the radius. Without a
                            // regenerate the fitting can report stale geometry.
                            doc.Regenerate();

                            // Set radius from the corresponding bend in this collection
                            if (i < colBendIndices.Count)
                            {
                                double rMm = radii[(col, colBendIndices[i])];
                                string setName = SetRadius(elbow, rMm);
                                doc.Regenerate();
                                Say(log, RadiusLine(tag, true, setName, rMm));
                            }
                            else
                            {
                                Say(log, RadiusLine(tag, false, null, 0.0));
                            }

                            SetMark(elbow, tag);
                            created += 1;
                        }
                        catch (Exception ex)
                        {
                            failed += 1;
                            Say(log, Py.Fmt("  {}: **FAILED** - {}", tag, ex.Message));
                        }
                    }
                }

                t.Commit();
            }

            return (created, failed);
        }
    }
}
