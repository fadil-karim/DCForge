using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    public static partial class ConduitAnalysis
    {
        /// <summary>Port of conduit_analysis/plan_view.py: the 2D plan view (runs_plan.html).</summary>
        public static partial class PlanView
        {
            private static JArr Coords(IEnumerable<double> xs)
            {
                var a = new JArr();
                foreach (double x in xs) a.Add(x);
                return a;
            }

            private static JObj Obj(params object[] kv)
            {
                var o = new JObj();
                for (int i = 0; i < kv.Length; i += 2) o[(string)kv[i]] = kv[i + 1];
                return o;
            }

            /// <summary>
            /// generate_plan_html(all_run_curves, collections=None,
            /// plan_bend_outlines=None, straight_outlines=None, output_path=None): the
            /// top-down Plotly view of the runs, start/end markers, plan bend outlines
            /// and straight outlines. Returns the HTML; also writes it when
            /// output_path is given.
            /// </summary>
            public static string GeneratePlanHtml(IList<List<Curve>> allRunCurves, IList<List<int>> collections = null,
                                                  IList<PlanBendOutline> planBendOutlines = null, IList<StraightOutline> straightOutlines = null,
                                                  string outputPath = null)
            {
                bool haveCollections = collections != null && collections.Count > 0;
                var runToCol = new Dictionary<int, int>();
                if (haveCollections)
                    for (int ci = 0; ci < collections.Count; ci++)
                        foreach (int r in collections[ci]) runToCol[r] = ci;

                var runSegments = new JArr();
                var runStarts = new JArr();
                var runEnds = new JArr();

                for (int ri = 0; ri < allRunCurves.Count; ri++)
                {
                    List<Curve> curves = allRunCurves[ri];
                    string color = Visualization.COLORS[ri % Visualization.COLORS.Length];
                    int colId = Py.Get(runToCol, ri, 0);
                    string runLabel = haveCollections ? Num.Fmt("Col {} / Run {}", colId + 1, ri + 1) : Num.Fmt("Run {}", ri + 1);

                    foreach (Curve curve in curves)
                    {
                        string cat = Visualization.ClassifySegment(curve);
                        List<double[]> pts = curve.Points.Select(ToList).ToList();
                        runSegments.Add(Obj("run_idx", ri, "col_id", colId, "color", color,
                                            "name", runLabel, "category", cat,
                                            "x", Coords(pts.Select(p => p[0])), "y", Coords(pts.Select(p => p[1]))));
                    }

                    double[] firstPt = ToList(curves[0].Points[0]);
                    List<double[]> lastPts = curves[curves.Count - 1].Points;
                    double[] lastPt = ToList(lastPts[lastPts.Count - 1]);
                    runStarts.Add(Obj("col_id", colId, "color", color, "name", runLabel,
                                      "x", Coords(new[] { firstPt[0] }), "y", Coords(new[] { firstPt[1] })));
                    runEnds.Add(Obj("col_id", colId, "color", color, "name", runLabel,
                                    "x", Coords(new[] { lastPt[0] }), "y", Coords(new[] { lastPt[1] })));
                }

                // outline traces (2D projection)
                var outlineTraces = new JArr();
                if (planBendOutlines != null && planBendOutlines.Count > 0)
                {
                    foreach (PlanBendOutline o in planBendOutlines)
                    {
                        JArr ox = new JArr(), oy = new JArr();
                        foreach (double[] p in o.OuterArcPoints) { ox.Add(p[0]); oy.Add(p[1]); }
                        // the line from the outer end to the inner end
                        ox.Add(o.OuterEnd[0]); oy.Add(o.OuterEnd[1]);
                        ox.Add(o.InnerEnd[0]); oy.Add(o.InnerEnd[1]);
                        // the inner arc reversed
                        for (int i = o.InnerArcPoints.Count - 1; i >= 0; i--) { ox.Add(o.InnerArcPoints[i][0]); oy.Add(o.InnerArcPoints[i][1]); }
                        // close: inner start to outer start
                        ox.Add(o.InnerStart[0]); oy.Add(o.InnerStart[1]);
                        ox.Add(o.OuterStart[0]); oy.Add(o.OuterStart[1]);
                        outlineTraces.Add(Obj("x", ox, "y", oy, "col_id", o.CollectionId,
                                              "name", Num.Fmt("Col {} Bend {}", o.CollectionId + 1, o.BendIdx)));
                    }
                }

                // straight outline traces (plan: the 4-corner polygon, closed)
                var straightTraces = new JArr();
                if (straightOutlines != null && straightOutlines.Count > 0)
                {
                    foreach (StraightOutline o in straightOutlines)
                    {
                        var cs = new[] { o.Corner1, o.Corner2, o.Corner3, o.Corner4, o.Corner1 };
                        straightTraces.Add(Obj("x", Coords(cs.Select(c => c[0])), "y", Coords(cs.Select(c => c[1])),
                                               "col_id", o.CollectionId,
                                               "name", Num.Fmt("Col {} Straight {}", o.CollectionId + 1, o.SegmentIdx)));
                    }
                }

                string data = JsonDumps(Obj(
                    "run_segments", runSegments,
                    "run_starts", runStarts,
                    "run_ends", runEnds,
                    "outlines", outlineTraces,
                    "straights", straightTraces));

                string colChecks = "";
                if (haveCollections)
                {
                    var sb = new StringBuilder("<h4>Collections</h4>\n");
                    for (int ci = 0; ci < collections.Count; ci++)
                    {
                        int n = collections[ci].Count;
                        string cis = Num.Str(ci);
                        sb.Append("<div class=\"col_row\">"
                                  + "<label><input type=\"checkbox\" class=\"col_filter\" id=\"f_col_" + cis + "\" "
                                  + "data-col=\"" + cis + "\" checked onchange=\"applyFilters()\"> "
                                  + "Collection " + Num.Str(ci + 1) + " (" + Num.Str(n) + " runs)</label>"
                                  + "<button class=\"only_btn\" onclick=\"isolateCollection(" + cis + ")\">only</button>"
                                  + "</div>\n");
                    }
                    if (collections.Count > 1)
                        sb.Append("<button class=\"show_all_btn\" onclick=\"showAllCollections()\">"
                                  + "Show all collections</button>\n");
                    sb.Append("<div class=\"divider\"></div>\n");
                    colChecks = sb.ToString();
                }

                string html = HTML_0 + colChecks + HTML_1 + data + HTML_2;

                if (!string.IsNullOrEmpty(outputPath)) PyFile.Write(outputPath, html);
                return html;
            }
        }
    }
}
