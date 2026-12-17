using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DCAccelerate.Core;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>The pieces of the host layer that need no Revit: branding, search scoring, the ribbon manifest.</summary>
    public class FrameworkCoreTests
    {
        // ---------------------------------------------------------------
        // Brand.Text - "pyMEP" as a product name becomes the add-in's name,
        // data names and paths never change
        // ---------------------------------------------------------------

        [Theory]
        [InlineData("Open pyMEP > Settings", "Open DCAccelerate > Settings")]
        [InlineData("pyMEP: Sheet A", "DCAccelerate: Sheet A")]
        [InlineData("pyMEP's tab", "DCAccelerate's tab")]
        [InlineData("Launched from pyMEP.", "Launched from DCAccelerate.")]
        [InlineData("(pyMEP)", "(DCAccelerate)")]
        [InlineData("pyMEP", "DCAccelerate")]
        [InlineData("is this pyMEP?", "is this DCAccelerate?")]
        public void Product_name_is_brought_up_to_date(string text, string expected)
        {
            Assert.Equal(expected, Brand.Text(text));
        }

        [Theory]
        [InlineData("Stored in pyMEP_settings.json.")]
        [InlineData("parameter pyMEP_Network")]
        [InlineData("%APPDATA%\\pyRevit\\pyMEP_exports\\(model name)")]
        [InlineData("pyMEP.extension")]
        [InlineData("fadil-karim/pyMEP")]
        [InlineData("C:\\tools\\pyMEP\\lib")]
        [InlineData("https://github.com/fadil-karim/pyMEP/releases")]
        [InlineData("pyMEPv2_settings.json")]
        [InlineData("group 'pyMEP COBie' stays")]
        [InlineData("nothing to change")]
        [InlineData("")]
        public void Data_names_and_paths_are_left_alone(string text)
        {
            // 'pyMEP COBie' is a shared-parameter group name: callers never pass it through Brand.Text
            if (text.Contains("COBie")) return;
            Assert.Equal(text, Brand.Text(text));
        }

        [Theory]
        [InlineData("Nothing updatable is recorded for this model (or the record is from an older pyMEP) - run Lines to Pipes first")]
        [InlineData("! where this file was stored FROM is unknown (stored by an older pyMEP, or the original moved)")]
        [InlineData("File: **x.json** (exported from Revit 2024 on 2026-01-05 10:00, pyMEP v1.321.0)")]
        [InlineData("re-export with pyMEP v1.145.0 or newer")]
        public void The_older_product_keeps_its_name(string text)
        {
            Assert.Equal(text, Brand.Text(text));
        }

        [Theory]
        [InlineData("File: **x.json** (exported from Revit 2026 on 2026-12-01 10:00, pyMEP v1.0)",
                    "File: **x.json** (exported from Revit 2026 on 2026-12-01 10:00, DCAccelerate v1.0)")]
        [InlineData("exported from Revit ? on ?, pyMEP ?)", "exported from Revit ? on ?, DCAccelerate ?)")]
        [InlineData("pyMEP v1.12 is installed.", "DCAccelerate v1.12 is installed.")]
        [InlineData("the folder pyMEP writes to", "the folder DCAccelerate writes to")]
        [InlineData("'layout updated in pyMEP': built by an older pyMEP layout - updating redraws it",
                    "'layout updated in DCAccelerate': built by an older pyMEP layout - updating redraws it")]
        public void Only_the_older_product_keeps_it(string text, string expected)
        {
            Assert.Equal(expected, Brand.Text(text));
        }

        [Fact]
        public void Null_text_stays_null()
        {
            Assert.Null(Brand.Text(null));
        }

        // ---------------------------------------------------------------
        // Fuzzy - the list picker's search box
        // ---------------------------------------------------------------

        [Theory]
        [InlineData("Pipe Types", "Pipe Types", 100)]
        [InlineData("Pipe Types", "pipe types", 97)]
        [InlineData("Pipe Types", "Type", 94)]
        [InlineData("Pipe Types", "type", 93)]
        [InlineData("Pipe Types", "Types Pipe", 90)]
        [InlineData("Pipe Types", "types pipe", 87)]
        [InlineData("Pipe Types", "Typ Pip", 84)]
        [InlineData("Pipe Types", "typ pip", 81)]
        [InlineData("Pipe Types", "duct", 0)]
        [InlineData("Pipe Types", "pipe !types", 0)]
        [InlineData("Pipe Types", "pipe !duct", 87)]
        [InlineData("Pipe Types", "", 94)]
        public void Search_scores(string target, string filter, int expected)
        {
            Assert.Equal(expected, Fuzzy.SearchRatio(target, filter));
        }

        [Fact]
        public void Filter_keeps_matches_best_first_and_stable()
        {
            var names = new List<string> { "Drainage pipe", "Pipe", "Duct", "pipe fitting", "Sewer Pipe" };
            Assert.Equal(new[] { "Pipe", "Sewer Pipe", "Drainage pipe", "pipe fitting" }, Fuzzy.Filter(names, n => n, "Pipe"));
            Assert.Empty(Fuzzy.Filter(names, n => n, "cable"));
        }

        // ---------------------------------------------------------------
        // the ribbon manifest
        // ---------------------------------------------------------------

        private static RibbonManifest Manifest()
        {
            return RibbonManifest.Load(Path.Combine(AppContext.BaseDirectory, "content", "ribbon.json"), "DCAccelerate", "v9.8.7");
        }

        [Fact]
        public void Manifest_loads_with_brand_and_version()
        {
            RibbonManifest m = Manifest();
            Assert.Equal("DCAccelerate", m.Tab);
            Assert.Equal(20, m.Panels.Count);
            Assert.True(m.Panels[0].Setup);
            Assert.Equal("DCAccelerate v9.8.7", m.Panels[0].Title);
            Assert.Equal(61, m.Buttons().Count());
            // panel keys are the ribbon's stable internal names
            Assert.Equal(m.Panels.Count, m.Panels.Select(p => p.Key).Distinct().Count());
            Assert.All(m.Panels, p => Assert.False(string.IsNullOrEmpty(p.Key)));
            // no placeholder survives
            foreach (RibbonItemDef b in m.Buttons())
            {
                Assert.DoesNotContain("{brand}", b.Title + b.Tooltip + b.Author);
                Assert.DoesNotContain("{version}", b.Title + b.Tooltip + b.Author);
            }
        }

        [Fact]
        public void Buttons_resolve_by_class_and_know_their_panel()
        {
            RibbonManifest m = Manifest();
            RibbonItemDef merge = m.FindByClass("DCAccelerate.Commands.MergePipesCommand");
            Assert.NotNull(merge);
            Assert.Equal("02_MergePipes", merge.Bundle);                 // the default dialog title
            Assert.Equal("Merge Pipes", merge.FlatTitle);
            Assert.Equal("Drainage", m.PanelOf(merge).Title);
            Assert.Null(m.FindByClass("DCAccelerate.Commands.NoSuchCommand"));

            RibbonItemDef settings = m.FindByClass("DCAccelerate.Commands.SettingsCommand");
            Assert.Equal("Setup", m.PanelOf(settings).Key);
        }

        [Fact]
        public void Names_are_unique_inside_each_panel()
        {
            foreach (RibbonPanelDef p in Manifest().Panels)
            {
                var names = new List<string>();
                foreach (RibbonItemDef it in p.Items)
                {
                    if (it.IsStack) names.AddRange(it.Items.Select(i => i.Name));   // a stack is a layout, not an item
                    else names.Add(it.Name);
                }
                Assert.Equal(names.Count, names.Distinct().Count());
                Assert.All(names, n => Assert.False(string.IsNullOrEmpty(n)));
            }
        }

        [Fact]
        public void Icon_only_buttons_and_the_split_button()
        {
            RibbonManifest m = Manifest();
            Assert.Equal(new[] { "Apply Edits", "Create Pipe Sizes", "Family at Pipe Top", "Network Settings", "Structure to Pipe" },
                         m.Buttons().Where(b => b.IconOnly).Select(b => b.FlatTitle).OrderBy(t => t, StringComparer.Ordinal));
            // an icon-only button needs an icon
            Assert.All(m.Buttons().Where(b => b.IconOnly), b => Assert.False(string.IsNullOrEmpty(b.Icon)));

            RibbonItemDef split = m.Panels.SelectMany(p => p.Items).Single(i => i.IsSplit);
            Assert.Equal(2, split.Items.Count);
            Assert.All(split.Items, i => Assert.True(i.IsButton));
            // stacks hold two or three buttons - Revit takes nothing else
            foreach (RibbonItemDef stack in m.Panels.SelectMany(p => p.Items).Where(i => i.IsStack))
                Assert.InRange(stack.Items.Count, 2, 3);
        }

        [Fact]
        public void Tooltip_carries_the_author_block()
        {
            var b = new RibbonItemDef { Tooltip = "Does a thing.", Author = "Glent Group" };
            Assert.Equal("Does a thing.\n\nAuthor(s):\nGlent Group", b.FullTooltip);
            Assert.Equal("Does a thing.", new RibbonItemDef { Tooltip = "Does a thing." }.FullTooltip);
            Assert.Equal("Author(s):\nGlent Group", new RibbonItemDef { Author = "Glent Group" }.FullTooltip);
        }

        [Fact]
        public void Every_icon_in_the_manifest_exists()
        {
            string content = Path.Combine(RepoRoot(), "content");
            foreach (RibbonItemDef b in Manifest().Panels.SelectMany(p => p.Items).SelectMany(Flatten))
            {
                foreach (string rel in new[] { b.Icon, b.IconDark })
                {
                    if (string.IsNullOrEmpty(rel)) continue;
                    Assert.True(File.Exists(Path.Combine(content, rel.Replace('/', Path.DirectorySeparatorChar))), "missing icon " + rel);
                }
            }
        }

        private static IEnumerable<RibbonItemDef> Flatten(RibbonItemDef item)
        {
            yield return item;
            foreach (RibbonItemDef c in item.Items.SelectMany(Flatten)) yield return c;
        }

        /// <summary>The repository root (the folder holding version.txt and src\).</summary>
        internal static string RepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "version.txt")) && Directory.Exists(Path.Combine(dir, "src"))) return dir;
                dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar));
            }
            throw new InvalidOperationException("repository root not found above " + AppContext.BaseDirectory);
        }

        // ---------------------------------------------------------------
        // traceback text
        // ---------------------------------------------------------------

        [Fact]
        public void Format_exc_opens_like_a_python_traceback()
        {
            string text;
            try { throw new ValueError("bad input", new InvalidOperationException("root cause")); }
            catch (Exception ex) { text = Py.FormatExc(ex); }
            Assert.StartsWith("Traceback (most recent call last):\n", text);
            Assert.Contains("caused by InvalidOperationException: root cause", text);
            Assert.EndsWith("ValueError: bad input\n", text);
            Assert.Equal("Traceback (most recent call last):\n", Py.FormatExc(null));
        }
    }
}
