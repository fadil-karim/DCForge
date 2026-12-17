using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using ElementId = Autodesk.Revit.DB.ElementId;

namespace DCAccelerate.UI
{
    /// <summary>
    /// Annotate - the dialog of the Annotate button (the AnnotateWindow
    /// class of 06_Annotate.panel/00_Annotate.pushbutton/script.py over
    /// lib/pymep_annotate.xaml): the PREFIX, the TEXT TYPE, the bank gap and
    /// the order of the label's parts, each with its own SUFFIX and an
    /// optional line break after it.
    ///
    /// What the script read from its globals - the document's text note
    /// types, the default one and the log - comes in through the
    /// constructor; <see cref="Result"/> is the script's dlg.result.
    /// </summary>
    public partial class AnnotateWindow : Window
    {
        private bool _ready;
        private bool _syncing;
        private Dictionary<string, string> _suffix;
        private ComboBox[] _slots;
        private CheckBox[] _breaks;
        private TextBox[] _sufs;
        private Dictionary<string, string> _labelOf;
        private Dictionary<string, string> _keyOf;

        /// <summary>The chosen options, or null when the dialog was cancelled or closed.</summary>
        public Annotate.Options Result { get; private set; }

        public AnnotateWindow(JObj settings, string info, IList<(string name, ElementId id)> textTypes,
                              ElementId defaultTt, Action<string> log)
        {
            InitializeComponent();
            Wpf.Setup(this);
            log("- dialog XAML loaded.");
            Result = null;
            _ready = false;
            TxtInfo.Text = info;
            Annotate.Options saved = Annotate.AnnotateSettings(settings);
            string prefix = saved.Prefix, ttype = saved.TextType;
            List<string> order = saved.Order;
            List<bool> breaks = saved.Breaks;
            double gap = saved.Gap;
            _suffix = new Dictionary<string, string>(saved.Suffixes);
            _syncing = false;
            _slots = new[] { CmbSlot1, CmbSlot2, CmbSlot3, CmbSlot4 };
            _breaks = new[] { ChkBreak1, ChkBreak2, ChkBreak3 };
            _sufs = new[] { TxtSuf1, TxtSuf2, TxtSuf3, TxtSuf4 };
            foreach (ComboBox combo in _slots)
            {
                combo.Items.Clear();
                foreach ((string key, string label) item in Annotate.ITEM_LABELS)
                    combo.Items.Add(item.label);
            }
            _labelOf = new Dictionary<string, string>();
            _keyOf = new Dictionary<string, string>();
            foreach ((string key, string label) item in Annotate.ITEM_LABELS)
            {
                _labelOf[item.key] = item.label;
                _keyOf[item.label] = item.key;
            }
            for (int i = 0; i < _slots.Length && i < order.Count; i++)
                _slots[i].SelectedItem = Py.Get(_labelOf, order[i], "(none)");
            for (int i = 0; i < _breaks.Length && i < breaks.Count; i++)
                _breaks[i].IsChecked = breaks[i];
            TxtPrefix.Text = prefix;
            TxtBankGap.Text = Py.Fmt("{:g}", gap);
            ChkSwap.IsChecked = saved.Swap;
            CmbTextType.Items.Clear();
            foreach ((string name, ElementId id) tt in textTypes)
                CmbTextType.Items.Add(tt.name);
            string want = ttype;
            if (string.IsNullOrEmpty(want) && !ReferenceEquals(defaultTt, null))
            {
                foreach ((string name, ElementId id) tt in textTypes)
                {
                    if (tt.id == defaultTt)
                    {
                        want = tt.name;
                        break;
                    }
                }
            }
            CmbTextType.SelectedIndex = 0;
            for (int i = 0; i < textTypes.Count; i++)
            {
                if (textTypes[i].name == want)
                {
                    CmbTextType.SelectedIndex = i;
                    break;
                }
            }
            SyncSuffixes();
            _ready = true;
            Preview();
            log("- dialog fields filled.");
        }

        /// <summary>str(combo.SelectedItem or "")</summary>
        private static string SelectedText(ComboBox combo)
        {
            object item = combo.SelectedItem;
            return Py.Truthy(item) ? Py.Str(item) : "";
        }

