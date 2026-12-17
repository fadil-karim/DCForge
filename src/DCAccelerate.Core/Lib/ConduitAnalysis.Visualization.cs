using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    public static partial class ConduitAnalysis
    {
        /// <summary>Port of conduit_analysis/visualization.py: the interactive 3D view (runs_3d.html).</summary>
        public static partial class Visualization
        {
            /// <summary>The run colours, one per run in turn.</summary>
            public static readonly string[] COLORS = { "#e6194b", "#3cb44b", "#4363d8", "#f58231",
                                                       "#911eb4", "#42d4f4", "#f032e6", "#bfef45" };

            /// <summary>classify_segment(curve): "straight", "plan_bend" (ends within 5 mm in Z) or "vertical_bend".</summary>
            public static string ClassifySegment(Curve curve)
            {
                if (curve.Type == "Line") return "straight";
                List<double[]> pts = curve.Points;
                double[] sp = ToList(pts[0]);
                double[] ep = ToList(pts[pts.Count - 1]);
                double dz = Math.Abs(ep[2] - sp[2]);
                if (dz < 5.0) return "plan_bend";
                return "vertical_bend";
            }

            /// <summary>generate_html(...) with od_mm a per-collection dict {col_id: od}.</summary>
            public static string GenerateHtml(IList<List<Curve>> allRunCurves, IDictionary<int, double> odMm,
                                              IList<List<int>> collections = null, IList<PlanBendOutline> planBendOutlines = null,
                                              IList<StraightOutline> straightOutlines = null, IList<SlopedOutline> slopedOutlines = null,
                                              string outputPath = null)
            {
                // _vals = sorted(set(v for v in od_mm.values() if v))
                var vals = new List<double>();
                foreach (double v in odMm.Values)
                    if (v != 0.0 && !vals.Any(x => x == v)) vals.Add(v);
                vals = vals.OrderBy(x => x).ToList();
                object odStat = vals.Count > 0 ? (object)vals[vals.Count - 1] : 0;
                string odLabel;
                if (vals.Count == 0) odLabel = "";
                else if (vals.Count == 1) odLabel = Num.Fmt("{:.0f}", vals[0]);
                else odLabel = Num.Fmt("{:.0f}-{:.0f}", vals[0], vals[vals.Count - 1]);
                return Generate(allRunCurves, odStat, odLabel, collections, planBendOutlines, straightOutlines, slopedOutlines, outputPath);
            }

            /// <summary>
            /// generate_html(all_run_curves, od_mm=None, collections=None,
            /// plan_bend_outlines=None, straight_outlines=None, sloped_outlines=None,
            /// output_path=None): the Plotly HTML of the conduit runs, outlines and
            /// straight centrelines. Returns the HTML; also writes it when output_path
            /// is given.
            /// </summary>
            public static string GenerateHtml(IList<List<Curve>> allRunCurves, double? odMm = null,
                                              IList<List<int>> collections = null, IList<PlanBendOutline> planBendOutlines = null,
                                              IList<StraightOutline> straightOutlines = null, IList<SlopedOutline> slopedOutlines = null,
                                              string outputPath = null)
            {
                // od_stat = od_mm or 0; od_label = "{:.0f}".format(od_mm) if od_mm else ""
                bool truthy = odMm != null && odMm.Value != 0.0;
                object odStat = truthy ? (object)odMm.Value : 0;
                string odLabel = truthy ? Num.Fmt("{:.0f}", odMm.Value) : "";
                return Generate(allRunCurves, odStat, odLabel, collections, planBendOutlines, straightOutlines, slopedOutlines, outputPath);
            }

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

            private static string Generate(IList<List<Curve>> allRunCurves, object odStat, string odLabel,
                                           IList<List<int>> collections, IList<PlanBendOutline> planBendOutlines,
                                           IList<StraightOutline> straightOutlines, IList<SlopedOutline> slopedOutlines,
                                           string outputPath)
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
                    string color = COLORS[ri % COLORS.Length];
                    int colId = Py.Get(runToCol, ri, 0);
                    string runLabel = haveCollections ? Num.Fmt("Col {} / Run {}", colId + 1, ri + 1) : Num.Fmt("Run {}", ri + 1);

                    foreach (Curve curve in curves)
                    {
                        string cat = ClassifySegment(curve);
                        List<double[]> pts = curve.Points.Select(ToList).ToList();
                        runSegments.Add(Obj("run_idx", ri, "col_id", colId, "color", color, "name", runLabel, "category", cat,
                                            "x", Coords(pts.Select(p => p[0])), "y", Coords(pts.Select(p => p[1])), "z", Coords(pts.Select(p => p[2]))));
                    }

                    double[] firstPt = ToList(curves[0].Points[0]);
                    List<double[]> lastPts = curves[curves.Count - 1].Points;
                    double[] lastPt = ToList(lastPts[lastPts.Count - 1]);
                    runStarts.Add(Obj("run_idx", ri, "col_id", colId, "color", color, "name", runLabel,
                                      "x", Coords(new[] { firstPt[0] }), "y", Coords(new[] { firstPt[1] }), "z", Coords(new[] { firstPt[2] })));
                    runEnds.Add(Obj("run_idx", ri, "col_id", colId, "color", color, "name", runLabel,
                                    "x", Coords(new[] { lastPt[0] }), "y", Coords(new[] { lastPt[1] }), "z", Coords(new[] { lastPt[2] })));
                }

                // outline traces: one per outline, its parts joined by None separators
                var outlineTraces = new JArr();
                if (planBendOutlines != null && planBendOutlines.Count > 0)
                {
                    foreach (PlanBendOutline o in planBendOutlines)
                    {
                        JArr ox = new JArr(), oy = new JArr(), oz = new JArr();
                        Action<double[]> add = p => { ox.Add(p[0]); oy.Add(p[1]); oz.Add(p[2]); };
                        Action gap = () => { ox.Add(null); oy.Add(null); oz.Add(null); };
                        foreach (double[] p in o.OuterArcPoints) add(p);         // outer arc
                        gap();
                        add(o.OuterEnd); add(o.InnerEnd);                        // connecting line 2 (outer end -> inner end)
                        gap();
                        for (int i = o.InnerArcPoints.Count - 1; i >= 0; i--) add(o.InnerArcPoints[i]);   // inner arc, reversed
                        gap();
                        add(o.InnerStart); add(o.OuterStart);                    // connecting line 1 (closes the shape)
                        outlineTraces.Add(Obj("x", ox, "y", oy, "z", oz, "col_id", o.CollectionId,
                                              "name", Num.Fmt("Col {} Bend {}", o.CollectionId + 1, o.BendIdx)));
                    }
                }

                // straight outline traces: one closed 4-corner loop at top_z
                var straightTraces = new JArr();
                if (straightOutlines != null && straightOutlines.Count > 0)
                {
                    foreach (StraightOutline o in straightOutlines)
                    {
                        double z = o.TopZMm;
                        JArr ox = new JArr(), oy = new JArr(), oz = new JArr();
                        foreach (double[] p in new[] { o.Corner1, o.Corner2, o.Corner3, o.Corner4, o.Corner1 })
                        {
                            ox.Add(p[0]); oy.Add(p[1]); oz.Add(z);
                        }
                        straightTraces.Add(Obj("x", ox, "y", oy, "z", oz, "col_id", o.CollectionId,
                                               "name", Num.Fmt("Col {} Straight {}", o.CollectionId + 1, o.SegmentIdx)));
                    }
                }

                // per-collection straight centrelines (horizontal + sloped), numbered in segment order
                var centrelineTraces = new JArr();
                var centrelineLabels = new JArr();
                var perCol = new Dictionary<int, List<(int seg, double[] sp, double[] ep, string kind)>>();
                if (straightOutlines != null && straightOutlines.Count > 0)
                {
                    foreach (StraightOutline o in straightOutlines)
                    {
                        // horizontal straights: the envelope-midpoint duct axis (as in the duct_centrelines CSV)
                        double[] sp = o.DuctStart ?? o.CentreStart;
                        double[] ep = o.DuctEnd ?? o.CentreEnd;
                        Py.SetDefault(perCol, o.CollectionId, new List<(int, double[], double[], string)>()).Add((o.SegmentIdx, sp, ep, "horizontal"));
                    }
                }
                if (slopedOutlines != null && slopedOutlines.Count > 0)
                {
                    foreach (SlopedOutline o in slopedOutlines)
                        Py.SetDefault(perCol, o.CollectionId, new List<(int, double[], double[], string)>()).Add((o.SegmentIdx, o.CentreStart, o.CentreEnd, "sloped"));
                }
                foreach (int colId in perCol.Keys.OrderBy(k => k))
                {
                    var segs = perCol[colId].OrderBy(t => t.seg).ToList();
                    for (int k = 0; k < segs.Count; k++)
                    {
                        int order = k + 1;
                        var (segIdx, sp, ep, kind) = segs[k];
                        double[] mp = { (sp[0] + ep[0]) / 2.0, (sp[1] + ep[1]) / 2.0, (sp[2] + ep[2]) / 2.0 };
                        centrelineTraces.Add(Obj("x", Coords(new[] { sp[0], ep[0] }), "y", Coords(new[] { sp[1], ep[1] }), "z", Coords(new[] { sp[2], ep[2] }),
                                                 "col_id", colId, "order", order, "kind", kind,
                                                 "name", Num.Fmt("Col {} #{} ({}) seg {}", colId + 1, order, kind, segIdx)));
                        centrelineLabels.Add(Obj("x", Coords(new[] { mp[0] }), "y", Coords(new[] { mp[1] }), "z", Coords(new[] { mp[2] }),
                                                 "col_id", colId, "order", order,
                                                 "text", new JArr { Num.Str(order) }));
                    }
                }

                string data = JsonDumps(Obj(
                    "run_segments", runSegments,
                    "run_starts", runStarts,
                    "run_ends", runEnds,
                    "outlines", outlineTraces,
                    "straights", straightTraces,
                    "centrelines", centrelineTraces,
                    "centreline_labels", centrelineLabels,
                    "stats", Obj("n_runs", allRunCurves.Count, "od_mm", odStat)));

                // the info bar
                var infoBits = new List<string>();
                if (odLabel.Length > 0) infoBits.Add(Num.Fmt("OD: <span>{} mm</span>", odLabel));
                infoBits.Add(Num.Fmt("Runs: <span>{}</span>", allRunCurves.Count));
                if (haveCollections) infoBits.Add(Num.Fmt("Collections: <span>{}</span>", collections.Count));
                string infoHtml = string.Join(" | ", infoBits);

                // the collection check boxes
                string colChecks = "";
                if (haveCollections)
                {
                    var sb = new StringBuilder("<h4>Collections</h4>\n");
                    for (int ci = 0; ci < collections.Count; ci++)
                    {
                        int n = collections[ci].Count;
                        sb.Append(Num.Fmt("<label><input type=\"checkbox\" class=\"col_filter\" id=\"f_col_{}\" "
                                          + "data-col=\"{}\" checked onchange=\"applyFilters()\"> "
                                          + "Collection {} ({} runs)</label>\n", ci, ci, ci + 1, n));
                    }
                    sb.Append("<div class=\"divider\"></div>\n");
                    colChecks = sb.ToString();
                }

                string html = HTML_0 + infoHtml + HTML_1 + colChecks + HTML_2 + data + HTML_3;

                if (!string.IsNullOrEmpty(outputPath)) PyFile.Write(outputPath, html);
                return html;
            }
        }
    }
}
