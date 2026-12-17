using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DCAccelerate.Commands;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using Document = Autodesk.Revit.DB.Document;
using Element = Autodesk.Revit.DB.Element;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The CSV to Parameter dialog (CsvParamWindow of
    /// CsvToParameter.pushbutton/script.py, XAML pymep_csv_params.xaml):
    /// category, CSV file, match parameter and column, parameter to set and
    /// value column; the summary is recounted as the choices change, Preview
    /// writes the page and opens it, Apply hands the plan back in
    /// <see cref="Result"/>.
    /// </summary>
    public partial class CsvParamsWindow : Window
    {
        /// <summary>What Apply hands back to the command (the Python's self.result dict).</summary>
        public sealed class ApplyResult
        {
            public CsvParams.Plan Plan;
            public CsvParams.Lookup Lookup;
            public List<(string, string)> Meta;
            public string Category;
            public string Match;
            public string Set;
            public string KeyCol;
            public string ValueCol;
            public string Csv;
            public bool IgnoreCase;
            public bool SkipBlank;
            public bool Show;
            public ParamRw.ParamInfo Info;
        }

        // the script's module globals
        private readonly Document _doc;
        private readonly Dictionary<string, List<Element>> _byCategory;
        private readonly List<string> _categoryNames;
        private readonly HashSet<long> _selectedIds;
        private readonly JObj _settings;

        public ApplyResult Result { get; private set; }
        private bool _ready;
        private Dictionary<string, ParamRw.ParamInfo> _catalog = new Dictionary<string, ParamRw.ParamInfo>();
        private List<string> _headers = new List<string>();
        private List<List<string>> _rows = new List<List<string>>();
        private string _csvPath = "";
        private Dictionary<(string, bool, string, string), List<CsvParams.ElementRow>> _cache =
            new Dictionary<(string, bool, string, string), List<CsvParams.ElementRow>>();
        private int _sync;            // > 0 while a combo is being refilled by code

        public CsvParamsWindow(Document doc, Dictionary<string, List<Element>> byCategory, List<string> categoryNames,
                               HashSet<long> selectedIds, JObj settings)
        {
            _doc = doc;
            _byCategory = byCategory;
            _categoryNames = categoryNames;
            _selectedIds = selectedIds;
            _settings = settings;
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            _ready = false;
            foreach (string name in _categoryNames)
                CmbCategory.Items.Add(Py.Fmt("{0}  ({1})", name, _byCategory[name].Count));
            object remembered = _settings.Get(CsvToParameterCommand.S_CATEGORY);
            if (!Py.Truthy(remembered)) remembered = CsvToParameterCommand.DEFAULT_CATEGORY;
            var rem = remembered as string;
            int idx = rem != null && _categoryNames.Contains(rem) ? _categoryNames.IndexOf(rem) : 0;
            CmbCategory.SelectedIndex = idx;
            if (_selectedIds.Count > 0)
            {
                ChkSelection.Content = Py.Fmt("only the {0} element(s) selected in Revit", _selectedIds.Count);
                ChkSelection.IsChecked = true;
            }
            else
            {
                ChkSelection.IsEnabled = false;
                ChkSelection.Content = "only the elements selected in Revit (nothing is selected)";
            }
            ChkIgnoreCase.IsChecked = Py.Truthy(_settings.Get(CsvToParameterCommand.S_IGNORECASE, true));
            ChkSkipBlank.IsChecked = Py.Truthy(_settings.Get(CsvToParameterCommand.S_SKIPBLANK, true));
            ChkShowUnchanged.IsChecked = Py.Truthy(_settings.Get(CsvToParameterCommand.S_SHOW, false));
            _ready = true;
            LoadCategory();
            object lastObj = _settings.Get(CsvToParameterCommand.S_CSV);
            string last = Py.Truthy(lastObj) ? Py.Str(lastObj) : "";
            if (last.Length > 0 && File.Exists(last))
                LoadCsv(last, quietFail: true);
            Refresh();
        }

        // -- choices ------------------------------------------------------------

        private static string Text(object item)
        {
            return Py.Truthy(item) ? Py.Fmt("{0}", item) : "";
        }

        private string Category()
        {
            string text = Text(CmbCategory.SelectedItem);
            return Py.RSplit(text, "  (", 1)[0];
        }

        private bool SelectionOnly()
        {
            return _selectedIds.Count > 0 && ChkSelection.IsChecked == true;
        }

        private List<Element> Elements()
        {
            List<Element> els = Py.Get(_byCategory, Category(), new List<Element>());
            if (SelectionOnly())
                els = els.Where(e => _selectedIds.Contains(RevitUtil.IdValue(e.Id))).ToList();
            return els;
        }

        private string MatchParam() { return Text(CmbMatchParam.SelectedItem); }

        private string SetParam() { return Text(CmbSetParam.SelectedItem); }

        private string KeyCol() { return Text(CmbKeyCol.SelectedItem); }

        private string ValueCol() { return Text(CmbValueCol.SelectedItem); }

        private static bool Flag(CheckBox box, bool @default = true)
        {
            try
            {
                return box.IsChecked == true;
            }
            catch (Exception)
            {
                return @default;
            }
        }

        private void LoadCategory()
        {
            List<Element> els = Elements();
            _catalog = ParamRw.ParamCatalog(els);
            _cache = new Dictionary<(string, bool, string, string), List<CsvParams.ElementRow>>();
            TxtElements.Text = Py.Fmt("{0} element(s); {1} instance parameter(s) found on them.",
                els.Count, _catalog.Count);
            List<string> names = Py.Sorted(_catalog.Keys, n => n.ToLowerInvariant());
            var readable = new List<string> { CsvToParameterCommand.ELEMENT_ID };
            readable.AddRange(names);
            List<string> writable = names.Where(n => !_catalog[n].Readonly &&
                (_catalog[n].Storage == "String" || _catalog[n].Storage == "Integer" ||
                 _catalog[n].Storage == "Double")).ToList();
            Fill(CmbMatchParam, readable,
                 new object[] { MatchParam(), _settings.Get(CsvToParameterCommand.S_MATCH), "Mark" });
            Fill(CmbSetParam, writable,
                 new object[] { SetParam(), _settings.Get(CsvToParameterCommand.S_SET) });
            GuessColumns();
        }

        /// <summary>
        /// Refill a combo and pick the first preferred item that exists,
        /// else the first item. Selection events raised while doing so are
        /// ignored - the caller refreshes once afterwards.
        /// </summary>
        private void Fill(ComboBox combo, List<string> items, IList<object> preferred)
        {
            _sync += 1;
            try
            {
                combo.Items.Clear();
                foreach (string it in items)
                    combo.Items.Add(it);
                foreach (object want in preferred)
                {
                    var w = want as string;
                    if (Py.Truthy(want) && w != null && items.Contains(w))
                    {
                        combo.SelectedIndex = items.IndexOf(w);
                        return;
                    }
                }
                if (items.Count > 0)
                    combo.SelectedIndex = 0;
            }
            finally
            {
                _sync -= 1;
            }
        }

        private bool Busy()
        {
            return !_ready || _sync > 0;
        }

        private bool LoadCsv(string path, bool quietFail = false)
        {
            List<string> headers;
            List<List<string>> rows;
            try
            {
                var t = CsvParams.ReadTable(path);
                headers = t.headers;
                rows = t.rows;
            }
            catch (Exception ex)
            {
                if (!quietFail)
                    StatusText.Text = Py.Fmt("Could not read the CSV: {0}", ex.Message);
                return false;
            }
            _csvPath = path;
            _headers = headers;
            _rows = rows;
            TxtCsv.Text = path;
            string shown = string.Join(", ", Py.Slice(headers, 0, 8)) + (headers.Count > 8 ? " ..." : "");
            TxtCsvInfo.Text = Py.Fmt("{0} row(s), {1} column(s): {2}", rows.Count, headers.Count, shown);
            StatusText.Text = "";
            Fill(CmbKeyCol, headers, new object[0]);
            Fill(CmbValueCol, headers, new object[0]);
            GuessColumns(force: true);
            return true;
        }

        private void GuessColumns(bool force = false)
        {
            if (_headers.Count == 0)
                return;
            string key = KeyCol();
            if (force || key.Length == 0)
            {
                var kc = _settings.Get(CsvToParameterCommand.S_KEYCOL) as string;
                key = kc != null && _headers.Contains(kc) ? kc : CsvParams.GuessColumn(_headers, MatchParam());
                Fill(CmbKeyCol, _headers, new object[] { key });
            }
            string val = ValueCol();
            if (force || val.Length == 0)
            {
                var vc = _settings.Get(CsvToParameterCommand.S_VALCOL) as string;
                val = vc != null && _headers.Contains(vc) ? vc
                    : CsvParams.GuessColumn(_headers, SetParam(), avoid: new[] { key });
                Fill(CmbValueCol, _headers, new object[] { val });
            }
        }

        // -- the plan -------------------------------------------------------------

        private List<CsvParams.ElementRow> ElementRows()
        {
            var key = (Category(), SelectionOnly(), MatchParam(), SetParam());
            List<CsvParams.ElementRow> cached;
            if (_cache.TryGetValue(key, out cached))
                return cached;
            var rows = new List<CsvParams.ElementRow>();
            foreach (Element el in Elements())
            {
                rows.Add(new CsvParams.ElementRow(
                    RevitUtil.IdValue(el.Id), CsvToParameterCommand.ElementLabel(el),
                    CsvToParameterCommand.ReadParam(_doc, el, key.Item3),
                    key.Item4.Length > 0 ? CsvToParameterCommand.ReadParam(_doc, el, key.Item4) : ""));
            }
            _cache[key] = rows;
            return rows;
        }

        /// <summary>(plan, lookup, error text)</summary>
        private (CsvParams.Plan plan, CsvParams.Lookup lookup, string err) Plan()
        {
            if (_headers.Count == 0)
                return (null, null, "Pick a CSV file.");
            if (SetParam().Length == 0)
                return (null, null, "No writable text, number or yes/no parameter on these elements.");
            if (KeyCol().Length == 0 || ValueCol().Length == 0)
                return (null, null, "Pick the CSV columns.");
            if (KeyCol() == ValueCol())
                return (null, null, "The match column and the value column are the same column.");
            if (MatchParam() == SetParam())
                return (null, null, "The match parameter and the parameter to set are the same.");
            CsvParams.Lookup lookup;
            try
            {
                lookup = CsvParams.BuildLookup(_headers, _rows, KeyCol(), ValueCol(),
                                               ignoreCase: Flag(ChkIgnoreCase));
            }
            catch (ValueError ex)
            {
                return (null, null, Py.Fmt("{0}", ex.Message));
            }
            if (lookup.Map.Count == 0)
                return (null, null, Py.Fmt("The '{0}' column is empty.", KeyCol()));
            CsvParams.Plan plan = CsvParams.PlanUpdates(ElementRows(), lookup,
                skipBlank: Flag(ChkSkipBlank),
                validate: ParamRw.Validator(Py.Get(_catalog, SetParam(), null)));
            return (plan, lookup, "");
        }

        private void Refresh()
        {
            if (!_ready)
                return;
            var p = Plan();
            if (p.plan == null)
            {
                TxtSummary.Text = p.err;
                BtnApply.IsEnabled = false;
                BtnPreview.IsEnabled = false;
                return;
            }
            string noun = Py.Fmt("{0}", Category()).ToLowerInvariant();
            if (noun.Length == 0) noun = "element(s)";
            TxtSummary.Text = CsvParams.SummaryText(p.plan, noun);
            ParamRw.ParamInfo info = Py.Get(_catalog, SetParam(), null);
            string storage = info != null ? info.Storage : null;
            string kind = storage == "String" ? "text"
                        : storage == "Integer" ? "a whole number"
                        : storage == "Double" ? "a number in the parameter's project units"
                        : "";
            if (info != null && info.Yesno)
                kind = "yes/no";
            if (kind.Length > 0)
            {
                TxtSetInfo.Text = Py.Fmt("'{0}' takes {1}. A blank cell {2}.",
                    SetParam(), kind,
                    Flag(ChkSkipBlank) ? "leaves the parameter alone" : "clears the parameter");
            }
            BtnPreview.IsEnabled = true;
            BtnApply.IsEnabled = p.plan.ToSet > 0;
        }

        // -- handlers ---------------------------------------------------------------

        private void on_category_changed(object sender, RoutedEventArgs args)
        {
            if (!Busy())
            {
                LoadCategory();
                Refresh();
            }
        }

        private void on_scope_changed(object sender, RoutedEventArgs args)
        {
            if (!Busy())
            {
                LoadCategory();
                Refresh();
            }
        }

        private void on_browse(object sender, RoutedEventArgs args)
        {
            string init = _csvPath.Length > 0 ? Path.GetDirectoryName(_csvPath) : "";
            string path;
            try
            {
                path = init.Length > 0 ? Forms.PickFile("csv", initDir: init) : Forms.PickFile("csv");
            }
            catch (Exception)
            {
                path = Forms.PickFile("csv");
            }
            if (string.IsNullOrEmpty(path))
                return;
            if (LoadCsv(Py.Fmt("{0}", path)))
                Refresh();
        }

        private void on_match_changed(object sender, RoutedEventArgs args)
        {
            if (!Busy())
            {
                if (_headers.Count > 0)
                {
                    Fill(CmbKeyCol, _headers,
                         new object[] { CsvParams.GuessColumn(_headers, MatchParam()), KeyCol() });
                }
                Refresh();
            }
        }

        private void on_set_changed(object sender, RoutedEventArgs args)
        {
            if (!Busy())
            {
                if (_headers.Count > 0)
                {
                    Fill(CmbValueCol, _headers,
                         new object[] { CsvParams.GuessColumn(_headers, SetParam(), avoid: new[] { KeyCol() }),
                                        ValueCol() });
                }
                Refresh();
            }
        }

        private void on_column_changed(object sender, RoutedEventArgs args)
        {
            if (!Busy())
                Refresh();
        }

        private void on_option_changed(object sender, RoutedEventArgs args)
        {
            if (!Busy())
                Refresh();
        }

        private void on_preview(object sender, RoutedEventArgs args)
        {
            var p = Plan();
            if (p.plan == null)
            {
                StatusText.Text = p.err;
                return;
            }
            try
            {
                string path = CsvToParameterCommand.WritePreview(_doc, p.plan, p.lookup, Meta(),
                    MatchParam(), SetParam(), Flag(ChkShowUnchanged, false));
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
            var p = Plan();
            if (p.plan == null)
            {
                StatusText.Text = p.err;
                return;
            }
            if (p.plan.ToSet == 0)
            {
                StatusText.Text = "Nothing to change.";
                return;
            }
            Result = new ApplyResult
            {
                Plan = p.plan,
                Lookup = p.lookup,
                Meta = Meta(),
                Category = Category(),
                Match = MatchParam(),
                Set = SetParam(),
                KeyCol = KeyCol(),
                ValueCol = ValueCol(),
                Csv = _csvPath,
                IgnoreCase = Flag(ChkIgnoreCase),
                SkipBlank = Flag(ChkSkipBlank),
                Show = Flag(ChkShowUnchanged, false),
                Info = Py.Get(_catalog, SetParam(), null),
            };
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Result = null;
            Close();
        }

        private List<(string, string)> Meta()
        {
            string scope = Category();
            if (SelectionOnly())
                scope = Py.Fmt("{0} (selection only)", scope);
            return new List<(string, string)>
            {
                ("Model", _doc.Title), ("Elements", scope),
                ("CSV", Path.GetFileName(_csvPath)),
                ("Match", Py.Fmt("'{0}' = column '{1}'", MatchParam(), KeyCol())),
                ("Set", Py.Fmt("'{0}' from column '{1}'", SetParam(), ValueCol())),
                ("Written", DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            };
        }
    }
}
