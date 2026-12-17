using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>Fence: MARK numbering of a fence network and the update move plan (port of pymep_fence.py).</summary>
    public static partial class Fence
    {
        /// <summary>
        /// One line of a fence network as NetworkMarks reads it (the Python's
        /// {"poly": [...], "posts": [(station, kind, key), ...], "group": ...}).
        /// Kind is "node" (a corner: Key = the node index, an int), "double"
        /// or "post" (Key = whatever the caller wants back - compared with
        /// Equals, so value tuples work). Group is optional (the line style
        /// / config name); null = no group.
        /// </summary>
        public sealed class MarkEdge
        {
            public IList<(double X, double Y, double Z)> Poly;
            public IList<(double Station, string Kind, object Key)> Posts;
            public object Group;
        }

        private sealed class NetSeg
        {
            public int E;
            public double S0, S1;
            public int N0, N1;
            public List<(double Station, string Kind, object Key)> Mid;
        }

        /// <summary>0 -> A, 1 -> B, ... 25 -> Z, 26 -> AA.</summary>
        private static string Letters(int i)
        {
            string o = "";
            i += 1;
            while (i > 0)
            {
                int r = Py.Mod(i - 1, 26);
                i = Py.FloorDiv(i - 1, 26);
                o = (char)(65 + r) + o;
            }
            return o;
        }

        /// <summary>A node key as the int index the Python used it as.</summary>
        private static int NodeIndex(object key)
        {
            return Convert.ToInt32(key, Py.Inv);
        }

        /// <summary>The (kind, key) dictionary key; node keys are normalised to int.</summary>
        private static (string Kind, object Key) MarkKey(string kind, object key)
        {
            return kind == "node" ? (kind, (object)NodeIndex(key)) : (kind, key);
        }

        /// <summary>
        /// MARK values for every post of a fence network. <paramref name="prefix"/>
        /// lands in front of every number: 'FF' -> FF1, FF2... corners FF7A1.
        /// Every post is GUARANTEED a mark - anything the walks cannot reach
        /// (degenerate geometry) gets a prefix+X1, X2... fallback.
        ///
        /// <paramref name="edges"/>: edge id -> MarkEdge; every line END must
        /// carry a node. Group steers the BRANCH walks only (a branch follows
        /// its own line / style); the MAIN CHAIN ignores groups entirely.
        /// <paramref name="nodeXy"/>: (x, y) per node index.
        /// <paramref name="start"/>: the edge id of the HIGHEST-PRIORITY line -
        /// numbering begins at its station-0 end.
        ///
        /// Returns {(kind, key): mark} (node keys as int). The MAIN CHAIN is
        /// the FULL CIRCLE through the start line whenever one exists - line
        /// styles do not break it - numbered '1', '2', ... CLOCKWISE from the
        /// start line's station-0 end. With no circle, the LONGEST run from
        /// that start (by physical length) is the chain. Everything hanging
        /// OFF the chain is a BRANCH with its OWN system: the corner's mark +
        /// a letter per branch (clockwise from north) + its own running number
        /// - '7A1', '7A2'; a second branch at the same corner '7B1';
        /// sub-branches recurse ('7A2A1'). Disconnected parts get a 'C2-' /
        /// 'C3-' prefix and the same treatment.
        /// </summary>
        public static Dictionary<(string Kind, object Key), string> NetworkMarks(
            IDictionary<int, MarkEdge> edges, IList<(double X, double Y)> nodeXy, int start,
            double tol = 1e-6, string prefix = "")
        {
            return new NetworkMarker(edges, nodeXy, tol).Run(start, prefix ?? "");
        }

        /// <summary>The closures of network_marks, as one object.</summary>
        private sealed class NetworkMarker
        {
            private readonly IDictionary<int, MarkEdge> _edges;
            private readonly IList<(double X, double Y)> _nodeXy;
            private readonly double _tol;
            private readonly List<NetSeg> _segs = new List<NetSeg>();
            // ni -> [(seg_index, +1 | -1)]; insertion-ordered like the Python dict
            private readonly Dictionary<int, List<(int Si, int Dir)>> _nodeArms = new Dictionary<int, List<(int Si, int Dir)>>();
            private readonly List<int> _nodeArmsOrder = new List<int>();
            private readonly HashSet<int> _visited = new HashSet<int>();
            private readonly Dictionary<(string Kind, object Key), string> _marks = new Dictionary<(string Kind, object Key), string>();
            private readonly Dictionary<int, object> _groups = new Dictionary<int, object>();

            public NetworkMarker(IDictionary<int, MarkEdge> edges, IList<(double X, double Y)> nodeXy, double tol)
            {
                _edges = edges;
                _nodeXy = nodeXy;
                _tol = tol;

                // ---- segments: node-to-node stretches of each line ---------------
                foreach (int e in Py.Sorted(edges.Keys.ToList()))
                {
                    var posts = SortedPosts(e);
                    var nodePos = posts.Where(p => p.Kind == "node").Select(p => (St: p.Station, Key: NodeIndex(p.Key))).ToList();
                    for (int k = 0; k < nodePos.Count - 1; k++)
                    {
                        double s0 = nodePos[k].St;
                        int n0 = nodePos[k].Key;
                        double s1 = nodePos[k + 1].St;
                        int n1 = nodePos[k + 1].Key;
                        var mid = posts.Where(p => p.Kind != "node" && s0 + tol < p.Station && p.Station < s1 - tol).ToList();
                        int si = _segs.Count;
                        _segs.Add(new NetSeg { E = e, S0 = s0, S1 = s1, N0 = n0, N1 = n1, Mid = mid });
                        Arms(n0).Add((si, 1));
                        Arms(n1).Add((si, -1));
                    }
                }
                foreach (var kv in edges) _groups[kv.Key] = kv.Value.Group;
            }

            private List<(double Station, string Kind, object Key)> SortedPosts(int e)
            {
                return Py.Sorted(_edges[e].Posts ?? new List<(double Station, string Kind, object Key)>(), p => p.Station);
            }

            private List<(int Si, int Dir)> Arms(int node)
            {
                List<(int Si, int Dir)> l;
                if (!_nodeArms.TryGetValue(node, out l))
                {
                    l = new List<(int Si, int Dir)>();
                    _nodeArms[node] = l;
                    _nodeArmsOrder.Add(node);
                }
                return l;
            }

            /// <summary>sorted(node_arms.get(node) or []).</summary>
            private List<(int Si, int Dir)> SortedArms(int node)
            {
                List<(int Si, int Dir)> l;
                if (!_nodeArms.TryGetValue(node, out l)) return new List<(int Si, int Dir)>();
                return l.OrderBy(a => a.Si).ThenBy(a => a.Dir).ToList();
            }

            /// <summary>Unit direction of an arm: 'out' leaving its start node, 'in' arriving at its far node.</summary>
            private (double X, double Y) Dir(int si, int direction, string at)
            {
                var sg = _segs[si];
                var poly = _edges[sg.E].Poly;
                if (direction > 0)
                {
                    return PointAt(poly, at == "out" ? sg.S0 : sg.S1).Tangent;
                }
                var t = PointAt(poly, at == "out" ? sg.S1 : sg.S0).Tangent;
                return (-t.X, -t.Y);
            }

            private static double Turn((double X, double Y) dIn, (double X, double Y) dOut)
            {
                return Math.Atan2(dIn.X * dOut.Y - dIn.Y * dOut.X, dIn.X * dOut.X + dIn.Y * dOut.Y);
            }

            private object GroupOf(int e)
            {
                object g;
                return _groups.TryGetValue(e, out g) ? g : null;
            }

            /// <summary>
            /// The arm a run CONTINUES onto: its own line first (straight
            /// through a T), then its own group (line style) by the most
            /// CLOCKWISE turn. A different group never continues the run - it
            /// hangs off it as a BRANCH.
            /// </summary>
            private (int Si, int Dir)? PickNext(int node, (double X, double Y) dIn, int curE)
            {
                object curG = GroupOf(curE);
                bool have = false;
                int bestRank = 0;
                double bestTurn = 0.0;
                (int Si, int Dir) bestArm = (0, 0);
                foreach (var arm in SortedArms(node))
                {
                    if (_visited.Contains(arm.Si)) continue;
                    int e2 = _segs[arm.Si].E;
                    int rank;
                    if (e2 == curE) rank = 0;
                    else if (Equals(GroupOf(e2), curG)) rank = 1;
                    else continue;
                    var dOut = Dir(arm.Si, arm.Dir, "out");
                    double turn = Turn(dIn, dOut);
                    if (!have || rank < bestRank || (rank == bestRank && turn < bestTurn))
                    {
                        have = true;
                        bestRank = rank;
                        bestTurn = turn;
                        bestArm = arm;
                    }
                }
                return have ? bestArm : ((int Si, int Dir)?)null;
            }

            private void MarkMid(NetSeg sg, int dirn, ref int nextK, Func<int, string> markFn)
            {
                IEnumerable<(double Station, string Kind, object Key)> mid = sg.Mid;
                if (dirn <= 0) mid = Enumerable.Reverse(sg.Mid);
                foreach (var p in mid.ToList())
                {
                    var key = MarkKey(p.Kind, p.Key);
                    if (!_marks.ContainsKey(key))
                    {
                        _marks[key] = markFn(nextK);
                        nextK += 1;
                    }
                }
            }

            /// <summary>
            /// Traverse from <paramref name="arm"/>, numbering every unmarked
            /// post; stops at a dead end, a style change or an already-numbered
            /// corner. Returns (sequence, next_k, nodes seen).
            /// </summary>
            private (List<(int Si, int Dir)> Seq, int NextK, List<int> NodesSeen) Walk((int Si, int Dir)? arm, int nextK, Func<int, string> markFn)
            {
                var seq = new List<(int Si, int Dir)>();
                var nodesSeen = new List<int>();
                while (arm != null)
                {
                    int si = arm.Value.Si, dirn = arm.Value.Dir;
                    _visited.Add(si);
                    seq.Add(arm.Value);
                    var sg = _segs[si];
                    MarkMid(sg, dirn, ref nextK, markFn);
                    int far = dirn > 0 ? sg.N1 : sg.N0;
                    if (_marks.ContainsKey(("node", far)))
                    {
                        nodesSeen.Add(far);
                        break;
                    }
                    _marks[("node", far)] = markFn(nextK);
                    nextK += 1;
                    nodesSeen.Add(far);
                    arm = PickNext(far, Dir(si, dirn, "in"), sg.E);
                }
                return (seq, nextK, nodesSeen);
            }

            /// <summary>Re-number along a KNOWN arm sequence (the reversed loop).</summary>
            private int Replay(List<(int Si, int Dir)> seq, int nextK, Func<int, string> markFn)
            {
                foreach (var arm in seq)
                {
                    _visited.Add(arm.Si);
                    var sg = _segs[arm.Si];
                    MarkMid(sg, arm.Dir, ref nextK, markFn);
                    int far = arm.Dir > 0 ? sg.N1 : sg.N0;
                    if (!_marks.ContainsKey(("node", far)))
                    {
                        _marks[("node", far)] = markFn(nextK);
                        nextK += 1;
                    }
                }
                return nextK;
            }

            private int Far(int si, int dirn)
            {
                return dirn > 0 ? _segs[si].N1 : _segs[si].N0;
            }

            /// <summary>
            /// The FULL CIRCLE through the start line: a backtracking walk
            /// preferring the most CLOCKWISE turn - dead-end spurs are backed
            /// out of, so the perimeter is found even with branches hanging off
            /// it. Null when no cycle closes.
            /// </summary>
            private List<(int Si, int Dir)> FindCycle(int startNode, (int Si, int Dir) firstArm)
            {
                int budget = 4000;

                List<(int Si, int Dir)> Dfs(List<(int Si, int Dir)> path, HashSet<int> nodesIn, int node, (double X, double Y) dIn)
                {
                    if (budget <= 0) return null;
                    budget -= 1;
                    var used = new HashSet<int>(path.Select(p => p.Si));
                    var cands = new List<(double Turn, int Si, int Dir)>();
                    foreach (var arm in SortedArms(node))
                    {
                        if (_visited.Contains(arm.Si) || used.Contains(arm.Si)) continue;
                        var dOut = Dir(arm.Si, arm.Dir, "out");
                        cands.Add((Turn(dIn, dOut), arm.Si, arm.Dir));
                    }
                    cands = cands.OrderBy(c => c.Turn).ThenBy(c => c.Si).ThenBy(c => c.Dir).ToList();
                    foreach (var c in cands)
                    {
                        int far = Far(c.Si, c.Dir);
                        if (far == startNode)
                        {
                            var done = new List<(int Si, int Dir)>(path) { (c.Si, c.Dir) };
                            return done;
                        }
                        if (nodesIn.Contains(far)) continue;
                        var nextPath = new List<(int Si, int Dir)>(path) { (c.Si, c.Dir) };
                        var nextNodes = new HashSet<int>(nodesIn) { far };
                        var r = Dfs(nextPath, nextNodes, far, Dir(c.Si, c.Dir, "in"));
                        if (r != null) return r;
                    }
                    return null;
                }

                int far0 = Far(firstArm.Si, firstArm.Dir);
                if (far0 == startNode) return new List<(int Si, int Dir)> { firstArm };   // one closed line
                return Dfs(new List<(int Si, int Dir)> { firstArm }, new HashSet<int> { startNode, far0 }, far0,
                           Dir(firstArm.Si, firstArm.Dir, "in"));
            }

            /// <summary>
            /// No circle: the LONGEST run from the start line's start, by
            /// physical length - the rest hangs off it as branches.
            /// </summary>
            private List<(int Si, int Dir)> FindLongest(int startNode, (int Si, int Dir) firstArm)
            {
                double bestLen = -1.0;
                var bestPath = new List<(int Si, int Dir)> { firstArm };
                int budget = 6000;

                void Dfs(List<(int Si, int Dir)> path, HashSet<int> nodesIn, int node, double total)
                {
                    if (budget <= 0) return;
                    budget -= 1;
                    var used = new HashSet<int>(path.Select(p => p.Si));
                    bool extended = false;
                    foreach (var arm in SortedArms(node))
                    {
                        if (_visited.Contains(arm.Si) || used.Contains(arm.Si)) continue;
                        int far = Far(arm.Si, arm.Dir);
                        if (nodesIn.Contains(far)) continue;
                        extended = true;
                        var nextPath = new List<(int Si, int Dir)>(path) { arm };
                        var nextNodes = new HashSet<int>(nodesIn) { far };
                        Dfs(nextPath, nextNodes, far, total + (_segs[arm.Si].S1 - _segs[arm.Si].S0));
                    }
                    if (!extended && total > bestLen)
                    {
                        bestLen = total;
                        bestPath = path;
                    }
                }

                int far0 = Far(firstArm.Si, firstArm.Dir);
                Dfs(new List<(int Si, int Dir)> { firstArm }, new HashSet<int> { startNode, far0 }, far0,
                    _segs[firstArm.Si].S1 - _segs[firstArm.Si].S0);
                return bestPath;
            }

            /// <summary>
            /// The MAIN CHAIN: the FULL CIRCLE through the start line when one
            /// exists (always the main chain - numbered CLOCKWISE), else the
            /// LONGEST run from the start. Everything else branches off it.
            /// </summary>
            private void Chain(int firstNode, (int Si, int Dir) firstArm, Func<int, string> markFn)
            {
                var arms = FindCycle(firstNode, firstArm);
                if (arms != null)
                {
                    var ring = new List<int> { firstNode };
                    for (int i = 0; i < arms.Count - 1; i++) ring.Add(Far(arms[i].Si, arms[i].Dir));
                    double area = 0.0;
                    for (int i = 0; i < ring.Count; i++)
                    {
                        var p0 = _nodeXy[ring[i]];
                        var p1 = _nodeXy[ring[(i + 1) % ring.Count]];
                        area += p0.X * p1.Y - p1.X * p0.Y;
                    }
                    if (area > 0)
                    {
                        // counter-clockwise: flip
                        arms = Enumerable.Reverse(arms).Select(a => (a.Si, -a.Dir)).ToList();
                    }
                }
                else
                {
                    arms = FindLongest(firstNode, firstArm);
                }
                _marks[("node", firstNode)] = markFn(1);
                Replay(arms, 2, markFn);
            }

            /// <summary>
            /// Grow branches off every numbered corner until none are left: per
            /// corner, arms sorted CLOCKWISE from north get a letter each, and
            /// each walks with its own numbers.
            /// </summary>
            private void Branches()
            {
                bool grown = true;
                while (grown)
                {
                    grown = false;
                    var nodes = Py.Sorted(_nodeArmsOrder.Where(n => _marks.ContainsKey(("node", n))).ToList(),
                                          n => ((long)_marks[("node", n)].Length, _marks[("node", n)]));
                    foreach (int ni in nodes)
                    {
                        var arms = _nodeArms[ni].Where(a => !_visited.Contains(a.Si)).ToList();
                        if (arms.Count == 0) continue;
                        arms = Py.Sorted(arms, arm =>
                        {
                            var d = Dir(arm.Si, arm.Dir, "out");
                            return Py.Mod(Math.Atan2(d.X, d.Y), 2 * Math.PI);
                        });
                        string anchor = _marks[("node", ni)];
                        int bUsed = 0;
                        foreach (var arm in arms)
                        {
                            if (_visited.Contains(arm.Si)) continue;    // eaten by an earlier branch
                            string pref = anchor + Letters(bUsed);
                            bUsed += 1;
                            Walk(arm, 1, k => pref + Py.Str(k));
                        }
                        grown = true;
                        break;              // marked nodes changed - rescan
                    }
                }
            }

            public Dictionary<(string Kind, object Key), string> Run(int start, string prefix)
            {
                // ---- main chain from the start line's station-0 end --------------
                int comp = 1;
                if (_edges.ContainsKey(start))
                {
                    var posts0 = SortedPosts(start);
                    var nFirst = posts0.Where(p => p.Kind == "node").Select(p => NodeIndex(p.Key)).ToList();
                    if (nFirst.Count > 0)
                    {
                        int firstNode = nFirst[0];
                        (int Si, int Dir)? firstArm = null;
                        foreach (var arm in SortedArms(firstNode))
                        {
                            if (_segs[arm.Si].E == start && arm.Dir > 0 &&
                                Math.Abs(_segs[arm.Si].S0 - posts0[0].Station) <= _tol)
                            {
                                firstArm = arm;
                                break;
                            }
                        }
                        if (firstArm == null)
                        {
                            var arms0 = SortedArms(firstNode);
                            firstArm = arms0.Count > 0 ? arms0[0] : ((int Si, int Dir)?)null;
                        }
                        if (firstArm != null)
                        {
                            string p = prefix;
                            Chain(firstNode, firstArm.Value, k => p + Py.Str(k));
                            Branches();
                        }
                    }
                }

                // ---- disconnected parts: their own C2- / C3- systems -------------
                while (true)
                {
                    var left = Enumerable.Range(0, _segs.Count).Where(si => !_visited.Contains(si)).ToList();
                    if (left.Count == 0) break;
                    comp += 1;
                    int si0 = left[0];
                    string pref = Py.Fmt("{}C{}-", prefix, comp);
                    Chain(_segs[si0].N0, (si0, 1), k => pref + Py.Str(k));
                    Branches();
                }

                // ---- guarantee: NOTHING stays unnumbered -------------------------
                int x = 0;
                foreach (int e in Py.Sorted(_edges.Keys.ToList()))
                {
                    foreach (var p in SortedPosts(e))
                    {
                        var key = MarkKey(p.Kind, p.Key);
                        if (!_marks.ContainsKey(key))
                        {
                            x += 1;
                            _marks[key] = Py.Fmt("{}X{}", prefix, x);
                        }
                    }
                }
                return _marks;
            }
        }

        /// <summary>
        /// MOVE plan: [(instance_dict, new_station), ...] pairing the stored
        /// instances (by their station order) with the new stations - or null
        /// when the counts differ and the fence must be rebuilt instead.
        /// <paramref name="instances"/> holds the record's instance dicts
        /// (a JArr of JObj).
        /// </summary>
        public static List<(JObj Instance, double Station)> PairStations(IEnumerable instances, IList<double> dists, double tol = 1e-6)
        {
            var inst = instances.Cast<object>().Select(o => (JObj)o).ToList();
            if (inst.Count != dists.Count || inst.Count == 0) return null;
            inst = Py.Sorted(inst, r =>
            {
                object st = r.Get("station_ft");
                return ToFloat(Py.Truthy(st) ? st : (object)0.0);
            });
            var ds = Py.Sorted(dists);
            var outList = new List<(JObj Instance, double Station)>();
            for (int i = 0; i < inst.Count; i++) outList.Add((inst[i], ds[i]));
            return outList;
        }
    }
}
