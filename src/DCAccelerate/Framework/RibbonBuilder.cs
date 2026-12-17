using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;
using DCAccelerate.Core;
using AW = Autodesk.Windows;

namespace DCAccelerate.Framework
{
    /// <summary>
    /// Builds the ribbon tab from content\ribbon.json: panels in order, big
    /// buttons, stacked columns, the split button, icon-only buttons and the
    /// hidden-panels choice from Settings > Ribbon Panels.
    ///
    /// Build() is an "upsert": what is not on the ribbon yet is created, what
    /// is there already is re-pointed at THIS build's assembly and brought up
    /// to date. That is what lets Install Update switch a running session
    /// over to a new version without restarting Revit.
    /// </summary>
    public static class RibbonBuilder
    {
        private const int IconSmall = 16;
        private const int IconLarge = 32;

        /// <summary>A stack of this many (or more) buttons is never restyled - it would re-flow the row.</summary>
        private const int UntouchedStackSize = 3;

        /// <summary>The ribbon host: UIControlledApplication at startup, UIApplication later on.</summary>
        public sealed class Host
        {
            public Action<string> CreateTab;
            public Func<string, string, RibbonPanel> CreatePanel;
            public Func<string, IList<RibbonPanel>> GetPanels;

            public static Host From(UIControlledApplication app)
            {
                return new Host { CreateTab = app.CreateRibbonTab, CreatePanel = app.CreateRibbonPanel, GetPanels = app.GetRibbonPanels };
            }

            public static Host From(UIApplication app)
            {
                return new Host { CreateTab = app.CreateRibbonTab, CreatePanel = app.CreateRibbonPanel, GetPanels = app.GetRibbonPanels };
            }
        }

        /// <summary>Create or refresh the whole tab. Returns the number of buttons now pointing at this build.</summary>
        public static int Build(Host host, RibbonManifest manifest, string assemblyPath, string contentRoot, bool dark)
        {
            string tab = manifest.Tab;
            try { host.CreateTab(tab); }
            catch (Exception) { /* the tab is there already */ }

            IList<RibbonPanel> existing;
            try { existing = host.GetPanels(tab) ?? new List<RibbonPanel>(); }
            catch (Exception) { existing = new List<RibbonPanel>(); }

            int count = 0;
            foreach (RibbonPanelDef pd in manifest.Panels)
            {
                // the internal name stays put across versions; the caption may change ("DCAccelerate v1.2.0")
                RibbonPanel panel = existing.FirstOrDefault(p => p.Name == pd.Key);
                if (panel == null) panel = host.CreatePanel(tab, pd.Key);
                try { if (panel.Title != pd.Title) panel.Title = pd.Title; } catch (Exception) { }

                var have = new Dictionary<string, RibbonItem>();
                foreach (RibbonItem i in SafeItems(panel))
                {
                    try { if (!have.ContainsKey(i.Name)) have[i.Name] = i; }
                    catch (Exception) { }
                }
                try { panel.Visible = true; } catch (Exception) { }
                foreach (RibbonItemDef item in pd.Items)
                {
                    try { count += Upsert(panel, have, item, assemblyPath, contentRoot, dark); }
                    catch (Exception) { }
                }

                // a tool that left the manifest cannot be removed from a
                // running ribbon - it is hidden until Revit restarts
                var wanted = new HashSet<string>();
                foreach (RibbonItemDef item in pd.Items)
                {
                    wanted.Add(item.Name ?? "");
                    if (item.IsStack) foreach (RibbonItemDef b in item.Items) wanted.Add(b.Name ?? "");
                }
                foreach (KeyValuePair<string, RibbonItem> kv in have)
                {
                    if (wanted.Contains(kv.Key)) continue;
                    try { kv.Value.Visible = false; } catch (Exception) { }
                }
            }

            // the same goes for a whole panel
            foreach (RibbonPanel old in existing)
            {
                try
                {
                    string name = old.Name;
                    if (!manifest.Panels.Any(pd => pd.Key == name)) old.Visible = false;
                }
                catch (Exception) { }
            }
            return count;
        }

