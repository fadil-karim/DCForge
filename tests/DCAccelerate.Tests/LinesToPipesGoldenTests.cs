using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

using P2 = (double x, double y);

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Differential checks of LinesToPipes.Solve / BuildNetwork against the
    /// IronPython 2.7 run of lib/pymep_lines_to_pipes.py on twelve larger
    /// networks (grids with crossing laterals, duplicates, trees, a star, a
    /// looped square, per-line slopes, Invert Level heads, islands, ignored
    /// markers, min_run): nodes, depths (values AND IronPython's dict order),
    /// runs, tees, elbows, joins, every skipped sentence word for word.
    /// </summary>
    public class LinesToPipesGoldenTests
    {
        private static readonly JArr Cases = (JArr)Json.Parse(LinesToPipesGoldenData.Cases);
        private static readonly JArr Gold = (JArr)Json.Parse(LinesToPipesGoldenData.Gold);

        public static IEnumerable<object[]> CaseIndices()
        {
            for (int i = 0; i < Cases.Count; i++) yield return new object[] { i };
        }

        private static P2 Pt(object o)
        {
            var a = (JArr)o;
            return (Py.Float(a[0]), Py.Float(a[1]));
        }

        private static List<int> Ints(object o)
        {
            return ((JArr)o).Select(v => (int)Py.Float(v)).ToList();
        }

        private static LinesToPipes.Solution Run(JObj c, out List<(P2 a, P2 b)> lines)
        {
            lines = ((JArr)c["lines"]).Select(l => (Pt(((JArr)l)[0]), Pt(((JArr)l)[1]))).ToList();
            List<(P2 xy, double z)> sources = null;
            if (c["sources"] != null)
                sources = ((JArr)c["sources"]).Select(s => (Pt(((JArr)s)[0]), Py.Float(((JArr)s)[1]))).ToList();
            double minRun = c["min_run"] != null ? Py.Float(c["min_run"]) : LinesToPipes.MIN_RUN_MM;
            P2 pick = Pt(c["pick"]);
            if (c["slopes"] is JArr pairs)
            {
                var d = new Dictionary<int, double>();
                foreach (JArr kv in pairs) d[(int)Py.Float(kv[0])] = Py.Float(kv[1]);
                return LinesToPipes.Solve(lines, pick, d, minRun: minRun, sources: sources);
            }
            return LinesToPipes.Solve(lines, pick, Py.Float(c["slopes"]), minRun: minRun, sources: sources);
        }

        [Theory]
        [MemberData(nameof(CaseIndices))]
        public void Solve_matches_ironpython(int i)
        {
            var c = (JObj)Cases[i];
            var g = (JObj)Gold[i];
            Assert.Equal(c.GetStr("name"), g.GetStr("name"));
            List<(P2 a, P2 b)> lines;
            var sol = Run(c, out lines);

            var net = LinesToPipes.BuildNetwork(lines);
            Assert.Equal(Ints(g["line_nodes_order"]), net.LineNodes.Keys.ToList());

            Assert.Equal(g["outfall"] == null ? (int?)null : (int)Py.Float(g["outfall"]), sol.OutfallNode);

            var nodes = (JArr)g["nodes"];
            Assert.Equal(nodes.Count, sol.Nodes.Count);
            for (int k = 0; k < nodes.Count; k++)
            {
                P2 p = Pt(nodes[k]);
                Assert.True(Math.Abs(p.x - sol.Nodes[k].x) < 1e-6 && Math.Abs(p.y - sol.Nodes[k].y) < 1e-6,
                            "node " + k);
            }

            var depths = ((JArr)g["depths"]).Select(kv => ((int)Py.Float(((JArr)kv)[0]), Py.Float(((JArr)kv)[1]))).ToList();
            Assert.Equal(depths.Select(d => d.Item1).ToList(), sol.Depths.Keys.ToList());
            foreach (var (n, v) in depths)
                Assert.True(Math.Abs(v - sol.Depths[n]) < 1e-6, "depth of node " + n);

            var runs = ((JArr)g["runs"]).Select(r => ((int)Py.Float(((JArr)r)[0]), Ints(((JArr)r)[1]))).ToList();
            Assert.Equal(runs.Count, sol.Runs.Count);
            for (int k = 0; k < runs.Count; k++)
            {
                Assert.Equal(runs[k].Item1, sol.Runs[k].Line);
                Assert.Equal(runs[k].Item2, sol.Runs[k].Nodes);
                Assert.Equal(runs[k].Item2[0], sol.Runs[k].A);
                Assert.Equal(runs[k].Item2[runs[k].Item2.Count - 1], sol.Runs[k].B);
            }

            Assert.Equal(((JArr)g["tees"]).Select(t => Ints(t)).ToList(),
                         sol.Tees.Select(t => new List<int> { t.HostLine, t.BranchLine, t.Node }).ToList());
            Assert.Equal(((JArr)g["elbows"]).Select(e => Ints(e)).ToList(),
                         sol.Elbows.Select(e => new List<int> { e.La, e.Lb, e.Node }).ToList());
            var joins = (JArr)g["joins"];
            Assert.Equal(joins.Count, sol.Joins.Count);
            for (int k = 0; k < joins.Count; k++)
            {
                var jn = (JArr)joins[k];
                Assert.Equal((int)Py.Float(jn[0]), sol.Joins[k].Node);
                Assert.Equal(Ints(jn[1]), sol.Joins[k].Runs.Select(r => r.Line).ToList());
            }

            Assert.Equal(((JArr)g["skipped"]).Select(s => (string)s).ToList(), sol.Skipped);
            Assert.Equal(Ints(g["source_nodes"]), sol.SourceNodes);
        }

        [Fact]
        public void ParseStyleSlope_matches_ironpython_regex()
        {
            // what parse_style_slope gave under IronPython 2.7 (its re is the
            // .NET engine: \s takes a no-break or em space, \d any digit)
            var cases = new List<(string name, object want)>
            {
                ("Pipe 1-80\n", 80.0), ("Pipe 1 -\t60 ", 60.0), ("Pipe 1-0", null), ("Pipe 1-80.", null),
                ("Pipe 1\u201380", null), ("pipe 1-08", 8.0), ("Pipe 1-80\u00a0", 80.0), ("Pipe 1-80\n\n", 80.0),
                ("P 11-5", 5.0), ("1:0.5", 0.5), ("CUSTOM 1-80", "custom"), ("Pipe 1-80x", null),
                ("Pipe 1-\uff18\uff10", null), ("Pipe 1-80\u2003", 80.0),
            };
            foreach (var (name, want) in cases)
                Assert.Equal(want, LinesToPipes.ParseStyleSlope(name));
        }

        [Fact]
        public void IpyDictOrder_matches_ironpython_tables()
        {
            // keys 7, 2, 30, 1, 5 into {} iterate [30, 1, 2, 5, 7] under
            // IronPython 2.7; the comprehension over that (without 30) [7, 1, 2, 5]
            Assert.Equal(new List<int> { 30, 1, 2, 5, 7 }, LinesToPipes.IpyDictOrder(new[] { 7, 2, 30, 1, 5 }));
            Assert.Equal(new List<int> { 7, 1, 2, 5 }, LinesToPipes.IpyDictOrder(new[] { 1, 2, 5, 7 }));
            // 0, 2, 3, 5, 9, 12, 40, 41 -> [0, 2, 3, 5, 9, 40, 41, 12]
            Assert.Equal(new List<int> { 0, 2, 3, 5, 9, 40, 41, 12 },
                         LinesToPipes.IpyDictOrder(new[] { 0, 2, 3, 5, 9, 12, 40, 41 }));
            Assert.Equal(Enumerable.Range(0, 40).ToList(), LinesToPipes.IpyDictOrder(Enumerable.Range(0, 40)));
            Assert.Empty(LinesToPipes.IpyDictOrder(new int[0]));
        }
    }
}
