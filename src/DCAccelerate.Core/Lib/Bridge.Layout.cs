using System;
using System.Collections;
using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // 2. The layout along the span
    public static partial class Bridge
    {
        /// <summary>
        /// (s_a, s_b) a chord runs between. Each chord has its own end at the
        /// posts (top_chord_end / bottom_chord_end): "face" stops at the posts'
        /// inner faces less its cutback, "centre" runs to the post centrelines,
        /// "outer" to the posts' far faces (the end of the post). A typed chord
        /// extension (from older designs) still sets both chords' ends.
        /// </summary>
        public static (double a, double b) ChordExtent(JObj design, Frame frame, string role)
        {
            SpanLayout lay = Layout(design, frame);
            string key = null;
            if (role == "bottom_chord") key = "bottom_chord_cutback_m";
            else if (role == "top_chord") key = "top_chord_cutback_m";
            if (key == null)
                return (lay.S0, lay.S1);
            double cb = Min(F(design, key), Max(0.0, lay.Total / 2.0 - TOL));
            if (design.Get("chord_extension_m") != null)
                return (lay.S0 + cb, lay.S1 - cb);
            double half = frame.PostSize / 2.0;
            object mode = design.Get(role + "_end");
            if (!Py.Truthy(mode)) mode = "face";
            if (Eq(mode, "centre"))
                return (0.0, frame.Span);
            if (Eq(mode, "outer"))
                return (-half, frame.Span + half);
            return (half + cb, frame.Span - half - cb);
        }

        /// <summary>
        /// Stations along the span: the chords run from s0 to s1 (past the
        /// post centrelines by the chord extension, default the outer face) in
        /// n truss panels of length L; the deck and the plan bays run from
        /// d0 to d1 (inside the posts, less the clearance) in bays plan bays
        /// with stations at every bay line.
        /// </summary>
        public static SpanLayout Layout(JObj design, Frame frame)
        {
            double span = frame.Span;
            double half = frame.PostSize / 2.0;
            double ext;
            if (design["chord_extension_m"] != null)
            {
                ext = F(design, "chord_extension_m");
            }
            else
            {
                // the chords run on the post centrelines and butt against the posts'
                // inner faces
                ext = -half;
            }
            double s0 = -ext, s1 = span + ext;
            double total = s1 - s0;
            // the side frames' nodes run from post centreline to post centreline: the
            // end nodes are where the chords meet the posts, so the end panels are
            // the same as the rest and every triangle has the same angles (the end
            // clearance cuts the end diagonals back from the posts, not the run)
            double r0 = 0.0, r1 = span;
            double run = r1 - r0;
            long n;
            if (Eq(design["panel_mode"], "count"))
            {
                n = Math.Max(1L, PyInt(design["panels"]));
            }
            else if (Eq(design["panel_mode"], "angle"))
            {
                // the panel length that gives the diagonals the typed angle: a Warren
                // diagonal runs half a panel, the shared-node layouts a whole one
                double rise = Height(design, frame) - BottomChordLevel(design);
                double horiz = Div(rise, Math.Tan(Py.Radians(F(design, "brace_angle_deg"))));
                double target = (Eq(design["truss"], "warren") || Eq(design["truss"], "warren_verticals")) ? 2.0 * horiz : horiz;
                n = target > TOL ? Math.Max(1L, IntFromFloat(Py.Round(run / target))) : 1L;
            }
            else
            {
                n = Math.Max(1L, IntFromFloat(Py.Round(Div(run, F(design, "panel_length_m")))));
            }
            double L = run / n;
            // the plan bays run between the side frames' end nodes (the post
            // centrelines), so the cross beams land on the brace connection points -
            // every node when the bays follow the panels
            double d0 = r0, d1 = r1;
            if (d1 - d0 <= TOL)
                throw new ValueError("the posts are too close together for a deck");
            object planBays = design["plan_bays"];
            long bays = Py.Truthy(planBays) ? Whole(planBays) : n;
            double B = (d1 - d0) / bays;
            var lay = new SpanLayout();
            lay.S0 = s0;
            lay.S1 = s1;
            lay.N = Items(n + 1) - 1;
            lay.L = L;
            lay.Total = total;
            lay.Points = new List<double>();
            for (long i = 0; i < n + 1; i++) lay.Points.Add(r0 + L * i);
            lay.R0 = r0;
            lay.R1 = r1;
            lay.Run = run;
            lay.D0 = d0;
            lay.D1 = d1;
            lay.Bays = Items(bays + 1) - 1;
            lay.B = B;
            lay.Stations = new List<double>();
            for (long j = 0; j < bays + 1; j++) lay.Stations.Add(d0 + B * j);
            return lay;
        }

        /// <summary>
        /// The side diagonals' angle to the horizontal, in degrees, as laid
        /// out (the typed angle rounds to whole panels).
        /// </summary>
        public static double BraceAngle(JObj design, Frame frame)
        {
            if (Eq(design["truss"], "vierendeel"))
                return 0.0;
            SpanLayout lay = Layout(design, frame);
            double rise = Height(design, frame) - BottomChordLevel(design);
            double run = (Eq(design["truss"], "warren") || Eq(design["truss"], "warren_verticals")) ? lay.L / 2.0 : lay.L;
            if (run <= TOL)
                return 90.0;
            return Py.Degrees(Math.Atan2(rise, run));
        }

        /// <summary>
        /// _diagonal: Pratt / Howe / X diagonals in panel i (shared-node
        /// layouts) - each one from a ("bottom" or "top", s) to another.
        /// </summary>
        public static List<((string chord, double s) a, (string chord, double s) b)> Diagonal(
            string truss, int i, int n, double sA, double sB)
        {
            var res = new List<((string chord, double s) a, (string chord, double s) b)>();
            if (truss == "vierendeel")
                return res;
            if (truss == "x")
            {
                res.Add((("bottom", sA), ("top", sB)));
                res.Add((("top", sA), ("bottom", sB)));
                return res;
            }
            bool leftHalf = (i + 0.5) < n / 2.0;
            if (truss == "pratt")
            {
                if (leftHalf) res.Add((("top", sA), ("bottom", sB)));
                else res.Add((("bottom", sA), ("top", sB)));
                return res;
            }
            if (truss == "howe")
            {
                if (leftHalf) res.Add((("bottom", sA), ("top", sB)));
                else res.Add((("top", sA), ("bottom", sB)));
                return res;
            }
            return res;
        }

        /// <summary>
        /// The piece list with the variable piece at new_len (the chord's total
        /// length is fixed): the change is taken equally from the typed pieces
        /// either side of the variable one - a piece at either end of the chord
        /// has one neighbour, which takes it all. A neighbour that would drop
        /// below min_len is cut to min_len and the other side takes the rest; a
        /// longer variable piece gives the length back equally. ValueError when
        /// the neighbours cannot give enough, or new_len is below min_len.
        /// </summary>
        public static List<double?> ResizeVariable(IList<double?> piecesList, double total, double newLen,
                                                   double minLen = MIN_PIECE_M)
        {
            var lst = new List<double?>(piecesList);
            int blanks = 0;
            foreach (double? x in lst)
                if (x == null) blanks++;
            if (lst.Count < 2 || blanks != 1)
                throw new ValueError("the chord has no variable piece to resize");
            if (newLen < minLen - TOL)
                throw new ValueError(Py.Fmt("the variable piece cannot be shorter than {0:.0f} mm", minLen * 1000.0));
            int v = lst.IndexOf(null);
            double typed = 0.0;
            foreach (double? x in lst)
                if (x != null) typed += x.Value;
            double cur = total - typed;
            double delta = newLen - cur;
            var nb = new List<int>();
            foreach (int i in new[] { v - 1, v + 1 })
                if (0 <= i && i < lst.Count) nb.Add(i);
            if (delta <= TOL)
            {
                foreach (int i in nb)
                    lst[i] = lst[i].Value + -delta / nb.Count;
                return lst;
            }
            var caps = new Dictionary<int, double>();
            foreach (int i in nb) caps[i] = Max(0.0, lst[i].Value - minLen);
            double give = 0.0;
            foreach (int i in nb) give += caps[i];
            if (give < delta - TOL)
                throw new ValueError(Py.Fmt("the pieces next to it can give {0:.0f} mm at most (each kept to {1:.0f} mm), "
                                            + "not {2:.0f} mm", give * 1000.0, minLen * 1000.0, delta * 1000.0));
            if (nb.Count == 1)
            {
                lst[nb[0]] = lst[nb[0]].Value - delta;
                return lst;
            }
            int a = nb[0], b = nb[1];
            double takeA = Min(delta / 2.0, caps[a]);
            double takeB = delta - takeA;
            if (takeB > caps[b] + TOL)
            {
                takeB = caps[b];
                takeA = delta - takeB;
            }
            lst[a] = lst[a].Value - takeA;
            lst[b] = lst[b].Value - takeB;
            return lst;
        }

        /// <summary>
        /// (s_a, s_b) of a chord's pieces between s0 and s1. With a piece
        /// list the typed lengths run from the start in order and the None
        /// piece takes what is left, so it stretches and shrinks with the
        /// chord; without one, equal pieces no longer than max_len.
        /// </summary>
        public static List<(double a, double b)> PieceSpans(double s0, double s1, IList<double?> piecesList,
                                                            double maxLen = 0.0, string label = "chord")
        {
            if (piecesList == null || piecesList.Count == 0)
                return Pieces(s0, s1, maxLen);
            double total = s1 - s0;
            double typed = 0.0;
            foreach (double? v in piecesList)
                if (v != null) typed += v.Value;
            double rest = total - typed;
            if (rest <= TOL)
                throw new ValueError(Py.Fmt("the typed {0} pieces ({1:.3f} m) leave nothing for the variable piece "
                                            + "of a {2:.3f} m chord", label, typed, total));
            var spans = new List<(double a, double b)>();
            double s = s0;
            foreach (double? v in piecesList)
            {
                double step = v == null ? rest : v.Value;
                spans.Add((s, s + step));
                s += step;
            }
            spans[spans.Count - 1] = (spans[spans.Count - 1].a, s1);
            return spans;
        }

        /// <summary>
        /// A design's stored piece list as PieceSpans takes it; null when the
        /// Python would find it falsy (no list: equal pieces).
        /// </summary>
        private static List<double?> PieceList(object value)
        {
            if (!Py.Truthy(value)) return null;
            var seq = value as IEnumerable;
            if (seq == null || value is string)
                throw new InvalidCastException("unsupported operand type(s) for +: 'int' and '" + TypeName(value) + "'");
            var list = new List<double?>();
            foreach (object v in seq)
            {
                if (v == null) list.Add(null);
                else list.Add(Num(v));
            }
            return list;
        }

        /// <summary>
        /// (s_a, s_b) of equal pieces no longer than max_len between s0 and
        /// s1; one piece when max_len is 0.
        /// </summary>
        public static List<(double a, double b)> Pieces(double s0, double s1, double maxLen)
        {
            double total = s1 - s0;
            var res = new List<(double a, double b)>();
            if (maxLen <= TOL || total <= maxLen + TOL)
            {
                res.Add((s0, s1));
                return res;
            }
            long n = IntFromFloat(Math.Ceiling(total / maxLen - 1e-9));
            double L = Div(total, n);
            int count = Items(n);
            for (int k = 0; k < count; k++) res.Add((s0 + L * k, s0 + L * (k + 1)));
            return res;
        }

        /// <summary>
        /// t of every deck stiffener line, centred on the floor. By spacing:
        /// exactly stiffener_spacing_m from each other, as many as fit in the
        /// deck width with at least half a spacing to each edge, the set
        /// centred on the deck centreline (a 3.28 m deck between 3.5 m side
        /// beam centres at 0.5 m: six lines 0.5 m apart, 0.5 m in from the
        /// side beam centres). By count: stiffeners_across lines equally
        /// spaced across the deck width.
        /// </summary>
        public static List<double> StiffenerPositions(JObj design, Frame frame)
        {
            var deck = DeckExtent(design, frame);
            double tR = deck.tRight, tL = deck.tLeft;
            double width = tL - tR;
            double centre = (tL + tR) / 2.0;
            var lines = new List<double>();
            if (Eq(design["stiffener_mode"], "count"))
            {
                long k = Whole(design["stiffeners_across"]);
                int count = k > 0 ? Items(k) : 0;
                for (int m = 0; m < count; m++) lines.Add(tL - width * (m + 1) / (double)(k + 1));
                return lines;
            }
            double sp = F(design, "stiffener_spacing_m");
            if (sp <= TOL)
                return lines;
            long n = IntFromFloat(Math.Floor(width / sp + 1e-9));
            if (n < 1)
                return lines;
            int fit = Items(n);
            for (int m = 0; m < fit; m++) lines.Add(centre + sp * ((n - 1) / 2.0 - m));
            return lines;
        }

        /// <summary>
        /// (t of the left railing, t of the right railing): the typed railing
        /// width centred on the bridge centreline, else the deck edges less the
        /// inset.
        /// </summary>
        public static (double left, double right) RailingPositions(JObj design, Frame frame)
        {
            if (design["railing_width_m"] != null)
            {
                double w = F(design, "railing_width_m") / 2.0;
                return (w, -w);
            }
            var deck = DeckExtent(design, frame);
            double ins = F(design, "railing_inset_m");
            return (deck.tLeft - ins, deck.tRight + ins);
        }

        /// <summary>
        /// (d0, d1, t_right_edge, t_left_edge) of the deck. Along the span it
        /// runs to the outer faces of the posts (or deck_end_m past their
        /// centrelines when typed); across it sits inside the posts, inside
        /// the truss planes when those are inside the posts, less the
        /// clearance.
        /// </summary>
        public static (double d0, double d1, double tRight, double tLeft) DeckExtent(JObj design, Frame frame)
        {
            double half = frame.PostSize / 2.0;
            double halfT = PostHalfT(frame);
            double ext = design["deck_end_m"] != null ? F(design, "deck_end_m") : half;
            var plane = Planes(design, frame);
            double leftLimit = Min(frame.TL - halfT, plane.tl);
            double rightLimit = Max(frame.TR + halfT, plane.tr);
            double c = F(design, "deck_clearance_m");
            return (-ext, frame.Span + ext, rightLimit + c, leftLimit - c);
        }
    }
}
