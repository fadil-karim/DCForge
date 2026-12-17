using System;
using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // The members a design makes on a frame, and what the Revit side builds from
    public static partial class Bridge
    {
        /// <summary>
        /// The chord pieces between s0 and s1 the way Members asks for them:
        /// piece_spans(s0, s1, design[pieces], design[split], label) - the
        /// split length only matters when there is no piece list.
        /// </summary>
        private static List<(double a, double b)> ChordPieces(double s0, double s1, object piecesValue,
                                                             object splitValue, string label)
        {
            List<double?> list = PieceList(piecesValue);
            if (list == null || list.Count == 0)
                return Pieces(s0, s1, Num(splitValue));
            return PieceSpans(s0, s1, list, 0.0, label);
        }

        /// <summary>
        /// Every member in local coordinates: dicts with key (unique, stable
        /// across rebuilds), role, side ('L', 'R' or 'C'), i, p1, p2 as
        /// (s, t, z) with z relative to the post-base line, stype ('beam',
        /// 'brace', 'stiffener', 'railing') and zjust ('centre' or 'top' - the
        /// line is the member's top for cross beams and bracing, which sit
        /// under the floor).
        /// </summary>
        public static List<Member> Members(JObj design, Frame frame)
        {
            SpanLayout lay = Layout(design, frame);
            var plane = Planes(design, frame);
            double tl = plane.tl, tr = plane.tr;
            double zb = BottomChordLevel(design);
            double zt = Height(design, frame);
            double zd = F(design, "deck_top_offset_m");
            double zu = zd - F(design, "floor_thickness_m");        // floor underside
            double zc = zb - Max(0.0, F(design, "bottom_chord_depth_m")) / 2.0;   // the bottom chords' centre: the plan braces centre on it
            List<double> pts = lay.Points;
            int n = lay.N;
            var res = new List<Member>();

            void Add(string role, string side, int i, (double, double, double) p1, (double, double, double) p2, int sub = 0)
            {
                string key = Py.Fmt("{0}:{1}:{2}:{3}", role, side, i, sub);
                string stype = Array.IndexOf(BRACE_ROLES, role) >= 0
                    ? "brace"
                    : (Array.IndexOf(FRAMING_ROLES, role) >= 0 ? "beam" : role);
                res.Add(new Member
                {
                    Key = key, Role = role, Side = side, I = i, P1 = p1, P2 = p2,
                    Stype = stype, Zjust = Array.IndexOf(TOP_ALIGNED, role) >= 0 ? "top" : "centre",
                });
            }

            bool warren = Eq(design["truss"], "warren") || Eq(design["truss"], "warren_verticals");

            void FreeEnds(int k, int count)
            {
                // the chord's outer ends meet the posts: Revit is told not to join
                // them there, so it does not pull the chord back into the post and
                // the cutback holds (0 = start, 1 = end; splices keep their joins)
                var ends = new List<int>();
                if (k == 0) ends.Add(0);
                if (k == count - 1) ends.Add(1);
                res[res.Count - 1].FreeEnds = ends;
            }

            // the top nodes sit on the perpendicular to the sloping chords, not
            // plumb above the bottom nodes: along the span they move by
            // -(zt - zb) * sin * cos of the slope
            double g = frame.Gradient != 0.0 ? frame.Gradient : 0.0;      // "or 0.0": a negative zero reads 0.0
            double dtop = -(zt - zb) * g / (1.0 + g * g);
            foreach (var plan in new[] { ("L", tl), ("R", tr) })
            {
                string side = plan.Item1;
                double t = plan.Item2;
                var tc = ChordExtent(design, frame, "top_chord");
                var tps = ChordPieces(tc.a, tc.b, design["top_chord_pieces"], design["top_chord_split_m"], "top chord");
                for (int k = 0; k < tps.Count; k++)
                {
                    Add("top_chord", side, k, (tps[k].a, t, zt), (tps[k].b, t, zt));
                    FreeEnds(k, tps.Count);
                }
                var bc = ChordExtent(design, frame, "bottom_chord");
                var bps = ChordPieces(bc.a, bc.b, design["bottom_chord_pieces"], design["bottom_chord_split_m"], "bottom chord");
                for (int k = 0; k < bps.Count; k++)
                {
                    Add("bottom_chord", side, k, (bps[k].a, t, zb), (bps[k].b, t, zb));
                    FreeEnds(k, bps.Count);
                }
                if (Py.Truthy(design["end_posts"]))
                {
                    Add("end_post", side, 0, (lay.S0, t, zb), (lay.S0, t, zt));
                    Add("end_post", side, 1, (lay.S1, t, zb), (lay.S1, t, zt));
                }
                if (warren)
                {
                    // the drawing: bottom nodes at the panel points, top nodes at
                    // mid-panel, diagonals zigzag between them - no verticals, or
                    // one at every node; every top node is where the perpendicular
                    // to the chords meets the top chord (dtop), so the triangles are
                    // true to the slope
                    for (int i = 0; i < n; i++)
                    {
                        double mid = (pts[i] + pts[i + 1]) / 2.0;
                        Add("diagonal", side, i, (pts[i], t, zb), (mid + dtop, t, zt), 0);
                        Add("diagonal", side, i, (mid + dtop, t, zt), (pts[i + 1], t, zb), 1);
                    }
                    if (Eq(design["truss"], "warren_verticals"))
                    {
                        for (int i = 1; i < n; i++)
                            Add("vertical", side, i, (pts[i], t, zb), (pts[i] + dtop, t, zt), 0);
                        for (int i = 0; i < n; i++)
                        {
                            double mid = (pts[i] + pts[i + 1]) / 2.0;
                            Add("vertical", side, i, (mid, t, zb), (mid + dtop, t, zt), 1);
                        }
                    }
                }
                else
                {
                    for (int i = 1; i < n; i++)
                        Add("vertical", side, i, (pts[i], t, zb), (pts[i] + dtop, t, zt));

                    double Top(double s)
                    {
                        // a top node over a panel point moves by dtop, except at the
                        // two ends: there it is where the top chord meets the (plumb)
                        // post, on the post centreline
                        if (Math.Abs(s - pts[0]) <= TOL || Math.Abs(s - pts[pts.Count - 1]) <= TOL)
                            return s;
                        return s + dtop;
                    }

                    for (int i = 0; i < n; i++)
                    {
                        var diagonals = Diagonal(design["truss"] as string, i, n, pts[i], pts[i + 1]);
                        for (int sub = 0; sub < diagonals.Count; sub++)
                        {
                            var a = diagonals[sub].a;
                            var b = diagonals[sub].b;
                            double za = a.chord == "bottom" ? zb : zt;
                            double zb2 = b.chord == "bottom" ? zb : zt;
                            double sa = a.chord == "bottom" ? a.s : Top(a.s);
                            double sb = b.chord == "bottom" ? b.s : Top(b.s);
                            Add("diagonal", side, i, (sa, t, za), (sb, t, zb2), sub);
                        }
                    }
                }
            }

            // cross beams at every bay line, between the truss planes, tops on the
            // floor underside; one that falls within a post's footprint runs between
            // the posts' inner faces so it does not pass through the posts
            List<double> st = lay.Stations;
            double half = frame.PostSize / 2.0;
            double halfT = PostHalfT(frame);
            for (int j = 0; j < st.Count; j++)
            {
                double s = st[j];
                double ta, tb;
                if (Math.Abs(s) <= half + TOL || Math.Abs(s - frame.Span) <= half + TOL)
                {
                    ta = Min(tl, frame.TL - halfT);
                    tb = Max(tr, frame.TR + halfT);
                }
                else
                {
                    ta = tl;
                    tb = tr;
                }
                Add("crossbeam", "C", j, (s, ta, zu), (s, tb, zu));
                if (j == 0 || j == st.Count - 1)
                    res[res.Count - 1].TypeRole = "end_crossbeam";     // the end cross beams take their own type
            }
            // plan bracing: an X in every bay, or one diagonal at a time from side
            // beam to side beam over brace_bays bays, alternating (the drawing has
            // each diagonal over two bays, crossing the middle cross beam mid-width)
            if (Eq(design["bracing"], "x"))
            {
                for (int j = 0; j < st.Count - 1; j++)
                {
                    double sA = st[j], sB = st[j + 1];
                    if (Py.Truthy(design["split_x"]))
                    {
                        double sm = (sA + sB) / 2.0, tm = (tl + tr) / 2.0;
                        Add("bracing", "C", j, (sA, tl, zc), (sm, tm, zc), 0);
                        Add("bracing", "C", j, (sm, tm, zc), (sB, tr, zc), 1);
                        Add("bracing", "C", j, (sA, tr, zc), (sm, tm, zc), 2);
                        Add("bracing", "C", j, (sm, tm, zc), (sB, tl, zc), 3);
                    }
                    else
                    {
                        Add("bracing", "C", j, (sA, tl, zc), (sB, tr, zc), 0);
                        Add("bracing", "C", j, (sA, tr, zc), (sB, tl, zc), 1);
                    }
                }
            }
            else if (Eq(design["bracing"], "zigzag"))
            {
                long bb = Math.Max(1L, Whole(design["brace_bays"]));
                int j = 0;
                int k = 0;
                while (j < st.Count - 1)
                {
                    int j2 = (int)Math.Min(j + bb, (long)(st.Count - 1));
                    double tA = k % 2 == 0 ? tl : tr;
                    double tB = k % 2 == 0 ? tr : tl;
                    if (j2 - j > 1)
                    {
                        // always one piece per bay: a diagonal is cut at every cross
                        // beam it crosses, the pieces meeting on the cross beam
                        for (int q = j; q < j2; q++)
                        {
                            double f0 = (st[q] - st[j]) / (st[j2] - st[j]);
                            double f1 = (st[q + 1] - st[j]) / (st[j2] - st[j]);
                            Add("bracing", "C", k, (st[q], tA + (tB - tA) * f0, zc),
                                (st[q + 1], tA + (tB - tA) * f1, zc), q - j);
                        }
                    }
                    else
                    {
                        Add("bracing", "C", k, (st[j], tA, zc), (st[j2], tB, zc), 0);
                    }
                    j = j2;
                    k += 1;
                }
            }
            // mirror the plan bracing end for end and / or side for side: the
            // stations are symmetric about mid-span and the planes swap, so every
            // brace still runs cross beam to cross beam and side beam to side beam
            if (Py.Truthy(design["brace_mirror_span"]) || Py.Truthy(design["brace_mirror_across"]))
            {
                double sSum = st[0] + st[st.Count - 1], tSum = tl + tr;

                (double, double, double) Mirror((double, double, double) p)
                {
                    double s = p.Item1, t = p.Item2, z = p.Item3;
                    if (Py.Truthy(design["brace_mirror_span"])) s = sSum - s;
                    if (Py.Truthy(design["brace_mirror_across"])) t = tSum - t;
                    return (s, t, z);
                }

                foreach (Member m in res)
                {
                    if (m.Role == "bracing")
                    {
                        m.P1 = Mirror(m.P1);
                        m.P2 = Mirror(m.P2);
                    }
                }
            }
            PostEnds(design, frame, res);
            // beams along the span between consecutive cross beams, spread evenly
            // between the truss planes, tops on the floor underside like the cross beams
            object stringers = design["stringers_across"];
            if (Num(stringers) > 0)
            {
                long ks = Whole(stringers);
                for (int j = 0; j < st.Count - 1; j++)
                {
                    double sA = st[j], sB = st[j + 1];
                    for (int m = 0; m < ks; m++)
                    {
                        double t = tr + (tl - tr) * (m + 1) / (double)(ks + 1);
                        Add("stringer", "C", j, (sA, t, zu), (sB, t, zu), m);
                    }
                }
            }
            // stiffeners under the deck, along the span, between the cross beams,
            // set out across at the spacing (or count) between the side beam centres
            var deck = DeckExtent(design, frame);
            double d0 = deck.d0, d1 = deck.d1;
            List<double> lines = StiffenerPositions(design, frame);
            if (lines.Count > 0)
            {
                double gap = F(design, "stiffener_gap_m");
                for (int j = 0; j < st.Count - 1; j++)
                {
                    double sA = st[j] + gap, sB = st[j + 1] - gap;
                    if (sB - sA <= TOL)
                        continue;
                    for (int m = 0; m < lines.Count; m++)
                        Add("stiffener", "C", j, (sA, lines[m], zu), (sB, lines[m], zu), m);
                }
            }
            // railings along the deck edges
            var types = design["types"] as IDictionary<string, object>;
            if (types == null)
                throw new InvalidCastException("'" + TypeName(design["types"]) + "' object has no attribute 'get'");
            object railing;
            types.TryGetValue("railing", out railing);
            if (Py.Truthy(railing) && !Eq(railing, "none"))
            {
                var rails = RailingPositions(design, frame);
                Add("railing", "L", 0, (d0, rails.left, zd), (d1, rails.left, zd));
                Add("railing", "R", 0, (d0, rails.right, zd), (d1, rails.right, zd));
            }
            return res;
        }

        /// <summary>
        /// _box_exit: the fraction along p -> q where the line leaves the
        /// rectangle of half sides reach (along the span) and reach_t (across,
        /// reach when not given) round (sc, tc) in plan (p inside it).
        /// </summary>
        public static double BoxExit((double, double, double) p, (double, double, double) q, double sc, double tc,
                                     double reach, double? reachT = null)
        {
            double f = 1.0;
            for (int k = 0; k < 2; k++)
            {
                double centre = k == 0 ? sc : tc;
                double pk = k == 0 ? p.Item1 : p.Item2;
                double qk = k == 0 ? q.Item1 : q.Item2;
                double d = qk - pk;
                if (Math.Abs(d) <= TOL)
                    continue;
                double r = (k == 0 || reachT == null) ? reach : reachT.Value;
                double lim = centre + (d > 0 ? r : -r);
                f = Min(f, (lim - pk) / d);
            }
            return Max(0.0, Min(f, 0.9));
        }

        /// <summary>
        /// Brace ends on a post - the end diagonals at the nodes on the post
        /// centrelines (the chords' intersections with the posts), the plan
        /// bracing at the end cross beams: the line stays on the node like every
        /// other diagonal, so every triangle is the same, and the member itself
        /// stops the end clearance short of the post faces: "end_cuts" lists
        /// [end, fraction of the line cut off at that end] (Revit: a negative
        /// start / end extension); "free_ends" keeps Revit from joining the end
        /// to the post and moving it. Changes the members in place and returns
        /// the same list.
        /// </summary>
        public static List<Member> PostEnds(JObj design, Frame frame, List<Member> mems)
        {
            double half = frame.PostSize / 2.0;
            double halfT = PostHalfT(frame);
            double clr = Max(0.0, F(design, "brace_end_offset_m"));
            var posts = new[]
            {
                (0.0, frame.TL), (0.0, frame.TR),
                (frame.Span, frame.TL), (frame.Span, frame.TR),
            };
            foreach (Member m in mems)
            {
                if (m.Role != "diagonal" && m.Role != "bracing")
                    continue;
                var ends = new List<int>();
                var cuts = new List<(int end, double f)>();
                for (int e = 0; e < 2; e++)
                {
                    var p = e == 0 ? m.P1 : m.P2;
                    var q = e == 0 ? m.P2 : m.P1;
                    foreach (var post in posts)
                    {
                        double sc = post.Item1, tc = post.Item2;
                        if (Math.Abs(p.Item1 - sc) <= half + TOL && Math.Abs(p.Item2 - tc) <= halfT + TOL)
                        {
                            ends.Add(e);
                            double f = BoxExit(p, q, sc, tc, half + clr, halfT + clr);
                            if (f > TOL)
                                cuts.Add((e, f));
                            break;
                        }
                    }
                }
                if (ends.Count > 0)
                    m.FreeEnds = ends;
                if (cuts.Count > 0)
                    m.EndCuts = cuts;
                else if (m.EndCuts != null)
                    m.EndCuts = null;
            }
            return mems;
        }

        /// <summary>(p1, p2) of the member as built: the line less its end cuts.</summary>
        public static ((double, double, double) a, (double, double, double) b) CutPoints(Member m)
        {
            var p1 = m.P1;
            var p2 = m.P2;
            var a = p1;
            var b = p2;
            if (m.EndCuts != null)
            {
                foreach (var cut in m.EndCuts)
                {
                    double f = cut.f;
                    if (cut.end == 0)
                    {
                        a = (p1.Item1 + (p2.Item1 - p1.Item1) * f,
                             p1.Item2 + (p2.Item2 - p1.Item2) * f,
                             p1.Item3 + (p2.Item3 - p1.Item3) * f);
                    }
                    else
                    {
                        b = (p2.Item1 + (p1.Item1 - p2.Item1) * f,
                             p2.Item2 + (p1.Item2 - p2.Item2) * f,
                             p2.Item3 + (p1.Item3 - p2.Item3) * f);
                    }
                }
            }
            return (a, b);
        }

        /// <summary>The role whose family type the member is placed with.</summary>
        public static string TypeRole(Member m)
        {
            return string.IsNullOrEmpty(m.TypeRole) ? m.Role : m.TypeRole;
        }

        /// <summary>
        /// The four corners of the deck in local (s, t) - start left, end
        /// left, end right, start right.
        /// </summary>
        public static List<(double s, double t)> DeckProfile(JObj design, Frame frame)
        {
            var deck = DeckExtent(design, frame);
            return new List<(double s, double t)>
            {
                (deck.d0, deck.tLeft), (deck.d1, deck.tLeft), (deck.d1, deck.tRight), (deck.d0, deck.tRight),
            };
        }

        private static RoleTotal TotalOf(Dictionary<string, RoleTotal> totals, string role)
        {
            RoleTotal r;
            if (!totals.TryGetValue(role, out r))
            {
                r = new RoleTotal();
                totals[role] = r;
            }
            return r;
        }

        /// <summary>Counts and lengths for the page and the report.</summary>
        public static SummaryInfo Summary(JObj design, Frame frame, IList<Member> mems = null)
        {
            if (mems == null) mems = Members(design, frame);
            SpanLayout lay = Layout(design, frame);
            var byRole = new Dictionary<string, RoleTotal>();
            var byType = new Dictionary<string, RoleTotal>();
            double steel = 0.0;
            foreach (Member m in mems)
            {
                // (a - b) ** 2 is the runtime's pow in Python too, summed x, y, z
                double squares = 0.0;
                squares += Math.Pow(m.P1.Item1 - m.P2.Item1, 2.0);
                squares += Math.Pow(m.P1.Item2 - m.P2.Item2, 2.0);
                squares += Math.Pow(m.P1.Item3 - m.P2.Item3, 2.0);
                double d = Math.Sqrt(squares);
                RoleTotal r = TotalOf(byRole, m.Role);
                RoleTotal q = TotalOf(byType, TypeRole(m));
                q.Count += 1;
                q.LengthM += d;
                r.Count += 1;
                r.LengthM += d;
                if (Array.IndexOf(FRAMING_ROLES, m.Role) >= 0)
                    steel += d;
            }
            var deck = DeckExtent(design, frame);
            double d0 = deck.d0, d1 = deck.d1, tR = deck.tRight, tL = deck.tLeft;
            var info = new SummaryInfo();
            info.SpanM = frame.Span;
            info.Panels = lay.N;
            info.PanelLengthM = lay.L;
            info.BraceAngleDeg = BraceAngle(design, frame);
            info.TrussLengthM = lay.Total;
            info.Bays = lay.Bays;
            info.BayLengthM = lay.B;
            info.Members = mems.Count;
            info.SteelLengthM = steel;
            info.ByRole = byRole;
            info.ByType = byType;
            info.DeckLengthM = d1 - d0;
            info.DeckWidthM = tL - tR;
            info.DeckAreaM2 = (d1 - d0) * (tL - tR);
            info.HeightM = Height(design, frame);
            info.TrussHeightM = TrussHeight(design, frame);
            return info;
        }

        /// <summary>
        /// The members with p1 / p2 in model coordinates (metres), the typed
        /// end levels applied.
        /// </summary>
        public static List<Member> WorldMembers(JObj design, Frame frame, double sharedElevM = 0.0)
        {
            Frame f = EffectiveFrame(design, frame, sharedElevM);
            double g = f.Gradient;
            double ux = f.U.x, uy = f.U.y;
            double n = Math.Sqrt(1.0 + g * g);
            (double, double, double) up = (-g * ux / n, -g * uy / n, 1.0 / n);       // the floor's normal in the model
            var res = new List<Member>();
            foreach (Member m in Members(design, f))
            {
                Member w = m.Copy();
                w.P1 = ToWorld(f, m.P1.Item1, m.P1.Item2, m.P1.Item3);
                w.P2 = ToWorld(f, m.P2.Item1, m.P2.Item2, m.P2.Item3);
                if (m.Role == "crossbeam")
                {
                    // a cross beam runs across the fall: its section rolls about its
                    // own axis by the slope so its top lies on the floor underside
                    // (positive for a member running from the left plane to the right,
                    // the right-hand rule about its axis; the Revit side checks)
                    w.Roll = Math.Atan(g);
                    w.Up = up;
                }
                res.Add(w);
            }
            return res;
        }

        /// <summary>
        /// The deck for the Revit side: corners (x, y), the slope arrow from
        /// the deck start to the deck end (x, y), the deck top z at the arrow's
        /// tail, the slope ratio, the thickness and the length.
        /// </summary>
        public static Deck WorldDeck(JObj design, Frame frame, double sharedElevM = 0.0)
        {
            Frame f = EffectiveFrame(design, frame, sharedElevM);
            var corners = new List<(double x, double y)>();
            foreach (var st in DeckProfile(design, f))
            {
                var w = ToWorld(f, st.s, st.t);
                corners.Add((w.x, w.y));
            }
            var extent = DeckExtent(design, f);
            double d0 = extent.d0, d1 = extent.d1;
            var deck = new Deck();
            deck.Corners = corners;
            var tail = ToWorld(f, d0, 0.0);
            deck.Tail = (tail.x, tail.y);
            var head = ToWorld(f, d1, 0.0);
            deck.Head = (head.x, head.y);
            deck.TailTopZ = BaseZ(f, d0) + F(design, "deck_top_offset_m");
            deck.Slope = f.Gradient;
            deck.ThicknessM = F(design, "floor_thickness_m");
            deck.LengthM = d1 - d0;
            return deck;
        }
    }
}
