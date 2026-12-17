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
    /// The Add to Pile Sequence dialog (port of the SequenceWindow class in
    /// 12_Struct.panel/01_AddToPileSequence.pushbutton/script.py, XAML
    /// lib/pymep_pile_sequence.xaml). The script's module globals it reads
    /// (the category names, the marks by category, the settings and the
    /// write_preview function) are handed in.
    /// </summary>
    public partial class PileSequenceWindow : Window
    {
        public const string DEFAULT_CATEGORY = "Structural Foundations";
        public const string SETTINGS_CATEGORY = "pile_sequence_category";
        public const string SETTINGS_ALLGAPS = "pile_sequence_all_gaps";
        public const string NOTHING_TYPED = "Nothing typed - nothing is filled until you type the missing number(s).";
        public const string SETTINGS_SHOW = "pile_sequence_show_unchanged";
        public const string SETTINGS_SUFFIX = "pile_sequence_suffix_duplicates";

        /// <summary>write_preview(plan, ignored, category, prefix, bounds, show_unchanged) -> path.</summary>
        public delegate string PreviewWriter(PS.Plan plan, List<PS.IgnoredMark> ignored, string category, string prefix,
                                             (long low, long high)? bounds, bool showUnchanged);

        /// <summary>What Apply hands back to the script (the Python result dict).</summary>
        public sealed class SequenceResult
        {
            public PS.Plan Plan { get; set; }
            public string Category { get; set; }
            public string Prefix { get; set; }
            public (long low, long high)? Set { get; set; }
            public bool AllGaps { get; set; }
            public bool Suffix { get; set; }
            public bool Show { get; set; }
        }

        private readonly List<string> _categoryNames;
        private readonly Dictionary<string, List<(long id, string mark)>> _byCategory;
        private readonly PreviewWriter _writePreview;

        private bool _ready;
        private bool _syncing;
        private Dictionary<string, List<PS.Entry>> _groups = new Dictionary<string, List<PS.Entry>>();
        private List<string> _prefixKeys = new List<string>();
        /// <summary>[(bounds, entries)] of the chosen prefix.</summary>
        private List<((long low, long high) bounds, List<PS.Entry> entries)> _sets =
            new List<((long low, long high) bounds, List<PS.Entry> entries)>();

        /// <summary>self.result - null when the dialog was cancelled or closed.</summary>
        public SequenceResult Result { get; private set; }

        /// <summary>self.ignored - the ignored marks of the chosen category.</summary>
        public List<PS.IgnoredMark> Ignored { get; private set; }

        public PileSequenceWindow(List<string> categoryNames, Dictionary<string, List<(long id, string mark)>> byCategory,
                                  JObj settings, PreviewWriter writePreview)
        {
            _categoryNames = categoryNames;
            _byCategory = byCategory;
            _writePreview = writePreview;
            Ignored = new List<PS.IgnoredMark>();
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            _ready = false;
            _syncing = false;
            foreach (string name in _categoryNames)
                CmbCategory.Items.Add(Py.Fmt("{0}  ({1})", name, _byCategory[name].Count));
            object remembered = settings.Get(SETTINGS_CATEGORY);
            if (!Py.Truthy(remembered)) remembered = DEFAULT_CATEGORY;
            var rememberedName = remembered as string;
            int idx = rememberedName != null && _categoryNames.Contains(rememberedName)
                ? _categoryNames.IndexOf(rememberedName) : 0;
            CmbCategory.SelectedIndex = idx;
            ChkAllGaps.IsChecked = Py.Truthy(settings.Get(SETTINGS_ALLGAPS, false));
            ChkShowUnchanged.IsChecked = Py.Truthy(settings.Get(SETTINGS_SHOW, true));
            ChkSuffix.IsChecked = Py.Truthy(settings.Get(SETTINGS_SUFFIX, false));
            _ready = true;
            LoadCategory();
        }

        // -- piles --------------------------------------------------------------

        public string Category()
        {
            int i = CmbCategory.SelectedIndex;
            if (i < 0 || i >= _categoryNames.Count)
                return _categoryNames[0];
            return _categoryNames[i];
        }

        private void LoadCategory()
        {
            var grouped = PS.GroupMarks(_byCategory[Category()]);
            _groups = grouped.groups;
            Ignored = grouped.ignored;
            _prefixKeys = Py.Sorted(_groups.Keys, k => (-_groups[k].Count, k));
            CmbPrefix.Items.Clear();
            foreach (string k in _prefixKeys)
                CmbPrefix.Items.Add(PS.GroupLabel(k, _groups[k]));
            if (_prefixKeys.Count > 0)
            {
                int want = 0;
                for (int i = 0; i < _prefixKeys.Count; i++)
                {
                    if (_prefixKeys[i] == "P")
                    {
                        want = i;
                        break;
                    }
                }
                CmbPrefix.SelectedIndex = want;
            }
            LoadSets();
            Describe();
        }

        private List<PS.Entry> PrefixEntries()
        {
            int i = CmbPrefix.SelectedIndex;
            if (i < 0 || i >= _prefixKeys.Count)
                return new List<PS.Entry>();
            return _groups[_prefixKeys[i]];
        }

        /// <summary>The most common digit width of the prefix's marks (the smaller on a tie); 4 when there are none.</summary>
        private int PileWidth()
        {
            var counts = new Dictionary<int, int>();
            foreach (PS.Entry e in PrefixEntries())
                counts[e.Width] = Py.Get(counts, e.Width, 0) + 1;
            if (counts.Count == 0)
                return 4;
            return Py.Sorted(counts, kv => (-kv.Value, kv.Key))[0].Key;
        }

        private void LoadSets((long low, long high)? select = null)
        {
            _sets = PS.SplitSets(PrefixEntries());
            _syncing = true;
            try
            {
                CmbSet.Items.Clear();
                foreach (var s in _sets)
                    CmbSet.Items.Add(PS.SetLabel(s.bounds, s.entries));
                int idx = 0;
                for (int i = 0; i < _sets.Count; i++)
                {
                    if (select != null && _sets[i].bounds.Equals(select.Value))
                        idx = i;
                }
                if (_sets.Count > 0)
                    CmbSet.SelectedIndex = idx;
            }
            finally
            {
                _syncing = false;
            }
        }

        private int? SetIndex()
        {
            int i = CmbSet.SelectedIndex;
            if (i < 0 || i >= _sets.Count)
                return null;
            return i;
        }

        public (long low, long high)? Bounds()
        {
            int? i = SetIndex();
            return i != null ? _sets[i.Value].bounds : ((long low, long high)?)null;
        }

        private List<PS.Entry> Entries()
        {
            int? i = SetIndex();
            return i != null ? _sets[i.Value].entries : new List<PS.Entry>();
        }

        /// <summary>
        /// Point the Set combo at these bounds (adding an empty set when
        /// no pile is numbered there yet).
        /// </summary>
        private void SelectSet((long low, long high) bounds)
        {
            for (int i = 0; i < _sets.Count; i++)
            {
                if (_sets[i].bounds.Equals(bounds))
                {
                    if (CmbSet.SelectedIndex != i)
                    {
                        _syncing = true;
                        try
                        {
                            CmbSet.SelectedIndex = i;
                        }
                        finally
                        {
                            _syncing = false;
                        }
                        Describe(plan: false);
                    }
                    return;
                }
            }
            _sets.Add((bounds, new List<PS.Entry>()));
            _sets = Py.Sorted(_sets, kv => kv.bounds);
            // as written: LoadSets rebuilds the list from the numbered piles, so the
            // empty set added above is dropped again and the first set is chosen
            LoadSets(select: bounds);
            Describe(plan: false);
        }

        public string PrefixKey()
        {
            int i = CmbPrefix.SelectedIndex;
            if (i < 0 || i >= _prefixKeys.Count)
                return "";
            return _prefixKeys[i];
        }

        private void Describe(bool plan = true)
        {
            List<PS.Entry> e = Entries();
            PS.Summary s = PS.SequenceSummary(e);
            (long low, long high)? b = Bounds();
            if (s.Count == 0)
            {
                TxtSummary.Text = b != null
                    ? "No piles numbered in this set yet - numbers typed here are simply reserved."
                    : "No numbered marks in this category.";
                if (plan)
                    PlanText();
                return;
            }
            var bits = new List<string>
            {
                Py.Fmt("Set {0}-{1}: {2} pile(s) numbered {3} to {4}",
                       b.Value.low, b.Value.high, s.Count, s.Low, s.High)
            };
            if (s.Gaps.Count > 0)
            {
                string shown = string.Join(", ", Py.Slice(s.Gaps, null, 12).Select(g => Py.Fmt("{0}", g)));
                bits.Add(Py.Fmt("{0} gap(s): {1}{2}", s.Gaps.Count, shown, s.Gaps.Count > 12 ? " ..." : ""));
            }
            if (s.Duplicates.Count > 0)
            {
                string shown = string.Join(", ", Py.Slice(Py.Sorted(s.Duplicates, kv => kv.Key), null, 12)
                                                   .Select(kv => Py.Fmt("{0} (x{1})", kv.Key, kv.Value)));
                bits.Add(Py.Fmt("{0} duplicate number(s): {1}", s.Duplicates.Count, shown));
            }
            if (Ignored.Count > 0)
                bits.Add(Py.Fmt("{0} mark(s) ignored (suffix or no number)", Ignored.Count));
            TxtSummary.Text = string.Join(".  ", bits) + ".";
            if (plan)
                PlanText();
        }

        // -- the plan -----------------------------------------------------------

        /// <summary>(numbers, error text)</summary>
        private (List<long> nums, string err) Numbers()
        {
            List<long> nums;
            try
            {
                nums = PS.ParseNumbers(TxtNumbers.Text);
            }
            catch (ValueError ex)
            {
                return (null, Py.Fmt("Cannot read '{0}' - use numbers like 1605, 1606 " +
                                     "or a range 1605-1608.", ex.Message));
            }
            return (nums, "");
        }

        public bool AllGaps()
        {
            try
            {
                return ChkAllGaps.IsChecked == true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public bool Suffix()
        {
            try
            {
                return ChkSuffix.IsChecked == true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private (PS.Plan plan, string err) MakePlan()
        {
            (List<long> nums, string err) = Numbers();
            if (nums == null)
                return (null, err);
            if (PrefixEntries().Count == 0)
                return (null, "No numbered marks to work on.");
            if (nums.Count > 0)
            {
                (long low, long high)? target = PS.NumbersSet(nums, PileWidth());
                if (target == null)
                    return (null, "The numbers span more than one set - do one " +
                                  "set at a time.");
                if (!target.Equals(Bounds()))
                    SelectSet(target.Value);
            }
            // Nothing typed means nothing is filled - the "every gap" tick only
            // widens a typed list, it never fills gaps on its own.
            nums = PS.NumbersToFill(nums, PS.SequenceSummary(Entries()).Gaps, AllGaps());
            if (nums.Count == 0 && !Suffix())
                return (null, NOTHING_TYPED);
            PS.Plan plan;
            try
            {
                plan = PS.PlanFill(Entries(), nums, bounds: Bounds(), suffixDuplicates: Suffix(),
                                   taken: PS.TakenSuffixes(Ignored, PrefixKey()));
            }
            catch (ValueError ex)
            {
                return (null, Py.Fmt("{0}", ex.Message));
            }
            return (plan, "");
        }

        private void PlanText()
        {
            if (!_ready)
                return;
            (PS.Plan plan, string err) = MakePlan();
            if (plan == null)
            {
                TxtPlan.Text = err;
                return;
            }
            string filled = string.Join(", ", plan.Filled.Select(n => Py.Fmt("{0}", n)));
            string freed = string.Join(", ", plan.Freed.Select(n => Py.Fmt("{0}", n)));
            TxtPlan.Text = Py.Fmt("Fills {0}; renames {1} pile(s); frees {5} at the " +
                                  "top; suffixes {4} duplicate(s); {2} duplicate " +
                                  "number(s) left; {3} gap(s) left.",
                                  filled.Length > 0 ? filled : "nothing",
                                  plan.Renamed, plan.DuplicatesAfter.Count,
                                  plan.GapsAfter.Count, plan.Suffixed,
                                  freed.Length > 0 ? freed : "nothing");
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
                Describe();
            }
        }

        private void on_set_changed(object sender, SelectionChangedEventArgs args)
        {
            if (_ready && !_syncing)
                Describe();
        }

        private void on_numbers_changed(object sender, RoutedEventArgs args)
        {
            PlanText();
        }

        private void on_preview(object sender, RoutedEventArgs args)
        {
            (PS.Plan plan, string err) = MakePlan();
            if (plan == null)
            {
                StatusText.Text = err;
                return;
            }
            try
            {
                string path = _writePreview(plan, Ignored, Category(), PrefixKey(), Bounds(),
                                            ChkShowUnchanged.IsChecked == true);
                DashboardLaunch.LaunchHtml(path);
                StatusText.Foreground = TxtSummary.Foreground;
                StatusText.Text = Py.Fmt("Preview opened: {0}", path);
            }
            catch (Exception ex)
            {
                StatusText.Text = Py.Fmt("Could not write the preview: {0}", ex.Message);
            }
        }

        private void on_apply(object sender, RoutedEventArgs args)
        {
            (PS.Plan plan, string err) = MakePlan();
            if (plan == null)
            {
                StatusText.Text = err;
                return;
            }
            Result = new SequenceResult
            {
                Plan = plan,
                Category = Category(),
                Prefix = PrefixKey(),
                Set = Bounds(),
                AllGaps = AllGaps(),
                Suffix = Suffix(),
                Show = ChkShowUnchanged.IsChecked == true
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
