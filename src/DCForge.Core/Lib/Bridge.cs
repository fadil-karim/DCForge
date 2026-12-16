using System;
using System.Collections;
using System.Collections.Generic;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// Bridge Builder - the pure part (no Revit): the design of a steel truss
    /// footbridge between two pairs of posts, the members it makes, the frame
    /// that puts them in the model, what an update must change, and the
    /// tracking registry (port of lib/pymep_bridge.py).
    ///
    /// A bridge runs between a START pair and an END pair of posts - vertical
    /// structural framing (or columns) already in the model, two at each end,
    /// one each side. The posts give everything the frame needs: the span
    /// (between the pair midpoints), the width (between the left and the right
    /// post), the deck level at each end (the post bases) and the default truss
    /// height (the post length). The deck is a sloped floor fitted inside the
    /// four posts; two trusses carry the chords, verticals and diagonals in
    /// planes set against the posts (outside faces by default); cross beams
    /// join the trusses under the deck with their tops on the floor underside,
    /// plan bracing crosses every bay, stiffeners run under the deck between
    /// the cross beams, and railings follow the deck edges.
    ///
    /// Local coordinates: s along the span from the start pair's midpoint
    /// (metres), t across (left positive), z relative to the post BASE line at
    /// that s - the base line follows the two post-base levels linearly.
    /// ToWorld turns (s, t, z) into model coordinates.
    ///
    /// Everything here is metres; the Revit side converts to feet.
    ///
    /// What the Python keeps in dicts that go to JSON stays JSON here: a
    /// design, a source, a post, a registry and its records are JObj / JArr
    /// with the Python keys. The dicts that never reach a file are small
    /// classes: Frame, SpanLayout, Member, SummaryInfo, Deck, MemberDiff,
    /// DeckMove.
    /// </summary>
    public static partial class Bridge
    {
        public static readonly (string key, string label)[] TRUSSES =
        {
            ("warren", "Warren - top nodes at mid-panel, no verticals (as the drawing)"),
            ("warren_verticals", "Warren with verticals at every node"),
            ("pratt", "Pratt (diagonals lean to the centre)"),
            ("howe", "Howe (diagonals lean to the ends)"),
            ("x", "X braced (both diagonals)"),
            ("vierendeel", "Vierendeel (verticals only)"),
        };

        public static readonly (string key, string label)[] BRACINGS =
        {
            ("zigzag", "one diagonal at a time, alternating, each over brace_bays bays (as the drawing)"),
            ("x", "X in every bay"),
            ("none", "none"),
        };

        /// <summary>Where a chord's ends stop at the posts, top and bottom chords each.</summary>
        public static readonly (string key, string label)[] CHORD_ENDS =
        {
            ("face", "the post face (the near side of the steel, less the cutback)"),
            ("centre", "the post centre (the middle of the post)"),
            ("outer", "the far face (the end of the post)"),
        };

        public static readonly (string key, string label)[] PLANES =
        {
            ("outside", "the outside faces of the posts"),
            ("centre", "the post centrelines"),
            ("inside", "the inside faces of the posts"),
        };

        public static readonly string[] FRAMING_ROLES =
        {
            "top_chord", "bottom_chord", "end_post", "vertical", "diagonal", "crossbeam", "bracing", "stringer",
        };

        public static readonly string[] ROLES =
        {
            "top_chord", "bottom_chord", "end_post", "vertical", "diagonal", "crossbeam", "bracing", "stringer",
            "stiffener", "railing",
        };

        /// <summary>
        /// A member placed with another role's type: the two end cross beams (on
        /// the post centrelines) take "end_crossbeam" - the cross beam type when unset.
        /// </summary>
        public static readonly Dictionary<string, string> TYPE_ROLES = new Dictionary<string, string>
        {
            { "end_crossbeam", "crossbeam" },
        };

        public static readonly string[] TABLE_ROLES =
        {
            "top_chord", "bottom_chord", "end_post", "vertical", "diagonal", "end_crossbeam",
            "crossbeam", "bracing", "stringer", "stiffener", "railing",
        };

        public static readonly Dictionary<string, string> ROLE_LABELS = new Dictionary<string, string>
        {
            { "top_chord", "Top chord" }, { "bottom_chord", "Bottom chord" },
            { "end_post", "End post" }, { "vertical", "Vertical" },
            { "diagonal", "Diagonal" }, { "crossbeam", "Cross beam" }, { "end_crossbeam", "End cross beam" },
            { "bracing", "Plan bracing" },
            { "stringer", "Beam between cross beams" }, { "stiffener", "Deck stiffener" }, { "railing", "Railing" },
        };

        /// <summary>Placed as braces, the rest as beams.</summary>
        public static readonly string[] BRACE_ROLES = { "diagonal", "bracing" };

        /// <summary>The member's top sits on the line: the floor underside, or the chord levels as top of steel.</summary>
        public static readonly string[] TOP_ALIGNED = { "crossbeam", "stringer", "top_chord", "bottom_chord" };

        /// <summary>
        /// The design defaults, with the Python keys. Whole numbers are long, as
        /// everywhere in a JObj.
        /// </summary>
        public static readonly JObj DEFAULTS = new JObj
        {
            { "truss", "warren" },
            { "panel_mode", "length" },          // "length": aim for panel_length_m; "count": panels; "angle": from brace_angle_deg
            { "brace_angle_deg", 55.0 },         // the side diagonals' angle to the horizontal, in angle mode
            { "panel_length_m", 2.5 },
            { "panels", 9L },
            { "height_m", null },                // truss height, bottom chord line to top chord line; None = top chord at the post top
            { "level_start_m", null },           // deck datum at the start as a SHARED elevation; None = post base
            { "level_end_m", null },             // same at the end
            { "truss_plane", "centre" },         // the side frames on the posts' centre points
            { "bottom_chord_offset_m", null },   // bottom chord top of steel above the post base; None = the chords' centre at the cross beams' centre
            { "bottom_chord_cutback_m", 0.01 },  // the bottom chords stop this short of each end (the post faces) - a fit-up gap
            { "top_chord_cutback_m", 0.01 },     // the top chords likewise
            { "top_chord_end", "face" },         // where the top chords stop at the posts: "face", "centre" or "outer" (see CHORD_ENDS)
            { "bottom_chord_end", "face" },      // the same for the bottom chords
            { "crossbeam_depth_m", 0.0 },        // replaced by the cross beam type's section depth
            { "top_chord_split_m", 0.0 },        // longest top chord piece; 0 = one piece
            { "bottom_chord_split_m", 0.0 },     // longest bottom chord piece; 0 = one piece
            { "top_chord_pieces", new JArr() },  // typed piece lengths from the start, None = the variable
            { "bottom_chord_pieces", new JArr() },   // piece that takes the rest; [] = one piece (then *_split_m)
            { "chord_extension_m", null },       // chords run this far past the post centrelines; None = outer face
            { "brace_end_offset_m", 0.15 },      // the end diagonals (and plan braces) stop this short of the post faces; their lines still end on the post centrelines
            { "end_posts", false },              // the posts are already there
            { "deck_top_offset_m", 0.0 },        // deck top relative to the post base
            { "deck_end_m", null },              // deck end past the post centrelines; None = the outer face
            { "deck_clearance_m", 0.01 },        // gap between the deck edges and the posts / truss planes
            { "floor_thickness_m", 0.006 },      // replaced by the chosen floor type's thickness
            { "bottom_chord_depth_m", 0.0 },     // replaced by the bottom chord type's section depth; the plan braces centre on the chord centre
            { "plan_bays", null },               // cross beam bays along the deck; None = one per truss panel
            { "bracing", "zigzag" },
            { "brace_bays", 2L },                // bays each zigzag diagonal spans (2: side beam to side beam over two bays)
            { "split_x", true },                 // an X split at its centre (long diagonals are always cut at the cross beams)
            { "brace_mirror_span", false },      // plan bracing mirrored end for end (about mid-span)
            { "brace_mirror_across", false },    // plan bracing mirrored side for side (about the centreline)
            { "stiffener_mode", "spacing" },     // "spacing": lines at stiffener_spacing_m; "count": stiffeners_across lines
            { "stiffener_spacing_m", 0.5 },      // between the side beam centres (the truss planes), first and last included
            { "stiffeners_across", 1L },         // stiffener lines per bay across the deck in count mode; 0 = none
            { "stringers_across", 0L },          // beams along the span between the cross beams, per bay; 0 = none
            { "stiffener_gap_m", 0.1 },          // stiffener end gap to the cross beams
            { "railing_inset_m", 0.1 },          // railing path inside the deck edge when no width is typed; type "none" = none
            { "railing_width_m", null },         // railing to railing, centred on the bridge centreline; None = deck less the inset
            { "types", new JObj() },             // role -> type id (text); "floor", "stiffener", "railing", "end_crossbeam" too
            { "level", null },                   // level id the floor and beams reference
        };

        public const double TOL = 1e-6;

        /// <summary>
        /// Bumped when the same design and posts give different members than
        /// before, or when built bridges need redrawing (2: the side frames' end
        /// nodes on the post centrelines, the end clearance cutting the end
        /// diagonals back; 3: updates check every member, putting back any a
        /// Revit join dragged off its node; 4: the posts' centres and faces from
        /// their measured sections, so the chords stop at the real post faces;
        /// 5: each chord's own end at the posts, and every member checked again
        /// after the post tops are set); a bridge built under an older layout is
        /// offered for an update.
        /// </summary>
        public const int LAYOUT_VERSION = 5;

        /// <summary>The shortest a chord piece is cut to when the variable piece is resized.</summary>
        public const double MIN_PIECE_M = 0.5;

        /// <summary>_SHAPE_KEYS: the deck does not care about the post height.</summary>
        public static readonly string[] SHAPE_KEYS = { "span", "tL", "tR", "post_size", "post_size_t" };

        public static readonly string[] FRAME_KEYS =
        {
            "z0", "z1", "span", "angle", "tL", "tR", "post_size", "post_size_t", "post_height",
        };

        /// <summary>The values Build / Update read from the model's types into a design.</summary>
        public static readonly string[] INJECTED_KEYS = { "floor_thickness_m", "bottom_chord_depth_m", "crossbeam_depth_m" };

        public const string PLACEHOLDER = "/*__BRIDGE_DATA__*/null";

        // =================================================================
        // the records the Python keeps in plain dicts (never written to a file)
        // =================================================================

        /// <summary>
        /// The frame dict: origin is the start pair's midpoint, u runs to the
        /// end pair's midpoint, v is across (left positive); tL / tR are the
        /// centreline offsets of the left and right posts, post_size /
        /// post_size_t the posts' plan sizes along the span and across, z0 / z1
        /// the post-base levels at the two ends. A key the Python dict would not
        /// have reads 0.0 here (PostFrom: null).
        /// </summary>
        public sealed class Frame
        {
            /// <summary>"origin"</summary>
            public (double x, double y) Origin;
            /// <summary>"u"</summary>
            public (double x, double y) U;
            /// <summary>"v"</summary>
            public (double x, double y) V;
            /// <summary>"span"</summary>
            public double Span;
            /// <summary>"angle"</summary>
            public double Angle;
            /// <summary>"tL"</summary>
            public double TL;
            /// <summary>"tR"</summary>
            public double TR;
            /// <summary>"post_size"</summary>
            public double PostSize;
            /// <summary>"post_size_t" (0.0 = not measured apart: PostHalfT falls back on PostSize)</summary>
            public double PostSizeT;
            /// <summary>"post_from": "geometry" or "parameters"; null when the frame does not say (a recorded frame).</summary>
            public string PostFrom;
            /// <summary>"z0"</summary>
            public double Z0;
            /// <summary>"z1"</summary>
            public double Z1;
            /// <summary>"post_height"</summary>
            public double PostHeight;
            /// <summary>"gradient"</summary>
            public double Gradient;

            /// <summary>dict(frame): a copy.</summary>
            public Frame Copy()
            {
                return (Frame)MemberwiseClone();
            }

            /// <summary>
            /// frame[key] for the numbers, by their Python key (FRAME_KEYS and
            /// "gradient"). KeyError for any other key.
            /// </summary>
            public double this[string key]
            {
                get
                {
                    switch (key)
                    {
                        case "z0": return Z0;
                        case "z1": return Z1;
                        case "span": return Span;
                        case "angle": return Angle;
                        case "tL": return TL;
                        case "tR": return TR;
                        case "post_size": return PostSize;
                        case "post_size_t": return PostSizeT;
                        case "post_height": return PostHeight;
                        case "gradient": return Gradient;
                        default: throw new KeyError(key);
                    }
                }
                set
                {
                    switch (key)
                    {
                        case "z0": Z0 = value; break;
                        case "z1": Z1 = value; break;
                        case "span": Span = value; break;
                        case "angle": Angle = value; break;
                        case "tL": TL = value; break;
                        case "tR": TR = value; break;
                        case "post_size": PostSize = value; break;
                        case "post_size_t": PostSizeT = value; break;
                        case "post_height": PostHeight = value; break;
                        case "gradient": Gradient = value; break;
                        default: throw new KeyError(key);
                    }
                }
            }
        }

        /// <summary>What Layout returns: the stations along the span.</summary>
        public sealed class SpanLayout
        {
            /// <summary>"s0" / "s1": the chords' run.</summary>
            public double S0, S1;
            /// <summary>"n": truss panels.</summary>
            public int N;
            /// <summary>"L": panel length.</summary>
            public double L;
            /// <summary>"total": s1 - s0.</summary>
            public double Total;
            /// <summary>"points": the n + 1 panel points.</summary>
            public List<double> Points;
            /// <summary>"r0" / "r1" / "run": the side frames' nodes, post centreline to post centreline.</summary>
            public double R0, R1, Run;
            /// <summary>"d0" / "d1": the plan bays' run.</summary>
            public double D0, D1;
            /// <summary>"bays": plan bays.</summary>
            public int Bays;
            /// <summary>"B": bay length.</summary>
            public double B;
            /// <summary>"stations": the bays + 1 bay lines.</summary>
            public List<double> Stations;
        }

        /// <summary>
        /// A member dict: key (unique, stable across rebuilds), role, side ('L',
        /// 'R' or 'C'), i, p1, p2 - (s, t, z) with z relative to the post-base
        /// line from Members, (x, y, z) in the model from WorldMembers - stype
        /// ('beam', 'brace', 'stiffener', 'railing') and zjust ('centre' or
        /// 'top'). The optional keys are null when the dict would not have them.
        /// </summary>
        public sealed class Member
        {
            /// <summary>"key"</summary>
            public string Key;
            /// <summary>"role"</summary>
            public string Role;
            /// <summary>"side"</summary>
            public string Side;
            /// <summary>"i"</summary>
            public int I;
            /// <summary>"p1"</summary>
            public (double, double, double) P1;
            /// <summary>"p2"</summary>
            public (double, double, double) P2;
            /// <summary>"stype"</summary>
            public string Stype;
            /// <summary>"zjust"</summary>
            public string Zjust;
            /// <summary>"free_ends": the ends (0 = start, 1 = end) Revit must not join; null = no such key.</summary>
            public List<int> FreeEnds;
            /// <summary>"end_cuts": [end, fraction of the line cut off at that end]; null = no such key.</summary>
            public List<(int end, double f)> EndCuts;
            /// <summary>"type_role": the role whose type the member takes; null = no such key (its own role).</summary>
            public string TypeRole;
            /// <summary>"roll" (WorldMembers, cross beams only); null = no such key.</summary>
            public double? Roll;
            /// <summary>"up" (WorldMembers, cross beams only): the floor's normal in the model; null = no such key.</summary>
            public (double, double, double)? Up;

            /// <summary>dict(m): a shallow copy - the free_ends / end_cuts lists are shared, as in Python.</summary>
            public Member Copy()
            {
                return (Member)MemberwiseClone();
            }
        }

        /// <summary>{"count", "length_m"} of one role in a summary.</summary>
        public sealed class RoleTotal
        {
            /// <summary>"count"</summary>
            public int Count;
            /// <summary>"length_m"</summary>
            public double LengthM;
        }

        /// <summary>What Summary returns: counts and lengths for the page and the report.</summary>
        public sealed class SummaryInfo
        {
            /// <summary>"span_m"</summary>
            public double SpanM;
            /// <summary>"panels"</summary>
            public int Panels;
            /// <summary>"panel_length_m"</summary>
            public double PanelLengthM;
            /// <summary>"brace_angle_deg"</summary>
            public double BraceAngleDeg;
            /// <summary>"truss_length_m"</summary>
            public double TrussLengthM;
            /// <summary>"bays"</summary>
            public int Bays;
            /// <summary>"bay_length_m"</summary>
            public double BayLengthM;
            /// <summary>"members"</summary>
            public int Members;
            /// <summary>"steel_length_m"</summary>
            public double SteelLengthM;
            /// <summary>"by_role": role -> totals, in the order the roles first appear.</summary>
            public Dictionary<string, RoleTotal> ByRole;
            /// <summary>"by_type": type role -> totals, in the order they first appear.</summary>
            public Dictionary<string, RoleTotal> ByType;
            /// <summary>"deck_length_m"</summary>
            public double DeckLengthM;
            /// <summary>"deck_width_m"</summary>
            public double DeckWidthM;
            /// <summary>"deck_area_m2"</summary>
            public double DeckAreaM2;
            /// <summary>"height_m"</summary>
            public double HeightM;
            /// <summary>"truss_height_m"</summary>
            public double TrussHeightM;
        }

        /// <summary>
        /// What WorldDeck returns - the deck for the Revit side: corners (x, y),
        /// the slope arrow from the deck start to the deck end (x, y), the deck
        /// top z at the arrow's tail, the slope ratio, the thickness and the
        /// length.
        /// </summary>
        public sealed class Deck
        {
            /// <summary>"corners"</summary>
            public List<(double x, double y)> Corners;
            /// <summary>"tail"</summary>
            public (double x, double y) Tail;
            /// <summary>"head"</summary>
            public (double x, double y) Head;
            /// <summary>"tail_top_z"</summary>
            public double TailTopZ;
            /// <summary>"slope"</summary>
            public double Slope;
            /// <summary>"thickness_m"</summary>
            public double ThicknessM;
            /// <summary>"length_m"</summary>
            public double LengthM;
        }

        /// <summary>What DiffMembers returns: what an update does with the tracked members.</summary>
        public sealed class MemberDiff
        {
            /// <summary>"update": (key, member) for keys that still exist.</summary>
            public List<(string key, Member member)> Update;
            /// <summary>"create": the members with new keys.</summary>
            public List<Member> Create;
            /// <summary>"delete": the keys that vanished.</summary>
            public List<string> Delete;
        }

        /// <summary>
        /// What DeckMotion returns when the deck need not be rebuilt: Same
        /// (Python's "same"), or a rigid move (dx, dy, dz, dangle, about).
        /// </summary>
        public sealed class DeckMove
        {
            /// <summary>True for Python's "same": the deck stays where it is (the other fields are 0).</summary>
            public bool Same;
            public double Dx, Dy, Dz, Da;
            /// <summary>The point the turn is about (the old deck's first corner).</summary>
            public (double x, double y) About;
        }

        // =================================================================
        // Python semantics the port leans on
        // =================================================================

        /// <summary>Python's name of a value's type, for the error texts.</summary>
        private static string TypeName(object v)
        {
            if (v == null) return "NoneType";
            if (v is string) return "str";
            if (v is bool) return "bool";
            if (v is double || v is float) return "float";
            if (v is long || v is int) return "int";
            if (v is IEnumerable<KeyValuePair<string, object>>) return "dict";
            if (v is IEnumerable) return "list";
            return v.GetType().Name;
        }

        /// <summary>
        /// A stored value used in arithmetic: ints, floats and bools are
        /// numbers; anything else is Python's TypeError (InvalidCastException).
        /// </summary>
        private static double Num(object v)
        {
            double d;
            if (v != null && !(v is string) && Py.TryFloat(v, out d)) return d;
            throw new InvalidCastException("unsupported operand type(s): '" + TypeName(v) + "' is not a number");
        }

        /// <summary>design[key] used in arithmetic (KeyError when the design lacks the key).</summary>
        private static double F(JObj design, string key)
        {
            return Num(design[key]);
        }

        /// <summary>
        /// float(x): numbers, bools and numeric text; ValueError for other
        /// text, TypeError (InvalidCastException) for anything else.
        /// </summary>
        private static double PyFloat(object v)
        {
            double d;
            var s = v as string;
            if (s != null)
            {
                if (Py.TryFloat(s, out d)) return d;
                throw new ValueError("invalid literal for float(): " + s);
            }
            if (v != null && Py.TryFloat(v, out d)) return d;
            throw new InvalidCastException("float() argument must be a string or a number, not '" + TypeName(v) + "'");
        }

        /// <summary>int(x) of a float: truncated; NaN is a ValueError, infinity an OverflowError.</summary>
        private static long IntFromFloat(double x)
        {
            if (double.IsNaN(x)) throw new ValueError("cannot convert float NaN to integer");
            if (double.IsInfinity(x)) throw new OverflowException("cannot convert float infinity to integer");
            double t = Math.Truncate(x);
            // Python carries on with a big integer; whole numbers stop at 64 bits here
            if (t >= 9223372036854775808.0 || t < -9223372036854775808.0)
                throw new OverflowException("the whole number is beyond the 64-bit range");
            return (long)t;
        }

        /// <summary>
        /// int(x): whole numbers and bools as they are, floats truncated, text
        /// parsed (ValueError when it is not a whole number), TypeError
        /// (InvalidCastException) for anything else.
        /// </summary>
        private static long PyInt(object v)
        {
            if (v is long) return (long)v;
            if (v is int) return (int)v;
            if (v is bool) return (bool)v ? 1L : 0L;
            if (v is double) return IntFromFloat((double)v);
            if (v is float) return IntFromFloat((float)v);
            var s = v as string;
            if (s != null)
            {
                long l;
                if (Py.TryInt(s, out l)) return l;
                throw new ValueError("invalid integer number literal");
            }
            throw new InvalidCastException("int() argument must be a string or a number, not '" + TypeName(v) + "'");
        }

        /// <summary>
        /// A stored value used as a count or an index (range(), list[i]): whole
        /// numbers and bools only; a float there is Python's TypeError.
        /// </summary>
        private static long Whole(object v)
        {
            if (v is long) return (long)v;
            if (v is int) return (int)v;
            if (v is bool) return (bool)v ? 1L : 0L;
            throw new InvalidCastException("'" + TypeName(v) + "' object cannot be interpreted as an integer");
        }

        /// <summary>A count that sizes a list: Python runs out of memory long before 2^31 items.</summary>
        private static int Items(long n)
        {
            if (n > int.MaxValue - 1) throw new OverflowException("range() result has too many items");
            return (int)n;
        }

        /// <summary>
        /// list(x) / "for i in x": the items of a list, the letters of a text,
        /// the keys of a dict; TypeError (InvalidCastException) for anything
        /// that cannot be walked through.
        /// </summary>
        private static List<object> ItemsOf(object value)
        {
            var items = new List<object>();
            var text = value as string;
            if (text != null)
            {
                foreach (char c in text) items.Add(c.ToString());
                return items;
            }
            var map = value as IEnumerable<KeyValuePair<string, object>>;
            if (map != null)
            {
                foreach (var kv in map) items.Add(kv.Key);
                return items;
            }
            var seq = value as IEnumerable;
            if (seq == null) throw new InvalidCastException("'" + TypeName(value) + "' object is not iterable");
            foreach (object x in seq) items.Add(x);
            return items;
        }

        /// <summary>
        /// A stored value used as a dict (value.get(..), value.items()): Python's
        /// AttributeError (InvalidCastException) when it is not one.
        /// </summary>
        private static JObj AsDict(object value, string attribute = "get")
        {
            var o = value as JObj;
            if (o == null)
                throw new InvalidCastException("'" + TypeName(value) + "' object has no attribute '" + attribute + "'");
            return o;
        }

        /// <summary>value == text, the way Python compares a stored value with a str.</summary>
        private static bool Eq(object v, string text)
        {
            var s = v as string;
            return s != null && s == text;
        }

        /// <summary>max(a, b): the FIRST of the largest, like Python (Math.Max differs on NaN and on -0.0).</summary>
        private static double Max(double a, double b)
        {
            return b > a ? b : a;
        }

        /// <summary>min(a, b): the FIRST of the smallest, like Python.</summary>
        private static double Min(double a, double b)
        {
            return b < a ? b : a;
        }

        /// <summary>a / b on floats: Python raises ZeroDivisionError where C# would hand back infinity or NaN.</summary>
        private static double Div(double a, double b)
        {
            if (b == 0.0) throw new DivideByZeroException("float division by zero");
            return a / b;
        }

        // IronPython 2.7's own math.hypot / radians / degrees, operation for
        // operation: Py.Hypot (sqrt(x*x + y*y)), Py.Radians (d * pi / 180) and
        // Py.Degrees (r * 180 / pi) differ from them in the last digit for about
        // a third of all inputs, and the span of every bridge comes out of hypot.

        /// <summary>math.hypot(x, y) as IronPython computes it: the larger times sqrt(1 + (smaller / larger)^2).</summary>
        private static double Hypot(double x, double y)
        {
            if (double.IsInfinity(x) || double.IsInfinity(y)) return double.PositiveInfinity;
            if (x < 0.0) x = -x;
            if (y < 0.0) y = -y;
            if (x == 0.0) return y;
            if (y == 0.0) return x;
            if (x < y) { double temp = y; y = x; x = temp; }
            y /= x;
            return x * Math.Sqrt(1 + y * y);
        }

        private const double DegreesToRadians = Math.PI / 180.0;

        /// <summary>math.radians(d) as IronPython computes it: d * (pi / 180).</summary>
        private static double Radians(double degrees)
        {
            return degrees * DegreesToRadians;
        }

        /// <summary>math.degrees(r) as IronPython computes it: r / (pi / 180).</summary>
        private static double Degrees(double radians)
        {
            return radians / DegreesToRadians;
        }
    }
}
