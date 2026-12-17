using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure parts of the Match Sections button script
    /// (04_Chambers.panel/05_MatchSections.pushbutton/script.py): the SIDE
    /// letter of a section type name, the greedy nearest-chamber matching,
    /// and the rename plan with its unique names. The Revit half is
    /// <c>DCAccelerate.Commands.MatchSectionsCommand</c>.
    /// </summary>
    public static class MatchSectionsLogic
    {
        public const double MM_PER_FOOT = 304.8;

        /// <summary>
        /// _side_from_type_name: 'A' or 'B' from a section type name like
        /// 'GLT_MV CHAMBER SECTION SIDE A'. Matches 'SIDE A'/'SIDE B' or a
        /// trailing '_A'/'_B'/' A'/' B', case-insensitive; null otherwise.
        /// </summary>
        public static string SideFromTypeName(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return null;
            string u = typeName.ToUpperInvariant();
            int idx = Py.RFind(u, "SIDE");
            if (idx != -1)
            {
                string tail = Py.Strip(Py.Strip(Py.Slice(u, idx + 4)).Replace("_", " "));
                if (Py.Slice(tail, null, 1) == "A") return "A";
                if (Py.Slice(tail, null, 1) == "B") return "B";
            }
            string stripped = Py.RStrip(u);
            if (Py.EndsWith(stripped, " A") || Py.EndsWith(stripped, "_A")) return "A";
            if (Py.EndsWith(stripped, " B") || Py.EndsWith(stripped, "_B")) return "B";
            return null;
        }

        /// <summary>_dist2: squared XY distance.</summary>
        public static double Dist2((double x, double y) a, (double x, double y) b)
        {
            double dx = a.x - b.x;
            double dy = a.y - b.y;
            return dx * dx + dy * dy;
        }

        /// <summary>_unique_name: base, or base_2, base_3 ... - the first one not in <paramref name="used"/>.</summary>
        public static string UniqueName(string @base, ICollection<string> used)
        {
            if (!used.Contains(@base)) return @base;
            long i = 2;
            while (true)
            {
                string cand = @base + "_" + Py.Str(i);
                if (!used.Contains(cand)) return cand;
                i += 1;
            }
        }

        /// <summary>
        /// _sanitize: Revit-forbidden view-name characters become '_' (the
        /// transform Chamber Plans uses), then the ends are trimmed.
        /// </summary>
        public static string Sanitize(string name)
        {
            const string bad = "\\:{}[]|;<>?`~";
            var chars = name.Select(ch => bad.IndexOf(ch) >= 0 ? '_' : ch).ToArray();
            return Py.Strip(new string(chars));
        }

        /// <summary>One section to match: its id and its origin's XY.</summary>
        public struct SectionPoint
        {
            public long Sid;
            public double X;
            public double Y;

            public SectionPoint(long sid, double x, double y)
            {
                Sid = sid;
                X = x;
                Y = y;
            }
        }

        /// <summary>One matched pair: indexes into the section and chamber lists, the SIDE and the distance in feet.</summary>
        public struct Pair
        {
            public int Section;
            public int Chamber;
            public string Side;
            public double Dist;
        }

        /// <summary>
        /// Every (chamber, section) pair within the limit, assigned greedily
        /// by ascending distance so the closest pairings win: a section is
        /// taken once, a chamber takes at most one section per SIDE.
        /// <paramref name="maxD2"/> is the squared limit in feet (null = no
        /// limit); <paramref name="sideOf"/> maps a section id to its SIDE.
        /// </summary>
        public static List<Pair> MatchNearest(IList<(double x, double y)> chambers, IList<SectionPoint> sections,
                                              IDictionary<long, string> sideOf, double? maxD2)
        {
            var candidates = new List<(double d2, int fi, int si)>();
            for (int fi = 0; fi < chambers.Count; fi++)
            {
                for (int si = 0; si < sections.Count; si++)
                {
                    double d2 = Dist2((sections[si].X, sections[si].Y), chambers[fi]);
                    if (maxD2 != null && d2 > maxD2.Value) continue;
                    candidates.Add((d2, fi, si));
                }
            }
            Py.Sort(candidates, c => c.d2);

            var claimed = new HashSet<long>();
            var famSideClaimed = new HashSet<(int, string)>();
            var pairs = new List<Pair>();
            foreach (var c in candidates)
            {
                long sid = sections[c.si].Sid;
                if (claimed.Contains(sid)) continue;
                string side;
                if (!sideOf.TryGetValue(sid, out side) || side == null) continue;
                if (famSideClaimed.Contains((c.fi, side))) continue;
                pairs.Add(new Pair { Section = c.si, Chamber = c.fi, Side = side, Dist = Math.Pow(c.d2, 0.5) });
                claimed.Add(sid);
                famSideClaimed.Add((c.fi, side));
            }
            return pairs;
        }

        /// <summary>The closest chamber-to-section distance in feet (null when either list is empty).</summary>
        public static double? NearestDistance(IList<(double x, double y)> chambers, IList<SectionPoint> sections)
        {
            double? nearest = null;
            foreach (var fd in chambers)
            {
                foreach (SectionPoint sec in sections)
                {
                    double d = Math.Pow(Dist2((sec.X, sec.Y), fd), 0.5);
                    if (nearest == null || d < nearest.Value) nearest = d;
                }
            }
            return nearest;
        }

        /// <summary>The alert shown when nothing matched.</summary>
        public static string NoMatchMessage(string typeLabel, double? nearest, double? maxD2)
        {
            string msg = Py.Fmt("No sections matched a '{0}' instance.", typeLabel);
            if (nearest != null)
            {
                msg += Py.Fmt("\n\nClosest chamber-to-section distance: {0:.0f} mm.", nearest.Value * MM_PER_FOOT);
                if (maxD2 != null && Math.Pow(nearest.Value, 2) > maxD2.Value)
                    msg += "\nThis exceeds your max distance - raise it and re-run.";
            }
            return msg;
        }

        /// <summary>One entry of the rename plan (the script's plan dicts).</summary>
        public sealed class RenameItem
        {
            /// <summary>The section's element id.</summary>
            public long Sid { get; set; }
            public string Base { get; set; }
            public string Old { get; set; }
            public string Mark { get; set; }
            public string Side { get; set; }
            public double Dist { get; set; }
            public string New { get; set; }
            public bool Changed { get; set; }
        }

        /// <summary>
        /// The rename plan in pair order (before the names are assigned) and
        /// the names of the sections whose chamber has no Mark (each once).
        /// pairs: (section id, its current name, the chamber Mark or null,
        /// SIDE, distance in feet).
        /// </summary>
        public static (List<RenameItem> plan, List<string> noMark) PlanRenames(
            IEnumerable<(long sid, string name, string mark, string side, double dist)> pairs)
        {
            var plan = new List<RenameItem>();
            var noMark = new List<string>();
            foreach (var p in pairs)
            {
                if (string.IsNullOrEmpty(p.mark))
                {
                    if (!noMark.Contains(p.name)) noMark.Add(p.name);
                    continue;
                }
                plan.Add(new RenameItem
                {
                    Sid = p.sid,
                    Base = Py.Fmt("{0} SIDE {1}", Sanitize(ChamberSections.ChamberKey(p.mark)), p.side),
                    Old = p.name,
                    Mark = p.mark,
                    Side = p.side,
                    Dist = p.dist,
                });
            }
            return (plan, noMark);
        }

        /// <summary>
        /// Sort the plan by (Mark, SIDE, distance) and give each entry a name
        /// unique against <paramref name="usedNames"/> (every view name but
        /// the planned sections') and the names given before it.
        /// </summary>
        public static void AssignNames(List<RenameItem> plan, IEnumerable<string> usedNames)
        {
            Py.Sort(plan, r => (r.Mark, r.Side, r.Dist));
            var assigned = new HashSet<string>(usedNames, StringComparer.Ordinal);
            foreach (RenameItem r in plan)
            {
                string name = UniqueName(r.Base, assigned);
                r.New = name;
                assigned.Add(name);
                r.Changed = r.Old != r.New;
            }
        }

        /// <summary>The preview table's "New name" cell.</summary>
        public static string PreviewNewName(bool doRename, RenameItem r)
        {
            if (!doRename) return "-";
            if (r == null) return "<no Mark - not renamed>";
            if (r.Changed) return r.New;
            return "(already ok)";
        }
    }
}
