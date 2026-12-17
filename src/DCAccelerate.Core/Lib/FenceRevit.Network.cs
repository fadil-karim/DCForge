using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // The PLANNING half of model_network (pymep_fence_revit.py): lines ->
    // configs, corners, double posts, in-between stations, the sanity cap and
    // the MARK numbering - everything up to the first placement. The Revit
    // half (FenceRevit.Network.Revit.cs) tessellates the lines, places what
    // this plans and reports.
    public static partial class FenceRevit
    {
        /// <summary>One picked line as the planner reads it: its id (for notes), line style and tessellation (null = no geometry).</summary>
        public sealed class NetLine
        {
            public object Tag;          // the caller's element - handed back on the edge
            public long Id;
            public string Style;
            public IList<(double X, double Y, double Z)> Poly;
        }

        /// <summary>A line mapped to a configuration (the Python's edge dict).</summary>
        public sealed class NetEdge
        {
            public object Tag;
            public long Id;
            public string Style;
            public string Name;
            public IDictionary<string, object> Cfg;
            public IList<(double X, double Y, double Z)> Poly;
            public double Length;
            public List<double> Stations = new List<double>();                         // in-between posts
            public List<(double St, int Ni)> NodeMarks = new List<(double St, int Ni)>(); // corners on this line
            public List<double> PostStations = new List<double>();                     // every post, sorted
        }

        /// <summary>A corner (the Python's node dict).</summary>
        public sealed class NetNode
        {
            public (double X, double Y) Xy;
            public IDictionary<string, object> Cfg;
            public string Name;
            public (double X, double Y) Tangent;
            public double? R;
            public bool EndPriority;
        }

        /// <summary>One post to place, in placement order: corners, then double posts, then in-between.</summary>
        public sealed class NetPut
        {
            public double X, Y;
            public (double X, double Y) Tangent;
            public IDictionary<string, object> Cfg;
            public bool UseEnds;
            public string Mark;          // null = none
        }

        public sealed class NetworkPlan
        {
            public List<NetEdge> Edges = new List<NetEdge>();
            public List<(double X, double Y)> Centers = new List<(double X, double Y)>();
            public List<NetNode> Nodes = new List<NetNode>();
            public List<(int E, double St, int Ni)> Doubles = new List<(int E, double St, int Ni)>();
            public bool MarkOn;
            public string MarkPrefix = "";
            public Dictionary<(string Kind, object Key), string> Marks = new Dictionary<(string Kind, object Key), string>();
            public List<NetPut> Puts = new List<NetPut>();
        }

        /// <summary>
        /// The foundation circle radius (feet) at a post of <paramref name="cfg"/>:
        /// the CONFIG's own Diameter field first (the dims write the diameter
        /// onto the INSTANCE, so the family type often carries none), then the
        /// family type's Diameter parameter (<paramref name="diameterOfFoundation"/>:
        /// label -> feet or null). Null when neither is known.
        /// </summary>
        public static double? FndRadius(IDictionary<string, object> cfg, bool useEnds, Func<double, double> mm2ft,
                                        Func<string, double?> diameterOfFoundation)
        {
            try
            {
                double v = Py.Float(Py.Strip(FndDimsOf(cfg, useEnds)["diameter"] ?? ""));
                if (v > 0) return mm2ft(v) / 2.0;
            }
            catch (Exception) { }
            string lbl = useEnds ? Fence.EndFamilies(cfg).Foundation : S(Get(cfg, "foundation"));
            if (lbl.Length == 0) return null;
            double? dia = diameterOfFoundation(lbl);
            return dia.HasValue && dia.Value != 0.0 ? dia.Value / 2.0 : (double?)null;
        }

        /// <summary>
        /// Plan a fence NETWORK (model_network up to the placements).
        /// <paramref name="note"/> receives every note in order.
        /// <paramref name="mm2ft"/> / <paramref name="ft2mm"/> are Revit's unit
        /// conversions; <paramref name="diameterOfFoundation"/> resolves a
        /// foundation family label to its type's Diameter (feet) or null.
        /// Raises ValueError (before anything is placed) on the sanity cap or
        /// when nothing is mappable.
        /// </summary>
        public static NetworkPlan PlanNetwork(IEnumerable<NetLine> lines, IDictionary<string, object> cfgs,
                                              (bool Enabled, string Prefix)? markOpts,
                                              Func<double, double> mm2ft, Func<double, double> ft2mm,
                                              Func<string, double?> diameterOfFoundation, Action<string> note)
        {
            var plan = new NetworkPlan();
            double tol = mm2ft(NODE_TOL_MM);

            // ---- lines -> configs by style -----------------------------------
            List<NetEdge> edges = plan.Edges;
            foreach (NetLine ln in lines)
            {
                string style = ln.Style;
                var poly = ln.Poly;
                if (poly == null || poly.Count == 0 || Fence.PolyLength(poly) <= 1e-9)
                {
                    note(Py.Fmt("line {}: no length - skipped", ln.Id));
                    continue;
                }
                var m = Fence.ConfigForStyle(cfgs, style);
                if (m == null)
                {
                    note(Py.Fmt("line {} ('{}'): NO configuration is bound to this line style - skipped",
                                ln.Id, string.IsNullOrEmpty(style) ? "?" : style));
                    continue;
                }
                edges.Add(new NetEdge
                {
                    Tag = ln.Tag, Id = ln.Id, Style = style, Name = m.Value.Name, Cfg = m.Value.Cfg,
                    Poly = poly, Length = Fence.PolyLength(poly),
                });
            }
            if (edges.Count == 0)
                throw new ValueError("no line could be mapped to a configuration - bind line styles in Fence Configs");

            double? Radius(IDictionary<string, object> cfg, bool useEnds)
            {
                return FndRadius(cfg, useEnds, mm2ft, diameterOfFoundation);
            }

            // ---- corners: EVERY intersection of the lines --------------------
            // candidates carry which (edge, station) they pin
            var cands = new List<(double X, double Y)>();
            var pins = new List<(int E, double St)>();

            void Cand(double x, double y, int eI, double st)
            {
                cands.Add((x, y));
                pins.Add((eI, st));
            }

            for (int i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                Cand(e.Poly[0].X, e.Poly[0].Y, i, 0.0);
                Cand(e.Poly[e.Poly.Count - 1].X, e.Poly[e.Poly.Count - 1].Y, i, e.Length);
            }
            for (int i = 0; i < edges.Count; i++)
            {
                for (int j = i + 1; j < edges.Count; j++)
                {
                    foreach (var hit in Fence.PolyIntersections(edges[i].Poly, edges[j].Poly))
                    {
                        Cand(hit.X, hit.Y, i, hit.DistA);
                        Cand(hit.X, hit.Y, j, hit.DistB);
                    }
                }
            }
            // T-junctions with a snap gap: an endpoint NEAR another line
            for (int i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                foreach (var pt in new[] { e.Poly[0], e.Poly[e.Poly.Count - 1] })
                {
                    for (int j = 0; j < edges.Count; j++)
                    {
                        if (j == i) continue;
                        var o = edges[j];
                        var pr = Fence.ProjectToPoly(o.Poly, pt.X, pt.Y);
                        if (pr != null && pr.Value.Away <= tol && tol < pr.Value.Along && pr.Value.Along < o.Length - tol)
                            Cand(pr.Value.Px, pr.Value.Py, j, pr.Value.Along);
                    }
                }
            }

            var clustered = Fence.ClusterNodes(cands, tol);
            List<(double X, double Y)> centers = clustered.Centers;
            plan.Centers = centers;
            // ni -> {e_i: set of stations}. The Python dict of small int keys
            // iterates in ascending key order (IronPython's bucket order for
            // keys below its table size); the station sets iterate in
            // insertion order.
            var nodePins = new SortedDictionary<int, SortedDictionary<int, List<double>>>();
            for (int cI = 0; cI < clustered.Index.Count; cI++)
            {
                int ni = clustered.Index[cI];
                var pin = pins[cI];
                SortedDictionary<int, List<double>> per;
                if (!nodePins.TryGetValue(ni, out per))
                {
                    per = new SortedDictionary<int, List<double>>();
                    nodePins[ni] = per;
                }
                List<double> sts;
                if (!per.TryGetValue(pin.E, out sts))
                {
                    sts = new List<double>();
                    per[pin.E] = sts;
                }
                if (!sts.Any(s => s == pin.St)) sts.Add(pin.St);
            }

            List<NetNode> nodes = plan.Nodes;
            for (int ni = 0; ni < centers.Count; ni++)
            {
                SortedDictionary<int, List<double>> per;
                if (!nodePins.TryGetValue(ni, out per)) per = new SortedDictionary<int, List<double>>();
                var keys = per.Keys.ToList();      // sorted
                var incident = keys.Select(eI => (edges[eI].Name, edges[eI].Cfg)).ToList();
                var win = Fence.PickPriority(incident).Value;
                // the corner post ALIGNS to the PRIORITY line: the winning
                // config's own edge at this node sets the tangent
                int pickE = -1;
                foreach (int eI in keys)
                {
                    if (edges[eI].Name == win.Name)
                    {
                        pickE = eI;
                        break;
                    }
                }
                if (pickE < 0) pickE = keys[0];
                double st = Py.Sorted(per[pickE])[0];
                var tangent = Fence.PointAt(edges[pickE].Poly, st).Tangent;
                nodes.Add(new NetNode
                {
                    Xy = centers[ni], Cfg = win.Cfg, Name = win.Name, Tangent = tangent,
                    R = Radius(win.Cfg, true), EndPriority = Py.Truthy(Get(win.Cfg, "end_priority")),
                });
            }

            // ---- plan the DOUBLE posts + per-edge node marks ------------------
            // doubles: winner has END PRIORITY on -> every OTHER config's line
            // TERMINATING there sets its own end post tangent to the winner's
            // (ONE post next to the big one - nothing else touches)
            var doubles = plan.Doubles;
            var dblAt = new Dictionary<(int E, int Ni), double>();
            for (int ni = 0; ni < nodes.Count; ni++)
            {
                var nd = nodes[ni];
                if (!nd.EndPriority) continue;
                SortedDictionary<int, List<double>> per;
                if (!nodePins.TryGetValue(ni, out per)) continue;
                foreach (var kv in per)
                {
                    int eI = kv.Key;
                    var e = edges[eI];
                    if (e.Name == nd.Name) continue;
                    double? rEnd = Radius(e.Cfg, true);
                    if (nd.R == null || rEnd == null)
                    {
                        note(Py.Fmt("corner at node {}: no Diameter on a family - no double post for line {}",
                                    ni + 1, e.Id));
                        continue;
                    }
                    double d = nd.R.Value + rEnd.Value;
                    foreach (double st in kv.Value)
                    {
                        double dbl;
                        if (st <= tol)                       // line starts here
                            dbl = Math.Min(d, e.Length);
                        else if (st >= e.Length - tol)       // line ends here
                            dbl = Math.Max(e.Length - d, 0.0);
                        else
                            continue;                        // passes through
                        doubles.Add((eI, dbl, ni));
                        dblAt[(eI, ni)] = dbl;
                    }
                }
            }

            // ---- in-between stations per edge segment ------------------------
            long total = nodes.Count + doubles.Count;
            for (int eI = 0; eI < edges.Count; eI++)
            {
                var e = edges[eI];
                var marks = new List<(double St, int Ni)>();
                foreach (var kv in nodePins)
                {
                    List<double> sts;
                    if (kv.Value.TryGetValue(eI, out sts))
                    {
                        foreach (double st in sts) marks.Add((Math.Min(Math.Max(st, 0.0), e.Length), kv.Key));
                    }
                }
                Py.Sort(marks, m => (m.St, m.Ni));
                var merged = new List<(double St, int Ni)>();
                foreach (var m in marks)
                {
                    if (merged.Count > 0 && Math.Abs(m.St - merged[merged.Count - 1].St) <= tol) continue;
                    merged.Add(m);
                }
                double? rEdge = Radius(e.Cfg, false);
                double? rEndOwn = Radius(e.Cfg, true);
                double spacingFt = mm2ft(Py.Float(e.Cfg["spacing_mm"]));
                var stsAll = new List<double>();
                int edgeIndex = eI;

                // the spacing counts from the near boundary's DOUBLE post when
                // one sits on this line; the run SPLITS into full spacings + one
                // shorter EXTRA bay - a bay NEVER exceeds the spacing, and the
                // far corner's foundation clearance only SHIFTS the last post,
                // it never widens a bay
                double Anchor(int ni2, double boundary)
                {
                    double st2;
                    return dblAt.TryGetValue((edgeIndex, ni2), out st2) ? Math.Abs(st2 - boundary) : 0.0;
                }

                double? FarClear(int ni2, double boundary)
                {
                    double st2;
                    if (dblAt.TryGetValue((edgeIndex, ni2), out st2))
                    {
                        double gap = rEndOwn != null && rEdge != null ? rEndOwn.Value + rEdge.Value : 0.0;
                        return Math.Abs(st2 - boundary) + gap;
                    }
                    double? rn = nodes[ni2].R;
                    if (rn != null && rEdge != null) return rn.Value + rEdge.Value;
                    return null;
                }

                for (int k = 0; k < merged.Count - 1; k++)
                {
                    double s0 = merged[k].St;
                    int n0 = merged[k].Ni;
                    double s1 = merged[k + 1].St;
                    int n1 = merged[k + 1].Ni;
                    double sub = s1 - s0;
                    if (sub <= tol) continue;
                    long p0 = Priority(nodes[n0].Cfg);
                    long p1 = Priority(nodes[n1].Cfg);
                    if (p0 <= p1)
                    {
                        var seg = Fence.EdgeStations(sub, spacingFt, Anchor(n0, s0), FarClear(n1, s1));
                        stsAll.AddRange(seg.Select(d => s0 + d));
                    }
                    else
                    {
                        var seg = Fence.EdgeStations(sub, spacingFt, Anchor(n1, s1), FarClear(n0, s0));
                        stsAll.AddRange(seg.Select(d => s1 - d));
                    }
                }
                e.Stations = Py.Sorted(stsAll);
                e.NodeMarks = merged;
                var post = new List<double>();
                post.AddRange(merged.Select(m => m.St));
                post.AddRange(doubles.Where(db => db.E == edgeIndex).Select(db => db.St));
                post.AddRange(stsAll);
                e.PostStations = Py.Sorted(post);
                // the corner-post-to-DOUBLE-post bay gets a (short) panel like
                // any other bay - the fence is continuous through a
                // style-to-style connection
                int nPanels = Py.Truthy(Get(e.Cfg, "panel"))
                    ? Fence.PanelBays(e.PostStations, mm2ft(Fence.PANEL_MIN_MM)).Count
                    : 0;
                total += e.Stations.Count + nPanels;
                var bays = new List<double>();
                for (int k = 0; k < e.PostStations.Count - 1; k++)
                    bays.Add(e.PostStations[k + 1] - e.PostStations[k]);
                string bayTxt = "";
                if (bays.Count > 0)
                    bayTxt = Py.Fmt(", bays {:.0f}-{:.0f} mm", ft2mm(bays.Min()), ft2mm(bays.Max()));
                note(Py.Fmt("line {} ('{}' -> {}): {} corner(s), {} in-between post(s){}{}",
                            e.Id, e.Style, e.Name, merged.Count, e.Stations.Count,
                            nPanels != 0 ? Py.Fmt(", {} panel(s)", nPanels) : "", bayTxt));
            }
            if (total > Fence.MAX_INSTANCES)
                throw new ValueError(Py.Fmt("{} instances would be placed - over the {} sanity cap. Check the spacing.",
                                            total, Fence.MAX_INSTANCES));

            // ---- MARK numbering: clockwise from the top-priority line --------
            bool markOn = markOpts.HasValue && markOpts.Value.Enabled;
            string markPrefix = markOpts.HasValue ? markOpts.Value.Prefix : "";
            plan.MarkOn = markOn;
            plan.MarkPrefix = markPrefix;
            var netMarks = new Dictionary<(string Kind, object Key), string>();
            if (markOn)
            {
                var mEdges = new Dictionary<int, Fence.MarkEdge>();
                for (int eI = 0; eI < edges.Count; eI++)
                {
                    var e = edges[eI];
                    var posts = new List<(double Station, string Kind, object Key)>();
                    posts.AddRange(e.NodeMarks.Select(m => (m.St, "node", (object)m.Ni)));
                    int edgeIndex = eI;
                    posts.AddRange(doubles.Where(db => db.E == edgeIndex)
                                          .Select(db => (db.St, "double", (object)(db.E, db.Ni))));
                    posts.AddRange(e.Stations.Select(st => (st, "post", (object)(edgeIndex, st))));
                    mEdges[eI] = new Fence.MarkEdge
                    {
                        Poly = e.Poly,
                        Posts = Py.Sorted(posts, p => p.Station),
                        Group = e.Name,
                    };
                }
                int startE = Py.MinBy(Enumerable.Range(0, edges.Count), i => (Priority(edges[i].Cfg), i));
                try
                {
                    netMarks = Fence.NetworkMarks(mEdges, centers, startE, tol, markPrefix);
                }
                catch (Exception ex)
                {
                    note(Py.Fmt("! MARK numbering failed: {}", ex.Message));
                    netMarks = new Dictionary<(string Kind, object Key), string>();
                }
            }
            plan.Marks = netMarks;

            string MarkOf(string kind, object key)
            {
                string mk;
                return netMarks.TryGetValue((kind, key), out mk) ? mk : null;
            }

            // ---- place: corners FIRST, then doubles, then in-between ---------
            for (int ni = 0; ni < nodes.Count; ni++)
            {
                var nd = nodes[ni];
                plan.Puts.Add(new NetPut
                {
                    X = nd.Xy.X, Y = nd.Xy.Y, Tangent = nd.Tangent, Cfg = nd.Cfg, UseEnds = true,
                    Mark = MarkOf("node", ni),
                });
            }
            foreach (var db in doubles)
            {
                var e = edges[db.E];
                var pt = Fence.PointAt(e.Poly, db.St);
                plan.Puts.Add(new NetPut
                {
                    X = pt.Point.Value.X, Y = pt.Point.Value.Y, Tangent = pt.Tangent, Cfg = e.Cfg, UseEnds = true,
                    Mark = MarkOf("double", (db.E, db.Ni)),
                });
            }
            for (int eI = 0; eI < edges.Count; eI++)
            {
                var e = edges[eI];
                foreach (double d in e.Stations)
                {
                    var pt = Fence.PointAt(e.Poly, d);
                    plan.Puts.Add(new NetPut
                    {
                        X = pt.Point.Value.X, Y = pt.Point.Value.Y, Tangent = pt.Tangent, Cfg = e.Cfg, UseEnds = false,
                        Mark = MarkOf("post", (eI, d)),
                    });
                }
            }
            return plan;
        }
    }
}