        private static IEnumerable<RibbonItem> SafeItems(RibbonPanel panel)
        {
            try { return panel.GetItems() ?? new List<RibbonItem>(); }
            catch (Exception) { return new List<RibbonItem>(); }
        }

        private static PushButtonData Data(RibbonItemDef b, string assemblyPath, string contentRoot, bool dark)
        {
            var data = new PushButtonData(b.Name, b.Title, assemblyPath, b.Class);
            string tip = b.FullTooltip;
            if (tip.Length > 0) data.ToolTip = tip;
            ImageSource large = LoadIcon(contentRoot, b, IconLarge, dark);
            ImageSource small = LoadIcon(contentRoot, b, IconSmall, dark);
            if (large != null) data.LargeImage = large;
            if (small != null) data.Image = small;
            return data;
        }

        private static void Refresh(PushButton pb, RibbonItemDef b, string assemblyPath, string contentRoot, bool dark)
        {
            pb.AssemblyName = assemblyPath;
            pb.ClassName = b.Class;
            try { if (pb.ItemText != b.Title) pb.ItemText = b.Title; } catch (Exception) { }
            try { pb.ToolTip = b.FullTooltip; } catch (Exception) { }
            try
            {
                ImageSource large = LoadIcon(contentRoot, b, IconLarge, dark);
                ImageSource small = LoadIcon(contentRoot, b, IconSmall, dark);
                if (large != null) pb.LargeImage = large;
                if (small != null) pb.Image = small;
            }
            catch (Exception) { }
            try { pb.Visible = true; } catch (Exception) { }
        }

        private static int Upsert(RibbonPanel panel, Dictionary<string, RibbonItem> have, RibbonItemDef item,
                                  string assemblyPath, string contentRoot, bool dark)
        {
            if (item.IsButton)
            {
                RibbonItem found;
                if (have.TryGetValue(item.Name, out found) && found is PushButton)
                    Refresh((PushButton)found, item, assemblyPath, contentRoot, dark);
                else
                    panel.AddItem(Data(item, assemblyPath, contentRoot, dark));
                return 1;
            }

            if (item.IsStack)
            {
                List<RibbonItemDef> buttons = item.Items.Where(i => i.IsButton).ToList();
                List<RibbonItemDef> missing = buttons.Where(b => !(have.ContainsKey(b.Name) && have[b.Name] is PushButton)).ToList();
                foreach (RibbonItemDef b in buttons.Except(missing))
                    Refresh((PushButton)have[b.Name], b, assemblyPath, contentRoot, dark);
                if (missing.Count == buttons.Count && (buttons.Count == 2 || buttons.Count == 3))
                {
                    List<PushButtonData> data = buttons.Select(b => Data(b, assemblyPath, contentRoot, dark)).ToList();
                    if (data.Count == 2) panel.AddStackedItems(data[0], data[1]);
                    else panel.AddStackedItems(data[0], data[1], data[2]);
                }
                else
                {
                    // a button new to an existing column (or an odd-sized
                    // stack) cannot join it in a running session: it goes on
                    // the panel on its own until Revit restarts
                    foreach (RibbonItemDef b in missing) panel.AddItem(Data(b, assemblyPath, contentRoot, dark));
                }
                return buttons.Count;
            }

            if (item.IsSplit)
            {
                SplitButton split = null;
                RibbonItem found;
                if (have.TryGetValue(item.Name, out found)) split = found as SplitButton;
                if (split == null) split = panel.AddItem(new SplitButtonData(item.Name, item.Title)) as SplitButton;
                if (split == null) return 0;

                Dictionary<string, PushButton> children;
                try { children = (split.GetItems() ?? new List<PushButton>()).ToDictionary(c => c.Name, c => c); }
                catch (Exception) { children = new Dictionary<string, PushButton>(); }
                int n = 0;
                foreach (RibbonItemDef b in item.Items.Where(i => i.IsButton))
                {
                    PushButton child;
                    if (children.TryGetValue(b.Name, out child)) Refresh(child, b, assemblyPath, contentRoot, dark);
                    else split.AddPushButton(Data(b, assemblyPath, contentRoot, dark));
                    n++;
                }
                // the top half keeps the split button's own caption and icon
                // and always runs the first entry
                try { split.IsSynchronizedWithCurrentItem = false; } catch (Exception) { }
                try { if (split.ItemText != item.Title) split.ItemText = item.Title; } catch (Exception) { }
                try
                {
                    string tip = item.FullTooltip;
                    if (tip.Length > 0) split.ToolTip = tip;
                    ImageSource large = LoadIcon(contentRoot, item, IconLarge, dark);
                    ImageSource small = LoadIcon(contentRoot, item, IconSmall, dark);
                    if (large != null) split.LargeImage = large;
                    if (small != null) split.Image = small;
                }
                catch (Exception) { }
                return n;
            }
            return 0;
        }

