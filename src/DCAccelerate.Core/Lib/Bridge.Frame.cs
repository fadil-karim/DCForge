using System;
using System.Collections;
using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // 1. The frame: four posts -> span, width, levels, height
    public static partial class Bridge
    {
        /// <summary>_mean: sum(vals) / float(len(vals)), summed from the left as Python's sum does.</summary>
        public static double Mean(IEnumerable<double> vals)
        {
            double total = 0.0;
            int n = 0;
            foreach (double v in vals)
            {
                total += v;
                n++;
            }
            if (n == 0) throw new DivideByZeroException("float division by zero");
            return total / (double)n;
        }

        /// <summary>p[key] for p in posts, as numbers.</summary>
        private static IEnumerable<double> Of(IEnumerable<JObj> posts, string key)
        {
            foreach (JObj p in posts) yield return Num(p[key]);
        }

        /// <summary>list(start_pair) + list(end_pair)</summary>
        private static List<JObj> Both(IList<JObj> startPair, IList<JObj> endPair)
        {
            var posts = new List<JObj>(startPair);
            posts.AddRange(endPair);
            return posts;
        }

        /// <summary>all(p.get("section") for p in posts)</summary>
        private static bool AllMeasured(IEnumerable<JObj> posts)
        {
            foreach (JObj p in posts)
                if (!Py.Truthy(p.Get("section"))) return false;
            return true;
        }

        /// <summary>
        /// The frame from the two pairs of posts. Each post is a dict with x,
        /// y (metres, at its base), z_bottom, z_top and size_m (its plan size).
        ///
        /// origin is the start pair's midpoint, u runs to the end pair's
        /// midpoint, v is across (left positive); tL / tR are the centreline
        /// offsets of the left and right posts (averaged over both ends),
        /// post_size the mean plan size, z0 / z1 the post-base levels at the
        /// two ends, post_height the mean post length. ValueError when a pair
        /// is not one post each side, or the two pairs coincide.
        /// </summary>
        public static Frame FrameFromPosts(IList<JObj> startPair, IList<JObj> endPair)
        {
            if (startPair.Count != 2 || endPair.Count != 2)
                throw new ValueError("each end needs exactly two posts");
            double sx = Mean(Of(startPair, "x")), sy = Mean(Of(startPair, "y"));
            double ex = Mean(Of(endPair, "x")), ey = Mean(Of(endPair, "y"));
            double dx = ex - sx, dy = ey - sy;
            double span = Py.Hypot(dx, dy);
            if (span <= TOL)
                throw new ValueError("the start posts and the end posts are at the same place");
            double ux = dx / span, uy = dy / span;
            double vx = -uy, vy = ux;

            var lefts = new List<double>();
            var rights = new List<double>();
            foreach (IList<JObj> pair in new[] { startPair, endPair })
            {
                double a = (Num(pair[0]["x"]) - sx) * vx + (Num(pair[0]["y"]) - sy) * vy;
                double b = (Num(pair[1]["x"]) - sx) * vx + (Num(pair[1]["y"]) - sy) * vy;
                double lo = a, hi = b;      // sorted()
                if (b < a) { lo = b; hi = a; }
                if (hi - lo <= TOL)
                    throw new ValueError("the two posts of a pair sit on the same side");
                rights.Add(lo);
                lefts.Add(hi);
            }
            var size = PostSizes(startPair, endPair, (ux, uy), (vx, vy));
            List<JObj> posts = Both(startPair, endPair);
            bool measured = AllMeasured(posts);
            var f = new Frame();
            f.Origin = (sx, sy);
            f.U = (ux, uy);
            f.V = (vx, vy);
            f.Span = span;
            f.Angle = Math.Atan2(uy, ux);
            f.TL = Mean(lefts);
            f.TR = Mean(rights);
            f.PostSize = size.sizeS;
            f.PostSizeT = size.sizeT;
            f.PostFrom = measured ? "geometry" : "parameters";
            f.Z0 = Mean(Of(startPair, "z_bottom"));
            f.Z1 = Mean(Of(endPair, "z_bottom"));
            var lengths = new List<double>();
            foreach (JObj p in posts) lengths.Add(Num(p["z_top"]) - Num(p["z_bottom"]));
            f.PostHeight = Mean(lengths);
            f.Gradient = (Mean(Of(endPair, "z_bottom")) - Mean(Of(startPair, "z_bottom"))) / span;
            return f;
        }

        /// <summary>x, y = pt: one point of a measured section.</summary>
        private static (double x, double y) SectionPoint(object pt)
        {
            if (pt is ValueTuple<double, double>) return (ValueTuple<double, double>)pt;
            var seq = pt as IEnumerable;
            if (seq == null || pt is string)
                throw new InvalidCastException("'" + TypeName(pt) + "' object is not iterable");
            var items = new List<object>();
            foreach (object x in seq) items.Add(x);
            if (items.Count > 2) throw new ValueError("too many values to unpack");
            if (items.Count < 2)
                throw new ValueError(Py.Fmt("need more than {0} value{1} to unpack", items.Count, items.Count == 1 ? "" : "s"));
            return (Num(items[0]), Num(items[1]));
        }

        /// <summary>
        /// _reach: how far the post's measured section reaches from its centre
        /// in direction d (a unit vector), or None when it has no section.
        /// </summary>
        public static double? Reach(JObj p, (double x, double y) d)
        {
            object pts = p.Get("section");
            if (!Py.Truthy(pts)) return null;
            var seq = pts as IEnumerable;
            if (seq == null || pts is string)
                throw new InvalidCastException("'" + TypeName(pts) + "' object is not iterable");
            bool any = false;
            double best = 0.0;
            foreach (object pt in seq)
            {
                var xy = SectionPoint(pt);
                double r = (xy.x - Num(p["x"])) * d.x + (xy.y - Num(p["y"])) * d.y;
                if (!any || r > best) best = r;      // max(): the first of the largest
                any = true;
            }
            if (!any) throw new ValueError("max() arg is an empty sequence");
            return best;
        }

        /// <summary>
        /// (along the span, across) post sizes: twice the mean reach of the
        /// posts' measured sections to their inner faces - towards the other
        /// pair along the span, towards the bridge centreline across - when
        /// every post has a section (read from its geometry); else the mean of
        /// their size_m both ways (from the type's parameters).
        /// </summary>
        public static (double sizeS, double sizeT) PostSizes(IList<JObj> startPair, IList<JObj> endPair,
                                                            (double x, double y) u, (double x, double y) v)
        {
            List<JObj> posts = Both(startPair, endPair);
            if (AllMeasured(posts))
            {
                double midX = Mean(Of(posts, "x")), midY = Mean(Of(posts, "y"));
                var along = new List<double>();
                var across = new List<double>();
                foreach (JObj p in startPair) along.Add(Reach(p, u).Value);
                foreach (JObj p in endPair) along.Add(Reach(p, (-u.x, -u.y)).Value);
                foreach (JObj p in posts)
                {
                    double side = (Num(p["x"]) - midX) * v.x + (Num(p["y"]) - midY) * v.y;
                    across.Add(Reach(p, side > 0 ? (-v.x, -v.y) : v).Value);
                }
                bool any = false;
                double least = 0.0;      // min(along + across): the first of the smallest
                foreach (List<double> list in new[] { along, across })
                {
                    foreach (double r in list)
                    {
                        if (!any || r < least) least = r;
                        any = true;
                    }
                }
                if (least > 0.005)
                    return (2.0 * Mean(along), 2.0 * Mean(across));
            }
            var sizes = new List<double>();
            foreach (JObj p in posts)
            {
                object size;
                sizes.Add(p.TryGetValue("size_m", out size) ? Num(size) : 0.2);
            }
            double s = Mean(sizes);
            return (s, s);
        }

        /// <summary>
        /// How far (metres) a typed chord extension runs the chords past the
        /// posts' inner faces - from the design alone, whatever Revit gives;
        /// 0 when the chords stop at or short of the faces.
        /// </summary>
        public static double ChordIntoPosts(JObj design, Frame frame)
        {
            if (design.Get("chord_extension_m") == null)
                return 0.0;
            double half = frame.PostSize / 2.0;
            double worst = 0.0;
            foreach (string role in new[] { "bottom_chord", "top_chord" })
            {
                var ab = ChordExtent(design, frame, role);
                worst = Max(Max(worst, half - ab.a), ab.b - (frame.Span - half));
            }
            return worst > 1e-4 ? worst : 0.0;
        }

        /// <summary>
        /// Half the posts' size across the bridge (their inner faces from
        /// their centres); the size along the span when not measured apart.
        /// </summary>
        public static double PostHalfT(Frame frame)
        {
            return (frame.PostSizeT != 0.0 ? frame.PostSizeT : frame.PostSize) / 2.0;
        }

        /// <summary>
        /// A frame from two plain points (x, y, z) - for tests and for
        /// designs that have no posts: posts are imagined width apart.
        /// </summary>
        public static Frame FrameFromPoints((double x, double y, double z) start, (double x, double y, double z) end,
                                            double width = 3.0, double postSize = 0.2, double height = 1.8)
        {
            double half = width / 2.0;
            Func<double, double, double, double, JObj> mk = (x, y, z, t) => new JObj
            {
                { "x", x - Div(t * (end.y - start.y), Py.Hypot(end.x - start.x, end.y - start.y)) },
                { "y", y + Div(t * (end.x - start.x), Py.Hypot(end.x - start.x, end.y - start.y)) },
                { "z_bottom", z }, { "z_top", z + height }, { "size_m", postSize },
            };
            return FrameFromPosts(
                new List<JObj> { mk(start.x, start.y, start.z, half), mk(start.x, start.y, start.z, -half) },
                new List<JObj> { mk(end.x, end.y, end.z, half), mk(end.x, end.y, end.z, -half) });
        }

        /// <summary>
        /// The frame with the design's typed end levels applied. A typed
        /// level is the survey level of the FLOOR TOP at that end of the deck -
        /// at the deck's end edge, which is at the posts' outer faces by default,
        /// where a level is taken - so the floor comes out at exactly the typed
        /// figures there; z = level - shared_elev_m - deck top offset, carried
        /// back to the post centreline along the slope. A blank end keeps the
        /// post base at its centreline. The other keys are untouched.
        /// </summary>
        public static Frame EffectiveFrame(JObj design, Frame frame, double sharedElevM = 0.0)
        {
            Frame f = frame.Copy();
            double span = f.Span;
            double half = f.PostSize / 2.0;
            double ext = design.Get("deck_end_m") != null ? F(design, "deck_end_m") : half;
            double d0 = -ext, d1 = span + ext;
            object offset = design.Get("deck_top_offset_m");
            double top = Py.Truthy(offset) ? PyFloat(offset) : 0.0;
            double? t0 = null, t1 = null;
            if (design.Get("level_start_m") != null) t0 = PyFloat(design["level_start_m"]) - sharedElevM - top;
            if (design.Get("level_end_m") != null) t1 = PyFloat(design["level_end_m"]) - sharedElevM - top;
            if (t0 != null && t1 != null)
            {
                double g = Math.Abs(d1 - d0) > TOL ? (t1.Value - t0.Value) / (d1 - d0) : 0.0;
                f.Z0 = t0.Value - g * d0;
                f.Z1 = f.Z0 + g * span;
            }
            else if (t0 != null)
            {
                double g = Math.Abs(span - d0) > TOL ? (f.Z1 - t0.Value) / (span - d0) : 0.0;
                f.Z0 = t0.Value - g * d0;
            }
            else if (t1 != null)
            {
                double g = Math.Abs(d1) > TOL ? (t1.Value - f.Z0) / d1 : 0.0;
                f.Z1 = f.Z0 + g * span;
            }
            f.Gradient = span != 0.0 ? (f.Z1 - f.Z0) / span : 0.0;
            return f;
        }

        /// <summary>
        /// zb: the bottom chords' top of steel above the post base. Typed, or
        /// derived so the chords' centre sits at the cross beams' centre - the
        /// cross beams hang from the floor underside, so the side beams move
        /// to suit them: zb = underside - cross beam depth / 2 + chord depth / 2.
        /// </summary>
        public static double BottomChordLevel(JObj design)
        {
            if (design["bottom_chord_offset_m"] != null)
                return F(design, "bottom_chord_offset_m");
            double zu = F(design, "deck_top_offset_m") - F(design, "floor_thickness_m");
            return zu - Max(0.0, F(design, "crossbeam_depth_m")) / 2.0 + Max(0.0, F(design, "bottom_chord_depth_m")) / 2.0;
        }

        /// <summary>
        /// (t of the left truss plane, t of the right truss plane): always the
        /// posts' centre points, so the side frames line up with the original
        /// four posts whatever an older design file says.
        /// </summary>
        public static (double tl, double tr) Planes(JObj design, Frame frame)
        {
            return (frame.TL, frame.TR);
        }

        /// <summary>
        /// zt: the top chord line (its top of steel) above the post base. A
        /// typed height is the truss height from the bottom chord line, so the
        /// whole frame builds up from wherever the bottom chords sit; blank puts
        /// the top chord at the post top.
        /// </summary>
        public static double Height(JObj design, Frame frame)
        {
            if (design["height_m"] == null)
                return frame.PostHeight;
            return BottomChordLevel(design) + F(design, "height_m");
        }

        /// <summary>Bottom chord line to top chord line.</summary>
        public static double TrussHeight(JObj design, Frame frame)
        {
            return Height(design, frame) - BottomChordLevel(design);
        }

        /// <summary>Model z of the post-base line at station s (extrapolates).</summary>
        public static double BaseZ(Frame frame, double s)
        {
            return frame.Z0 + frame.Gradient * s;
        }

        /// <summary>(x, y, z) in the model for local (s, t, z relative to the base line).</summary>
        public static (double x, double y, double z) ToWorld(Frame frame, double s, double t, double zRel = 0.0)
        {
            double ox = frame.Origin.x, oy = frame.Origin.y;
            double ux = frame.U.x, uy = frame.U.y;
            double vx = frame.V.x, vy = frame.V.y;
            return (ox + ux * s + vx * t, oy + uy * s + vy * t, BaseZ(frame, s) + zRel);
        }
    }
}
