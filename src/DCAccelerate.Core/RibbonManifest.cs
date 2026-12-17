using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DCAccelerate.Core
{
    /// <summary>One entry of content/ribbon.json: a button, a stack or a split button.</summary>
    public sealed class RibbonItemDef
    {
        /// <summary>"pushbutton", "stack" or "splitpushbutton".</summary>
        public string Type = "";
        /// <summary>Internal name, unique inside its panel.</summary>
        public string Name = "";
        /// <summary>Ribbon caption (line breaks as "\n").</summary>
        public string Title = "";
        public string Tooltip = "";
        public string Author = "";
        /// <summary>Full name of the IExternalCommand class (push buttons only).</summary>
        public string Class = "";
        /// <summary>
        /// The command's short name - the default title of its dialogs and of
        /// its output window (e.g. "02_MergePipes").
        /// </summary>
        public string Bundle = "";
        /// <summary>Where the tool came from in pyMEP (documentation only).</summary>
        public string Source = "";
        /// <summary>Icon path relative to the content folder ("" = no icon).</summary>
        public string Icon = "";
        /// <summary>Dark-theme icon path relative to the content folder ("" = none).</summary>
        public string IconDark = "";
        /// <summary>Shown as a big icon with no caption (the name lives in the tooltip).</summary>
        public bool IconOnly;
        /// <summary>Children of a stack or split button.</summary>
        public List<RibbonItemDef> Items = new List<RibbonItemDef>();

        public bool IsButton { get { return Type == "pushbutton"; } }
        public bool IsStack { get { return Type == "stack"; } }
        public bool IsSplit { get { return Type == "splitpushbutton"; } }

        /// <summary>The caption on one line ("Merge Pipes").</summary>
        public string FlatTitle { get { return string.Join(" ", Py.Split(Title)); } }

        /// <summary>The tooltip as the ribbon shows it: the text, then the author block.</summary>
        public string FullTooltip
        {
            get
            {
                string tip = Tooltip ?? "";
                if (!string.IsNullOrEmpty(Author))
                    tip = (tip.Length > 0 ? tip + "\n\n" : "") + "Author(s):\n" + Author;
                return tip;
            }
        }
    }

    public sealed class RibbonPanelDef
    {
        public string Key = "";
        public string Title = "";
        public string Source = "";
        /// <summary>The versioned setup panel: never hidden, carries Settings.</summary>
        public bool Setup;
        public List<RibbonItemDef> Items = new List<RibbonItemDef>();
    }

    /// <summary>
    /// content/ribbon.json - the whole ribbon as data: tab, panels in order,
    /// buttons, stacks and split buttons. "{brand}" and "{version}" in any
    /// text are replaced when the file is read.
    /// </summary>
    public sealed class RibbonManifest
    {
        public string Tab = "";
        public List<RibbonPanelDef> Panels = new List<RibbonPanelDef>();

        public static RibbonManifest Load(string path, string brand, string versionTag)
        {
            return Parse(PyFile.Read(path), brand, versionTag);
        }

        public static RibbonManifest Parse(string json, string brand, string versionTag)
        {
            JObj root = Json.ParseObj(json);
            if (root == null) throw new ValueError("ribbon.json: not a JSON object");
            Func<string, string> x = s => (s ?? "").Replace("{brand}", brand ?? "").Replace("{version}", versionTag ?? "");
            var m = new RibbonManifest { Tab = x(root.GetStr("tab", "")) };
            foreach (object po in root.GetArr("panels") ?? new JArr())
            {
                var p = po as JObj;
                if (p == null) continue;
                var panel = new RibbonPanelDef
                {
                    Key = p.GetStr("key", ""),
                    Title = x(p.GetStr("title", "")),
                    Source = p.GetStr("source", ""),
                    Setup = p.GetBool("setup", false),
                };
                foreach (object io in p.GetArr("items") ?? new JArr())
                {
                    RibbonItemDef item = ParseItem(io as JObj, x);
                    if (item != null) panel.Items.Add(item);
                }
                m.Panels.Add(panel);
            }
            return m;
        }

        private static RibbonItemDef ParseItem(JObj o, Func<string, string> x)
        {
            if (o == null) return null;
            var item = new RibbonItemDef
            {
                Type = o.GetStr("type", "pushbutton"),
                Name = o.GetStr("name", ""),
                Title = x(o.GetStr("title", "")),
                Tooltip = x(o.GetStr("tooltip", "")),
                Author = x(o.GetStr("author", "")),
                Class = o.GetStr("class", ""),
                Bundle = o.GetStr("bundle", ""),
                Source = o.GetStr("source", ""),
                Icon = o.GetStr("icon", "") ?? "",
                IconDark = o.GetStr("icon_dark", "") ?? "",
                IconOnly = o.GetBool("icon_only", false),
            };
            foreach (object co in o.GetArr("items") ?? new JArr())
            {
                RibbonItemDef child = ParseItem(co as JObj, x);
                if (child != null) item.Items.Add(child);
            }
            return item;
        }

        /// <summary>Every push button of the ribbon, in ribbon order.</summary>
        public IEnumerable<RibbonItemDef> Buttons()
        {
            foreach (RibbonPanelDef p in Panels)
                foreach (RibbonItemDef b in Flatten(p.Items))
                    yield return b;
        }

        private static IEnumerable<RibbonItemDef> Flatten(IEnumerable<RibbonItemDef> items)
        {
            foreach (RibbonItemDef it in items)
            {
                if (it.IsButton) yield return it;
                else
                    foreach (RibbonItemDef c in Flatten(it.Items)) yield return c;
            }
        }

        /// <summary>The button a command class belongs to, or null.</summary>
        public RibbonItemDef FindByClass(string fullClassName)
        {
            return Buttons().FirstOrDefault(b => b.Class == fullClassName);
        }

        /// <summary>The panel a button sits in, or null.</summary>
        public RibbonPanelDef PanelOf(RibbonItemDef button)
        {
            return Panels.FirstOrDefault(p => Flatten(p.Items).Contains(button));
        }
    }
}
