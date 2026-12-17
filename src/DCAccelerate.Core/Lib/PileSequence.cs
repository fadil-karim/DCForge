using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Add to Pile Sequence / Number Unmarked Piles - the pure half (port of
    /// lib/pymep_pile_sequence.py). The buttons do the Revit side: reading
    /// Marks, the dialogs, writing the renames.
    ///
    /// THE SEQUENCE
    ///   A mark is a letter prefix, a number and an optional suffix: P1604 is
    ///   prefix 'P' number 1604; P1604-1 carries the suffix '-1'. The letters
    ///   are ignored for ordering - the number is the sequence - but kept when
    ///   a mark is rewritten, as is zero padding (P0012 -> P0013). Marks are
    ///   grouped by prefix (case-insensitive) so a model with P and TP piles
    ///   gives two sequences. A mark with a suffix, or without a number, is
    ///   left alone and listed as ignored.
    ///
    /// SETS
    ///   Each set of foundations starts at a new leading digit: P1001.. is set
    ///   1 (1000-1999), P2001.. set 2, P6001.. set 6. The tool works on ONE set
    ///   at a time: the numbers typed must all lie in the chosen set, only that
    ///   set's piles move, and a move that would run past the set's last number
    ///   (P1999 -> P2000) is refused rather than spilling into the next set.
    ///
    /// FILLING NUMBERS
    ///   The numbers typed are the MISSING ones. Each pile above a typed number
    ///   moves DOWN by one for every typed number below it, so the holes close
    ///   and the sequence stays in order: with 1605 and 1606 missing, 1607
    ///   becomes 1605, 1608 becomes 1606, 1609 becomes 1607 and so on. The old
    ///   top numbers come free for new piles. A typed number that is in use,
    ///   or above the last pile, is refused - there is nothing to close there.
    ///   Duplicates (two piles with the same mark) move together.
    ///
    /// DUPLICATES
    ///   Two piles with the same mark move together and are flagged. With
    ///   suffix_duplicates on, every pile sharing a number is given a suffix
    ///   instead - P1608-1, P1608-2, ... in element id order, the first one
    ///   included - at the number it ends up on. A suffix already carried by
    ///   an ignored mark at that number (an earlier P1608-1) is skipped, so
    ///   the pass never makes a new clash. Suffixed marks are ignored by the
    ///   next run, like every other suffix.
    ///
    /// Numbers and element ids are 64-bit here (Python's are unbounded): a
    /// run of more than 18 digits is not read as a number.
    /// </summary>
    public static class PileSequence
    {
        public static readonly Regex MARK_RE = new Regex(@"^\s*([A-Za-z]*[-_ .]?)\s*(\d+)(.*?)\s*$");
        public const int MAX_RANGE = 5000;

        // the patterns parse_numbers writes inline
        private static readonly Regex NumbersSplitRe = new Regex(@"[,\s;]+");
        private static readonly Regex LettersRe = new Regex(@"[A-Za-z]");
        private static readonly Regex NumberTokenRe = new Regex(@"^(\d+)(?:-(\d+))?$");

        // -----------------------------------------------------------------
        // the dictionaries the Python passes around
        // -----------------------------------------------------------------

        /// <summary>parse_mark's {'prefix', 'number', 'width', 'suffix'}.</summary>
        public class ParsedMark
        {
            public string Prefix { get; set; }
            public long Number { get; set; }
            public int Width { get; set; }
            public string Suffix { get; set; }
        }

        /// <summary>One numbered pile of a prefix group: {id, mark, prefix, number, width, suffix}.</summary>
        public sealed class Entry : ParsedMark
        {
            public long Id { get; set; }
            public string Mark { get; set; }

            public Entry() { }

            /// <summary>dict(p) - a copy of a parsed mark or of another entry.</summary>
            public Entry(ParsedMark p)
            {
                Prefix = p.Prefix;
                Number = p.Number;
                Width = p.Width;
                Suffix = p.Suffix;
                var e = p as Entry;
                if (e != null)
                {
                    Id = e.Id;
                    Mark = e.Mark;
                }
            }
        }

        /// <summary>A mark that is left alone: {id, mark, reason}.</summary>
        public sealed class IgnoredMark
        {
            public long Id { get; set; }
            public string Mark { get; set; }
            public string Reason { get; set; }
        }

        /// <summary>sequence_summary's {'count', 'low', 'high', 'gaps', 'duplicates'}.</summary>
        public sealed class Summary
        {
            public int Count { get; set; }
            /// <summary>None when there are no entries.</summary>
            public long? Low { get; set; }
            /// <summary>None when there are no entries.</summary>
            public long? High { get; set; }
            public List<long> Gaps { get; set; }
            /// <summary>{number: count} of the numbers more than one pile carries.</summary>
            public Dictionary<long, int> Duplicates { get; set; }

            public Summary()
            {
                Gaps = new List<long>();
                Duplicates = new Dictionary<long, int>();
            }
        }

        /// <summary>
        /// One row of a plan: {id, old, new, number_old, number_new, changed,
        /// kind, duplicate}. kind is 'kept', 'renamed', 'suffixed', 'freed' (a
        /// top number that comes free: id None, old '') or 'numbered' (a pile
        /// that had no mark).
        /// </summary>
        public sealed class Row
        {
            /// <summary>None for a freed number.</summary>
            public long? Id { get; set; }
            public string Old { get; set; }
            public string New { get; set; }
            /// <summary>None for a freed number and for a pile that had no mark.</summary>
            public long? NumberOld { get; set; }
            public long NumberNew { get; set; }
            public bool Changed { get; set; }
            public string Kind { get; set; }
            public bool Duplicate { get; set; }
        }

        /// <summary>What plan_fill and plan_numbering return (and preview_html reads).</summary>
        public sealed class Plan
        {
            public List<Row> Rows { get; set; }
            public List<long> Filled { get; set; }
            public List<long> Freed { get; set; }
            public int Renamed { get; set; }
            public int Suffixed { get; set; }
            public Dictionary<long, int> DuplicatesBefore { get; set; }
            public Dictionary<long, int> DuplicatesAfter { get; set; }
            public List<long> GapsAfter { get; set; }

            // plan_numbering only (a plan_fill plan has no such keys: they stay null / 0)
            public List<long> Assigned { get; set; }
            public long? TopBefore { get; set; }
            public List<long> BelowTop { get; set; }
            public List<long> AboveTop { get; set; }
            public int Numbered { get; set; }

            // added by the Number Unmarked Piles dialog: what the plan writes
            public string Prefix { get; set; }
            public int Width { get; set; }
            public (long low, long high)? Bounds { get; set; }

            public Plan()
            {
                Rows = new List<Row>();
                Filled = new List<long>();
                Freed = new List<long>();
                DuplicatesBefore = new Dictionary<long, int>();
                DuplicatesAfter = new Dictionary<long, int>();
                GapsAfter = new List<long>();
            }
        }

        // -----------------------------------------------------------------
        // marks
        // -----------------------------------------------------------------

        /// <summary>
        /// int(digits) for a run of decimal digits the pattern matched. False
        /// for a run of more than 18 digits: numbers are 64-bit here.
        /// </summary>
        private static bool TryDigits(string digits, out long value)
        {
            value = 0;
            if (digits.Length == 0 || digits.Length > 18) return false;
            foreach (char ch in digits)
            {
                int d = CharUnicodeInfo.GetDecimalDigitValue(ch);
                if (d < 0) return false;
                value = value * 10 + d;
            }
            return true;
        }

        /// <summary>
        /// {'prefix', 'number', 'width', 'suffix'} for a mark with a number
        /// in it, else None.
        /// </summary>
        public static ParsedMark ParseMark(string text)
        {
            Match m = MARK_RE.Match(Py.Fmt("{0}", text != null ? text : ""));
            if (!m.Success) return null;
            long number;
            if (!TryDigits(m.Groups[2].Value, out number)) return null;   // more than 18 digits: no number (see the class summary)
            return new ParsedMark
            {
                Prefix = m.Groups[1].Value,
                Number = number,
                Width = m.Groups[2].Value.Length,
                Suffix = Py.Strip(m.Groups[3].Value)
            };
        }

        /// <summary>The mark text for a number, keeping the prefix and zero padding.</summary>
        public static string FormatMark(string prefix, long number, int width)
        {
            string digits = Py.Fmt("{0}", number);
            if (digits.Length < width)
                digits = Py.Mul("0", width - digits.Length) + digits;
            return Py.Fmt("{0}{1}", string.IsNullOrEmpty(prefix) ? "" : prefix, digits);
        }

        /// <summary>
        /// '1605, 1606' / 'P1605 P1606' / '1605-1608' -> sorted unique
        /// numbers (letters ignored). Raises ValueError naming a token it
        /// cannot read.
        /// </summary>
        public static List<long> ParseNumbers(string text)
        {
            var found = new HashSet<long>();
            foreach (string tok in NumbersSplitRe.Split(Py.Strip(Py.Fmt("{0}", string.IsNullOrEmpty(text) ? "" : text))))
            {
                if (tok.Length == 0) continue;
                string bare = LettersRe.Replace(tok, "");
                Match m = NumberTokenRe.Match(bare);
                if (!m.Success) throw new ValueError(tok);
                long a, b;
                if (!TryDigits(m.Groups[1].Value, out a)) throw new ValueError(tok);   // more than 18 digits
                if (m.Groups[2].Success && m.Groups[2].Value.Length > 0)
                {
                    if (!TryDigits(m.Groups[2].Value, out b)) throw new ValueError(tok);
                }
                else
                {
                    b = a;
                }
                if (b < a)
                {
                    long t = a;
                    a = b;
                    b = t;
                }
                if (b - a > MAX_RANGE) throw new ValueError(tok);
                for (long n = a; n <= b; n++) found.Add(n);
            }
            return Py.Sorted(found);
        }

        /// <summary>
        /// items: [(id, mark)] -> (groups, ignored). groups maps the upper-
        /// case prefix to its entries {id, mark, prefix, number, width,
        /// suffix}; ignored lists {id, mark, reason} for marks with a suffix or
        /// no number.
        /// </summary>
        public static (Dictionary<string, List<Entry>> groups, List<IgnoredMark> ignored) GroupMarks(
            IEnumerable<(long id, string mark)> items)
        {
            var groups = new Dictionary<string, List<Entry>>();
            var ignored = new List<IgnoredMark>();
            foreach ((long id, string mark) item in items)
            {
                long eid = item.id;
                string mark = item.mark;
                ParsedMark p = ParseMark(mark);
                if (p == null)
                {
                    ignored.Add(new IgnoredMark
                    {
                        Id = eid,
                        Mark = Py.Fmt("{0}", string.IsNullOrEmpty(mark) ? "" : mark),
                        Reason = "no number"
                    });
                    continue;
                }
                if (p.Suffix.Length > 0)
                {
                    ignored.Add(new IgnoredMark { Id = eid, Mark = mark, Reason = Py.Fmt("suffix '{0}'", p.Suffix) });
                    continue;
                }
                var e = new Entry(p);
                e.Id = eid;
                e.Mark = mark;
                string key = Py.Strip(p.Prefix).ToUpperInvariant();
                List<Entry> group;
                if (!groups.TryGetValue(key, out group))
                {
                    group = new List<Entry>();
                    groups[key] = group;
                }
                group.Add(e);
            }
            return (groups, ignored);
        }

        public static readonly Regex SUFFIX_RE = new Regex(@"^-(\d+)$");

        /// <summary>
        /// {number: set(suffix ints)} of the ignored marks of one prefix
        /// group that carry a -N suffix, so new suffixes can skip them.
        /// </summary>
        public static Dictionary<long, HashSet<long>> TakenSuffixes(IEnumerable<IgnoredMark> ignored, string prefixKey)
        {
            var res = new Dictionary<long, HashSet<long>>();
            if (ignored == null) return res;
            foreach (IgnoredMark g in ignored)
            {
                ParsedMark p = ParseMark(g.Mark);
                if (p == null || Py.Strip(p.Prefix).ToUpperInvariant() != (string.IsNullOrEmpty(prefixKey) ? "" : prefixKey).ToUpperInvariant())
                    continue;
                Match m = SUFFIX_RE.Match(p.Suffix);
                if (m.Success)
                {
                    long n;
                    if (!TryDigits(m.Groups[1].Value, out n)) continue;   // more than 18 digits: can never clash with -1, -2, ...
                    HashSet<long> set;
                    if (!res.TryGetValue(p.Number, out set))
                    {
                        set = new HashSet<long>();
                        res[p.Number] = set;
                    }
                    set.Add(n);
                }
            }
            return res;
        }

        /// <summary>The most frequent value; None when there are none.</summary>
        public static string Dominant(IEnumerable<string> values)
        {
            var counts = new Dictionary<string, int>();
            var order = new List<string>();
            int nulls = 0;   // a dictionary cannot hold a null key; Python counts None like any other value
            foreach (string v in values)
            {
                if (v == null)
                {
                    if (nulls == 0) order.Add(null);
                    nulls++;
                    continue;
                }
                int c;
                if (!counts.TryGetValue(v, out c)) order.Add(v);
                counts[v] = c + 1;
            }
            Func<string, int> count = k => k == null ? nulls : counts[k];
            string best = null;
            foreach (string v in order)
            {
                int n = count(v);
                // odd but as written: a tie goes to the value whose TEXT sorts first
                if (best == null || n > count(best) ||
                    (n == count(best) && string.CompareOrdinal(Py.Fmt("{0}", v), Py.Fmt("{0}", best)) < 0))
                    best = v;
            }
            return best;
        }

        /// <summary>The most frequent value; None when there are none.</summary>
        public static int? Dominant(IEnumerable<int> values)
        {
            var counts = new Dictionary<int, int>();
            var order = new List<int>();
            foreach (int v in values)
            {
                int c;
                if (!counts.TryGetValue(v, out c)) order.Add(v);
                counts[v] = c + 1;
            }
            int? best = null;
            foreach (int v in order)
            {
                int n = counts[v];
                // odd but as written: a tie goes to the value whose TEXT sorts first ("10" before "4")
                if (best == null || n > counts[best.Value] ||
                    (n == counts[best.Value] && string.CompareOrdinal(Py.Fmt("{0}", v), Py.Fmt("{0}", best.Value)) < 0))
                    best = v;
            }
            return best;
        }

        /// <summary>
        /// {'count', 'low', 'high', 'gaps': [numbers], 'duplicates':
        /// {number: count}} for one prefix group ([] / None when empty).
        /// </summary>
        public static Summary SequenceSummary(IEnumerable<Entry> entries)
        {
            List<long> numbers = Py.Sorted(entries.Select(e => e.Number));
            if (numbers.Count == 0)
                return new Summary { Count = 0, Low = null, High = null };
            var have = new HashSet<long>(numbers);
            var dups = new Dictionary<long, int>();
            foreach (long n in numbers)
            {
                int c;
                dups.TryGetValue(n, out c);
                dups[n] = c + 1;
            }
            long low = numbers[0], high = numbers[numbers.Count - 1];
            var gaps = new List<long>();
            for (long n = low; n <= high; n++)
                if (!have.Contains(n)) gaps.Add(n);
            var duplicates = new Dictionary<long, int>();
            foreach (KeyValuePair<long, int> kv in dups)
                if (kv.Value > 1) duplicates[kv.Key] = kv.Value;
            return new Summary { Count = numbers.Count, Low = low, High = high, Gaps = gaps, Duplicates = duplicates };
        }

        // -----------------------------------------------------------------
        // sets - the leading-digit blocks
        // -----------------------------------------------------------------

        /// <summary>
        /// (low, high) of the set a number sits in: the block of numbers
        /// sharing its leading digit at that digit width. 1604 at width 4 ->
        /// (1000, 1999); 2 at width 1 -> (0, 9).
        /// </summary>
        public static (long low, long high) SetBounds(long number, int width)
        {
            width = Math.Max(width != 0 ? width : 1, Py.Fmt("{0}", number).Length);
            if (width <= 1) return (0, 9);
            long block = 1;
            for (int i = 0; i < width - 1; i++) block = checked(block * 10);   // 10 ** (width - 1)
            long low = Py.FloorDiv(number, block) * block;
            return (low, checked(low + block - 1));
        }

        /// <summary>[(bounds, [entries])] of one prefix group, lowest set first.</summary>
        public static List<((long low, long high) bounds, List<Entry> entries)> SplitSets(IEnumerable<Entry> entries)
        {
            var sets = new Dictionary<(long low, long high), List<Entry>>();
            var order = new List<(long low, long high)>();
            foreach (Entry e in entries)
            {
                (long low, long high) b = SetBounds(e.Number, e.Width);
                List<Entry> list;
                if (!sets.TryGetValue(b, out list))
                {
                    list = new List<Entry>();
                    sets[b] = list;
                    order.Add(b);
                }
                list.Add(e);
            }
            var items = new List<((long low, long high) bounds, List<Entry> entries)>();
            foreach ((long low, long high) b in order) items.Add((b, sets[b]));
            return Py.Sorted(items, kv => kv.bounds);
        }

        public static string SetLabel((long low, long high) bounds, IEnumerable<Entry> entries)
        {
            Summary s = SequenceSummary(entries);
            // the set's digit is the first character of its low bound ("0" for 0-9 and 0-99)
            string head = Py.Fmt("{0}-{1}  (set {2})", bounds.low, bounds.high,
                                 Py.Fmt("{0}", bounds.low).Substring(0, 1));
            if (s.Count == 0)
                return head + "  -  empty";
            return Py.Fmt("{0}  -  {1} pile(s), {2} to {3}{4}{5}",
                head, s.Count, s.Low, s.High,
                s.Gaps.Count > 0 ? Py.Fmt(", {0} gap(s)", s.Gaps.Count) : "",
                s.Duplicates.Count > 0 ? Py.Fmt(", {0} duplicate number(s)", s.Duplicates.Count) : "");
        }

        /// <summary>
        /// The one set every typed number falls in, or None when they span
        /// several sets (or there are none).
        /// </summary>
        public static (long low, long high)? NumbersSet(IEnumerable<long> numbers, int width)
        {
            var found = new HashSet<(long low, long high)>();
            if (numbers != null)
                foreach (long n in numbers) found.Add(SetBounds(n, width));
            if (found.Count == 1) return found.First();
            return null;
        }

        public static string GroupLabel(string key, IEnumerable<Entry> entries)
        {
            Summary s = SequenceSummary(entries);
            if (s.Count == 0)
                return Py.Fmt("{0} (empty)", string.IsNullOrEmpty(key) ? "(no prefix)" : key);
            return Py.Fmt("{0}  -  {1} mark(s), {2} to {3}{4}{5}",
                string.IsNullOrEmpty(key) ? "(no prefix)" : key, s.Count, s.Low, s.High,
                s.Gaps.Count > 0 ? Py.Fmt(", {0} gap(s)", s.Gaps.Count) : "",
                s.Duplicates.Count > 0 ? Py.Fmt(", {0} duplicate number(s)", s.Duplicates.Count) : "");
        }

        // -----------------------------------------------------------------
        // the plan
        // -----------------------------------------------------------------

        /// <summary>
        /// The numbers a run fills: the typed ones, plus every other gap in
        /// the set when all_gaps is ticked - but only when something was typed.
        /// Nothing typed means nothing is filled; the tool never decides on
        /// its own to close gaps.
        /// </summary>
        public static List<long> NumbersToFill(IEnumerable<long> typed, IEnumerable<long> gaps, bool allGaps = false)
        {
            List<long> sortedTyped = Py.Sorted(new HashSet<long>(typed ?? Enumerable.Empty<long>()));
            if (sortedTyped.Count == 0)
                return new List<long>();
            if (allGaps)
            {
                var all = new HashSet<long>(sortedTyped);
                if (gaps != null)
                    foreach (long g in gaps) all.Add(g);
                return Py.Sorted(all);
            }
            return sortedTyped;
        }

        /// <summary>
        /// Where every pile ends up once the typed (missing) numbers are
        /// closed up: each pile moves down by the count of typed numbers below
        /// it. entries are ONE set's piles.
        ///
        /// Raises ValueError for a typed number that is in use, lies outside
        /// bounds (low, high), or sits above the last pile. With
        /// suffix_duplicates, piles sharing a number afterwards get -1, -2, ...
        /// (element id order, first included), skipping the suffixes in taken
        /// {number: set(ints)}.
        ///
        /// Returns {'rows', 'filled', 'freed', 'renamed', 'suffixed',
        /// 'duplicates_before', 'duplicates_after', 'gaps_after'}. A row is
        /// {id, old, new, number_old, number_new, changed, kind, duplicate}
        /// with kind 'kept', 'renamed', 'suffixed' or 'freed' (a top number
        /// that comes free, id None, old '').
        /// </summary>
        public static Plan PlanFill(IList<Entry> entries, IEnumerable<long> numbers,
                                    (long low, long high)? bounds = null, bool suffixDuplicates = false,
                                    IDictionary<long, HashSet<long>> taken = null)
        {
            List<long> wanted = Py.Sorted(new HashSet<long>(numbers ?? Enumerable.Empty<long>()));
            var occupied = new HashSet<long>(entries.Select(e => e.Number));
            long? top = occupied.Count > 0 ? occupied.Max() : (long?)null;
            if (bounds != null)
            {
                long low = bounds.Value.low, high = bounds.Value.high;
                foreach (long n in wanted)
                    if (n < low || n > high)
                        throw new ValueError(Py.Fmt("{0} is outside this set ({1}-{2}) - do " +
                                                    "one set at a time", n, low, high));
            }
            foreach (long n in wanted)
            {
                if (occupied.Contains(n))
                    throw new ValueError(Py.Fmt("{0} is in use - type the missing numbers only", n));
                if (top == null || n > top.Value)
                    throw new ValueError(Py.Fmt("{0} is above the last pile ({1}) - nothing " +
                                                "to move down", n, top != null ? (object)top.Value : "none"));
            }
            Summary before = SequenceSummary(entries);
            string prefix = entries.Count > 0 ? Dominant(entries.Select(e => e.Prefix)) : "";
            int width = entries.Count > 0 ? Dominant(entries.Select(e => e.Width)).Value : 1;

            Func<long, long> shift = k => wanted.Count(n => n < k);

            var occ = new Dictionary<long, List<Entry>>();
            foreach (Entry e in entries)
            {
                long k = e.Number - shift(e.Number);
                List<Entry> at;
                if (!occ.TryGetValue(k, out at))
                {
                    at = new List<Entry>();
                    occ[k] = at;
                }
                at.Add(new Entry(e));   // dict(e): a copy, so two piles are told apart even when one entry is passed twice
            }

            var rows = new List<Row>();
            var dupAfter = new Dictionary<long, int>();
            foreach (long k in Py.Sorted(occ.Keys))
            {
                List<Entry> real = occ[k];
                bool suffixing = suffixDuplicates && real.Count > 1;
                if (real.Count > 1 && !suffixing)
                    dupAfter[k] = real.Count;
                var suffixOf = new Dictionary<Entry, long>();   // keyed by the copy itself (Python: id(o))
                if (suffixing)
                {
                    var used = new HashSet<long>();
                    HashSet<long> takenHere;
                    if (taken != null && taken.TryGetValue(k, out takenHere) && takenHere != null)
                        foreach (long x in takenHere) used.Add(x);
                    long nxt = 1;
                    foreach (Entry o in Py.Sorted(real, IdKey))
                    {
                        while (used.Contains(nxt)) nxt += 1;
                        suffixOf[o] = nxt;
                        used.Add(nxt);
                        nxt += 1;
                    }
                }
                foreach (Entry o in real)
                {
                    if (suffixing)
                    {
                        rows.Add(new Row
                        {
                            Id = o.Id,
                            Old = o.Mark,
                            NumberOld = o.Number,
                            New = Py.Fmt("{0}-{1}", FormatMark(o.Prefix, k, o.Width), suffixOf[o]),
                            NumberNew = k,
                            Changed = true,
                            Kind = "suffixed",
                            Duplicate = true
                        });
                        continue;
                    }
                    bool changed = k != o.Number;
                    rows.Add(new Row
                    {
                        Id = o.Id,
                        Old = o.Mark,
                        NumberOld = o.Number,
                        New = changed ? FormatMark(o.Prefix, k, o.Width) : o.Mark,
                        NumberNew = k,
                        Changed = changed,
                        Kind = changed ? "renamed" : "kept",
                        Duplicate = real.Count > 1
                    });
                }
            }
            long? newTop = occ.Count > 0 ? occ.Keys.Max() : (long?)null;
            var freed = new List<long>();
            if (top != null && newTop != null && wanted.Count > 0)
                for (long n = newTop.Value + 1; n <= top.Value; n++) freed.Add(n);
            foreach (long n in freed)
                rows.Add(new Row
                {
                    Id = null,
                    Old = "",
                    NumberOld = null,
                    New = FormatMark(prefix, n, width),
                    NumberNew = n,
                    Changed = true,
                    Kind = "freed",
                    Duplicate = false
                });
            List<long> allNums = Py.Sorted(occ.Keys);
            var gapsAfter = new List<long>();
            if (allNums.Count > 0)
                for (long n = allNums[0]; n <= allNums[allNums.Count - 1]; n++)
                    if (!occ.ContainsKey(n)) gapsAfter.Add(n);
            return new Plan
            {
                Rows = rows,
                Filled = wanted,
                Freed = freed,
                Renamed = rows.Count(r => r.Kind == "renamed"),
                Suffixed = rows.Count(r => r.Kind == "suffixed"),
                DuplicatesBefore = before.Duplicates,
                DuplicatesAfter = dupAfter,
                GapsAfter = gapsAfter
            };
        }

        /// <summary>
        /// plan_fill's _id_key: piles take their suffixes in element id order.
        /// (The Python falls back to the text of an id that is not an integer
        /// and sorts those last; ids are 64-bit integers here.)
        /// </summary>
        private static (int, long) IdKey(Entry o)
        {
            return (0, o.Id);
        }

        // -----------------------------------------------------------------
        // numbering piles that have no mark (the Number Unmarked Piles button)
        // -----------------------------------------------------------------

        public static readonly (string key, string label)[] ORDERS =
        {
            ("placement", "The order they were placed in (element id)"),
            ("west_east", "West to east"),
            ("north_south", "North to south")
        };

        public static readonly (string key, string label)[] MODES =
        {
            ("above", "Above the highest number in the set"),
            ("gaps", "Gaps in the sequence first, then above the highest")
        };

        /// <summary>
        /// Element id order. (The Python falls back to the text of an id that
        /// is not an integer and sorts those last; ids are 64-bit integers here.)
        /// </summary>
        public static (int, long) IdOrder(long i)
        {
            return (0, i);
        }

        /// <summary>
        /// The unmarked piles in the order they take their numbers: element
        /// id order, or west to east / north to south across the plan from
        /// points {id: (x, y) metres} (piles without a location last, in id
        /// order).
        /// </summary>
        public static List<long> OrderUnmarked(IEnumerable<long> ids, IDictionary<long, (double x, double y)> points = null,
                                               string order = "placement")
        {
            List<long> all = ids != null ? ids.ToList() : new List<long>();
            if (points == null) points = new Dictionary<long, (double x, double y)>();
            List<long> placed = all.Where(i => points.ContainsKey(i)).ToList();
            List<long> rest = Py.Sorted(all.Where(i => !points.ContainsKey(i)), IdOrder);
            if (order == "west_east")
                Py.Sort(placed, i => (Py.Round(points[i].x, 3), -Py.Round(points[i].y, 3), IdOrder(i)));
            else if (order == "north_south")
                Py.Sort(placed, i => (-Py.Round(points[i].y, 3), Py.Round(points[i].x, 3), IdOrder(i)));
            else
                return Py.Sorted(all, IdOrder);
            placed.AddRange(rest);
            return placed;
        }

        /// <summary>
        /// Every number taken in a set: the numbered piles' plus those of the
        /// ignored marks of the same prefix carrying a suffix (P1608-1 holds
        /// 1608), within bounds when given.
        /// </summary>
        public static HashSet<long> NumbersInUse(IEnumerable<Entry> entries, IEnumerable<IgnoredMark> ignored = null,
                                                 string prefixKey = null, (long low, long high)? bounds = null)
        {
            var used = new HashSet<long>();
            if (entries != null)
                foreach (Entry e in entries) used.Add(e.Number);
            if (ignored != null)
            {
                foreach (IgnoredMark g in ignored)
                {
                    ParsedMark p = ParseMark(g.Mark);
                    // as written: with no prefix key (None) the ignored marks of EVERY prefix hold their numbers
                    if (p == null || (prefixKey != null &&
                                      Py.Strip(p.Prefix).ToUpperInvariant() != prefixKey.ToUpperInvariant()))
                        continue;
                    if (bounds == null || (bounds.Value.low <= p.Number && p.Number <= bounds.Value.high))
                        used.Add(p.Number);
                }
            }
            return used;
        }

        /// <summary>
        /// The count numbers new piles take in the set bounds (low, high):
        /// 'above' - after the highest number in use, from the set's first
        /// number (x001) when nothing is in use yet; 'gaps' - the unused numbers
        /// in the sequence first (the gaps between the lowest and the highest
        /// number in use), lowest first, then above the highest. ValueError when
        /// the set has too few numbers left.
        /// </summary>
        public static List<long> NumbersFree(IEnumerable<long> used, (long low, long high) bounds, int count,
                                             string mode = "above")
        {
            long low = bounds.low, high = bounds.high;
            long first = high > low ? low + 1 : low;
            var inSet = new HashSet<long>();
            if (used != null)
                foreach (long n in used)
                    if (low <= n && n <= high) inSet.Add(n);
            long? top = inSet.Count > 0 ? inSet.Max() : (long?)null;
            var res = new List<long>();
            if (mode == "gaps" && top != null)
            {
                var gaps = new List<long>();
                for (long n = inSet.Min(); n < top.Value; n++)
                {
                    if (count >= 0 && gaps.Count >= count) break;   // [:count] keeps no more than this anyway
                    if (!inSet.Contains(n)) gaps.Add(n);
                }
                res = Py.Slice(gaps, null, count);
            }
            long next = top != null ? top.Value + 1 : first;
            while (res.Count < count && next <= high)
            {
                if (!inSet.Contains(next)) res.Add(next);
                next += 1;
            }
            if (res.Count < count)
                throw new ValueError(Py.Fmt("set {0}-{1} has only {2} free number(s){3} - {4} pile(s) " +
                                            "need one", low, high, res.Count,
                                            mode == "gaps" ? "" : Py.Fmt(" above {0}", top != null ? top.Value : first - 1),
                                            count));
            return res;
        }

        /// <summary>
        /// The marks for the piles ids (in the order they take numbers) in
        /// the set bounds of one prefix: entries are the set's numbered piles,
        /// used the numbers taken (default: theirs). Returns a plan for
        /// preview_html: rows {id, old, new, number_old, number_new, changed,
        /// kind ('kept' or 'numbered'), duplicate}, 'assigned' numbers,
        /// 'below_top' and 'above_top' (which of them fill unused numbers below
        /// the previous highest and which go above it), 'top_before', and the
        /// usual counts.
        /// </summary>
        public static Plan PlanNumbering(IList<Entry> entries, IList<long> ids, (long low, long high) bounds,
                                         string mode = "above", string prefix = "P", int width = 4,
                                         IEnumerable<long> used = null)
        {
            if (entries == null) entries = new List<Entry>();
            if (ids == null) ids = new List<long>();
            HashSet<long> usedSet = used != null ? new HashSet<long>(used) : new HashSet<long>(entries.Select(e => e.Number));
            List<long> nums = NumbersFree(usedSet, bounds, ids.Count, mode);
            List<long> inSet = usedSet.Where(n => bounds.low <= n && n <= bounds.high).ToList();
            long? top = inSet.Count > 0 ? inSet.Max() : (long?)null;
            Summary before = SequenceSummary(entries);
            var rows = new List<Row>();
            foreach (Entry e in entries)
                rows.Add(new Row
                {
                    Id = e.Id,
                    Old = e.Mark,
                    New = e.Mark,
                    NumberOld = e.Number,
                    NumberNew = e.Number,
                    Changed = false,
                    Kind = "kept",
                    Duplicate = before.Duplicates.ContainsKey(e.Number)
                });
            for (int i = 0; i < ids.Count && i < nums.Count; i++)   // zip(ids, nums)
                rows.Add(new Row
                {
                    Id = ids[i],
                    Old = "",
                    New = FormatMark(prefix, nums[i], width),
                    NumberOld = null,
                    NumberNew = nums[i],
                    Changed = true,
                    Kind = "numbered",
                    Duplicate = false
                });
            var afterSet = new HashSet<long>(inSet);
            foreach (long n in nums) afterSet.Add(n);
            List<long> after = Py.Sorted(afterSet);
            var gapsAfter = new List<long>();
            if (after.Count > 0)
                for (long n = after[0]; n <= after[after.Count - 1]; n++)
                    if (!afterSet.Contains(n)) gapsAfter.Add(n);
            return new Plan
            {
                Rows = rows,
                Assigned = nums,
                TopBefore = top,
                BelowTop = nums.Where(n => top != null && n < top.Value).ToList(),
                AboveTop = nums.Where(n => top == null || n > top.Value).ToList(),
                Numbered = nums.Count,
                Renamed = 0,
                Suffixed = 0,
                Filled = new List<long>(),
                Freed = new List<long>(),
                DuplicatesBefore = before.Duplicates,
                DuplicatesAfter = before.Duplicates,   // as written: numbering leaves the duplicates as they were
                GapsAfter = gapsAfter
            };
        }

        /// <summary>One line saying which marks the unmarked piles get.</summary>
        public static string NumberingText(Plan plan, string prefix, int width)
        {
            Func<List<long>, string> span = ns =>
            {
                if (ns.Count == 0)
                    return "";
                if (ns.Count == 1)
                    return FormatMark(prefix, ns[0], width);
                var runs = new List<(long a, long b)>();
                long a = ns[0], b = ns[0];
                for (int i = 1; i < ns.Count; i++)
                {
                    long n = ns[i];
                    if (n == b + 1)
                    {
                        b = n;
                        continue;
                    }
                    runs.Add((a, b));
                    a = b = n;
                }
                runs.Add((a, b));
                return string.Join(", ", runs.Select(r => r.a == r.b
                    ? FormatMark(prefix, r.a, width)
                    : Py.Fmt("{0} to {1}", FormatMark(prefix, r.a, width), FormatMark(prefix, r.b, width))));
            };
            var bits = new List<string>();
            if (plan.BelowTop.Count > 0)
                bits.Add(Py.Fmt("{0} unused below the top ({1})", plan.BelowTop.Count, span(plan.BelowTop)));
            if (plan.AboveTop.Count > 0)
                bits.Add(Py.Fmt("{0} above {1} ({2})",
                    plan.AboveTop.Count,
                    plan.TopBefore != null ? FormatMark(prefix, plan.TopBefore.Value, width) : "an empty set",
                    span(plan.AboveTop)));
            string joined = string.Join("; then ", bits);
            return Py.Fmt("Numbers {0} pile(s): {1}.", plan.Numbered, joined.Length > 0 ? joined : "nothing");
        }

        /// <summary>
        /// The renames, LOWEST new number first: a pile moving down lands on
        /// a number its lower neighbour has just left, so no two piles share a
        /// mark part-way through the write.
        /// </summary>
        public static List<Row> ApplyOrder(IEnumerable<Row> rows)
        {
            return Py.Sorted(rows.Where(r => r.Kind == "renamed" || r.Kind == "suffixed"),
                             r => (r.NumberNew, r.New));
        }

        // -----------------------------------------------------------------
        // the preview page
        // -----------------------------------------------------------------

        public static string Esc(object text)
        {
            return Py.Fmt("{0}", text != null ? text : "")
                .Replace("&", "&amp;").Replace("<", "&lt;")
                .Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        public const string CSS =
            "\n" +
            "body{font-family:Segoe UI,Arial,sans-serif;font-size:13px;color:#222;margin:0;background:#fff}\n" +
            "header{background:#f4f4f4;padding:14px 20px;border-bottom:1px solid #ddd}\n" +
            "h1{font-size:18px;margin:0 0 4px 0}\n" +
            ".meta{color:#666;font-size:12px}\n" +
            ".sum{display:flex;flex-wrap:wrap;gap:10px;padding:12px 20px}\n" +
            ".sum div{border:1px solid #ddd;border-radius:4px;padding:6px 10px;min-width:110px}\n" +
            ".sum b{display:block;font-size:18px}\n" +
            ".legend{padding:0 20px 8px 20px;font-size:12px;color:#444}\n" +
            ".legend span{display:inline-block;padding:2px 8px;margin-right:8px;border-radius:3px}\n" +
            "main{padding:0 20px 30px 20px}\n" +
            "table{border-collapse:collapse;width:100%;margin-top:10px}\n" +
            "th,td{border:1px solid #e3e3e3;padding:4px 8px;text-align:left;white-space:nowrap}\n" +
            "th{background:#f7f7f7;position:sticky;top:0}\n" +
            "tr.renamed td{background:#fff3b0}\n" +
            "tr.numbered td{background:#dbeeff}\n" +
            "tr.freed td{background:#d9f2d9;font-weight:600}\n" +
            "tr.dup td{color:#b00020;font-weight:600}\n" +
            "tr.dup td.mark{border-left:4px solid #b00020}\n" +
            "tr.suffixed td{background:#fde2e4;color:#222;font-weight:600}\n" +
            "tr.gap td{color:#999;font-style:italic;background:#fafafa}\n" +
            "tr.ignored td{color:#777}\n" +
            "td.num{text-align:right;font-variant-numeric:tabular-nums}\n" +
            "h2{font-size:14px;margin:22px 0 4px 0}\n" +
            ".tabs{display:flex;gap:4px;padding:0 20px;border-bottom:1px solid #ddd;margin-top:6px}\n" +
            ".tabs button{border:1px solid #ddd;border-bottom:none;background:#f4f4f4;padding:6px 16px;cursor:pointer;font-size:13px;border-radius:4px 4px 0 0}\n" +
            ".tabs button.on{background:#fff;font-weight:600}\n" +
            ".pane{display:none}.pane.on{display:block}\n" +
            ".planwrap{display:flex;gap:14px;align-items:flex-start;margin-top:10px}\n" +
            ".planbox{flex:1;border:1px solid #ddd;background:#fbfbfb;position:relative;min-height:420px}\n" +
            ".planbox svg{width:100%;height:72vh;display:block;cursor:grab;touch-action:none}\n" +
            ".planside{width:280px;font-size:12px}\n" +
            ".planside .info{border:1px solid #ddd;border-radius:4px;padding:8px 10px;min-height:120px;background:#fff}\n" +
            ".planside .info b{display:block;font-size:14px;margin-bottom:4px}\n" +
            ".planside .k{color:#666}\n" +
            ".pl{display:flex;align-items:center;gap:6px;margin:3px 0}\n" +
            ".pl i{display:inline-block;width:12px;height:12px;border-radius:50%;border:1px solid #999}\n" +
            ".plan-kept{fill:#cfd8e3;stroke:#8d99a8;stroke-width:1}\n" +
            ".plan-renamed{fill:#f2a900;stroke:#8a6100;stroke-width:1}\n" +
            ".plan-numbered{fill:#1f77d0;stroke:#0d3f75;stroke-width:1}\n" +
            ".plan-suffixed{fill:#d9534f;stroke:#7a1f1c;stroke-width:1}\n" +
            ".plan-dup{stroke:#b00020 !important;stroke-width:3 !important}\n" +
            "svg .lbl{font-family:Segoe UI,Arial,sans-serif;fill:#333;pointer-events:none;display:none}\n" +
            "svg.labels .lbl{display:block}\n" +
            "svg circle:hover{stroke:#000;stroke-width:2}\n";

        public const string PLAN_JS =
            "\n" +
            "(function(){\n" +
            "  var tabs=document.querySelectorAll('.tabs button'),panes=document.querySelectorAll('.pane');\n" +
            "  function show(name){for(var i=0;i<tabs.length;i++){tabs[i].classList.toggle('on',tabs[i].dataset.tab===name);}\n" +
            "    for(var j=0;j<panes.length;j++){panes[j].classList.toggle('on',panes[j].id==='pane-'+name);}}\n" +
            "  for(var t=0;t<tabs.length;t++){tabs[t].addEventListener('click',function(){show(this.dataset.tab);});}\n" +
            "  show(location.hash==='#plan'&&document.getElementById('pane-plan')?'plan':'table');\n" +
            "  var svg=document.getElementById('plan');if(!svg){return;}\n" +
            "  var info=document.getElementById('plan-info'),def=info.innerHTML;\n" +
            "  var vb=svg.getAttribute('viewBox').split(' ').map(Number),home=vb.slice();\n" +
            "  function apply(){svg.setAttribute('viewBox',vb.join(' '));}\n" +
            "  svg.addEventListener('mouseover',function(e){var c=e.target;if(c.tagName!=='circle'){return;}var d=c.dataset;\n" +
            "    info.innerHTML='<b>'+(d.nw||'')+'</b><span class=k>was</span> '+(d.old||'-')+'<br><span class=k>change</span> '+d.change+\n" +
            "      '<br><span class=k>element id</span> '+d.id+'<br><span class=k>x, y</span> '+d.x+' m, '+d.y+' m';});\n" +
            "  svg.addEventListener('mouseout',function(e){if(e.target.tagName==='circle'){info.innerHTML=def;}});\n" +
            "  svg.addEventListener('wheel',function(e){e.preventDefault();var r=svg.getBoundingClientRect();\n" +
            "    var px=vb[0]+(e.clientX-r.left)/r.width*vb[2],py=vb[1]+(e.clientY-r.top)/r.height*vb[3];\n" +
            "    var f=e.deltaY>0?1.2:1/1.2;vb[0]=px-(px-vb[0])*f;vb[1]=py-(py-vb[1])*f;vb[2]*=f;vb[3]*=f;apply();},{passive:false});\n" +
            "  var drag=null;\n" +
            "  svg.addEventListener('pointerdown',function(e){drag=[e.clientX,e.clientY,vb[0],vb[1]];svg.setPointerCapture(e.pointerId);});\n" +
            "  svg.addEventListener('pointermove',function(e){if(!drag){return;}var r=svg.getBoundingClientRect();\n" +
            "    vb[0]=drag[2]-(e.clientX-drag[0])/r.width*vb[2];vb[1]=drag[3]-(e.clientY-drag[1])/r.height*vb[3];apply();});\n" +
            "  svg.addEventListener('pointerup',function(){drag=null;});svg.addEventListener('pointercancel',function(){drag=null;});\n" +
            "  var lab=document.getElementById('plan-labels');if(lab){lab.addEventListener('change',function(){svg.classList.toggle('labels',lab.checked);});}\n" +
            "  var fit=document.getElementById('plan-fit');if(fit){fit.addEventListener('click',function(){vb=home.slice();apply();});}\n" +
            "})();\n";

        /// <summary>The (+N) / (-N) of a move, as "{0:+d}" prints it.</summary>
        private static long Moved(Row r)
        {
            return r.NumberNew - r.NumberOld.Value;
        }

        /// <summary>
        /// The plan view: an SVG of every pile that has a location in
        /// points {id: (x, y) metres}, north up, coloured by what happens to
        /// it, each circle carrying its details for the hover panel and a
        /// &lt;title&gt; as the plain tooltip. '' when nothing can be drawn.
        /// </summary>
        public static string PlanMarkup(IEnumerable<Row> rows, IDictionary<long, (double x, double y)> points)
        {
            var pts = new List<(Row row, double x, double y)>();
            foreach (Row r in rows)
            {
                if (r.Id == null || points == null || !points.ContainsKey(r.Id.Value))
                    continue;
                (double x, double y) p = points[r.Id.Value];
                pts.Add((r, p.x, p.y));
            }
            if (pts.Count == 0)
                return "";
            // min() / max() the way Python walks a list
            double minx = pts[0].x, maxx = pts[0].x, miny = pts[0].y, maxy = pts[0].y;
            foreach ((Row row, double x, double y) p in pts)
            {
                if (p.x < minx) minx = p.x;
                if (p.x > maxx) maxx = p.x;
                if (p.y < miny) miny = p.y;
                if (p.y > maxy) maxy = p.y;
            }
            double span = maxx - minx;
            if (maxy - miny > span) span = maxy - miny;
            if (1.0 > span) span = 1.0;
            double pad = span * 0.06;
            double W = (maxx - minx) + 2 * pad;
            double H = (maxy - miny) + 2 * pad;
            double radius = span / 150.0;
            var res = new List<string>
            {
                Py.Fmt("<svg id='plan' xmlns='http://www.w3.org/2000/svg' " +
                       "viewBox='0 0 {0:.3f} {1:.3f}' preserveAspectRatio='xMidYMid meet'>", W, H)
            };
            var order = new Dictionary<string, int> { { "kept", 0 }, { "renamed", 1 }, { "suffixed", 2 }, { "numbered", 3 } };
            foreach ((Row row, double x, double y) p in Py.Sorted(pts, q => Py.Get(order, q.row.Kind, 0)))
            {
                Row rw = p.row;
                double x = p.x, y = p.y;
                double sx = x - minx + pad;
                double sy = (maxy - y) + pad;
                string cls = "plan-" + rw.Kind;
                if (rw.Duplicate && rw.Kind != "suffixed")
                    cls += " plan-dup";
                string change;
                if (rw.Kind == "renamed")
                    change = Py.Fmt("renamed ({0:+d})", Moved(rw));
                else if (rw.Kind == "suffixed")
                    change = Py.Fmt("duplicate - given the suffix {0}",
                                    Py.Slice(rw.New, Py.RFind(rw.New, "-")));   // new[new.rfind("-"):] - no "-" gives the last character
                else if (rw.Kind == "numbered")
                    change = "had no mark - numbered";
                else
                    change = "unchanged";
                if (rw.Duplicate && rw.Kind != "suffixed")
                    change += " - DUPLICATE";
                res.Add(Py.Fmt("<circle class='{0}' cx='{1:.3f}' cy='{2:.3f}' r='{3:.3f}' " +
                               "data-old='{4}' data-nw='{5}' data-change='{6}' data-id='{7}' " +
                               "data-x='{8:.2f}' data-y='{9:.2f}'><title>{5}  ({4}) - {6}" +
                               "</title></circle>",
                               cls, sx, sy, radius, Esc(rw.Old), Esc(rw.New),
                               Esc(change), Esc(rw.Id), x, y));
                res.Add(Py.Fmt("<text class='lbl' x='{0:.3f}' y='{1:.3f}' font-size='{2:.3f}'>" +
                               "{3}</text>", sx + radius * 1.3, sy + radius * 0.5, radius * 1.8,
                               Esc(rw.New)));
            }
            res.Add("</svg>");
            return string.Concat(res);
        }

        /// <summary>
        /// A self-contained page: the sequence after the plan as a table -
        /// one row per pile, changed rows highlighted, duplicates in red, freed
        /// numbers in green, remaining gaps as muted rows, ignored marks listed
        /// below - and, when points {id: (x, y) metres} are given, a Plan tab
        /// drawing the piles where they stand with hover details, zoom and
        /// labels. No external resources.
        /// </summary>
        public static string PreviewHtml(string title, IEnumerable<(string key, string value)> meta, Plan plan,
                                         IList<IgnoredMark> ignored = null, bool showUnchanged = true,
                                         IDictionary<long, (double x, double y)> points = null)
        {
            List<Row> rows = plan.Rows;
            string svg = points != null && points.Count > 0 ? PlanMarkup(rows, points) : "";
            int renamed = plan.Renamed;
            int suffixed = plan.Suffixed;
            int kept = rows.Count(r => r.Kind == "kept");
            int numbered = rows.Count(r => r.Kind == "numbered");
            List<long> filled = plan.Filled ?? new List<long>();
            List<long> freed = plan.Freed ?? new List<long>();
            Dictionary<long, int> dups = plan.DuplicatesAfter;
            var gaps = new HashSet<long>(plan.GapsAfter);
            int ignoredCount = ignored != null ? ignored.Count : 0;
            var res = new List<string>
            {
                "<!DOCTYPE html><html><head><meta charset='utf-8'>",
                Py.Fmt("<title>{0}</title><style>{1}</style></head><body>",
                       Esc(title), CSS),
                Py.Fmt("<header><h1>{0}</h1><div class='meta'>{1}</div></header>",
                       Esc(title),
                       string.Join(" &nbsp;|&nbsp; ", (meta ?? Enumerable.Empty<(string key, string value)>())
                           .Select(kv => Py.Fmt("{0}: {1}", Esc(kv.key), Esc(kv.value))))),
                "<div class='sum'>" + (numbered != 0 ? Py.Fmt("<div><b>{0}</b>had no mark - numbered</div>", numbered)
                                                     : "") +
                Py.Fmt("<div><b>{0}</b>renamed</div><div><b>{1}</b>unchanged</div>" +
                       "<div><b>{2}</b>number(s) filled</div><div><b>{7}</b>freed at the " +
                       "top</div><div><b>{3}</b>duplicate number(s) left</div><div><b>{6}" +
                       "</b>duplicate(s) suffixed</div><div><b>{4}</b>gap(s) left</div>" +
                       "<div><b>{5}</b>ignored</div></div>",
                       renamed, kept, filled.Count, dups.Count, gaps.Count,
                       ignoredCount, suffixed, freed.Count),
                "<div class='legend'>" + (numbered != 0 ? "<span style='background:#dbeeff'>had no mark - " +
                                                          "numbered</span>" : "") +
                "<span style='background:#fff3b0'>renamed</span>" +
                "<span style='background:#d9f2d9'>freed at the top for new piles</span>" +
                "<span style='color:#b00020;border:1px solid #b00020'>duplicate " +
                "mark</span><span style='background:#fde2e4'>duplicate given a " +
                "suffix</span><span style='color:#999;border:1px solid #ddd'>gap" +
                "</span></div>"
            };
            if (svg.Length > 0)
                res.Add("<div class='tabs'><button data-tab='table' class='on'>" +
                        "Table</button><button data-tab='plan'>Plan</button></div>");
            res.Add("<main><div id='pane-table' class='pane on'>");
            if (filled.Count > 0)
                res.Add(Py.Fmt("<p>Filled: <b>{0}</b>{1}</p>",
                    Esc(string.Join(", ", filled.Select(n => Py.Fmt("{0}", n)))),
                    freed.Count > 0
                        ? Py.Fmt(" &nbsp;-&nbsp; freed at the top: <b>{0}</b>",
                                 Esc(string.Join(", ", freed.Select(n => Py.Fmt("{0}", n)))))
                        : ""));
            res.Add("<table><tr><th>Number</th><th>Old mark</th><th>New mark</th>" +
                    "<th>Change</th><th>Element id</th></tr>");
            var byNum = new Dictionary<long, List<Row>>();
            foreach (Row r in rows)
            {
                List<Row> at;
                if (!byNum.TryGetValue(r.NumberNew, out at))
                {
                    at = new List<Row>();
                    byNum[r.NumberNew] = at;
                }
                at.Add(r);
            }
            var numSet = new HashSet<long>(byNum.Keys);
            foreach (long g in gaps) numSet.Add(g);
            foreach (long n in Py.Sorted(numSet))
            {
                if (gaps.Contains(n))
                {
                    res.Add(Py.Fmt("<tr class='gap'><td class='num'>{0}</td><td>-</td>" +
                                   "<td>-</td><td>gap</td><td></td></tr>", n));
                    continue;
                }
                foreach (Row r in byNum[n])
                {
                    if (r.Kind == "kept" && !showUnchanged)
                        continue;
                    var cls = new List<string>();
                    if (r.Kind != "kept") cls.Add(r.Kind);
                    if (r.Duplicate && r.Kind != "suffixed")
                        cls.Add("dup");
                    string change;
                    if (r.Kind == "freed")
                        change = "freed at the top - available for a new pile";
                    else if (r.Kind == "renamed")
                        change = Py.Fmt("renamed ({0:+d})", Moved(r));
                    else if (r.Kind == "numbered")
                        change = "had no mark - given this number";
                    else if (r.Kind == "suffixed")
                    {
                        change = Py.Fmt("duplicate - given the suffix {0}",
                                        Py.Slice(r.New, Py.RFind(r.New, "-")));   // new[new.rfind("-"):]
                        if (r.NumberNew != r.NumberOld)
                            change += Py.Fmt(" after moving {0:+d}", Moved(r));
                    }
                    else
                        change = "unchanged";
                    if (r.Duplicate && r.Kind != "suffixed")
                        change += Py.Fmt(" - DUPLICATE x{0}", Py.Get(dups, n, 2));   // x2 when the plan does not count this number
                    res.Add(Py.Fmt("<tr class='{0}'><td class='num'>{1}</td><td class='mark'>" +
                                   "{2}</td><td class='mark'>{3}</td><td>{4}</td><td>{5}" +
                                   "</td></tr>",
                                   string.Join(" ", cls), n, Esc(r.Old), Esc(r.New),
                                   Esc(change),
                                   r.Id != null ? Esc(r.Id) : ""));
                }
            }
            res.Add("</table>");
            if (!showUnchanged)
                res.Add("<p class='meta'>Unchanged piles are hidden.</p>");
            if (ignoredCount > 0)
            {
                res.Add(Py.Fmt("<h2>Ignored ({0})</h2><p class='meta'>Left exactly as " +
                               "they are: marks with a suffix such as -1, and marks " +
                               "without a number.</p><table><tr><th>Mark</th><th>Why" +
                               "</th><th>Element id</th></tr>", ignored.Count));
                foreach (IgnoredMark g in Py.Sorted(ignored, x => Py.Fmt("{0}", x.Mark)))
                    res.Add(Py.Fmt("<tr class='ignored'><td>{0}</td><td>{1}</td><td>{2}" +
                                   "</td></tr>", Esc(g.Mark), Esc(g.Reason),
                                   Esc(g.Id)));
                res.Add("</table>");
            }
            res.Add("</div>");
            if (svg.Length > 0)
                res.Add(Py.Fmt("<div id='pane-plan' class='pane'><div class='planwrap'>" +
                               "<div class='planbox'>{0}</div><div class='planside'>" +
                               "<div class='info' id='plan-info'><b>Hover a pile</b>" +
                               "old and new mark, the change and the element id show " +
                               "here. Wheel to zoom, drag to pan.</div>" +
                               "<div style='margin:10px 0'><label><input type='checkbox' " +
                               "id='plan-labels'> show new marks as labels</label> &nbsp; " +
                               "<button id='plan-fit'>Fit</button></div>" +
                               "<div class='pl'><i style='background:#cfd8e3'></i>unchanged</div>" +
                               "<div class='pl'><i style='background:#f2a900'></i>renamed</div>" +
                               "<div class='pl'><i style='background:#1f77d0'></i>had no mark - numbered</div>" +
                               "<div class='pl'><i style='background:#d9534f'></i>duplicate " +
                               "given a suffix</div>" +
                               "<div class='pl'><i style='border:3px solid #b00020'></i>" +
                               "duplicate left as it is</div>" +
                               "<p class='meta'>North up, internal coordinates in metres. " +
                               "Numbers freed at the top have no pile yet, so nothing is " +
                               "drawn for them{1}.</p></div></div></div>",
                               svg, freed.Count > 0
                                   ? ": " + Esc(string.Join(", ", freed.Select(n => Py.Fmt("{0}", n))))
                                   : ""));
            res.Add(Py.Fmt("</main><script>{0}</script></body></html>", PLAN_JS));
            return string.Concat(res);
        }
    }
}
