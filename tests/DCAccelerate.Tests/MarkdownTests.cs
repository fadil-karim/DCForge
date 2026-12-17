using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The Markdown the output window renders. The rules are Python-Markdown's
    /// (what the original tools printed through), so a line a tool logs lays
    /// out the same way here.
    /// </summary>
    public class MarkdownTests
    {
        private static string Kinds(IEnumerable<MdInline> nodes)
        {
            return string.Join(" ", nodes.Select(n => n.Kind == MdKind.Text ? "T(" + n.Text + ")"
                : n.Kind == MdKind.Code ? "C(" + n.Text + ")"
                : n.Kind == MdKind.Break ? "BR"
                : n.Kind == MdKind.Link ? "L[" + Kinds(n.Children) + "](" + n.Href + ")"
                : (n.Kind == MdKind.Strong ? "B" : "I") + "{" + Kinds(n.Children) + "}"));
        }

        private static string Inline(string text) { return Kinds(Markdown.ParseInline(text)); }

        [Fact]
        public void Headings()
        {
            List<MdBlock> doc = Markdown.Parse("### Install Update");
            var h = Assert.IsType<MdHeading>(Assert.Single(doc));
            Assert.Equal(3, h.Level);
            Assert.Equal("Install Update", Markdown.PlainText(h.Inlines));

            // no space needed after the hashes, closing hashes are dropped
            h = Assert.IsType<MdHeading>(Assert.Single(Markdown.Parse("##Done ##")));
            Assert.Equal(2, h.Level);
            Assert.Equal("Done", Markdown.PlainText(h.Inlines));

            // underlined
            doc = Markdown.Parse("Title\n=====\n\nSub\n---");
            Assert.Equal(1, ((MdHeading)doc[0]).Level);
            Assert.Equal(2, ((MdHeading)doc[1]).Level);
        }

        [Fact]
        public void A_heading_inside_a_block_splits_it()
        {
            List<MdBlock> doc = Markdown.Parse("before\n## Head\nafter");
            Assert.Equal(3, doc.Count);
            Assert.IsType<MdParagraph>(doc[0]);
            Assert.IsType<MdHeading>(doc[1]);
            Assert.Equal("after", Markdown.PlainText(((MdParagraph)doc[2]).Inlines));
        }

        [Fact]
        public void Strong_em_and_code()
        {
            Assert.Equal("T(Repo: ) B{T(fadil-karim/Accelerated-Digital-Construction)}", Inline("Repo: **fadil-karim/Accelerated-Digital-Construction**"));
            Assert.Equal("I{T(note)} T( and ) B{T(bold)}", Inline("*note* and __bold__"));
            Assert.Equal("T(run ) C(x = 1) T( now)", Inline("run `x = 1` now"));
            Assert.Equal("B{I{T(both)}}", Inline("***both***"));
            // emphasis inside strong
            Assert.Equal("B{T(a ) I{T(b)} T( c)}", Inline("**a *b* c**"));
        }

        [Fact]
        public void Underscores_inside_words_are_text()
        {
            Assert.Equal("T(pyMEP_Network and pile_seq_no stay)", Inline("pyMEP_Network and pile_seq_no stay"));
            Assert.Equal("T(a ) I{T(whole word)} T( b)", Inline("a _whole word_ b"));
            // a lone star between spaces is a star
            List<MdInline> stars = Markdown.ParseInline("2 * 3 * 4");
            Assert.Equal("2 * 3 * 4", Markdown.PlainText(stars));
            Assert.All(stars, n => Assert.Equal(MdKind.Text, n.Kind));
        }

        [Fact]
        public void Code_protects_its_content()
        {
            Assert.Equal("C(**not bold** <tag>)", Inline("`**not bold** <tag>`"));
            Assert.Equal("C(a ` b)", Inline("``a ` b``"));
        }

        [Fact]
        public void Escapes_and_entities()
        {
            Assert.Equal("T(*) T(not em) T(*)", Inline("\\*not em\\*"));
            Assert.Equal("T(a ) T(&) T( b ) T(→)", Inline("a &amp; b &#8594;"));
            // a backslash before an ordinary character stays
            Assert.Equal("T(C:\\temp\\x)", Inline("C:\\temp\\x"));
        }

        [Fact]
        public void Links()
        {
            Assert.Equal("L[T(12345)](dca-select:12345)", Inline("[12345](dca-select:12345)"));
            Assert.Equal("T(see ) L[T(the docs)](https://example.com/a_b) T(.)", Inline("see [the docs](https://example.com/a_b)."));
            Assert.Equal("L[T(https://example.com)](https://example.com)", Inline("<https://example.com>"));
            // link text may carry emphasis
            Assert.Equal("L[B{T(x)}](u)", Inline("[**x**](u)"));
        }

        [Fact]
        public void Line_breaks_and_tags()
        {
            Assert.Equal("T(one) BR T(two)", Inline("one  \ntwo"));
            Assert.Equal("T(one) BR T(two)", Inline("one<br>two"));
            Assert.Equal("T(one) BR T(two)", Inline("one<br/>two"));
            // any other tag stays visible exactly as typed
            Assert.Equal("T(family ) T(<Unnamed>) T( used)", Inline("family <Unnamed> used"));
            // a plain newline inside a paragraph is kept (rendered as a space)
            Assert.Equal("T(one\ntwo)", Inline("one\ntwo"));
        }

        [Fact]
        public void Lists_start_their_block()
        {
            List<MdBlock> doc = Markdown.Parse("- one\n- two **b**\n- three");
            var list = Assert.IsType<MdList>(Assert.Single(doc));
            Assert.False(list.Ordered);
            Assert.Equal(3, list.Items.Count);
            Assert.Equal("two b", Markdown.PlainText(((MdParagraph)list.Items[1][0]).Inlines));

            doc = Markdown.Parse("1. first\n2. second");
            Assert.True(Assert.IsType<MdList>(Assert.Single(doc)).Ordered);

            // a marker in the middle of a paragraph is NOT a list
            doc = Markdown.Parse("Found:\n- one\n- two");
            Assert.IsType<MdParagraph>(Assert.Single(doc));

            // neighbouring lists of one kind are one list
            doc = Markdown.Parse("- one\n\n- two");
            Assert.Equal(2, Assert.IsType<MdList>(Assert.Single(doc)).Items.Count);
        }

        [Fact]
        public void Nested_list()
        {
            List<MdBlock> doc = Markdown.Parse("- top\n    - inner a\n    - inner b\n- next");
            var list = Assert.IsType<MdList>(Assert.Single(doc));
            Assert.Equal(2, list.Items.Count);
            Assert.Equal(2, list.Items[0].Count);
            Assert.Equal(2, Assert.IsType<MdList>(list.Items[0][1]).Items.Count);
        }

        [Fact]
        public void Tables()
        {
            List<MdBlock> doc = Markdown.Parse("| Name | Count |\n|:-----|------:|\n| Pipes | 12 |\n| `a|b` | **3** |");
            var t = Assert.IsType<MdTable>(Assert.Single(doc));
            Assert.Equal(new[] { "left", "right" }, t.Align);
            Assert.Equal(new[] { "Name", "Count" }, t.Header.Select(Markdown.PlainText));
            Assert.Equal(2, t.Rows.Count);
            Assert.Equal("12", Markdown.PlainText(t.Rows[0][1]));
            Assert.Equal("a|b", Markdown.PlainText(t.Rows[1][0]));       // a pipe inside code is not a column
            Assert.Equal(MdKind.Strong, t.Rows[1][1][0].Kind);

            // without outer pipes, short rows padded
            t = Assert.IsType<MdTable>(Assert.Single(Markdown.Parse("A | B | C\n--|--|--\n1 | 2")));
            Assert.Equal(3, t.Header.Count);
            Assert.Equal("", Markdown.PlainText(t.Rows[0][2]));

            // text with a pipe but no separator row is a paragraph
            Assert.IsType<MdParagraph>(Assert.Single(Markdown.Parse("a | b\nc | d")));
        }

        [Fact]
        public void Code_blocks()
        {
            List<MdBlock> doc = Markdown.Parse("text\n\n    x = 1\n    y = 2\n\nmore");
            Assert.Equal(3, doc.Count);
            Assert.Equal("x = 1\ny = 2", Assert.IsType<MdCodeBlock>(doc[1]).Text);

            doc = Markdown.Parse("```\nraw **text**\n\nsecond\n```\nafter");
            Assert.Equal("raw **text**\n\nsecond", Assert.IsType<MdCodeBlock>(doc[0]).Text);
            Assert.IsType<MdParagraph>(doc[1]);
        }

        [Fact]
        public void Rules_and_quotes()
        {
            List<MdBlock> doc = Markdown.Parse("above\n\n---\n\n> quoted\n> text");
            Assert.IsType<MdParagraph>(doc[0]);
            Assert.IsType<MdRule>(doc[1]);
            var q = Assert.IsType<MdQuote>(doc[2]);
            Assert.Equal("quoted\ntext", Markdown.PlainText(((MdParagraph)q.Blocks[0]).Inlines));
        }

        [Fact]
        public void Empty_and_odd_input_never_throws()
        {
            Assert.Empty(Markdown.Parse(null));
            Assert.Empty(Markdown.Parse(""));
            Assert.Empty(Markdown.Parse("\n\n  \n"));
            foreach (string odd in new[] { "*", "**", "_", "`", "[", "[]()", "![x](", "<", "&", "|", "|\n|", "#", "- ", "1. ", ">", "\\", "***", "** **", "a\rb\r\nc", "\t\tcode" })
                Assert.NotNull(Markdown.Parse(odd));
            // the characters the parser uses as its own markers cannot leak in
            Assert.Equal("T(a0b)", Inline("a\uE0000\uE001b"));
        }
    }
}
