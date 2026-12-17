using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    public static partial class ConduitAnalysis
    {
        /// <summary>The command-line arguments of run_analysis.py, with the same defaults.</summary>
        public sealed class Options
        {
            /// <summary>--folder: the folder holding the pipes_*.csv / fittings_*.csv pairs.</summary>
            public string Folder = "Revit Exports";
            /// <summary>--timestamp: the export set (YYYYMMDD_HHMMSS); null or empty = the most recent.</summary>
            public string Timestamp = null;
            /// <summary>--cover: extra cover added to the outer/inner radii and the straight cross-section (mm).</summary>
            public double Cover = 100.0;
            /// <summary>--tolerance: distance tolerance for clustering runs into collections (mm).</summary>
            public double Tolerance = 2000.0;
            /// <summary>--no-viz: skip the 3D and plan HTML views.</summary>
            public bool NoViz = false;
            /// <summary>--open: open the HTML views in the default browser.</summary>
            public bool OpenBrowser = false;
            /// <summary>--no-chain-csv: skip chain_order_&lt;TS&gt;.csv.</summary>
            public bool NoChainCsv = false;
        }

        /// <summary>
        /// The port of run_analysis.main(): every line the script printed goes to
        /// stdout (same text, same order, each ended by "\n"); returns the process
        /// exit code the script would have ended with (0, or the sys.exit code on
        /// its error paths). Exceptions (a traceback in Python) propagate.
        ///
        /// The script ran with the export folder as its working directory (the
        /// Encasement button starts it that way), so the files it wrote under bare
        /// names land in <see cref="Options.Folder"/>; a relative Folder is taken
        /// from the process's working directory.
        /// </summary>
        public static int Run(Options options, TextWriter stdout)
        {
            Action<string> print = s => stdout.Write(s + "\n");
            Action<string> hrule = title =>
            {
                string bar = Py.Mul("=", 60);
                if (title != null) { print("\n" + bar); print(title); print(bar); }
                else print(bar);
            };
            string workDir = AbsPath(options.Folder);
            Func<string, string> outPath = name => Path.Combine(workDir, name);

            // ---------- 1. Pick export set ----------
            hrule("1. Selecting export set");
            Loader.ExportSet selected;
            int exit = ChooseExportSet(options.Folder, options.Timestamp, print, out selected);
            if (exit != 0) return exit;
            string ts = selected.Timestamp;
            print(Num.Fmt("Using:     {}", selected.Label ?? ts));
            print(Num.Fmt("Pipes:     {}", selected.Pipes));
            print(Num.Fmt("Fittings:  {}", selected.Fittings));

            // ---------- 2. Load ----------
            hrule("2. Loading data");
            List<CsvRow> pipes = Parser.ParseFile(selected.Pipes);
            List<CsvRow> fittings = Parser.ParseFile(selected.Fittings);
            var (odById, defaultOd) = Parser.GetOdMap(pipes);
            print(Num.Fmt("Pipes:     {}", pipes.Count));
            print(Num.Fmt("Fittings:  {}", fittings.Count));
            if (odById.Count > 0)
            {
                // sorted(set(od_by_id.values()))
                var ods = new List<double>();
                foreach (double v in odById.Values)
                    if (!ods.Any(x => x == v)) ods.Add(v);
                ods = ods.OrderBy(x => x).ToList();
                if (ods.Count == 1)
                    print(Num.Fmt("OD:        {:.1f} mm (uniform)", ods[0]));
                else
                    print(Num.Fmt("OD:        {:.1f}-{:.1f} mm (per-pipe; {} distinct)", ods[0], ods[ods.Count - 1], ods.Count));
            }
            else
                print(Num.Fmt("OD:        {:.1f} mm (default - no OD_mm in export)", defaultOd));
            print(Num.Fmt("Cover:     {:.0f} mm", options.Cover));
            print(Num.Fmt("Tolerance: {:.0f} mm", options.Tolerance));

            // ---------- 3. Cluster ----------
            hrule("3. Clustering & ordering runs");
            var (elems, orderedRuns) = Clustering.ClusterAndOrder(pipes, fittings);
            print(Num.Fmt("Runs found: {}", orderedRuns.Count));

            // ---------- 4. Build curves ----------
            hrule("4. Building run curves");
            var allRunCurves = orderedRuns.Select(chain => Geometry.BuildRunCurves(chain, elems)).ToList();

            // ---------- 5. Collections ----------
            hrule("5. Grouping into collections");
            List<List<int>> collections = Clustering.ClusterRunsIntoCollections(allRunCurves, options.Tolerance);
            print(Num.Fmt("Collections: {}", collections.Count));

            // per-collection OD: each collection is sized to the largest pipe OD it contains
            Dictionary<int, double> odMm = Geometry.ComputeCollectionOds(allRunCurves, collections, defaultOd);

            // ---------- 6. Plan bend outlines ----------
            hrule("6. Computing plan bend outlines");
            List<PlanBendOutline> outlines = Geometry.ComputePlanBendOutlines(allRunCurves, collections, odMm, options.Cover);
            print(Num.Fmt("Plan bend outlines: {}", outlines.Count));

            // ---------- 7. Straight outlines ----------
            hrule("7. Computing straight run outlines");
            List<StraightOutline> straightOutlines = Geometry.ComputeStraightRunOutlines(allRunCurves, collections, odMm, options.Cover, outlines);
            print(Num.Fmt("Horizontal straight outlines: {}", straightOutlines.Count));

            List<SlopedOutline> slopedOutlines = Geometry.ComputeSlopedStraightOutlines(allRunCurves, collections, odMm, options.Cover);
            print(Num.Fmt("Sloped straight outlines:     {}", slopedOutlines.Count));

            // ---------- 8. Unify Z ranges ----------
            hrule("8. Unifying Z ranges (straight <- adjacent plan bends)");
            Geometry.UnifyCollectionZRanges(outlines, straightOutlines);
            // a quick sanity summary
            var heightsByCol = new Dictionary<int, List<double>>();
            foreach (PlanBendOutline o in outlines)
                Py.SetDefault(heightsByCol, o.CollectionId, new List<double>()).Add(o.TopZMm - o.BottomZMm);
            int tall = 0;
            foreach (StraightOutline s in straightOutlines)
            {
                double h = s.TopZMm - s.BottomZMm;
                List<double> bh = Py.Get(heightsByCol, s.CollectionId);
                if (bh != null && bh.Count > 0 && h > Num.Max(bh) * 1.3) tall++;
            }
            print(Num.Fmt("Straights >30% taller than any bend in their collection: {}", tall));

            // sloped dims from the collection's horizontal width + plan-bend height
            Geometry.UnifySlopedCollectionDims(outlines, straightOutlines, slopedOutlines);
            if (slopedOutlines.Count > 0)
                print(Num.Fmt("Unified {} sloped segments to collection dimensions.", slopedOutlines.Count));

            // ---------- 9. CSVs ----------
            hrule("9. Writing CSVs");
            string outlineCsv = Num.Fmt("plan_bend_outlines_{}.csv", ts);
            string straightCsv = Num.Fmt("straight_outlines_{}.csv", ts);
            string slopedCsv = Num.Fmt("sloped_straights_{}.csv", ts);
            Geometry.OutlinesToCsv(outlines, outPath(outlineCsv));
            Geometry.StraightOutlinesToCsv(straightOutlines, outPath(straightCsv));
            Geometry.SlopedStraightOutlinesToCsv(slopedOutlines, outPath(slopedCsv));
            print(Num.Fmt("Wrote: {}", outlineCsv));
            print(Num.Fmt("Wrote: {}", straightCsv));
            print(Num.Fmt("Wrote: {}", slopedCsv));

            // ---------- 9b. Duct centrelines CSV ----------
            // One row per straight (horizontal + sloped), grouped by collection, sorted
            // by SegmentIdx. Width/Height come from the collection's canonical dims
            // (first horizontal straight; else the first sloped). These are the exact
            // numbers the Build Ducts button reads to place ducts.
            string ductCentrelinesCsv = Num.Fmt("duct_centrelines_{}.csv", ts);
            var perCol = new Dictionary<int, List<DuctRow>>();
            foreach (StraightOutline o in straightOutlines)
                Py.SetDefault(perCol, o.CollectionId, new List<DuctRow>()).Add(new DuctRow
                {
                    Seg = o.SegmentIdx, Kind = "horizontal", Sp = o.DuctStart, Ep = o.DuctEnd,
                    Width = o.DuctWidthMm, Height = o.DuctHeightMm,
                });
            foreach (SlopedOutline o in slopedOutlines)
                Py.SetDefault(perCol, o.CollectionId, new List<DuctRow>()).Add(new DuctRow
                {
                    Seg = o.SegmentIdx, Kind = "sloped", Sp = o.CentreStart, Ep = o.CentreEnd,
                    Width = o.HalfWidthMm * 2.0, Height = o.HalfHeightMm * 2.0,
                });
            // canonical collection dims: the first horizontal, else the first sloped
            var colDims = new Dictionary<int, (double, double)>();
            foreach (var kv in perCol)
            {
                List<DuctRow> horiz = kv.Value.Where(r => r.Kind == "horizontal").ToList();
                DuctRow src = horiz.Count > 0 ? horiz[0] : kv.Value[0];
                colDims[kv.Key] = (src.Width, src.Height);
            }

            var csv = new StringBuilder();
            csv.Append("Collection,Order,SegmentIdx,Kind,"
                       + "StartX_mm,StartY_mm,StartZ_mm,"
                       + "EndX_mm,EndY_mm,EndZ_mm,"
                       + "Width_mm,Height_mm,Length_mm\n");
            int nRows = 0;
            foreach (int cid in perCol.Keys.OrderBy(k => k))
            {
                List<DuctRow> rows = perCol[cid].OrderBy(r => r.Seg).ToList();
                var (w, h) = colDims[cid];
                for (int k = 0; k < rows.Count; k++)
                {
                    DuctRow r = rows[k];
                    double[] sp = r.Sp, ep = r.Ep;
                    double length = Math.Sqrt(Num.SqChecked(ep[0] - sp[0]) + Num.SqChecked(ep[1] - sp[1]) + Num.SqChecked(ep[2] - sp[2]));
                    csv.Append(Num.Fmt("{},{},{},{},"
                                       + "{:.3f},{:.3f},{:.3f},"
                                       + "{:.3f},{:.3f},{:.3f},"
                                       + "{:.3f},{:.3f},{:.3f}\n",
                                       cid + 1, k + 1, r.Seg, r.Kind,
                                       sp[0], sp[1], sp[2],
                                       ep[0], ep[1], ep[2],
                                       w, h, length));
                    nRows++;
                }
            }
            PyFile.Write(outPath(ductCentrelinesCsv), csv.ToString());
            print(Num.Fmt("Wrote: {} ({} centrelines across {} collection(s))", ductCentrelinesCsv, nRows, perCol.Count));

            if (!options.NoChainCsv)
            {
                string chainCsv = Num.Fmt("chain_order_{}.csv", ts);
                var runToCol = new Dictionary<int, int>();
                for (int ci = 0; ci < collections.Count; ci++)
                    foreach (int r in collections[ci]) runToCol[r] = ci + 1;
                var sb = new StringBuilder("Collection,Run,ChainOrder,ElementType,ID\n");
                for (int runId = 0; runId < orderedRuns.Count; runId++)
                {
                    int col = Py.Get(runToCol, runId, 0);
                    List<int> chain = orderedRuns[runId];
                    for (int k = 0; k < chain.Count; k++)
                    {
                        Elem e = elems[chain[k]];
                        sb.Append(Num.Fmt("{},{},{},{},{}\n", col, runId + 1, k + 1, e.Type, e.Id ?? ""));
                    }
                }
                PyFile.Write(outPath(chainCsv), sb.ToString());
                print(Num.Fmt("Wrote: {}", chainCsv));
            }

            // ---------- 10. Visualisations ----------
            var writtenHtml = new List<string>();
            if (!options.NoViz)
            {
                hrule("10. Generating visualisations");
                string html3d = "runs_3d.html";
                string htmlPlan = "runs_plan.html";
                Visualization.GenerateHtml(allRunCurves, odMm, collections, outlines, straightOutlines, slopedOutlines, outPath(html3d));
                PlanView.GeneratePlanHtml(allRunCurves, collections, outlines, straightOutlines, outPath(htmlPlan));
                print(Num.Fmt("Wrote: {}", html3d));
                print(Num.Fmt("Wrote: {}", htmlPlan));
                writtenHtml = new List<string> { html3d, htmlPlan };
            }

            // ---------- Done ----------
            hrule("Done");
            if (options.OpenBrowser && writtenHtml.Count > 0)
            {
                foreach (string h in writtenHtml)
                {
                    string uri = "file://" + AbsPath(outPath(h));
                    print(Num.Fmt("Opening: {}", uri));
                    Shell.Open(uri);
                }
            }
            return 0;
        }

        /// <summary>A row of the duct centrelines table: seg, kind, sp, ep, width, height.</summary>
        private sealed class DuctRow
        {
            public int Seg;
            public string Kind;
            public double[] Sp;
            public double[] Ep;
            public double Width;
            public double Height;
        }

        /// <summary>
        /// choose_export_set(folder, requested_ts): the requested set, or the most
        /// recent. Prints the error and returns 1 (sys.exit(1)) when there is no set
        /// or the timestamp is unknown; 0 otherwise.
        /// </summary>
        private static int ChooseExportSet(string folder, string requestedTs, Action<string> print, out Loader.ExportSet selected)
        {
            selected = null;
            List<Loader.ExportSet> sets = Loader.FindExportSets(folder);
            if (sets.Count == 0)
            {
                print(Num.Fmt("ERROR: no export sets found in: {}", AbsPath(folder)));
                return 1;
            }
            if (!string.IsNullOrEmpty(requestedTs))
            {
                foreach (Loader.ExportSet s in sets)
                {
                    if (s.Timestamp == requestedTs) { selected = s; return 0; }
                }
                print(Num.Fmt("ERROR: timestamp '{}' not found. Available sets:", requestedTs));
                foreach (Loader.ExportSet s in sets)
                    print(Num.Fmt("  {}  ({} pipes, {} fittings)", s.Timestamp, s.NPipes, s.NFittings));
                return 1;
            }
            selected = sets[0];                                  // the most recent
            return 0;
        }

        /// <summary>os.path.abspath(p): the full path, normalised, without a trailing separator (except a root).</summary>
        internal static string AbsPath(string p)
        {
            string full = Path.GetFullPath(p.Length == 0 ? "." : p);
            string root = Path.GetPathRoot(full) ?? "";
            while (full.Length > root.Length && (full[full.Length - 1] == Path.DirectorySeparatorChar || full[full.Length - 1] == Path.AltDirectorySeparatorChar))
                full = full.Substring(0, full.Length - 1);
            return full;
        }
    }
}