        // -----------------------------------------------------------------
        // icons
        // -----------------------------------------------------------------

        /// <summary>
        /// An icon file as a ribbon image of <paramref name="size"/> units,
        /// decoded at twice that many pixels so it stays crisp on scaled
        /// screens. null when the item has no icon.
        /// </summary>
        public static ImageSource LoadIcon(string contentRoot, RibbonItemDef item, int size, bool dark)
        {
            try
            {
                string rel = dark && !string.IsNullOrEmpty(item.IconDark) ? item.IconDark : item.Icon;
                if (string.IsNullOrEmpty(rel)) return null;
                string path = Path.Combine(contentRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(path)) return null;

                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.UriSource = new Uri(path, UriKind.Absolute);
                bi.DecodePixelHeight = size * 2;
                bi.EndInit();

                // same pixels, but measured as size x size units
                int stride = bi.PixelWidth * ((bi.Format.BitsPerPixel + 7) / 8);
                var pixels = new byte[stride * bi.PixelHeight];
                bi.CopyPixels(pixels, stride, 0);
                double dpi = 96.0 * bi.PixelHeight / size;
                BitmapSource result = BitmapSource.Create(bi.PixelWidth, bi.PixelHeight, dpi, dpi, bi.Format, bi.Palette, pixels, stride);
                result.Freeze();
                return result;
            }
            catch (Exception) { return null; }
        }

        // -----------------------------------------------------------------
        // the parts only the underlying Autodesk.Windows ribbon can do
        // -----------------------------------------------------------------

        private static AW.RibbonTab FindTab(string title)
        {
            AW.RibbonControl ribbon = AW.ComponentManager.Ribbon;
            if (ribbon == null) return null;
            foreach (AW.RibbonTab tab in ribbon.Tabs)
            {
                try { if (tab.Title == title) return tab; }
                catch (Exception) { }
            }
            return null;
        }

