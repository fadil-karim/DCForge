using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DCAccelerate.Core;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Ports of tests/test_ribbon.py and tests/test_ribbon_panels.py: every
    /// panel on the tab can be turned off and on from Settings - its title
    /// must match an entry of RibbonPanels.HIDEABLE_PANELS (the versioned
    /// Setup panel is the one exception) and no entry may be left over.
    /// The panel titles come from the ribbon manifest the add-in builds
    /// its tab from.
    /// </summary>
    public class RibbonTests
    {
        private static JObj Manifest()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "content", "ribbon.json");
            return (JObj)Json.Load(path);
        }

        private static List<JObj> Panels()
        {
            return Manifest().GetArr("panels").Cast<JObj>().ToList();
        }

        private static IEnumerable<JObj> Buttons(JArr items)
        {
            foreach (JObj it in items)
            {
                if (it.GetStr("type") == "pushbutton") yield return it;
                else foreach (var b in Buttons(it.GetArr("items"))) yield return b;
            }
        }

        [Fact]
        public void Every_hideable_panel_matches_itself()
        {
            foreach (var name in RibbonPanels.HIDEABLE_PANELS)
                Assert.Equal(name, RibbonPanels.PanelKey(name));
        }

        [Fact]
        public void Longest_prefix_wins()
        {
            Assert.Equal("Pipe Networks", RibbonPanels.PanelKey("Pipe Networks"));
            Assert.Equal("Networks", RibbonPanels.PanelKey("Networks"));
        }

        [Fact]
        public void Versioned_and_unknown_titles()
        {
            Assert.Null(RibbonPanels.PanelKey("pyMEP v1.147.0"));
            Assert.Null(RibbonPanels.PanelKey(Brand.Name + " v1.0.0"));
            Assert.Null(RibbonPanels.PanelKey("Something Else"));
        }

        [Fact]
        public void Every_panel_is_hideable_and_resolves_to_itself()
        {
            foreach (var p in Panels())
            {
                if (p.GetBool("setup")) continue;                // the Setup panel stays
                string title = p.GetStr("title");
                Assert.Equal(title, RibbonPanels.PanelKey(title));
            }
        }

        [Fact]
        public void No_stale_entries_and_entries_are_unique()
        {
            var titles = Panels().Where(p => !p.GetBool("setup")).Select(p => p.GetStr("title")).ToList();
            foreach (var entry in RibbonPanels.HIDEABLE_PANELS)
                Assert.Contains(titles, t => t.StartsWith(entry, StringComparison.Ordinal));
            Assert.Equal(RibbonPanels.HIDEABLE_PANELS.Length, RibbonPanels.HIDEABLE_PANELS.Distinct().Count());
        }

        [Fact]
        public void Manifest_is_complete()
        {
            var m = Manifest();
            Assert.Equal("{brand}", m.GetStr("tab"));
            var panels = Panels();
            Assert.Equal(20, panels.Count);
            Assert.True(panels[0].GetBool("setup"));
            Assert.Equal("{brand} {version}", panels[0].GetStr("title"));
            var buttons = panels.SelectMany(p => Buttons(p.GetArr("items"))).ToList();
            Assert.Equal(61, buttons.Count);
            // one command class per button, every button titled and bundle-named
            Assert.Equal(buttons.Count, buttons.Select(b => b.GetStr("class")).Distinct().Count());
            foreach (var b in buttons)
            {
                Assert.False(string.IsNullOrEmpty(b.GetStr("title")));
                Assert.False(string.IsNullOrEmpty(b.GetStr("bundle")));
                Assert.StartsWith("DCAccelerate.Commands.", b.GetStr("class"));
                Assert.EndsWith("Command", b.GetStr("class"));
            }
        }

        [Fact]
        public void Hidden_panels_setting_reads_as_a_set()
        {
            var s = (JObj)Json.Parse("{\"hidden_panels\": [\"Networks\", \"Path\", 3]}");
            var hidden = RibbonPanels.HiddenFromSettings(s);
            Assert.Equal(2, hidden.Count);
            Assert.Contains("Networks", hidden);
            Assert.Empty(RibbonPanels.HiddenFromSettings(new JObj()));
        }
    }
}
