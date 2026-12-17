using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using PS = DCAccelerate.Lib.PileSequence;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The Number Unmarked Piles dialog (port of the NumberWindow class in
    /// 12_Struct.panel/02_NumberUnmarkedPiles.pushbutton/script.py, XAML
    /// lib/pymep_pile_number.xaml). The script's module globals it reads
    /// (the category names, the numbered and unmarked piles by category,
    /// their plan points, the selection, the settings and the write_preview
    /// function) are handed in.
    /// </summary>
    public partial class PileNumberWindow : Window
    {
        public const string DEFAULT_CATEGORY = "Structural Foundations";
        public const string SETTINGS_CATEGORY = "pile_number_category";
        public const string SETTINGS_MODE = "pile_number_mode";
        public const string SETTINGS_ORDER = "pile_number_order";

        /// <summary>write_preview(plan, ignored, category) -> path.</summary>
        public delegate string PreviewWriter(PS.Plan plan, List<PS.IgnoredMark> ignored, string category);

        /// <summary>What Apply hands back to the script (the Python result dict).</summary>
        public sealed class NumberResult
        {
            public PS.Plan Plan { get; set; }
            public string Category { get; set; }
            public string Mode { get; set; }
            public string Order { get; set; }
            public List<PS.IgnoredMark> Ignored { get; set; }
        }

        private readonly List<string> _categoryNames;
        private readonly Dictionary<string, List<(long id, string mark)>> _numbered;
        private readonly Dictionary<string, List<long>> _unmarked;
        private readonly Dictionary<long, (double x, double y)> _points;
        private readonly HashSet<long> _selected;
        private readonly PreviewWriter _writePreview;

        private bool _ready;
        private Dictionary<string, List<PS.Entry>> _groups = new Dictionary<string, List<PS.Entry>>();
        private List<PS.IgnoredMark> _ignored = new List<PS.IgnoredMark>();
        private List<string> _prefixKeys = new List<string>();
        private List<((long low, long high) bounds, List<PS.Entry> entries)> _sets =
            new List<((long low, long high) bounds, List<PS.Entry> entries)>();

        /// <summary>self.result - null when the dialog was cancelled or closed.</summary>
        public NumberResult Result { get; private set; }

        public PileNumberWindow(List<string> categoryNames, Dictionary<string, List<(long id, string mark)>> numbered,
                                Dictionary<string, List<long>> unmarked, Dictionary<long, (double x, double y)> points,
                                HashSet<long> selected, JObj settings, PreviewWriter writePreview)
        {
            _categoryNames = categoryNames;
            _numbered = numbered;
            _unmarked = unmarked;
            _points = points;
            _selected = selected;
            _writePreview = writePreview;
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            _ready = false;
            foreach (string name in _categoryNames)
                CmbCategory.Items.Add(Py.Fmt("{0}  ({1} without a mark)", name, _unmarked[name].Count));
            foreach ((string key, string label) o in PS.ORDERS)
                CmbOrder.Items.Add(o.label);
            List<string> keys = PS.ORDERS.Select(o => o.key).ToList();
            object order = settings.Get(SETTINGS_ORDER);
            if (!Py.Truthy(order)) order = "placement";
            var orderKey = order as string;
            CmbOrder.SelectedIndex = orderKey != null && keys.Contains(orderKey) ? keys.IndexOf(orderKey) : 0;
            if (Equals(settings.Get(SETTINGS_MODE), "gaps"))
                RadGaps.IsChecked = true;
            else
                RadAbove.IsChecked = true;
            object remembered = settings.Get(SETTINGS_CATEGORY);
            if (!Py.Truthy(remembered)) remembered = DEFAULT_CATEGORY;
            var rememberedName = remembered as string;
            CmbCategory.SelectedIndex = rememberedName != null && _categoryNames.Contains(rememberedName)
                ? _categoryNames.IndexOf(rememberedName) : 0;
            _ready = true;
            LoadCategory();
        }

        // -- reading the dialog -------------------------------------------------

        public string Category()
        {
            int i = CmbCategory.SelectedIndex;
            if (i < 0 || i >= _categoryNames.Count)
                return _categoryNames[0];
            return _categoryNames[i];
        }

        /// <summary>The chosen prefix; None when there is none to choose.</summary>
        private string PrefixKey()
        {
            int i = CmbPrefix.SelectedIndex;
            if (i < 0 || i >= _prefixKeys.Count)
                return null;
            return _prefixKeys[i];
        }

        private List<PS.Entry> GroupEntries()
        {
            string k = PrefixKey();
            return k != null ? Py.Get(_groups, k, new List<PS.Entry>()) : new List<PS.Entry>();
        }

        private int GroupWidth()
        {
            List<int> ws = GroupEntries().Select(e => e.Width).ToList();
            return ws.Count > 0 ? PS.Dominant(ws).Value : 4;
        }

        public string Mode()
        {
            try
            {
                return RadGaps.IsChecked == true ? "gaps" : "above";
            }
            catch (Exception)
            {
                return "above";
            }
        }

        public string Order()
        {
            int i = CmbOrder.SelectedIndex;
            List<string> keys = PS.ORDERS.Select(o => o.key).ToList();
            return 0 <= i && i < keys.Count ? keys[i] : "placement";
        }

        private List<long> SelectedUnmarked()
        {
            return Py.Get(_unmarked, Category(), new List<long>()).Where(i => _selected.Contains(i)).ToList();
        }

        private List<long> Targets()
        {
            List<long> ids = Py.Get(_unmarked, Category(), new List<long>());
            try
            {
                if (ChkSelected.IsChecked == true)
                    ids = SelectedUnmarked();
            }
            catch (Exception)
            {
            }
            return PS.OrderUnmarked(ids, _points, Order());
        }

        /// <summary>(bounds, error): the typed set wins over the chosen one.</summary>
        private ((long low, long high)? bounds, string err) Bounds()
        {
            string typed = Py.Strip(TxtSet.Text ?? "");
            if (typed.Length > 0)
            {
                List<long> nums;
                try
                {
                    nums = PS.ParseNumbers(typed);
                }
                catch (ValueError)
                {
                    nums = new List<long>();
                }
                if (nums.Count != 1)
                    return (null, "Type one number in the set to use, such as 3001 or P3001.");
                int digits = Py.Fmt("{0}", nums[0]).Length;
                return (PS.SetBounds(nums[0], Math.Max(digits, _prefixKeys.Count > 0 ? GroupWidth() : digits)), "");
            }
            int i = CmbSet.SelectedIndex;
            if (i < 0 || i >= _sets.Count)
                return (null, "Choose a set, or type a number in the set to use.");
            return (_sets[i].bounds, "");
        }

        /// <summary>The plan and the prefix / width it writes, or (None, error).</summary>
        private (PS.Plan plan, string err) Numbering()
        {
            List<long> ids = Targets();
            if (ids.Count == 0)
                return (null, ChkSelected.IsChecked == true
                    ? "None of the selected elements is an unmarked pile of this category."
                    : "No pile of this category has an empty Mark.");
            ((long low, long high)? bb, string err) = Bounds();
            if (bb == null)
                return (null, err);
            (long low, long high) b = bb.Value;
            List<PS.Entry> entries = GroupEntries().Where(e => b.low <= e.Number && e.Number <= b.high).ToList();
            string prefix;
            if (_prefixKeys.Count > 0)
            {
                prefix = PS.Dominant((entries.Count > 0 ? entries : GroupEntries()).Select(e => e.Prefix));
            }
            else
            {
                prefix = Py.Strip(TxtPrefix.Text ?? "");
                if (prefix.Length == 0) prefix = "P";
            }
            int width = entries.Count > 0 ? PS.Dominant(entries.Select(e => e.Width)).Value : Py.Fmt("{0}", b.high).Length;
            HashSet<long> used = PS.NumbersInUse(entries, _ignored, PrefixKey(), b);
            PS.Plan plan;
            try
            {
                plan = PS.PlanNumbering(entries, ids, b, Mode(), prefix, width, used);
            }
            catch (ValueError ex)
            {
                return (null, Py.Fmt("{0}", ex.Message));
            }
            plan.Prefix = prefix;
            plan.Width = width;
            plan.Bounds = b;
            return (plan, "");
        }

        // -- filling the dialog -------------------------------------------------

        private static void ShowControl(UIElement ctl, bool on)
        {
            try
            {
                ctl.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception)
            {
            }
        }

        private void LoadCategory()
        {
            var grouped = PS.GroupMarks(Py.Get(_numbered, Category(), new List<(long id, string mark)>()));
            _groups = grouped.groups;
            _ignored = grouped.ignored;
            _prefixKeys = Py.Sorted(_groups.Keys, k => (-_groups[k].Count, k));
            CmbPrefix.Items.Clear();
            foreach (string k in _prefixKeys)
                CmbPrefix.Items.Add(PS.GroupLabel(k, _groups[k]));
            ShowControl(TxtPrefix, _prefixKeys.Count == 0);
            ShowControl(TxtPrefixHint, _prefixKeys.Count == 0);
            if (_prefixKeys.Count == 0 && Py.Strip(TxtPrefix.Text ?? "").Length == 0)
                TxtPrefix.Text = "P";
            if (_prefixKeys.Count > 0)
                CmbPrefix.SelectedIndex = _prefixKeys.Contains("P") ? _prefixKeys.IndexOf("P") : 0;
            LoadSets();
            int nSel = SelectedUnmarked().Count;
            ChkSelected.IsEnabled = nSel > 0;
            if (nSel == 0)
                ChkSelected.IsChecked = false;
            ChkSelected.Content = nSel > 0
                ? Py.Fmt("only the piles selected in the model ({0} of them have no mark)", nSel)
                : "only the piles selected in the model (none selected)";
            Refresh();
        }

        private void LoadSets()
        {
            _sets = PS.SplitSets(GroupEntries());
            CmbSet.Items.Clear();
            foreach (var s in _sets)
                CmbSet.Items.Add(PS.SetLabel(s.bounds, s.entries));
            if (_sets.Count > 0)
                CmbSet.SelectedIndex = 0;
        }

        private void Refresh()
        {
            if (!_ready)
                return;
            int n = Py.Get(_unmarked, Category(), new List<long>()).Count;
            int nSel = SelectedUnmarked().Count;
            TxtUnmarked.Text = Py.Fmt("{0} element(s) of {1} have an empty Mark{2}.",
                                      n, Category(), nSel > 0 ? Py.Fmt(" - {0} of them selected", nSel) : "");
            (PS.Plan plan, string err) = Numbering();
            TxtPlan.Text = plan != null ? PS.NumberingText(plan, plan.Prefix, plan.Width) : err;
            StatusText.Text = "";
        }

        // -- handlers -----------------------------------------------------------

        private void on_category_changed(object sender, SelectionChangedEventArgs args)
        {
            if (_ready)
                LoadCategory();
        }

        private void on_prefix_changed(object sender, SelectionChangedEventArgs args)
        {
            if (_ready)
            {
                LoadSets();
                Refresh();
            }
        }

        /// <summary>Wired to selection, text and check changes alike.</summary>
        private void on_changed(object sender, RoutedEventArgs args)
        {
            Refresh();
        }

        private void on_preview(object sender, RoutedEventArgs args)
        {
            (PS.Plan plan, string err) = Numbering();
            if (plan == null)
            {
                StatusText.Text = err;
                return;
            }
            try
            {
                string path = _writePreview(plan, _ignored, Category());
                DashboardLaunch.LaunchHtml(path);
                StatusText.Text = "";
                TxtPlan.Text = PS.NumberingText(plan, plan.Prefix, plan.Width) +
                               Py.Fmt("  Preview opened: {0}", path);
            }
            catch (Exception ex)
            {
                StatusText.Text = Py.Fmt("Could not write the preview: {0}", ex.Message);
            }
        }

        private void on_apply(object sender, RoutedEventArgs args)
        {
            (PS.Plan plan, string err) = Numbering();
            if (plan == null)
            {
                StatusText.Text = err;
                return;
            }
            Result = new NumberResult
            {
                Plan = plan, Category = Category(), Mode = Mode(), Order = Order(), Ignored = _ignored
            };
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Result = null;
            Close();
        }
    }
}
