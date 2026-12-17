using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Place at Coordinates - the pure part (no Revit): reading the typed
    /// points, turning them into internal feet, and searching the family
    /// list (port of lib/pymep_place_coords.py).
    ///
    /// The Revit side (Commands/Site/PlaceAtCoordinatesCommand) lists the
    /// loaded family types and the levels, hands the typed text here, and
    /// places one instance per point on the chosen level; Element
    /// Coordinates (Commands/Site/ElementCoordinatesCommand) uses the reverse
    /// maths and the table formatting to read coordinates back out; Move to
    /// Coordinates (Commands/Site/MoveToCoordinatesCommand) uses the pairing
    /// of elements with typed points.
    ///
    /// The Python handed plain dicts around. Here each kind of dict is a
    /// small class with the dict's keys as fields: <see cref="TypedPoint"/>,
    /// <see cref="PreparedPoint"/>, <see cref="Row"/>, <see cref="Movable"/>,
    /// <see cref="Move"/>, <see cref="MovePlan"/>, <see cref="Entry"/> - and
    /// the **position keywords are a <see cref="Position"/>.
    /// </summary>
    public static class PlaceCoords
    {
        public static readonly Dictionary<string, double> FT_PER_UNIT = new Dictionary<string, double>
        {
            { "m", 1.0 / 0.3048 }, { "mm", 1.0 / 304.8 }, { "ft", 1.0 },
        };

        public static readonly IReadOnlyList<(string key, string label)> UNITS = new[]
        {
            ("m", "metres"), ("mm", "millimetres"), ("ft", "feet"),
        };

        public static readonly IReadOnlyList<(string key, string label)> SYSTEMS = new[]
        {
            ("internal", "internal origin (model coordinates)"),
            ("pbp", "project base point"),
            ("shared", "shared / survey point (easting, northing)"),
        };

        private static readonly Regex NUM = new Regex(
            @"^[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?$", RegexOptions.CultureInvariant);

        // a letters-only label with spaces around its = or : before a number, as
        // AutoCAD's ID command writes them (X = 47289.0     Y = 47289.0     Z = 0.0):
        // joined up to X=47289.0 so the label is dropped like a typed x=12.5
        private static readonly Regex SPACED_LABEL = new Regex(
            @"(?<![A-Za-z0-9_.])([A-Za-z_]+)\s*([=:])\s*(?=[-+]?(?:\d|\.\d))", RegexOptions.CultureInvariant);

        private static readonly Regex LABEL = new Regex(
            @"^[A-Za-z_][A-Za-z_ ]*[=:]\s*(.*)$", RegexOptions.CultureInvariant);

        // -----------------------------------------------------------------
        // the dicts of the Python, as classes
        // -----------------------------------------------------------------

        /// <summary>A typed point as <see cref="ParsePoints"/> reads it.</summary>
        public sealed class TypedPoint
        {
            /// <summary>The line number in the typed text, from 1.</summary>
            public int Line;
            /// <summary>The line as typed, without the blanks around it.</summary>
            public string Text = "";
            public double X;
            public double Y;
            /// <summary>The typed z (the offset above the level), or the default z.</summary>
            public double Z;
            /// <summary>True when a z was typed.</summary>
            public bool HasZ;
            /// <summary>The typed end point (x1, y1, x2, y2), null without one.</summary>
            public double? X2;
            public double? Y2;
            public bool HasEnd;
            /// <summary>The one extra word on the line (written to Mark), "" when none.</summary>
            public string Name = "";
        }

        /// <summary>A point of the placement list: a typed point as internal feet (see <see cref="Prepare"/>).</summary>
        public sealed class PreparedPoint
        {
            public int Line;
            public string Name = "";
            /// <summary>The line as typed.</summary>
            public string Typed = "";
            /// <summary>Internal x, y in feet; z = level elevation + offset.</summary>
            public double X;
            public double Y;
            public double Z;
            /// <summary>The end point in internal feet, null without one.</summary>
            public double? X2;
            public double? Y2;
            public bool HasEnd;
            public bool HasZ;
            /// <summary>The typed z in feet.</summary>
            public double Offset;
            public double TypedX;
            public double TypedY;
            public double TypedZ;
        }

        /// <summary>
        /// Where the model sits - the Python's **position keywords. Everything
        /// in feet, the angle in radians; what is not set is 0.
        /// </summary>
        public sealed class Position
        {
            /// <summary>The internal origin's shared easting.</summary>
            public double East;
            /// <summary>The internal origin's shared northing.</summary>
            public double North;
            /// <summary>The project position's Elevation.</summary>
            public double Elev;
            /// <summary>The project position's Angle.</summary>
            public double Angle;
            /// <summary>The project base point's internal position.</summary>
            public double PbpX;
            public double PbpY;
            public double PbpZ;
        }

        /// <summary>A row of <see cref="CoordsTable"/> / <see cref="PlaceLines"/>: x, y, z in internal feet.</summary>
        public class Row
        {
            public string Name = "";
            public string Point = "";
            public double X;
            public double Y;
            public double Z;
            public string Level = "";
            public string Label = "";
            /// <summary>The element id, null when there is none.</summary>
            public long? Id;
        }

        /// <summary>An element of <see cref="PlanMoves"/>: x, y, z are the internal feet of its reference point.</summary>
        public class Movable
        {
            public long Id;
            /// <summary>The element's Mark.</summary>
            public string Name = "";
            public string Label = "";
            public double X;
            public double Y;
            public double Z;
            /// <summary>The internal z of its level, null when it has none.</summary>
            public double? LevelZ;
            /// <summary>True for view-specific 2D elements - regions, annotations - whose z never moves.</summary>
            public bool Flat;
        }

        /// <summary>One move of a <see cref="MovePlan"/>; dx, dy, dz and dist in feet.</summary>
        public sealed class Move
        {
            public long Id;
            public string Name = "";
            public string Label = "";
            public bool Flat;
            public (double x, double y, double z) From;
            public (double x, double y, double z) To;
            public double Dx;
            public double Dy;
            public double Dz;
            public double Dist;
            /// <summary>The line number of the typed point it goes to.</summary>
            public int Line;
        }

        /// <summary>What <see cref="PlanMoves"/> returns.</summary>
        public sealed class MovePlan
        {
            /// <summary>"named", "group" or "ordered".</summary>
            public string Mode = "";
            public List<Move> Moves = new List<Move>();
            public List<string> Warnings = new List<string>();
            /// <summary>The elements left alone.</summary>
            public List<Movable> Stay = new List<Movable>();
        }

        /// <summary>An entry of <see cref="Search{T}"/> (plus whatever the caller adds in a subclass).</summary>
        public class Entry
        {
            public string Label = "";
            public string Category = "";
        }

        // -----------------------------------------------------------------
        // reading the typed points
        // -----------------------------------------------------------------

        /// <summary>
        /// Cells of a line: split on commas, semicolons, tabs, or runs of
        /// spaces; '=' and ':' labels such as x=12.5, E: 523.1 or AutoCAD's
        /// X = 47289.0 are dropped.
        /// </summary>
        public static List<string> Tokens(string line)
        {
            string s = SPACED_LABEL.Replace(Py.Strip(line), "$1$2");
            IEnumerable<string> parts;
            if (s.IndexOf(',') >= 0 || s.IndexOf(';') >= 0 || s.IndexOf('\t') >= 0)
                parts = s.Split(',', ';', '\t');
            else
                parts = Py.Split(s);
            var res = new List<string>();
            foreach (string part in parts)
            {
                string p = Py.Strip(part);
                if (p.Length == 0) continue;
                Match m = LABEL.Match(p);
                if (m.Success)
                {
                    p = Py.Strip(m.Groups[1].Value);
                    if (p.Length == 0) continue;
                }
                res.Add(p);
            }
            return res;
        }

        /// <summary>
        /// (points, errors) from text with one point per line.
        ///
        /// A line is x, y or x, y, z - z is the offset above the level and
        /// is defaultZ when left out. Values can be labelled, as AutoCAD's
        /// ID command writes a point: X = 47289.0     Y = 47289.0     Z = 0.0
        /// (x=12.5, E: 523.1 too) - the labels are dropped and the values read
        /// in order, so Z is the offset above the level like a typed third
        /// number. Four numbers are two points, x1, y1,
        /// x2, y2 (the start and end of a line based family, or the length
        /// and direction of an adaptive one), five add a common z. Commas,
        /// semicolons, tabs or spaces separate the values. One extra word on
        /// the line, before or after the numbers, is kept as the point's name
        /// (written to Mark). Blank lines and lines starting with # are
        /// skipped. errors: [(line number, text, why)].
        /// </summary>
        public static (List<TypedPoint> points, List<(int line, string text, string why)> errors) ParsePoints(
            string text, double defaultZ = 0.0)
        {
            var points = new List<TypedPoint>();
            var errors = new List<(int line, string text, string why)>();
            int n = 0;
            foreach (string raw in Py.SplitLines(string.IsNullOrEmpty(text) ? "" : text))
            {
                n++;
                string line = Py.Strip(raw);
                if (line.Length == 0 || Py.StartsWith(line, "#")) continue;
                List<string> toks = Tokens(line);
                List<string> nums = toks.Where(t => NUM.IsMatch(t)).ToList();
                List<string> words = toks.Where(t => !NUM.IsMatch(t)).ToList();
                if (words.Count > 1)
                {
                    errors.Add((n, raw, "more than one word on the line"));
                    continue;
                }
                if (nums.Count < 2)
                {
                    errors.Add((n, raw, "needs at least x and y"));
                    continue;
                }
                if (nums.Count > 5)
                {
                    errors.Add((n, raw, "more than five numbers"));
                    continue;
                }
                double x = Py.Float(nums[0]);
                double y = Py.Float(nums[1]);
                bool hasEnd = nums.Count >= 4;
                double? x2 = hasEnd ? Py.Float(nums[2]) : (double?)null;
                double? y2 = hasEnd ? Py.Float(nums[3]) : (double?)null;
                bool hasZ = nums.Count == 3 || nums.Count == 5;
                double z = hasZ ? Py.Float(nums[nums.Count - 1]) : defaultZ;
                points.Add(new TypedPoint
                {
                    Line = n, Text = Py.Strip(raw), X = x, Y = y, Z = z,
                    HasZ = hasZ, X2 = x2, Y2 = y2, HasEnd = hasEnd,
                    Name = words.Count > 0 ? words[0] : "",
                });
            }
            return (points, errors);
        }

        // -----------------------------------------------------------------
        // units and coordinate systems
        // -----------------------------------------------------------------

        /// <summary>A length typed in unit ('m', 'mm', 'ft') as internal feet.</summary>
        public static double ToFeet(double value, string unit)
        {
            double perUnit;
            if (unit == null || !FT_PER_UNIT.TryGetValue(unit, out perUnit))
                throw new ValueError(Py.Fmt("unknown unit '{0}'", unit));
            return value * perUnit;
        }

        /// <summary>
        /// Internal (model) x, y in feet for a point typed in a coordinate
        /// system - everything in feet, angle in radians.
        ///
        /// internal: as typed.
        /// pbp:      relative to the project base point, whose internal
        ///           position is (pbpX, pbpY); axes are project north, so no
        ///           rotation.
        /// shared:   easting / northing. The internal origin sits at (east,
        ///           north) in shared coordinates and the model is rotated by
        ///           angle (the project position's Angle, anticlockwise from
        ///           shared north to project north), so shared = R(angle) *
        ///           internal + (east, north) and this is that inverse.
        /// </summary>
        public static (double x, double y) InternalXy(double x, double y, string system = "internal",
                                                      double east = 0.0, double north = 0.0, double angle = 0.0,
                                                      double pbpX = 0.0, double pbpY = 0.0)
        {
            if (system == "internal") return (x, y);
            if (system == "pbp") return (x + pbpX, y + pbpY);
            if (system == "shared")
            {
                double dx = x - east;
                double dy = y - north;
                double c = Math.Cos(angle);
                double s = Math.Sin(angle);
                return (dx * c + dy * s, -dx * s + dy * c);
            }
            throw new ValueError(Py.Fmt("unknown coordinate system '{0}'", system));
        }

        /// <summary>internal_xy(x, y, system, **position): elev and pbp_z play no part here.</summary>
        public static (double x, double y) InternalXy(double x, double y, string system, Position position)
        {
            Position p = position ?? new Position();
            return InternalXy(x, y, system, p.East, p.North, p.Angle, p.PbpX, p.PbpY);
        }

        /// <summary>
        /// The other way: internal feet -> shared easting / northing (feet),
        /// for reporting what was placed.
        /// </summary>
        public static (double x, double y) SharedXy(double x, double y, double east = 0.0, double north = 0.0,
                                                    double angle = 0.0)
        {
            double c = Math.Cos(angle);
            double s = Math.Sin(angle);
            return (x * c - y * s + east, x * s + y * c + north);
        }

        /// <summary>Internal feet shown in unit ('m', 'mm', 'ft').</summary>
        public static double FromFeet(double value, string unit)
        {
            double perUnit;
            if (unit == null || !FT_PER_UNIT.TryGetValue(unit, out perUnit))
                throw new ValueError(Py.Fmt("unknown unit '{0}'", unit));
            return value / perUnit;
        }

        /// <summary>
        /// An internal point (feet) as (X, Y, Z) feet in a coordinate system
        /// - the reverse of InternalXy, with the elevation carried too:
        /// pbp subtracts the base point's internal position, shared rotates
        /// and shifts by the project position (elev is its Elevation).
        /// </summary>
        public static (double x, double y, double z) CoordsIn(string system, double x, double y, double z,
                                                              double east = 0.0, double north = 0.0, double elev = 0.0,
                                                              double angle = 0.0, double pbpX = 0.0, double pbpY = 0.0,
                                                              double pbpZ = 0.0)
        {
            if (system == "internal") return (x, y, z);
            if (system == "pbp") return (x - pbpX, y - pbpY, z - pbpZ);
            if (system == "shared")
            {
                (double sx, double sy) = SharedXy(x, y, east, north, angle);
                return (sx, sy, z + elev);
            }
            throw new ValueError(Py.Fmt("unknown coordinate system '{0}'", system));
        }

        /// <summary>coords_in(system, x, y, z, **position).</summary>
        public static (double x, double y, double z) CoordsIn(string system, double x, double y, double z,
                                                              Position position)
        {
            Position p = position ?? new Position();
            return CoordsIn(system, x, y, z, p.East, p.North, p.Elev, p.Angle, p.PbpX, p.PbpY, p.PbpZ);
        }

        public static readonly Dictionary<string, string[]> AXES = new Dictionary<string, string[]>
        {
            { "internal", new[] { "X", "Y", "Z" } }, { "pbp", new[] { "X", "Y", "Z" } },
            { "shared", new[] { "Easting", "Northing", "Elevation" } },
        };

        /// <summary>_fmt: internal feet as text in the unit - no decimals for mm, three otherwise.</summary>
        public static string Fmt(double value, string unit, int? decimals = null)
        {
            if (decimals == null) decimals = unit == "mm" ? 0 : 3;
            return Py.Fmt("{0:.{1}f}", FromFeet(value, unit), decimals.Value);
        }

        /// <summary>dict(pairs).get(key, key)</summary>
        private static string NameOf(IReadOnlyList<(string key, string label)> pairs, string key)
        {
            string found = key;
            foreach ((string key, string label) pair in pairs)
                if (pair.key == key) found = pair.label;
            return found;
        }

        /// <summary>value or u""</summary>
        private static string OrEmpty(string value)
        {
            return string.IsNullOrEmpty(value) ? "" : value;
        }

        /// <summary>
        /// Tab-separated text for a spreadsheet: a header, then one line per
        /// row - name, point, X, Y, Z in the system and unit, level, element.
        /// rows: name, point, x, y, z (internal feet), level, label, id.
        /// </summary>
        public static string CoordsTable(IEnumerable<Row> rows, string system, string unit, int? decimals = null,
                                         string sep = "\t", Position position = null)
        {
            string[] ax = Py.Get(AXES, system, AXES["internal"]);
            string u = NameOf(UNITS, unit);
            var lines = new List<string>
            {
                string.Join(sep, new[]
                {
                    "Name", "Point", Py.Fmt("{0} ({1})", ax[0], u),
                    Py.Fmt("{0} ({1})", ax[1], u), Py.Fmt("{0} ({1})", ax[2], u),
                    "Level", "Element", "Id",
                }),
            };
            foreach (Row r in rows)
            {
                (double X, double Y, double Z) = CoordsIn(system, r.X, r.Y, r.Z, position);
                lines.Add(string.Join(sep, new[]
                {
                    OrEmpty(r.Name), OrEmpty(r.Point),
                    Fmt(X, unit, decimals), Fmt(Y, unit, decimals), Fmt(Z, unit, decimals),
                    OrEmpty(r.Level), OrEmpty(r.Label),
                    r.Id != null ? Py.Fmt("{0}", r.Id.Value) : "",
                }));
            }
            return string.Join("\n", lines);
        }

        /// <summary>
        /// The rows as lines Place at Coordinates reads back - name, X, Y -
        /// one per row, in the same system and unit (no z: there it would be
        /// an offset above a level, not an elevation).
        /// </summary>
        public static string PlaceLines(IEnumerable<Row> rows, string system, string unit, int? decimals = null,
                                        Position position = null)
        {
            var res = new List<string>();
            foreach (Row r in rows)
            {
                (double X, double Y, double _) = CoordsIn(system, r.X, r.Y, r.Z, position);
                string name = Py.Strip(OrEmpty(r.Name));
                name = name.Length > 0 ? Py.Split(name)[0] : "";
                var cells = new List<string>();
                if (name.Length > 0) cells.Add(name);
                cells.Add(Fmt(X, unit, decimals));
                cells.Add(Fmt(Y, unit, decimals));
                res.Add(string.Join(", ", cells));
            }
            return string.Join("\n", res);
        }

        /// <summary>
        /// The placement list: every parsed point as internal feet -
        /// x, y through the coordinate system and unit, z = level elevation +
        /// the offset (offset converted from unit). Each entry keeps the typed
        /// values for the report.
        /// </summary>
        public static List<PreparedPoint> Prepare(IEnumerable<TypedPoint> points, string unit, double levelElevationFt,
                                                  string system = "internal", Position position = null)
        {
            var res = new List<PreparedPoint>();
            foreach (TypedPoint p in points)
            {
                double xFt = ToFeet(p.X, unit);
                double yFt = ToFeet(p.Y, unit);
                (double ix, double iy) = InternalXy(xFt, yFt, system, position);
                double off = ToFeet(p.Z, unit);
                double? ex = null;
                double? ey = null;
                if (p.HasEnd)
                {
                    (double endX, double endY) = InternalXy(ToFeet(p.X2.Value, unit), ToFeet(p.Y2.Value, unit),
                                                            system, position);
                    ex = endX;
                    ey = endY;
                }
                res.Add(new PreparedPoint
                {
                    Line = p.Line, Name = p.Name, Typed = p.Text,
                    X = ix, Y = iy, Z = levelElevationFt + off,
                    X2 = ex, Y2 = ey, HasEnd = p.HasEnd,
                    HasZ = p.HasZ,
                    Offset = off, TypedX = p.X, TypedY = p.Y,
                    TypedZ = p.Z,
                });
            }
            return res;
        }

        /// <summary>A line based family with one point: 1 m east.</summary>
        public const double DEFAULT_LINE_FT = 1.0 / 0.3048;

        /// <summary>
        /// (x2, y2) internal feet for a prepared point: the typed end when
        /// there is one, else lengthFt due east of the point.
        /// </summary>
        public static (double x, double y) LineEnd(PreparedPoint pt, double lengthFt = DEFAULT_LINE_FT)
        {
            if (pt.HasEnd && pt.X2 != null) return (pt.X2.Value, pt.Y2.Value);
            return (pt.X + lengthFt, pt.Y);
        }

        /// <summary>
        /// count (x, y) internal points for an adaptive family: the typed
        /// point, the typed end when there is one, and the rest carrying on in
        /// that direction at spacingFt (east when no end was typed).
        /// </summary>
        public static List<(double x, double y)> SpreadPoints(PreparedPoint pt, int count,
                                                              double spacingFt = DEFAULT_LINE_FT)
        {
            double x = pt.X;
            double y = pt.Y;
            var pts = new List<(double x, double y)>();
            if (count <= 1)
            {
                pts.Add((x, y));
                return pts;
            }
            if (pt.HasEnd && pt.X2 != null)
            {
                double ex = pt.X2.Value;
                double ey = pt.Y2.Value;
                double dx = ex - x;
                double dy = ey - y;
                double length = Py.Hypot(dx, dy);
                double ux = length > 1e-9 ? dx / length : 1.0;
                double uy = length > 1e-9 ? dy / length : 0.0;
                double step = length > 1e-9 ? length : spacingFt;
                pts.Add((x, y));
                pts.Add((ex, ey));
                for (int i = 2; i < count; i++)
                    pts.Add((ex + ux * step * (i - 1), ey + uy * step * (i - 1)));
                return pts;
            }
            for (int i = 0; i < count; i++)
                pts.Add((x + spacingFt * i, y));
            return pts;
        }

        // -----------------------------------------------------------------
        // Moving elements to typed coordinates
        // -----------------------------------------------------------------

        /// <summary>e.get("name") or e.get("label") or e.get("id")</summary>
        private static object Who(Movable e)
        {
            if (!string.IsNullOrEmpty(e.Name)) return e.Name;
            if (!string.IsNullOrEmpty(e.Label)) return e.Label;
            return e.Id;
        }

        /// <summary>
        /// Which element goes where.
        ///
        /// elements: id, name (Mark), x, y, z (internal feet of the
        ///           element's reference point), LevelZ (internal z of its
        ///           level, or null) and Flat (true for view-specific 2D
        ///           elements - regions, annotations - whose z never moves).
        /// targets:  prepared points (see Prepare) - x, y internal feet, z the
        ///           level elevation + offset, HasZ, name.
        ///
        /// Three ways to pair them: every target named -> matched to the
        /// element with that Mark (case aside); one target -> the reference
        /// element (index) lands on it and the others move by the same vector;
        /// as many targets as elements -> paired in order. Anything else is an
        /// error (a ValueError). Returns the mode, the moves, the warnings and
        /// the elements left alone; each move has dx, dy, dz, dist (feet).
        /// </summary>
        public static MovePlan PlanMoves(IReadOnlyList<Movable> elements, IReadOnlyList<PreparedPoint> targets,
                                         int reference = 0)
        {
            if (elements == null || elements.Count == 0)
                throw new ValueError("nothing selected");
            if (targets == null || targets.Count == 0)
                throw new ValueError("type where to move to - x, y  or  x, y, z");
            List<PreparedPoint> named = targets.Where(t => !string.IsNullOrEmpty(t.Name)).ToList();
            var moves = new List<Move>();
            var warnings = new List<string>();
            // (element, target, the vector they all share - null when each has its own)
            var pairs = new List<(Movable e, PreparedPoint t, (double dx, double dy, double dz)? vec)>();
            string mode;
            if (named.Count > 0 && named.Count == targets.Count)
            {
                mode = "named";
                var byMark = new Dictionary<string, List<Movable>>();
                foreach (Movable e in elements)
                    Py.SetDefault(byMark, NormName(e.Name), new List<Movable>()).Add(e);
                foreach (PreparedPoint t in targets)
                {
                    string key = NormName(t.Name);
                    List<Movable> hits = Py.Get(byMark, key, new List<Movable>());
                    if (hits.Count == 0)
                    {
                        warnings.Add(Py.Fmt("no selected element has the Mark '{0}' (line {1})", t.Name, t.Line));
                        continue;
                    }
                    if (hits.Count > 1)
                        warnings.Add(Py.Fmt("{0} selected elements share the Mark '{1}' - all move", hits.Count, t.Name));
                    foreach (Movable e in hits)
                        pairs.Add((e, t, null));
                }
            }
            else if (named.Count > 0)
            {
                throw new ValueError("either name every line with a Mark or none of them");
            }
            else if (targets.Count == 1)
            {
                mode = "group";
                Movable refEl = 0 <= reference && reference < elements.Count ? elements[reference] : elements[0];
                PreparedPoint t = targets[0];
                double dx = t.X - refEl.X;
                double dy = t.Y - refEl.Y;
                double dz = 0.0;
                if (t.HasZ && refEl.LevelZ != null && !refEl.Flat)
                    dz = (refEl.LevelZ.Value + t.Offset) - refEl.Z;
                foreach (Movable e in elements)
                    pairs.Add((e, t, (dx, dy, dz)));
            }
            else if (targets.Count == elements.Count)
            {
                mode = "ordered";
                for (int i = 0; i < elements.Count; i++)
                    pairs.Add((elements[i], targets[i], null));
            }
            else
            {
                throw new ValueError(Py.Fmt("{0} element(s) but {1} line(s) - give one line to move them " +
                                            "together, one line per element, or name each line with a " +
                                            "Mark", elements.Count, targets.Count));
            }
            var movedIds = new HashSet<long>();
            foreach (var pair in pairs)
            {
                Movable e = pair.e;
                PreparedPoint t = pair.t;
                double dx, dy, dz;
                if (pair.vec == null)
                {
                    dx = t.X - e.X;
                    dy = t.Y - e.Y;
                    dz = 0.0;
                    if (t.HasZ && !e.Flat)
                    {
                        if (e.LevelZ != null)
                            dz = (e.LevelZ.Value + t.Offset) - e.Z;
                        else
                            warnings.Add(Py.Fmt("'{0}' has no level - its z is left alone", Who(e)));
                    }
                }
                else
                {
                    dx = pair.vec.Value.dx;
                    dy = pair.vec.Value.dy;
                    dz = pair.vec.Value.dz;
                }
                if (e.Flat)
                    dz = 0.0;
                moves.Add(new Move
                {
                    Id = e.Id, Name = OrEmpty(e.Name), Label = OrEmpty(e.Label),
                    Flat = e.Flat,
                    From = (e.X, e.Y, e.Z),
                    To = (e.X + dx, e.Y + dy, e.Z + dz),
                    Dx = dx, Dy = dy, Dz = dz,
                    Dist = Math.Sqrt(dx * dx + dy * dy + dz * dz), Line = t.Line,
                });
                movedIds.Add(e.Id);
            }
            List<Movable> stay = elements.Where(e => !movedIds.Contains(e.Id)).ToList();
            return new MovePlan { Mode = mode, Moves = moves, Warnings = warnings, Stay = stay };
        }

        public static string NormName(string text)
        {
            return string.Join(" ", Py.Split(OrEmpty(text))).ToLowerInvariant();
        }

        /// <summary>
        /// The move plan as lines for the dialog: each element, where it is
        /// and where it goes in the chosen system and unit, and how far.
        /// </summary>
        public static string MovesText(MovePlan plan, string system, string unit, int? decimals = null,
                                       Position position = null)
        {
            string mode;
            if (plan.Mode == "named") mode = "matched by Mark";
            else if (plan.Mode == "group") mode = "moved together - the reference element lands on the point";
            else if (plan.Mode == "ordered") mode = "paired in list order";
            else mode = plan.Mode;
            var lines = new List<string> { Py.Fmt("{0} element(s) move ({1}).", plan.Moves.Count, mode) };
            foreach (Move m in plan.Moves)
            {
                (double fx, double fy, double fz) = CoordsIn(system, m.From.x, m.From.y, m.From.z, position);
                (double tx, double ty, double tz) = CoordsIn(system, m.To.x, m.To.y, m.To.z, position);
                string who = !string.IsNullOrEmpty(m.Name) ? m.Name
                    : !string.IsNullOrEmpty(m.Label) ? m.Label : Py.Fmt("{0}", m.Id);
                if (Math.Abs(m.Dz) > 1e-9)
                    lines.Add(Py.Fmt("  {0}: {1}, {2}, {3}  ->  {4}, {5}, {6}   ({7} {8})",
                        who, Fmt(fx, unit, decimals), Fmt(fy, unit, decimals), Fmt(fz, unit, decimals),
                        Fmt(tx, unit, decimals), Fmt(ty, unit, decimals), Fmt(tz, unit, decimals),
                        Fmt(m.Dist, unit, decimals), unit));
                else
                    lines.Add(Py.Fmt("  {0}: {1}, {2}  ->  {3}, {4}   ({5} {6})",
                        who, Fmt(fx, unit, decimals), Fmt(fy, unit, decimals),
                        Fmt(tx, unit, decimals), Fmt(ty, unit, decimals),
                        Fmt(m.Dist, unit, decimals), unit));
            }
            foreach (Movable e in plan.Stay)
                lines.Add(Py.Fmt("  {0}: stays (no line for it)", Who(e)));
            foreach (string w in plan.Warnings)
                lines.Add(Py.Fmt("  ! {0}", w));
            return string.Join("\n", lines);
        }

        // -----------------------------------------------------------------
        // the family list and the dialog's summary line
        // -----------------------------------------------------------------

        /// <summary>
        /// The family types whose 'Family : Type' label (or category) holds
        /// every word typed, case aside, within one category when given.
        /// entries: label and category (plus whatever the caller
        /// needs); the result keeps the entries' order.
        /// </summary>
        public static List<T> Search<T>(IEnumerable<T> entries, string text, string category = null) where T : Entry
        {
            List<string> words = Py.Split(OrEmpty(text).ToLowerInvariant());
            var res = new List<T>();
            foreach (T e in entries)
            {
                if (!string.IsNullOrEmpty(category) && e.Category != category)
                    continue;
                // e.get("label", u""): a label of None reads "None", as the Python formats it
                string hay = Py.Fmt("{0} {1}", e.Label, e.Category).ToLowerInvariant();
                if (words.All(w => Py.In(w, hay)))
                    res.Add(e);
            }
            return res;
        }

        public static string TypeLabel(string family, string typeName)
        {
            return Py.Fmt("{0} : {1}", family, typeName);
        }

        /// <summary>
        /// One line for the dialog: how many points read, and the first
        /// error when there is one.
        /// </summary>
        public static string SummaryText(IReadOnlyList<TypedPoint> points,
                                         IReadOnlyList<(int line, string text, string why)> errors, string unit)
        {
            int pointCount = points != null ? points.Count : 0;
            int errorCount = errors != null ? errors.Count : 0;
            var bits = new List<string>();
            if (pointCount > 0)
            {
                int withZ = points.Count(p => p.HasZ);
                bits.Add(Py.Fmt("{0} point(s) read in {1}", pointCount, NameOf(UNITS, unit)));
                int withEnd = points.Count(p => p.HasEnd);
                if (withEnd > 0)
                    bits.Add(Py.Fmt("{0} with an end point (line based families)", withEnd));
                if (withZ > 0 && withZ < pointCount)
                    bits.Add(Py.Fmt("{0} with an offset, the rest at the level", withZ));
                else if (withZ > 0)
                    bits.Add("all with an offset above the level");
                else
                    bits.Add("all at the level (no z typed)");
                int namedCount = points.Count(p => !string.IsNullOrEmpty(p.Name));
                if (namedCount > 0)
                    bits.Add(Py.Fmt("{0} named (goes to Mark)", namedCount));
            }
            if (errorCount > 0)
            {
                (int n, string raw, string why) = errors[0];
                bits.Add(Py.Fmt("line {0} skipped - {1}: '{2}'{3}",
                    n, why, Py.Strip(raw), errorCount > 1 ? Py.Fmt(" (+{0} more)", errorCount - 1) : ""));
            }
            if (pointCount == 0 && errorCount == 0)
                return "Type one point per line: x, y  or  x, y, z.";
            return string.Join("; ", bits) + ".";
        }
    }
}
