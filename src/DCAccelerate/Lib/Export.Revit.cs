using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Export pipework data from a Revit selection to two CSVs (port of
    /// lib/pymep_export.py). ExportPipework runs the full workflow and
    /// returns the summary.
    /// </summary>
    public static partial class Export
    {
        private static string TypeNameOrQ(Element e, Document doc)
        {
            try
            {
                return RevitUtil.SafeName(doc.GetElement(e.GetTypeId()));
            }
            catch (Exception)
            {
                return "?";
            }
        }

        private static string PipeRow(Element e, Document doc)
        {
            long eid = RevitUtil.IdValue(e.Id);
            string tname = TypeNameOrQ(e, doc);
            List<Connector> conns = RevitUtil.GetConnectors(e);
            double? od = RevitUtil.GetOd(e, conns);
            double? idVal = RevitUtil.GetId(e);
            Location loc = e.Location;
            XYZ sp, ep;
            double lengthFt;
            var lc = loc as LocationCurve;
            if (lc != null && lc.Curve != null)
            {
                Curve crv = lc.Curve;
                sp = crv.GetEndPoint(0); ep = crv.GetEndPoint(1);
                lengthFt = crv.Length;
            }
            else if (conns.Count >= 2)
            {
                sp = conns[0].Origin; ep = conns[1].Origin;
                lengthFt = sp.DistanceTo(ep);
            }
            else
            {
                return null;
            }
            return PipeRowText(eid, tname, sp.X, sp.Y, sp.Z, ep.X, ep.Y, ep.Z, lengthFt, od, idVal);
        }

        private static string FittingRow(Element e, Document doc)
        {
            long eid = RevitUtil.IdValue(e.Id);
            string tname = TypeNameOrQ(e, doc);
            List<Connector> conns = RevitUtil.GetConnectors(e);
            double? od = RevitUtil.GetOd(e, conns);
            if (conns.Count < 2) return null;
            XYZ sp = conns[0].Origin, ep = conns[1].Origin;

            var (ctr, radius) = RevitUtil.ArcFromConnectors(e);
            double? angle = RevitUtil.GetBendAngle(e);
            double? brParam = RevitUtil.GetParamMm(e, "Bend Radius");

            return FittingRowText(eid, tname, sp.X, sp.Y, sp.Z, ep.X, ep.Y, ep.Z, od, radius, angle, brParam);
        }

        /// <summary>
        /// Main entry point. Splits the current selection into pipes/conduits
        /// and fittings, writes pipes_&lt;TS&gt;.csv and fittings_&lt;TS&gt;.csv
        /// into <paramref name="outputFolder"/>. Returns the summary.
        /// </summary>
        public static ExportResult ExportPipework(Document doc, UIDocument uidoc, string outputFolder, Action<string> log = null)
        {
            Action<string> say = msg => { if (log != null) log(msg); };

            ICollection<ElementId> selIds = uidoc.Selection.GetElementIds();
            if (selIds == null || selIds.Count == 0)
                throw new ValueError("Select pipes/conduits and fittings first.");

            var pipes = new List<Element>();
            var fits = new List<Element>();
            foreach (ElementId eid in selIds)
            {
                Element e = doc.GetElement(eid);
                Category cat = e.Category;
                if (cat == null) continue;
                long bi = RevitUtil.IdValue(cat.Id);
                if (RevitUtil.PIPE_CATS.Contains(bi)) pipes.Add(e);
                else if (RevitUtil.FIT_CATS.Contains(bi)) fits.Add(e);
            }

            if (pipes.Count == 0 && fits.Count == 0)
                throw new ValueError("No pipes, conduits, or fittings in selection.");

            string ts = Timestamp(DateTime.Now);
            var result = new ExportResult { Timestamp = ts, Folder = outputFolder };

            // Pipes CSV
            if (pipes.Count > 0)
            {
                var rows = new List<string>();
                foreach (Element e in pipes)
                {
                    string r = PipeRow(e, doc);
                    if (!string.IsNullOrEmpty(r)) rows.Add(r);
                }
                string path = PipesPath(outputFolder, ts);
                Csv.WriteCsv(path, PIPES_HEADER, rows);
                result.PipeCount = rows.Count;
                result.Files.Add(path);
                say(Py.Fmt("Pipes:     **{}** rows -> `pipes_{}.csv`", rows.Count, ts));
            }
            else
            {
                result.PipeCount = 0;
            }

            // Fittings CSV
            if (fits.Count > 0)
            {
                var rows = new List<string>();
                foreach (Element e in fits)
                {
                    string r = FittingRow(e, doc);
                    if (!string.IsNullOrEmpty(r)) rows.Add(r);
                }
                string path = FittingsPath(outputFolder, ts);
                Csv.WriteCsv(path, FITTINGS_HEADER, rows);
                result.FitCount = rows.Count;
                result.Files.Add(path);
                say(Py.Fmt("Fittings:  **{}** rows -> `fittings_{}.csv`", rows.Count, ts));
            }
            else
            {
                result.FitCount = 0;
            }

            return result;
        }
    }
}