        /// <summary>
        /// Show the manifest's icon-only buttons BIG with no caption (their
        /// names live in the tooltips). Stacks are limited to small text
        /// buttons through the official API; the underlying ribbon takes
        /// Size / ShowText happily. True when the tab was found.
        /// </summary>
        public static bool DressIconOnly(RibbonManifest manifest)
        {
            try
            {
                AW.RibbonTab tab = FindTab(manifest.Tab);
                if (tab == null) return false;
                var names = new HashSet<string>(manifest.Buttons().Where(b => b.IconOnly).Select(b => b.FlatTitle));
                foreach (AW.RibbonPanel panel in tab.Panels)
                {
                    try { Enlarge(panel.Source.Items, names, 0); }
                    catch (Exception) { }
                }
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>How many buttons sit in this container (row breaks are ribbon items too).</summary>
        private static int ButtonCount(IEnumerable<AW.RibbonItem> items)
        {
            int n = 0;
            foreach (AW.RibbonItem it in items)
            {
                if (SubItems(it) != null) continue;
                if (it.Text != null) n++;
            }
            return n;
        }

        /// <summary>The items inside a container item (a stack's row panel, a split button), else null.</summary>
        private static IEnumerable<AW.RibbonItem> SubItems(AW.RibbonItem item)
        {
            var row = item as AW.RibbonRowPanel;
            if (row != null) return row.Items;
            var list = item as AW.RibbonListButton;
            if (list != null) return list.Items;
            return null;
        }

        private static void Enlarge(IEnumerable<AW.RibbonItem> items, HashSet<string> names, int siblings)
        {
            foreach (AW.RibbonItem item in items.ToList())
            {
                IEnumerable<AW.RibbonItem> sub = SubItems(item);
                if (sub != null)
                {
                    Enlarge(sub, names, ButtonCount(sub));
                    continue;
                }
                if (siblings >= UntouchedStackSize) continue;
                string text;
                try { text = string.Join(" ", Py.Split(item.Text ?? "")); }
                catch (Exception) { continue; }
                if (!names.Contains(text)) continue;
                try
                {
                    if (item.LargeImage == null && item.Image != null) item.LargeImage = item.Image;
                    item.Size = AW.RibbonItemSize.Large;
                    item.ShowText = false;
                }
                catch (Exception) { }
            }
        }

        /// <summary>
        /// Show / hide the tab's panels: every hideable panel whose title
        /// prefix sits in <paramref name="hiddenTitles"/> goes invisible, the
        /// rest come (back) on. The versioned setup panel is never hidden -
        /// it carries Settings itself. Returns true when the tab was found.
        /// Never raises. (Port of pymep_ribbon.apply_panel_visibility.)
        /// </summary>
        public static bool ApplyPanelVisibility(IEnumerable<string> hiddenTitles, string tabTitle = null)
        {
            var hidden = new HashSet<string>(hiddenTitles ?? Enumerable.Empty<string>());
            try
            {
                tabTitle = tabTitle ?? Brand.Name;
                AW.RibbonTab tab = FindTab(tabTitle);
                if (tab == null) return false;
                foreach (AW.RibbonPanel panel in tab.Panels)
                {
                    string title;
                    try { title = panel.Source.Title ?? ""; }
                    catch (Exception) { continue; }
                    if (title.StartsWith(tabTitle, StringComparison.Ordinal)) continue;     // the Setup panel stays
                    string key = RibbonPanels.PanelKey(title);
                    if (key == null) continue;
                    try { panel.IsVisible = !hidden.Contains(key); }
                    catch (Exception) { }
                }
                return true;
            }
            catch (Exception) { }
            return false;
        }

        /// <summary>The hidden-panels choice from the settings file, applied.</summary>
        public static bool ApplySavedPanelVisibility()
        {
            try
            {
                string tab = Session.Manifest != null ? Session.Manifest.Tab : null;
                return ApplyPanelVisibility(RibbonPanels.HiddenFromSettings(Config.LoadSettings()), tab);
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// Sort the tab's panels into manifest order (panels added during a
        /// running session are appended by Revit; the underlying ribbon can
        /// move them).
        /// </summary>
        public static void ReorderPanels(RibbonManifest manifest)
        {
            try
            {
                AW.RibbonTab tab = FindTab(manifest.Tab);
                if (tab == null) return;
                List<string> order = manifest.Panels.Select(p => p.Title).ToList();
                Func<AW.RibbonPanel, int> rank = panel =>
                {
                    string title;
                    try { title = panel.Source.Title ?? ""; }
                    catch (Exception) { title = ""; }
                    int i = order.IndexOf(title);
                    return i >= 0 ? i : order.Count;
                };
                // selection sort via ObservableCollection.Move - the collection
                // is live WPF state, so Move (not Remove/Insert) keeps it happy
                int n = tab.Panels.Count;
                for (int target = 0; target < n; target++)
                {
                    int best = target;
                    for (int j = target + 1; j < n; j++)
                        if (rank(tab.Panels[j]) < rank(tab.Panels[best])) best = j;
                    if (best != target) tab.Panels.Move(best, target);
                }
            }
            catch (Exception) { }
        }
    }
}
