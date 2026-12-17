using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    public static partial class ConduitAnalysis
    {
        /// <summary>Port of conduit_analysis/clustering.py: cluster pipes and fittings into connected runs.</summary>
        public static class Clustering
        {
            /// <summary>Endpoint distance below which two elements connect (mm).</summary>
            public const double TOLERANCE = 5.0;

            /// <summary>dist(a, b): np.linalg.norm(np.array(a) - np.array(b)).</summary>
            public static double Dist(double[] a, double[] b)
            {
                return Num.Norm(Num.Sub(a, b));
            }

            /// <summary>build_elements(pipes, fittings): the unified element list, pipes first.</summary>
            public static List<Elem> BuildElements(IEnumerable<CsvRow> pipes, IEnumerable<CsvRow> fittings)
            {
                var elems = new List<Elem>();
                foreach (CsvRow p in pipes)
                    elems.Add(new Elem { Id = StripId(p), Type = "Pipe", Sp = p.Sp, Ep = p.Ep, Row = p });
                foreach (CsvRow f in fittings)
                    elems.Add(new Elem { Id = StripId(f), Type = "Fitting", Sp = f.Sp, Ep = f.Ep, Row = f });
                return elems;
            }

            /// <summary>row["ID"].strip(): a KeyError without the column, the AttributeError of None.strip() for a short row.</summary>
            private static string StripId(CsvRow r)
            {
                string v = r["ID"];
                if (v == null) throw new InvalidOperationException("'NoneType' object has no attribute 'strip'");
                return Num.Strip(v);
            }

            /// <summary>
            /// build_adjacency(elems): adj[i] = the elements with an endpoint within
            /// TOLERANCE of one of element i's endpoints. adj[i] is a Python set
            /// (iterated in CPython's order); the defaultdict becomes one set per index.
            /// </summary>
            public static PySet[] BuildAdjacency(IList<Elem> elems)
            {
                int n = elems.Count;
                var adj = new PySet[n];
                for (int i = 0; i < n; i++) adj[i] = new PySet();
                for (int i = 0; i < n; i++)
                {
                    for (int j = i + 1; j < n; j++)
                    {
                        Elem a = elems[i], b = elems[j];
                        bool connected = false;
                        foreach (double[] pa in new[] { a.Sp, a.Ep })
                        {
                            foreach (double[] pb in new[] { b.Sp, b.Ep })
                            {
                                if (Dist(pa, pb) < TOLERANCE) { connected = true; break; }
                            }
                            if (connected) break;
                        }
                        if (connected)
                        {
                            adj[i].Add(j);
                            adj[j].Add(i);
                        }
                    }
                }
                return adj;
            }

            /// <summary>cluster_elements(elems, adj): breadth-first clustering into connected runs.</summary>
            public static List<List<int>> ClusterElements(IList<Elem> elems, PySet[] adj)
            {
                return Bfs(elems.Count, adj);
            }

            private static List<List<int>> Bfs(int n, PySet[] adj)
            {
                var visited = new HashSet<int>();
                var clusters = new List<List<int>>();
                for (int start = 0; start < n; start++)
                {
                    if (visited.Contains(start)) continue;
                    var cluster = new List<int>();
                    var queue = new List<int> { start };
                    while (queue.Count > 0)
                    {
                        int node = queue[0];
                        queue.RemoveAt(0);
                        if (visited.Contains(node)) continue;
                        visited.Add(node);
                        cluster.Add(node);
                        foreach (int nb in adj[node])
                            if (!visited.Contains(nb)) queue.Add(nb);
                    }
                    clusters.Add(cluster);
                }
                return clusters;
            }

            /// <summary>order_chain(cluster, elems, adj): walk the chain from an end to get the ordered element indices.</summary>
            public static List<int> OrderChain(IList<int> cluster, IList<Elem> elems, PySet[] adj)
            {
                var clusterSet = new HashSet<int>(cluster);

                // ends: at most one neighbour within the cluster
                var endpoints = new List<int>();
                foreach (int idx in cluster)
                {
                    int nbrs = adj[idx].Count(x => clusterSet.Contains(x));
                    if (nbrs <= 1) endpoints.Add(idx);
                }
                if (endpoints.Count == 0) endpoints = new List<int> { cluster[0] };

                // walk from the first end
                var chain = new List<int>();
                int? cur = endpoints[0];
                var seen = new HashSet<int>();
                while (cur != null)
                {
                    seen.Add(cur.Value);
                    chain.Add(cur.Value);
                    int? nxt = null;
                    foreach (int nb in adj[cur.Value])
                    {
                        if (clusterSet.Contains(nb) && !seen.Contains(nb)) { nxt = nb; break; }
                    }
                    cur = nxt;
                }
                return chain;
            }

            /// <summary>
            /// orient_chains(ordered_runs, elems): every chain starts from its free end
            /// with the smaller X; then the runs are sorted by Z, then Y, of their
            /// first element's lower-X end. Changes the list in place and returns it.
            /// </summary>
            public static List<List<int>> OrientChains(List<List<int>> orderedRuns, IList<Elem> elems)
            {
                for (int ri = 0; ri < orderedRuns.Count; ri++)
                {
                    List<int> chain = orderedRuns[ri];
                    Elem first = elems[chain[0]];
                    Elem last = elems[chain[chain.Count - 1]];

                    // free end of the first element
                    double[] firstFree = first.Sp;
                    if (chain.Count > 1)
                    {
                        Elem nxt = elems[chain[1]];
                        foreach (double[] pt in new[] { first.Sp, first.Ep })
                        {
                            bool connected = false;
                            foreach (double[] pt2 in new[] { nxt.Sp, nxt.Ep })
                                if (Dist(pt, pt2) < TOLERANCE) { connected = true; break; }
                            if (!connected) { firstFree = pt; break; }
                        }
                    }

                    // free end of the last element
                    double[] lastFree = last.Ep;
                    if (chain.Count > 1)
                    {
                        Elem prev = elems[chain[chain.Count - 2]];
                        foreach (double[] pt in new[] { last.Sp, last.Ep })
                        {
                            bool connected = false;
                            foreach (double[] pt2 in new[] { prev.Sp, prev.Ep })
                                if (Dist(pt, pt2) < TOLERANCE) { connected = true; break; }
                            if (!connected) { lastFree = pt; break; }
                        }
                    }

                    // start from the smaller X
                    if (lastFree[0] < firstFree[0])
                    {
                        var rev = new List<int>(chain);
                        rev.Reverse();
                        orderedRuns[ri] = rev;
                    }
                }

                // sort the runs by Z then Y of the start point (list.sort is stable)
                Func<List<int>, (double, double)> sortKey = c =>
                {
                    Elem e = elems[c[0]];
                    double[] sp = MinBy(new[] { e.Sp, e.Ep }, p => p[0]);
                    return (sp[2], sp[1]);
                };
                List<List<int>> sorted = orderedRuns.OrderBy(sortKey, TupleLess.Instance).ToList();
                orderedRuns.Clear();
                orderedRuns.AddRange(sorted);
                return orderedRuns;
            }

            /// <summary>Python's &lt; on a (float, float) tuple, as an ordering.</summary>
            private sealed class TupleLess : IComparer<(double, double)>
            {
                public static readonly TupleLess Instance = new TupleLess();

                public int Compare((double, double) a, (double, double) b)
                {
                    if (a.Item1 != b.Item1) return a.Item1 < b.Item1 ? -1 : (b.Item1 < a.Item1 ? 1 : 0);
                    return a.Item2 < b.Item2 ? -1 : (b.Item2 < a.Item2 ? 1 : 0);
                }
            }

            /// <summary>
            /// cluster_and_order(pipes, fittings): build elements, cluster, order,
            /// orient. Returns (elems, ordered_runs).
            /// </summary>
            public static (List<Elem> elems, List<List<int>> orderedRuns) ClusterAndOrder(IList<CsvRow> pipes, IList<CsvRow> fittings)
            {
                List<Elem> elems = BuildElements(pipes, fittings);
                PySet[] adj = BuildAdjacency(elems);
                List<List<int>> clusters = ClusterElements(elems, adj);

                var orderedRuns = new List<List<int>>();
                foreach (List<int> cluster in clusters)
                    orderedRuns.Add(OrderChain(cluster, elems, adj));

                orderedRuns = OrientChains(orderedRuns, elems);
                return (elems, orderedRuns);
            }

            /// <summary>
            /// cluster_runs_into_collections(all_run_curves, tolerance=2000.0): runs
            /// whose start points AND end points are both within tolerance belong to
            /// one collection (transitively). Returns the collections as sorted lists
            /// of run indices.
            /// </summary>
            public static List<List<int>> ClusterRunsIntoCollections(IList<List<Curve>> allRunCurves, double tolerance = 2000.0)
            {
                int n = allRunCurves.Count;
                if (n == 0) return new List<List<int>>();

                var endpoints = new List<(double[] start, double[] end)>();
                foreach (List<Curve> curves in allRunCurves)
                {
                    double[] start = ToList(curves[0].Points[0]);
                    List<double[]> lastPts = curves[curves.Count - 1].Points;
                    double[] end = ToList(lastPts[lastPts.Count - 1]);
                    endpoints.Add((start, end));
                }

                var adj = new PySet[n];
                for (int i = 0; i < n; i++) adj[i] = new PySet();
                for (int i = 0; i < n; i++)
                {
                    for (int j = i + 1; j < n; j++)
                    {
                        double sDist = Num.Norm(Num.Sub(endpoints[i].start, endpoints[j].start));
                        double eDist = Num.Norm(Num.Sub(endpoints[i].end, endpoints[j].end));
                        if (sDist < tolerance && eDist < tolerance)
                        {
                            adj[i].Add(j);
                            adj[j].Add(i);
                        }
                    }
                }

                var collections = new List<List<int>>();
                foreach (List<int> cluster in Bfs(n, adj))
                {
                    var c = new List<int>(cluster);
                    c.Sort();
                    collections.Add(c);
                }
                return collections;
            }
        }
    }
}
