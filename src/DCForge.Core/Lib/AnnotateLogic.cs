using System;
using System.Collections.Generic;
using System.Linq;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// The pure half of the Annotate button
    /// (06_Annotate.panel/00_Annotate.pushbutton/script.py): the maths that
    /// turns a bank of runs into one label and the messages that are
    /// assembled from several optional parts. AnnotateCommand reads Revit,
    /// calls these in the script's order and places the text notes.
    /// </summary>
    public static class AnnotateLogic
    {
        // TextNote.AddLeader() values the script falls back to when
        // "TextNoteLeaderType" cannot be imported (StraightL=0, StraightR=1)
        public const int LEADER_LEFT = 0;
        public const int LEADER_RIGHT = 1;

        /// <summary>
        /// Whether note.AddLeader(side) went through under IronPython: it
        /// converts only the int 0 into an enum argument, so AddLeader(1)
        /// raised TypeError and the label was left without a leader.
        /// </summary>
        public static bool LeaderAccepted(int side)
        {
            return side == 0;
        }

        /// <summary>One bank as section 4 of the script records it.</summary>
        public sealed class BankRecord
        {
            /// <summary>The label parts the geometry decides: combination, diameter and slope.</summary>
            public Dictionary<string, string> Values { get; set; }
            /// <summary>XYZ(mm2ft(bx), mm2ft(by), mm2ft(z_mid)) - mid-run along the bank, centred across it (Revit ft).</summary>
            public (double x, double y, double z) Point { get; set; }
            /// <summary>(px, py): +90 deg CCW of the bank's direction in plan.</summary>
            public (double x, double y) Perp { get; set; }
            /// <summary>len(members)</summary>
            public int N { get; set; }
        }

        /// <summary>One label as section 5 of the script queues it (coordinates in Revit ft).</summary>
        public sealed class Label
        {
            public string Text { get; set; }
            public (double x, double y, double z) Anchor { get; set; }
            public (double x, double y, double z) LeaderEnd { get; set; }
            /// <summary>LEADER_LEFT or LEADER_RIGHT.</summary>
            public int LeaderSide { get; set; }
        }

        /// <summary>min(iterable): the FIRST smallest, compared with &lt; like Python.</summary>
        private static double MinOf(IEnumerable<double> values)
        {
            bool any = false;
            double best = 0.0;
            foreach (double v in values)
            {
                if (!any || v < best) best = v;
                any = true;
            }
            if (!any) throw new ValueError("min() arg is an empty sequence");
            return best;
        }

        /// <summary>max(iterable): the FIRST largest, compared with &gt; like Python.</summary>
        private static double MaxOf(IEnumerable<double> values)
        {
            bool any = false;
            double best = 0.0;
            foreach (double v in values)
            {
                if (!any || v > best) best = v;
                any = true;
            }
            if (!any) throw new ValueError("max() arg is an empty sequence");
            return best;
        }

        /// <summary>sum(iterable): added up left to right from 0.</summary>
        private static double Sum(IEnumerable<double> values)
        {
            double total = 0.0;
            foreach (double v in values) total += v;
            return total;
        }

        // ------------------------------------------------------------ messages

        /// <summary>
        /// The alert for a selection that mixes kinds -
        /// <paramref name="present"/> lists every kind that has runs, in the
        /// order pipe, conduit, duct.
        /// </summary>
        public static string MixedKindsMessage(IEnumerable<(string kind, int count)> present)
        {
            return Py.Fmt("The selection mixes {} - annotate one kind at a " +
                          "time: a bank's arrangement and size only mean " +
                          "something within a single category.",
                          string.Join(" and ", present.Select(p => Py.Fmt("{} {}(s)", p.count, p.kind))));
        }

        /// <summary>
        /// The alert for a selection without a single pipe, conduit or duct.
        /// <paramref name="otherNames"/> are the category names of whatever
        /// else was selected (the keys of the script's 'others' dict).
        /// </summary>
        public static string NoRunsMessage(int ignored, IEnumerable<string> otherNames)
        {
            return Py.Fmt("Select one or more PIPES, CONDUITS or DUCTS in the " +
                          "view first, then click the button.{}",
                          ignored != 0
                              ? Py.Fmt("\n\nThe {} selected element(s) are neither: {}.",
                                       ignored,
                                       string.Join(", ", Py.Sorted(otherNames)))
                              : "");
        }

        /// <summary>The dialog's top line: what was selected and how much of it was skipped.</summary>
        public static string InfoText(int count, string kind, int skipped)
        {
            return Py.Fmt("{} {}(s) selected{}.",
                          count, kind,
                          skipped != 0 ? Py.Fmt(" - {} skipped (no size / vertical)", skipped) : "");
        }

        /// <summary>The closing alert.</summary>
        public static string DoneMessage(int placed, string kind, int runs, int skipped, int ignored, int notPlaced)
        {
            return Py.Fmt("Annotated {} bank(s) of {}s from {} run(s){}{}{}.",
                          placed, kind, runs,
                          skipped != 0 ? Py.Fmt(", {} skipped", skipped) : "",
                          ignored != 0 ? Py.Fmt(", {} other element(s) ignored", ignored)
                                       : "",
                          notPlaced != 0 ? Py.Fmt(", {} label(s) NOT placed (see the output window)", notPlaced)
                                         : "");
        }

        // --------------------------------------------------------------- banks

        /// <summary>
        /// Section 4 of the script for one bank: its arrangement, sizes and
        /// slope as label parts, and the point the label hangs off.
        /// <paramref name="members"/> are indices into
        /// <paramref name="items"/>, as Annotate.Cluster returns them.
        /// </summary>
        public static BankRecord Bank(IList<Annotate.RunItem> items, IList<int> members, bool swap, bool isPipe)
        {
            Annotate.RunItem first = items[members[0]];
            double ux = first.Dir.x, uy = first.Dir.y;
            double px = -uy, py = ux;                       // +90 deg CCW in plan
            (double x, double y, double z) refPt = first.Mid;

            var cells = new List<(double across, double up)>();
            var alongs = new List<double>();
            foreach (int i in members)
            {
                Annotate.RunItem it = items[i];
                double dx = it.Mid.x - refPt.x;
                double dy = it.Mid.y - refPt.y;
                cells.Add((dx * px + dy * py, it.Mid.z - refPt.z));
                // for e in it["ends"]
                alongs.Add((it.Ends.a.x - refPt.x) * ux + (it.Ends.a.y - refPt.y) * uy);
                alongs.Add((it.Ends.b.x - refPt.x) * ux + (it.Ends.b.y - refPt.y) * uy);
            }

            // a run split into segments must count ONCE: cells closer than
            // this are the same position in the bank
            double smallest = 0.4 * MinOf(members.Select(i => items[i].Dia));
            double tol = smallest > 10.0 ? smallest : 10.0;      // max(10.0, ...): the first unless the second is larger
            string combo = Annotate.ComboText(cells, tol, swap: swap);
            string dia = Annotate.SizesText(members.Select(i => items[i].Size));
            string slope = isPipe
                ? Annotate.SlopeText(MaxOf(members.Select(i => items[i].Slope)))
                : "";

            // anchor: mid-run along the bank, centred across it
            double alongMid = (MinOf(alongs) + MaxOf(alongs)) / 2.0;
            double acrossMid = Sum(cells.Select(c => c.across)) / (double)cells.Count;
            double zMid = Sum(cells.Select(c => c.up)) / (double)cells.Count + refPt.z;
            double bx = refPt.x + ux * alongMid + px * acrossMid;
            double by = refPt.y + uy * alongMid + py * acrossMid;

            return new BankRecord
            {
                Values = new Dictionary<string, string>
                {
                    { Annotate.ITEM_COMBO, combo },
                    { Annotate.ITEM_DIA, dia },
                    { Annotate.ITEM_SLOPE, slope },
                },
                Point = (RevitUtil.Mm2Ft(bx), RevitUtil.Mm2Ft(by), RevitUtil.Mm2Ft(zMid)),
                Perp = (px, py),
                N = members.Count,
            };
        }

        /// <summary>
        /// Section 5 of the script for one bank: the composed text and where
        /// it goes, or null when the label comes out empty.
        /// </summary>
        public static Label MakeLabel(BankRecord rec, Annotate.Options opt, double offsetFt)
        {
            var values = new Dictionary<string, string>(rec.Values);
            values[Annotate.ITEM_PREFIX] = opt.Prefix;
            string text = Annotate.Compose(values, opt.Order, opt.Breaks,
                                           opt.Suffixes);
            if (text.Length == 0)
                return null;
            double px = rec.Perp.x, py = rec.Perp.y;
            (double x, double y, double z) pt = rec.Point;
            return new Label
            {
                Text = text,
                Anchor = (pt.x + px * offsetFt, pt.y + py * offsetFt, pt.z),
                LeaderEnd = pt,
                // the run sits opposite the offset, so the leader exits the
                // side of the text nearest to it
                LeaderSide = px > 0 ? LEADER_LEFT : LEADER_RIGHT,
            };
        }
    }
}
