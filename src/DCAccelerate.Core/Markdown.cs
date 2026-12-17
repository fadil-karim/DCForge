using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace DCAccelerate.Core
{
    // ---------------------------------------------------------------------
    // The Markdown the output window understands, as a small document model.
    // The rules follow Python-Markdown with its "extra" extension (what the
    // original tools printed through): blocks are separated by blank lines, a
    // list or a table has to START its block, four leading spaces make a code
    // block, "_" only emphasises whole words, "*" emphasises anywhere.
    // ---------------------------------------------------------------------

    public enum MdKind { Text, Strong, Em, Code, Link, Break }

    public sealed class MdInline
    {
        public MdKind Kind;
        /// <summary>Text (Text, Code).</summary>
        public string Text = "";
        /// <summary>Target (Link).</summary>
        public string Href = "";
        /// <summary>Content (Strong, Em, Link).</summary>
        public List<MdInline> Children = new List<MdInline>();

        /// <summary>The visible characters of this node and its children.</summary>
        public string PlainText()
        {
            switch (Kind)
            {
                case MdKind.Text:
                case MdKind.Code: return Text;
                case MdKind.Break: return "\n";
                default: return string.Concat(Children.Select(c => c.PlainText()));
            }
        }
    }

    public abstract class MdBlock { }
    public sealed class MdHeading : MdBlock { public int Level; public List<MdInline> Inlines = new List<MdInline>(); }
    public sealed class MdParagraph : MdBlock { public List<MdInline> Inlines = new List<MdInline>(); }
    public sealed class MdCodeBlock : MdBlock
    {
        public string Text = "";
        /// <summary>Made by four leading spaces (not a ``` fence): neighbours merge into one block.</summary>
        public bool Indented;
        public void TextAppend(string more) { Text += more; }
    }
    public sealed class MdRule : MdBlock { }
    public sealed class MdQuote : MdBlock { public List<MdBlock> Blocks = new List<MdBlock>(); }
    public sealed class MdList : MdBlock
    {
        public bool Ordered;
        /// <summary>Each item is a run of blocks (usually one paragraph, maybe a nested list).</summary>
        public List<List<MdBlock>> Items = new List<List<MdBlock>>();
    }
    public sealed class MdTable : MdBlock
    {
        public List<List<MdInline>> Header = new List<List<MdInline>>();
        /// <summary>"left", "right", "center" or "" per column.</summary>
        public List<string> Align = new List<string>();
        public List<List<List<MdInline>>> Rows = new List<List<List<MdInline>>>();
    }

    public static class Markdown
    {
        // =================================================================
        // blocks
        // =================================================================

        public static List<MdBlock> Parse(string md)
        {
            var result = new List<MdBlock>();
            if (string.IsNullOrEmpty(md)) return result;
            string text = md.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\uE000", "").Replace("\uE001", "");
            text = ExpandTabs(text);
            List<string> lines = text.Split('\n').ToList();

            // fenced code first: it may hold blank lines
            var chunk = new List<string>();
            int i = 0;
            while (i < lines.Count)
            {
                Match open = FenceOpen.Match(lines[i]);
                if (open.Success)
                {
                    string fence = open.Groups["fence"].Value;
                    int close = -1;
                    for (int j = i + 1; j < lines.Count; j++)
                    {
                        string t = lines[j].Trim();
                        if (t.Length >= fence.Length && t.All(ch => ch == fence[0])) { close = j; break; }
                    }
                    if (close > 0)
                    {
                        ParseChunk(chunk, result);
                        chunk.Clear();
                        result.Add(new MdCodeBlock { Text = string.Join("\n", lines.Skip(i + 1).Take(close - i - 1)) });
                        i = close + 1;
                        continue;
                    }
                }
                chunk.Add(lines[i]);
                i++;
            }
            ParseChunk(chunk, result);
            return result;
        }

        private static readonly Regex FenceOpen = new Regex(@"^(?<fence>`{3,}|~{3,})[ ]*[\w#.+-]*[ ]*$");

        private static string ExpandTabs(string s)
        {
            if (s.IndexOf('\t') < 0) return s;
            var sb = new StringBuilder(s.Length + 16);
            int col = 0;
            foreach (char ch in s)
            {
                if (ch == '\t')
                {
                    int n = 4 - (col % 4);
                    sb.Append(' ', n);
                    col += n;
                }
                else
                {
                    sb.Append(ch);
                    col = ch == '\n' ? 0 : col + 1;
                }
            }
            return sb.ToString();
        }

        /// <summary>Lines without fences: split on blank lines, then one block at a time.</summary>
        private static void ParseChunk(List<string> lines, List<MdBlock> into)
        {
            var block = new List<string>();
            foreach (string line in lines)
            {
                if (line.Trim().Length == 0)
                {
                    if (block.Count > 0) { ParseBlock(block, into); block = new List<string>(); }
                }
                else block.Add(line);
            }
            if (block.Count > 0) ParseBlock(block, into);
        }

        private static int Indent(string line)
        {
            int n = 0;
            while (n < line.Length && line[n] == ' ') n++;
            return n;
        }

        private static readonly Regex HashHeader = new Regex(@"^(?<level>#{1,6})(?<text>.*?)#*$");
        private static readonly Regex SetextLine = new Regex(@"^[=-]+[ ]*$");
        private static readonly Regex RuleLine = new Regex(@"^[ ]{0,3}(?:(?:-+[ ]{0,2}){3,}|(?:_+[ ]{0,2}){3,}|(?:\*+[ ]{0,2}){3,})[ ]*$");
        private static readonly Regex UlItem = new Regex(@"^[ ]{0,3}[*+-][ ]+(?<text>.*)$");
        private static readonly Regex OlItem = new Regex(@"^[ ]{0,3}\d+\.[ ]+(?<text>.*)$");
        private static readonly Regex QuoteLine = new Regex(@"^[ ]{0,3}>[ ]?(?<text>.*)$");

        private static void ParseBlock(List<string> block, List<MdBlock> into)
        {
            if (block.Count == 0) return;

            // --- indented code ---------------------------------------------
            if (Indent(block[0]) >= 4)
            {
                int n = 0;
                while (n < block.Count && Indent(block[n]) >= 4) n++;
                string code = string.Join("\n", block.Take(n).Select(l => l.Substring(4)));
                var prev = into.Count > 0 ? into[into.Count - 1] as MdCodeBlock : null;
                if (prev != null && prev.Indented) prev.TextAppend("\n\n" + code);
                else into.Add(new MdCodeBlock { Text = code, Indented = true });
                if (n < block.Count) ParseBlock(block.Skip(n).ToList(), into);
                return;
            }

            // --- table -----------------------------------------------------
            if (TryTable(block, into)) return;

            // --- # heading (anywhere in the block) ---------------------------
            for (int k = 0; k < block.Count; k++)
            {
                Match m = HashHeader.Match(block[k]);
                if (!m.Success) continue;
                if (k > 0) ParseBlock(block.Take(k).ToList(), into);
                into.Add(new MdHeading
                {
                    Level = m.Groups["level"].Value.Length,
                    Inlines = ParseInline(m.Groups["text"].Value.Trim()),
                });
                if (k + 1 < block.Count) ParseBlock(block.Skip(k + 1).ToList(), into);
                return;
            }

            // --- underlined heading ------------------------------------------
            if (block.Count >= 2 && SetextLine.IsMatch(block[1]))
            {
                into.Add(new MdHeading
                {
                    Level = block[1].StartsWith("=", StringComparison.Ordinal) ? 1 : 2,
                    Inlines = ParseInline(block[0].Trim()),
                });
                if (block.Count > 2) ParseBlock(block.Skip(2).ToList(), into);
                return;
            }

            // --- horizontal rule (anywhere in the block) -----------------------
            for (int k = 0; k < block.Count; k++)
            {
                if (!RuleLine.IsMatch(block[k])) continue;
                if (k > 0) ParseBlock(block.Take(k).ToList(), into);
                into.Add(new MdRule());
                if (k + 1 < block.Count) ParseBlock(block.Skip(k + 1).ToList(), into);
                return;
            }

            // --- lists: the block has to start with the marker -------------------
            bool ordered = OlItem.IsMatch(block[0]);
            if (ordered || UlItem.IsMatch(block[0]))
            {
                MdList list = ParseList(block, ordered);
                var prevList = into.Count > 0 ? into[into.Count - 1] as MdList : null;
                if (prevList != null && prevList.Ordered == ordered) prevList.Items.AddRange(list.Items);
                else into.Add(list);
                return;
            }

            // --- quote -----------------------------------------------------------
            for (int k = 0; k < block.Count; k++)
            {
                if (!QuoteLine.IsMatch(block[k])) continue;
                if (k > 0) ParseBlock(block.Take(k).ToList(), into);
                var inner = new List<string>();
                for (int j = k; j < block.Count; j++)
                {
                    Match qm = QuoteLine.Match(block[j]);
                    inner.Add(qm.Success ? qm.Groups["text"].Value : block[j]);
                }
                var quote = new MdQuote();
                ParseChunk(inner, quote.Blocks);
                into.Add(quote);
                return;
            }

            // --- paragraph ---------------------------------------------------------
            into.Add(new MdParagraph { Inlines = ParseInline(string.Join("\n", block.Select((l, idx) => idx == 0 ? l.TrimStart() : l))) });
        }

        private static MdList ParseList(List<string> block, bool ordered)
        {
            Regex marker = ordered ? OlItem : UlItem;
            var list = new MdList { Ordered = ordered };
            List<string> current = null;       // the item's own text lines
            List<string> nested = null;        // an indented sub-list inside the item
            Action flush = () =>
            {
                if (current == null) return;
                var item = new List<MdBlock>();
                item.Add(new MdParagraph { Inlines = ParseInline(string.Join("\n", current)) });
                if (nested != null && nested.Count > 0)
                {
                    List<string> dedented = nested.Select(l => l.Length >= 4 ? l.Substring(4) : l.TrimStart()).ToList();
                    ParseBlock(dedented, item);
                }
                list.Items.Add(item);
                current = null;
                nested = null;
            };
            foreach (string line in block)
            {
                Match m = Indent(line) < 4 ? marker.Match(line) : Match.Empty;
                if (m.Success)
                {
                    flush();
                    current = new List<string> { m.Groups["text"].Value };
                    continue;
                }
                if (current == null) { current = new List<string> { line.Trim() }; continue; }
                if (Indent(line) >= 4 && (nested != null || UlItem.IsMatch(line.Substring(4)) || OlItem.IsMatch(line.Substring(4))))
                {
                    if (nested == null) nested = new List<string>();
                    nested.Add(line);
                }
                else current.Add(line.Trim());
            }
            flush();
            return list;
        }

        // --- tables ------------------------------------------------------------------

        private static List<string> SplitRow(string row)
        {
            string r = row.Trim(' ');
            if (r.StartsWith("|", StringComparison.Ordinal)) r = r.Substring(1);
            if (r.EndsWith("|", StringComparison.Ordinal) && !r.EndsWith("\\|", StringComparison.Ordinal)) r = r.Substring(0, r.Length - 1);
            var cells = new List<string>();
            var sb = new StringBuilder();
            bool inCode = false;
            for (int i = 0; i < r.Length; i++)
            {
                char ch = r[i];
                if (ch == '\\' && i + 1 < r.Length && r[i + 1] == '|') { sb.Append('|'); i++; continue; }
                if (ch == '`') inCode = !inCode;
                if (ch == '|' && !inCode) { cells.Add(sb.ToString()); sb.Clear(); continue; }
                sb.Append(ch);
            }
            cells.Add(sb.ToString());
            return cells;
        }

        private static bool TryTable(List<string> block, List<MdBlock> into)
        {
            if (block.Count < 2) return false;
            string head = block[0].Trim(' ');
            bool border = head.StartsWith("|", StringComparison.Ordinal) || head.EndsWith("|", StringComparison.Ordinal);
            List<string> header = SplitRow(head);
            if (!(header.Count > 1 || (header.Count == 1 && border && head.IndexOf('|') >= 0))) return false;
            if (head.IndexOf('|') < 0) return false;
            List<string> sep = SplitRow(block[1]);
            if (sep.Count != header.Count) return false;
            if (string.Concat(sep).Any(ch => "|:- ".IndexOf(ch) < 0)) return false;

            var table = new MdTable();
            foreach (string s in sep)
            {
                string c = s.Trim();
                bool left = c.StartsWith(":", StringComparison.Ordinal), right = c.EndsWith(":", StringComparison.Ordinal);
                table.Align.Add(left && right ? "center" : left ? "left" : right ? "right" : "");
            }
            table.Header = header.Select(h => ParseInline(h.Trim())).ToList();
            for (int k = 2; k < block.Count; k++)
            {
                List<string> cells = SplitRow(block[k]);
                var row = new List<List<MdInline>>();
                for (int c = 0; c < header.Count; c++)
                    row.Add(ParseInline(c < cells.Count ? cells[c].Trim() : ""));
                table.Rows.Add(row);
            }
            into.Add(table);
            return true;
        }

        // =================================================================
        // inline
        // =================================================================

        private const char PhOpen = '\uE000';
        private const char PhClose = '\uE001';

        private sealed class Ctx
        {
            public readonly List<MdInline> Stash = new List<MdInline>();
            public string Hold(MdInline node)
            {
                Stash.Add(node);
                return PhOpen + (Stash.Count - 1).ToString(Py.Inv) + PhClose;
            }
        }

        private delegate MdInline Maker(Match m, int index, Ctx c);

        private sealed class Pattern
        {
            public Regex Re;
            public Maker Make;
        }

        private static Pattern P(string re, Maker make)
        {
            return new Pattern { Re = new Regex(re, RegexOptions.Singleline | RegexOptions.CultureInvariant), Make = make };
        }

        private const string Escapable = "\\`*_{}[]()>#+-.!|";

        private static MdInline Container(MdKind kind, string inner, int index, Ctx c)
        {
            // the content only sees the patterns AFTER the one that made it
            return new MdInline { Kind = kind, Text = Apply(inner, index + 1, c) };
        }

        private static readonly Pattern[] Patterns =
        {
            // `code`
            P(@"(?<!\\)(?<t>`+)(?<code>.+?)(?<!`)\k<t>(?!`)",
              (m, i, c) => new MdInline { Kind = MdKind.Code, Text = m.Groups["code"].Value.Trim() }),
            // \* escapes
            P(@"\\(?<ch>.)",
              (m, i, c) => Escapable.IndexOf(m.Groups["ch"].Value[0]) >= 0
                  ? new MdInline { Kind = MdKind.Text, Text = m.Groups["ch"].Value }
                  : null),
            // ![alt](src) - shown as a link carrying the alt text
            P(@"!\[(?<text>[^\[\]]*)\]\(\s*<?(?<href>[^\s<>""']*?)>?\s*(?:(?<q>[""'])(?<title>.*?)\k<q>\s*)?\)",
              (m, i, c) => new MdInline { Kind = MdKind.Link, Href = m.Groups["href"].Value, Text = Apply(m.Groups["text"].Value, i + 1, c) }),
            // [text](href "title")
            P(@"\[(?<text>[^\[\]]*(?:\[[^\[\]]*\][^\[\]]*)*)\]\(\s*<?(?<href>[^\s<>""']*?)>?\s*(?:(?<q>[""'])(?<title>.*?)\k<q>\s*)?\)",
              (m, i, c) => new MdInline { Kind = MdKind.Link, Href = m.Groups["href"].Value, Text = Apply(m.Groups["text"].Value, i + 1, c) }),
            // <http://...>
            P(@"<(?<href>(?:[Ff]|[Hh][Tt])[Tt][Pp][Ss]?://[^<>]*)>",
              (m, i, c) => new MdInline
              {
                  Kind = MdKind.Link, Href = m.Groups["href"].Value,
                  Children = { new MdInline { Kind = MdKind.Text, Text = m.Groups["href"].Value } },
              }),
            // two spaces before the line end = a line break
            P(@"  \n", (m, i, c) => new MdInline { Kind = MdKind.Break }),
            // <br> is honoured; any other tag stays visible as typed
            P(@"<[bB][rR][ ]*/?>", (m, i, c) => new MdInline { Kind = MdKind.Break }),
            P(@"<(?:[a-zA-Z/][^<>]*?|!--.*?--)>", (m, i, c) => new MdInline { Kind = MdKind.Text, Text = m.Value }),
            // &amp; &#8594; ...
            P(@"&[#a-zA-Z0-9]+;", (m, i, c) => new MdInline { Kind = MdKind.Text, Text = WebUtility.HtmlDecode(m.Value) }),
            // a lone * or _ between spaces stays as typed
            P(@"(?:^|(?<= ))(?:\*|_)(?= |$)", (m, i, c) => new MdInline { Kind = MdKind.Text, Text = m.Value }),
            // ***strong em***
            P(@"(?<d>\*|_)\k<d>{2}(?<a>.+?)\k<d>(?<b>.*?)\k<d>{2}",
              (m, i, c) =>
              {
                  var strong = new MdInline { Kind = MdKind.Strong };
                  strong.Text = c.Hold(Container(MdKind.Em, m.Groups["a"].Value, i, c)) + Apply(m.Groups["b"].Value, i + 1, c);
                  return strong;
              }),
            P(@"(?<d>\*|_)\k<d>{2}(?<a>.+?)\k<d>{2}(?<b>.*?)\k<d>",
              (m, i, c) =>
              {
                  var em = new MdInline { Kind = MdKind.Em };
                  em.Text = c.Hold(Container(MdKind.Strong, m.Groups["a"].Value, i, c)) + Apply(m.Groups["b"].Value, i + 1, c);
                  return em;
              }),
            // **strong**
            P(@"(?<d>\*{2})(?<a>.+?)\k<d>", (m, i, c) => Container(MdKind.Strong, m.Groups["a"].Value, i, c)),
            // *em*
            P(@"\*(?<a>[^*]+)\*", (m, i, c) => Container(MdKind.Em, m.Groups["a"].Value, i, c)),
            // __strong__ and _em_ : whole words only
            P(@"(?<![a-zA-Z0-9_])(?<d>_{2})(?!_)(?<a>.+?)(?<!_)\k<d>(?![a-zA-Z0-9_])",
              (m, i, c) => Container(MdKind.Strong, m.Groups["a"].Value, i, c)),
            P(@"(?<!\w)_(?!_)(?<a>.+?)(?<!_)_(?!\w)", (m, i, c) => Container(MdKind.Em, m.Groups["a"].Value, i, c)),
        };

        private static string Apply(string text, int start, Ctx c)
        {
            for (int i = start; i < Patterns.Length; i++)
            {
                Pattern p = Patterns[i];
                int pos = 0;
                while (pos <= text.Length)
                {
                    Match m = p.Re.Match(text, pos);
                    if (!m.Success) break;
                    MdInline node = p.Make(m, i, c);
                    if (node == null) { pos = m.Index + Math.Max(1, m.Length); continue; }
                    string ph = c.Hold(node);
                    text = text.Substring(0, m.Index) + ph + text.Substring(m.Index + m.Length);
                    pos = m.Index + ph.Length;
                }
            }
            return text;
        }

        private static List<MdInline> Resolve(string text, Ctx c)
        {
            var nodes = new List<MdInline>();
            var sb = new StringBuilder();
            Action flush = () =>
            {
                if (sb.Length == 0) return;
                nodes.Add(new MdInline { Kind = MdKind.Text, Text = sb.ToString() });
                sb.Clear();
            };
            int i = 0;
            while (i < text.Length)
            {
                char ch = text[i];
                if (ch == PhOpen)
                {
                    int close = text.IndexOf(PhClose, i + 1);
                    int idx;
                    if (close > i && int.TryParse(text.Substring(i + 1, close - i - 1), out idx) && idx >= 0 && idx < c.Stash.Count)
                    {
                        flush();
                        MdInline node = c.Stash[idx];
                        if (node.Kind == MdKind.Strong || node.Kind == MdKind.Em || (node.Kind == MdKind.Link && node.Children.Count == 0))
                        {
                            node.Children = Resolve(node.Text, c);
                            node.Text = "";
                        }
                        nodes.Add(node);
                        i = close + 1;
                        continue;
                    }
                }
                sb.Append(ch);
                i++;
            }
            flush();
            return nodes;
        }

        /// <summary>One run of text (a paragraph, a heading, a table cell) as inline nodes.</summary>
        public static List<MdInline> ParseInline(string text)
        {
            if (string.IsNullOrEmpty(text)) return new List<MdInline>();
            var c = new Ctx();
            string cleaned = text.Replace("\uE000", "").Replace("\uE001", "");
            return Resolve(Apply(cleaned, 0, c), c);
        }

        /// <summary>The visible text of a parsed document (tests, plain-text export).</summary>
        public static string PlainText(IEnumerable<MdInline> inlines)
        {
            return string.Concat((inlines ?? new List<MdInline>()).Select(n => n.PlainText()));
        }
    }

}