        /// <summary>The part key of the label a slot shows ("" for (none) or nothing).</summary>
        private string KeyOf(ComboBox combo)
        {
            return Py.Get(_keyOf, SelectedText(combo), Annotate.ITEM_NONE);
        }

        private List<string> Order()
        {
            var result = new List<string>();
            foreach (ComboBox combo in _slots)
                result.Add(KeyOf(combo));
            return result;
        }

        private List<bool> BreakFlags()
        {
            return _breaks.Select(c => c.IsChecked == true).ToList();
        }

        /// <summary>
        /// Show each slot's part suffix - so reordering carries the suffix
        /// with its part rather than leaving it in the row.
        /// </summary>
        private void SyncSuffixes()
        {
            _syncing = true;
            try
            {
                for (int i = 0; i < _slots.Length && i < _sufs.Length; i++)
                {
                    TextBox box = _sufs[i];
                    string key = KeyOf(_slots[i]);
                    box.IsEnabled = key.Length > 0;
                    box.Text = key.Length > 0 ? Py.Get(_suffix, key, "") : "";
                }
            }
            finally
            {
                _syncing = false;
            }
        }

        private void on_suffix_changed(object sender, TextChangedEventArgs args)
        {
            if (_syncing)
                return;
            try
            {
                // a handler that fires before the constructor has set these up
                // raised (and swallowed) an AttributeError in the Python
                if (_slots != null && _sufs != null)
                {
                    for (int i = 0; i < _slots.Length && i < _sufs.Length; i++)
                    {
                        TextBox box = _sufs[i];
                        if (ReferenceEquals(box, sender))
                        {
                            string key = KeyOf(_slots[i]);
                            if (key.Length > 0)
                                _suffix[key] = box.Text ?? "";
                            break;
                        }
                    }
                }
            }
            catch (Exception)
            {
            }
            Preview();
        }

        private void Preview()
        {
            // the XAML's own handlers can fire while the window is still
            // being built, before these fields exist
            if (!_ready)
                return;
            try
            {
                bool swap = ChkSwap.IsChecked == true;
                var demo = new Dictionary<string, string>
                {
                    { Annotate.ITEM_PREFIX, Py.Strip(TxtPrefix.Text ?? "") },
                    { Annotate.ITEM_COMBO, swap ? "1x2" : "2x1" },
                    { Annotate.ITEM_DIA, "150" },
                    { Annotate.ITEM_SLOPE, "1:150" },
                };
                string txt = Annotate.Compose(demo, Order(), BreakFlags(),
                                              _suffix);
                TxtPreview.Text = !string.IsNullOrEmpty(txt) ? txt : "(empty label)";
            }
            catch (Exception)
            {
            }
        }

        private void on_changed(object sender, RoutedEventArgs args)
        {
            Preview();
        }

        private void on_slot_changed(object sender, SelectionChangedEventArgs args)
        {
            if (_ready)
                SyncSuffixes();
            Preview();
        }

        private void on_go(object sender, RoutedEventArgs args)
        {
            List<string> order = Order();
            List<string> used = order.Where(k => k.Length > 0).ToList();
            if (used.Count == 0)
            {
                StatusText.Text = "Every slot is (none) - pick at least " +
                                  "one part for the label.";
                return;
            }
            if (new HashSet<string>(used).Count != used.Count)
            {
                StatusText.Text = "Each part can only be used once - " +
                                  "set the repeat to (none).";
                return;
            }
            double gap;
            if (!Py.TryFloat(Py.Strip(TxtBankGap.Text ?? ""), out gap))     // except ValueError
                gap = -1.0;
            if (gap < 0)
            {
                StatusText.Text = "Bank gap must be a number of mm " +
                                  "(0 or more).";
                return;
            }
            Result = new Annotate.Options
            {
                Prefix = Py.Strip(TxtPrefix.Text ?? ""),
                TextType = SelectedText(CmbTextType),
                Order = order,
                Breaks = BreakFlags(),
                Gap = gap,
                Suffixes = new Dictionary<string, string>(_suffix),
                Swap = ChkSwap.IsChecked == true,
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
