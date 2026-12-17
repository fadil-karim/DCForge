using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using DCAccelerate.Commands;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using BC = DCAccelerate.Lib.BulkChange;
using Element = Autodesk.Revit.DB.Element;
using Parameter = Autodesk.Revit.DB.Parameter;
using Transaction = Autodesk.Revit.DB.Transaction;
using ViewSchedule = Autodesk.Revit.DB.ViewSchedule;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The Bulk Change dialog (BulkWindow of BulkChange.pushbutton/script.py,
    /// XAML pymep_bulk_change.xaml): the source (a schedule or a category /
    /// family / type filter), the parameters to show, the grid with its
    /// column filters, and the change of the selected cells - written in one
    /// transaction per Change while the dialog stays open. What was changed
    /// is in <see cref="Log"/> for the command to print.
    /// </summary>
    public partial class BulkChangeWindow : Window
    {
        private const string ID_COL = BulkChangeCommand.ID_COL;
        private const string LABEL_COL = BulkChangeCommand.LABEL_COL;
        private const string LABEL_SORT = BulkChangeCommand.LABEL_SORT;
        private const string SHOW_COL = BulkChangeCommand.SHOW_COL;

        private readonly BulkChangeCommand.Model _m;
        private readonly List<ViewSchedule> schedules;
        private readonly JObj settings;

        private bool _ready;
        private int _sync;
        private List<(string category, int count)> cats;       // filter categories, read on first use
        private string mode;                                    // "schedule" or "filter"
        private List<BC.Param> @params = new List<BC.Param>();
        private Dictionary<string, BC.Param> param_by_key = new Dictionary<string, BC.Param>();
        private List<string> chosen = new List<string>();      // parameter keys, in column order
        private List<BC.Row> view_rows = new List<BC.Row>();
        private readonly Dictionary<(long, string), string> values =
            new Dictionary<(long, string), string>();           // (row id, key) -> text, null when missing
        private readonly Dictionary<(long?, string), string> _type_values =
            new Dictionary<(long?, string), string>();          // (type id, key) -> text, null when missing
        private Dictionary<long, DataRow> datarows = new Dictionary<long, DataRow>();   // row id -> DataRow
        private Dictionary<string, string> col_keys = new Dictionary<string, string>(); // column path -> parameter key
        private Dictionary<string, (string vpath, string spath)> paths =
            new Dictionary<string, (string, string)>();         // parameter key -> (value path, sort path)
        private DataTable table;
        private List<BC.Filter> filters = new List<BC.Filter>();                       // all must match
        private List<(string key, string label)> filter_cols = new List<(string, string)>();   // offered in the filter bar
        private readonly JObj remembered;
        private string _remember_key;
        private string source_text = "";
        private string source_note = "";

        /// <summary>(label, owner id, old, new, result) per value written or refused.</summary>
        public List<(string label, long? owner, string old, string @new, string result)> Log { get; private set; }
        public int Changes { get; private set; }

        public BulkChangeWindow(BulkChangeCommand.Model model)
        {
            _m = model;
            schedules = model.Schedules;
            settings = model.Settings;
            Log = new List<(string, long?, string, string, string)>();
            Changes = 0;
            // dict(settings.get(S_PARAMS) or {})
            var stored = settings.Get(BulkChangeCommand.S_PARAMS) as JObj;
            remembered = stored != null ? new JObj(stored) : new JObj();
            InitializeComponent();
            Wpf.Setup(this);
            _ready = false;
            _sync = 0;
            bool use_schedule = false;
            _sync += 1;
            try
            {
                foreach (ViewSchedule sch in schedules)
                    CmbSchedule.Items.Add(Py.Fmt("{0}", sch.Name));
                if (schedules.Count > 0)
                {
                    List<long> ids = schedules.Select(v => RevitUtil.IdValue(v.Id)).ToList();
                    List<string> names = schedules.Select(v => Py.Fmt("{0}", v.Name)).ToList();
                    string want = settings.Get(BulkChangeCommand.S_SCHEDULE) as string;
                    if (_m.ActiveSchedule != null && ids.Contains(_m.ActiveSchedule.Value))
                        CmbSchedule.SelectedIndex = ids.IndexOf(_m.ActiveSchedule.Value);
                    else if (want != null && names.Contains(want))
                        CmbSchedule.SelectedIndex = names.IndexOf(want);
                    else
                        CmbSchedule.SelectedIndex = 0;
                }
                else
                {
                    RbSchedule.IsEnabled = false;
                    RbSchedule.Content = "Schedule (none in this model)";
                    CmbSchedule.IsEnabled = false;
                }
                if (_m.SelectedIds.Count > 0)
                {
                    ChkSelection.Content = Py.Fmt("only the {0} selected in Revit", _m.SelectedIds.Count);
                    ChkSelection.IsChecked = true;
                }
                else
                {
                    ChkSelection.IsEnabled = false;
                    ChkSelection.Content = "selected in Revit only (nothing selected)";
                }
                foreach (var op in BC.OPS)
                    CmbFilterOp.Items.Add(op.label);
                CmbFilterOp.SelectedIndex = 0;
                // a schedule is the main way in; a selection made in a model
                // view (not in a schedule) is filtered instead
                use_schedule = schedules.Count > 0 && (_m.ActiveSchedule != null || _m.SelectedIds.Count == 0);
                if (use_schedule)
                    RbSchedule.IsChecked = true;
                else
                    RbFilter.IsChecked = true;
            }
            finally
            {
                _sync -= 1;
            }
            _ready = true;
            _set_mode(use_schedule ? "schedule" : "filter", first: true);
        }

        private static TextBlock _header(string text)
        {
            var tb = new TextBlock();
            tb.Text = text;          // a TextBlock keeps underscores (a plain string loses them)
            return tb;
        }

        // -- the source -----------------------------------------------------------------

        private ViewSchedule schedule()
        {
            int idx = CmbSchedule.SelectedIndex;
            return 0 <= idx && idx < schedules.Count ? schedules[idx] : null;
        }

        private HashSet<long> _selection()
        {
            return _m.SelectedIds.Count > 0 && ChkSelection.IsChecked == true ? _m.SelectedSet : null;
        }

        private void _set_mode(string newMode, bool first = false)
        {
            mode = newMode;
            bool is_filter = newMode == "filter";
            foreach (UIElement c in new UIElement[] { CmbCategory, CmbFamily, CmbType, LblCategory, LblFamily, LblType })
                c.IsEnabled = is_filter;
            CmbSchedule.IsEnabled = !is_filter && schedules.Count > 0;
            _remember();
            chosen = new List<string>();
            if (is_filter)
            {
                _ensure_categories();
                _load_category(first: first);
            }
            else
            {
                _load_schedule();
            }
        }

        private void _ensure_categories()
        {
            if (cats != null)
                return;
            List<BC.Row> rows = _m.AllRows();
            cats = BC.Categories(rows);
            _sync += 1;
            try
            {
                CmbCategory.Items.Clear();
                foreach (var (name, n) in cats)
                    CmbCategory.Items.Add(Py.Fmt("{0}  ({1})", name, n));
                List<string> names = cats.Select(c => c.category).ToList();
                object want = settings.Get(BulkChangeCommand.S_CATEGORY);
                if (_m.SelectedIds.Count > 0)
                {
                    var counts = new Dictionary<string, int>();
                    foreach (long i in _m.SelectedIds)
                    {
                        BC.Row r = Py.Get(_m.RowsById, i, null);
                        if (r != null)
                            counts[r.Category] = Py.Get(counts, r.Category, 0) + 1;
                    }
                    if (counts.Count > 0)
                        want = Py.Sorted(counts, kv => -kv.Value)[0].Key;
                }
                var w = want as string;
                CmbCategory.SelectedIndex = w != null && names.Contains(w) ? names.IndexOf(w) : 0;
            }
            finally
            {
                _sync -= 1;
            }
        }

        private void _load_schedule()
        {
            ViewSchedule sch = schedule();
            if (sch == null)
            {
                _set_source(new List<BC.Row>(), new List<BC.Param>(), null, new List<string>(), "No schedule picked", "");
                return;
            }
            var (srows, fields) = _m.ScheduleSource(sch);
            HashSet<long> ids = _selection();
            List<BC.Row> rows = srows.Where(r => ids == null || ids.Contains(r.Id)).ToList();
            var (usable, skipped) = BC.ScheduleFields(fields);
            List<BC.Row> sample = BC.SampleRows(rows);
            List<BC.Param> sparams = BC.ScheduleParams(usable, _m.Probe(usable, sample));
            List<BC.Param> merged = BC.MergeParams(sparams, _catalog(sample));
            string note = "";
            if (skipped.Count > 0)
            {
                note = Py.Fmt(" Schedule fields that are not parameters (count, formulas, room ...) "
                              + "are left out: {0}{1}.", string.Join(", ", Py.Slice(skipped, null, 6).Select(s => s.heading)),
                              skipped.Count > 6 ? " ..." : "");
            }
            _set_source(rows, merged, Py.Fmt("schedule:{0}", sch.Name),
                        usable.Where(f => !f.Hidden).Select(f => f.Key).ToList(),
                        Py.Fmt("Schedule '{0}'", sch.Name), note);
        }

        private List<BC.Param> _catalog(List<BC.Row> sample)
        {
            List<Element> els = sample.Select(r => _m.GetElement(r.Id)).Where(e => e != null).ToList();
            var type_ids = new List<long>();
            foreach (BC.Row r in sample)
            {
                if (r.TypeId != null && !type_ids.Contains(r.TypeId.Value))
                    type_ids.Add(r.TypeId.Value);
            }
            List<Element> types = type_ids.Select(i => _m.GetElement(i)).Where(t => t != null).ToList();
            return BC.BuildParams(ParamRw.ParamCatalog(els), ParamRw.ParamCatalog(types));
        }

        private void _set_source(List<BC.Row> rows, List<BC.Param> ps, string remember_key, List<string> default_chosen,
                                 string text, string note, bool keep_chosen = false)
        {
            view_rows = rows;
            @params = ps;
            param_by_key = new Dictionary<string, BC.Param>();
            foreach (BC.Param p in @params)
                param_by_key[p.Key] = p;
            List<string> keep = keep_chosen ? chosen.Where(k => param_by_key.ContainsKey(k)).ToList() : new List<string>();
            if (keep.Count == 0)
            {
                // self.remembered.get(remember_key) or []
                var stored = remember_key != null ? remembered.Get(remember_key) as JArr : null;
                keep = stored != null
                    ? stored.OfType<string>().Where(k => param_by_key.ContainsKey(k)).ToList()
                    : new List<string>();
            }
            if (keep.Count == 0)
                keep = default_chosen.Where(k => param_by_key.ContainsKey(k)).ToList();
            if (keep.Count == 0)
                keep = BC.DefaultKeys(@params);
            _remember_key = remember_key;
            chosen = keep;
            source_text = text;
            source_note = note;
            _fill_params();
            _build_grid();
        }

        // -- the filter (optional way in) -------------------------------------------------

        private string category()
        {
            int idx = CmbCategory.SelectedIndex;
            return cats != null && cats.Count > 0 && 0 <= idx && idx < cats.Count ? cats[idx].category : null;
        }

        private string family()
        {
            var s = CmbFamily.SelectedItem as string;
            return Py.Fmt("{0}", !string.IsNullOrEmpty(s) ? s : BC.ALL_FAMILIES);
        }

        private string type_name()
        {
            var s = CmbType.SelectedItem as string;
            return Py.Fmt("{0}", !string.IsNullOrEmpty(s) ? s : BC.ALL_TYPES);
        }

        private void _fill(ComboBox combo, List<string> items, object want)
        {
            _sync += 1;
            try
            {
                combo.Items.Clear();
                foreach (string it in items)
                    combo.Items.Add(it);
                var w = want as string;
                combo.SelectedIndex = w != null && items.Contains(w) ? items.IndexOf(w) : 0;
            }
            finally
            {
                _sync -= 1;
            }
        }

        private void _load_category(bool first = false)
        {
            string cat = category();
            _fill(CmbFamily, BC.FamilyOptions(_m.AllRows(), cat),
                  first && _m.SelectedIds.Count == 0 ? settings.Get(BulkChangeCommand.S_FAMILY) : BC.ALL_FAMILIES);
            _load_family(first);
        }

        private void _load_family(bool first = false)
        {
            _fill(CmbType, BC.TypeOptions(_m.AllRows(), category(), family()),
                  first && _m.SelectedIds.Count == 0 ? settings.Get(BulkChangeCommand.S_TYPE) : BC.ALL_TYPES);
            _load_rows(keep_chosen: !first);
        }

        private void _load_rows(bool keep_chosen = true)
        {
            List<BC.Row> rows = BC.FilterRows(_m.AllRows(), category(), family(), type_name(), _selection());
            List<BC.Row> sample = BC.SampleRows(rows);
            string cat = category();
            _set_source(rows, _catalog(sample), cat, new List<string>(),
                        Py.Fmt("{0}", !string.IsNullOrEmpty(cat) ? cat : "(no category)"), "",
                        keep_chosen: keep_chosen);
        }

        // -- the parameter list -------------------------------------------------------

        private void _fill_params()
        {
            _sync += 1;
            try
            {
                LstParams.Items.Clear();
                foreach (BC.Param p in BC.SearchParams(@params, TxtParamSearch.Text))
                {
                    var cb = new CheckBox();
                    cb.Content = _header(BC.ColumnHeader(p));
                    cb.Tag = p.Key;
                    cb.IsChecked = chosen.Contains(p.Key);
                    cb.Checked += on_param_toggled;
                    cb.Unchecked += on_param_toggled;
                    LstParams.Items.Add(cb);
                }
            }
            finally
            {
                _sync -= 1;
            }
        }

        private void on_param_toggled(object sender, RoutedEventArgs args)
        {
            if (_sync != 0)
                return;
            var cb = (CheckBox)sender;
            string key = Py.Fmt("{0}", cb.Tag);
            if (cb.IsChecked == true && !chosen.Contains(key))
                chosen.Add(key);
            else if (cb.IsChecked != true && chosen.Contains(key))
                chosen.Remove(key);
            _remember();
            _build_grid();
        }

        private void _remember()
        {
            if (!string.IsNullOrEmpty(_remember_key))
                remembered[_remember_key] = new JArr(chosen.Cast<object>());
        }

        // -- reading values -----------------------------------------------------------

        private string value(long rid, string key)
        {
            string text;
            if (values.TryGetValue((rid, key), out text))
                return text;
            BC.Param p = Py.Get(param_by_key, key, null);
            BC.Row row = Py.Get(_m.RowsById, rid, null);
            text = null;
            if (p != null && row != null)
            {
                if (p.Scope == BC.TYPE)
                {
                    var tkey = (row.TypeId, key);
                    if (!_type_values.ContainsKey(tkey))
                        _type_values[tkey] = _read(_m.GetElement(row.TypeId), p);
                    text = _type_values[tkey];
                }
                else
                {
                    text = _read(_m.GetElement(rid), p);
                }
            }
            values[(rid, key)] = text;
            return text;
        }

        private string _read(Element el, BC.Param p)
        {
            Parameter prm = _m.FindParam(el, p);
            return prm != null ? ParamRw.AsText(prm, _m.Doc) : null;
        }

        // -- the grid -----------------------------------------------------------------

        /// <summary>A cell's text for filtering - the fixed columns included.</summary>
        private string cell(BC.Row row, string key)
        {
            if (key == BC.ID_KEY)
                return Py.Fmt("{0}", row.Id);
            if (key == BC.LABEL_KEY)
                return Py.Fmt("{0} : {1}", row.Family, row.Type);
            return value(row.Id, key);
        }

        private void _build_grid()
        {
            // a filter on a column no longer shown goes with it
            filters = filters.Where(f => f.Key == BC.ID_KEY || f.Key == BC.LABEL_KEY || chosen.Contains(f.Key)).ToList();
            var t = new DataTable();
            t.Columns.Add(ID_COL, typeof(long));
            t.Columns.Add(LABEL_COL, typeof(string));
            t.Columns.Add(LABEL_SORT, typeof(string));
            t.Columns.Add(SHOW_COL, typeof(bool));
            col_keys = new Dictionary<string, string>(BulkChangeCommand.FIXED);
            paths = new Dictionary<string, (string, string)>();
            for (int i = 0; i < chosen.Count; i++)
            {
                string key = chosen[i];
                string vpath = Py.Fmt("p{0}", i);
                string spath = Py.Fmt("s{0}", i);       // sorts by value, not by text
                t.Columns.Add(vpath, typeof(string));
                t.Columns.Add(spath, typeof(string));
                col_keys[vpath] = key;
                col_keys[spath] = key;
                paths[key] = (vpath, spath);
            }
            HashSet<long> visible = _visible_ids();
            datarows = new Dictionary<long, DataRow>();
            foreach (BC.Row r in view_rows)
            {
                DataRow dr = t.NewRow();
                string label = Py.Fmt("{0} : {1}", r.Family, r.Type);
                dr[ID_COL] = r.Id;
                dr[LABEL_COL] = label;
                dr[LABEL_SORT] = BC.SortKey(label);
                dr[SHOW_COL] = visible.Contains(r.Id);
                foreach (var kv in paths)
                {
                    string v = value(r.Id, kv.Key);
                    dr[kv.Value.vpath] = v != null ? v : "";
                    dr[kv.Value.spath] = BC.SortKey(v);
                }
                t.Rows.Add(dr);
                datarows[r.Id] = dr;
            }
            t.DefaultView.RowFilter = Py.Fmt("{0} = true", SHOW_COL);
            table = t;
            _sync += 1;
            try
            {
                GridValues.ItemsSource = null;
                GridValues.Columns.Clear();
                foreach (var (vpath, spath, head) in new[] { (ID_COL, ID_COL, "Element Id"),
                                                             (LABEL_COL, LABEL_SORT, "Family : Type") })
                {
                    var col = new DataGridTextColumn();
                    col.Header = _header(head);
                    col.Binding = new Binding(vpath);
                    col.SortMemberPath = spath;
                    GridValues.Columns.Add(col);
                }
                foreach (string key in chosen)
                {
                    var (vpath, spath) = paths[key];
                    BC.Param p = param_by_key[key];
                    var col = new DataGridTextColumn();
                    col.Header = _header(BC.ColumnHeader(p));
                    col.Binding = new Binding(vpath);
                    col.SortMemberPath = spath;
                    GridValues.Columns.Add(col);
                }
                GridValues.ItemsSource = t.DefaultView;
            }
            finally
            {
                _sync -= 1;
            }
            _fill_filter_cols();
            _show_filters(visible.Count);
            _status();
        }

        // -- filters --------------------------------------------------------------------

        private HashSet<long> _visible_ids()
        {
            return new HashSet<long>(BC.ApplyFilters(view_rows, cell, filters).Select(r => r.Id));
        }

        private void _fill_filter_cols()
        {
            string keep = null;
            int idx = CmbFilterCol.SelectedIndex;
            if (0 <= idx && idx < filter_cols.Count)
                keep = filter_cols[idx].key;
            filter_cols = new List<(string, string)> { (BC.ID_KEY, "Element Id"), (BC.LABEL_KEY, "Family : Type") };
            filter_cols.AddRange(chosen.Select(k => (k, param_by_key[k].Label)));
            _sync += 1;
            try
            {
                CmbFilterCol.Items.Clear();
                foreach (var fc in filter_cols)
                    CmbFilterCol.Items.Add(fc.label);
                List<string> keys = filter_cols.Select(fc => fc.key).ToList();
                CmbFilterCol.SelectedIndex = keep != null && keys.Contains(keep) ? keys.IndexOf(keep)
                                             : (keys.Count > 2 ? 2 : 1);
            }
            finally
            {
                _sync -= 1;
            }
        }

        private string _column_label(string key)
        {
            foreach (var fc in filter_cols)
            {
                if (fc.key == key)
                    return fc.label;
            }
            BC.Param p = Py.Get(param_by_key, key, null);
            return p != null ? p.Label : key;
        }

        private void _show_filters(int shown)
        {
            PnlFilters.Children.Clear();
            if (filters.Count == 0)
            {
                var tb = new TextBlock();
                tb.Text = "No filters - every element above is listed.";
                try
                {
                    tb.Style = (Style)FindResource("Hint");
                }
                catch (Exception) { }
                PnlFilters.Children.Add(tb);
            }
            for (int i = 0; i < filters.Count; i++)
            {
                BC.Filter f = filters[i];
                var b = new Button();
                b.Content = _header(BC.FilterLabel(f, _column_label(f.Key)) + "   " + new string((char)0x00D7, 1));   // u"{0}   \u00d7"
                b.Tag = i;
                b.Margin = new Thickness(0, 0, 6, 4);
                b.Padding = new Thickness(8, 2, 8, 2);
                b.ToolTip = "Remove this filter";
                b.Click += on_remove_filter;
                PnlFilters.Children.Add(b);
            }
            TxtCount.Text = Py.Fmt("{0}: {1} element(s){2}; {3} parameter(s) to choose from.{4}",
                                   source_text, view_rows.Count,
                                   filters.Count > 0 ? Py.Fmt(", {0} shown by the filters", shown) : "",
                                   @params.Count, source_note);
        }

        private void _apply_filters()
        {
            if (table == null)
                return;
            HashSet<long> visible = _visible_ids();
            _sync += 1;
            try
            {
                GridValues.SelectedCells.Clear();
                DataView view = table.DefaultView;
                view.RowFilter = "";
                foreach (var kv in datarows)
                {
                    bool want = visible.Contains(kv.Key);
                    if ((bool)kv.Value[SHOW_COL] != want)
                        kv.Value[SHOW_COL] = want;
                }
                view.RowFilter = Py.Fmt("{0} = true", SHOW_COL);
            }
            finally
            {
                _sync -= 1;
            }
            _show_filters(visible.Count);
            _status();
        }

        // -- the selection ------------------------------------------------------------

        /// <summary>
        /// [(row id, key)] for the selected cells. The fixed Element Id
        /// and Family : Type columns come back as null unless anyColumn
        /// (filtering may use them, changing may not).
        /// </summary>
        private List<(long rid, string key)> selected_cells(bool any_column = false)
        {
            var cells = new List<(long, string)>();
            foreach (DataGridCellInfo ci in GridValues.SelectedCells)
            {
                string path;
                long rid;
                try
                {
                    path = Py.Fmt("{0}", ci.Column.SortMemberPath);
                    rid = Convert.ToInt64(((DataRowView)ci.Item).Row[ID_COL], Py.Inv);
                }
                catch (Exception)
                {
                    continue;
                }
                string key = Py.Get(col_keys, path, null);
                if ((key == BC.ID_KEY || key == BC.LABEL_KEY) && !any_column)
                    key = null;
                cells.Add((rid, key));
            }
            return cells;
        }

        /// <summary>(plan, param, error)</summary>
        private (BC.ChangePlan plan, BC.Param param, string error) plan()
        {
            List<(long rid, string key)> cells = selected_cells();
            var (key, why) = BC.SelectionColumn(cells);
            if (key == null)
                return (null, null, why);
            BC.Param param = Py.Get(param_by_key, key, null);
            if (param == null)
                return (null, null, "Unknown column.");
            var vals = new Dictionary<(long, string), string>();
            foreach (var (rid, k) in cells)
                vals[(rid, k)] = value(rid, k);
            return (BC.PlanChange(cells, _m.RowsById, param, TxtValue.Text, vals), param, "");
        }

        private void _status()
        {
            if (!_ready || _sync != 0)
                return;
            var (pl, param, err) = plan();
            if (pl == null)
            {
                StatusText.Text = err;
                BtnChange.IsEnabled = false;
                return;
            }
            int? rows_hit = null;
            if (param.Scope == BC.TYPE)
            {
                var owners = new HashSet<long?>(pl.Targets.Select(t => t.Owner));
                rows_hit = view_rows.Count(r => owners.Contains(r.TypeId));
            }
            StatusText.Text = BC.PlanText(pl, param, rows_hit);
            BtnChange.IsEnabled = pl.Targets.Count > 0;
        }

        // -- handlers -------------------------------------------------------------------

        private void on_mode_changed(object sender, RoutedEventArgs args)
        {
            if (!_ready || _sync != 0)
                return;
            string m = RbSchedule.IsChecked == true ? "schedule" : "filter";
            if (m != mode)
                _set_mode(m);
        }

        private void on_schedule_changed(object sender, SelectionChangedEventArgs args)
        {
            if (_ready && _sync == 0 && mode == "schedule")
            {
                _remember();
                chosen = new List<string>();
                _load_schedule();
            }
        }

        private void on_category_changed(object sender, SelectionChangedEventArgs args)
        {
            if (_ready && _sync == 0 && mode == "filter")
            {
                _remember();
                chosen = new List<string>();
                _load_category();
            }
        }

        private void on_family_changed(object sender, SelectionChangedEventArgs args)
        {
            if (_ready && _sync == 0 && mode == "filter")
                _load_family();
        }

        private void on_type_changed(object sender, SelectionChangedEventArgs args)
        {
            if (_ready && _sync == 0 && mode == "filter")
                _load_rows();
        }

        private void on_scope_changed(object sender, RoutedEventArgs args)
        {
            if (!_ready || _sync != 0)
                return;
            _remember();
            if (mode == "schedule")
                _load_schedule();
            else
                _load_rows();
        }

        private void on_param_search(object sender, TextChangedEventArgs args)
        {
            if (_ready && _sync == 0)
                _fill_params();
        }

        private void on_cells_changed(object sender, SelectedCellsChangedEventArgs args)
        {
            _status();
        }

        private void on_value_changed(object sender, TextChangedEventArgs args)
        {
            _status();
        }

        private void on_value_key(object sender, KeyEventArgs args)
        {
            if (args.Key == Key.Enter || args.Key == Key.Return)
            {
                args.Handled = true;
                on_change(sender, args);
            }
        }

        private void on_filter_op_changed(object sender, SelectionChangedEventArgs args)
        {
            if (TxtFilterValue == null)
                return;                     // fired while the XAML loads
            int idx = CmbFilterOp.SelectedIndex;
            string op = 0 <= idx && idx < BC.OPS.Length ? BC.OPS[idx].op : "contains";
            TxtFilterValue.IsEnabled = !BC.VALUELESS_OPS.Contains(op);
        }

        private void on_filter_value_key(object sender, KeyEventArgs args)
        {
            if (args.Key == Key.Enter || args.Key == Key.Return)
            {
                args.Handled = true;
                on_add_filter(sender, args);
            }
        }

        private void on_add_filter(object sender, RoutedEventArgs args)
        {
            int idx = CmbFilterCol.SelectedIndex;
            int oidx = CmbFilterOp.SelectedIndex;
            if (!(0 <= idx && idx < filter_cols.Count) || !(0 <= oidx && oidx < BC.OPS.Length))
            {
                StatusText.Text = "Pick the column and the condition to filter on.";
                return;
            }
            BC.Filter f;
            try
            {
                f = BC.MakeFilter(filter_cols[idx].key, BC.OPS[oidx].op, TxtFilterValue.Text);
            }
            catch (ValueError ex)
            {
                StatusText.Text = Py.Fmt("Filter not added - {0}.", ex.Message);
                return;
            }
            filters.Add(f);
            TxtFilterValue.Text = "";
            _apply_filters();
        }

        private void on_filter_selected(object sender, RoutedEventArgs args)
        {
            List<(long rid, string key)> cells = selected_cells(any_column: true);
            var keys = new List<string>();
            foreach (var c in cells)
                if (!keys.Contains(c.key)) keys.Add(c.key);
            if (cells.Count == 0)
            {
                StatusText.Text = "Select the cells whose values to keep, then press this.";
                return;
            }
            if (keys.Count != 1)
            {
                StatusText.Text = "Select cells in one column to filter on their values.";
                return;
            }
            string key = keys[0];
            var vals = new List<object>();
            bool blank = false;
            foreach (var (rid, _) in cells)
            {
                string v = cell(_m.RowsById[rid], key);
                if (v == null || Py.Strip(v).Length == 0)
                    blank = true;
                else if (!vals.Contains(v))
                    vals.Add(v);
            }
            BC.Filter f;
            try
            {
                if (vals.Count > 0)
                    f = BC.MakeFilter(key, "equals", values: vals);
                else
                    f = BC.MakeFilter(key, "blank");
            }
            catch (ValueError ex)
            {
                StatusText.Text = Py.Fmt("Filter not added - {0}.", ex.Message);
                return;
            }
            filters.Add(f);
            _apply_filters();
            if (blank && vals.Count > 0)
            {
                StatusText.Text = "Blank cells were left out of that filter - add 'is blank' "
                                  + "separately if you want them.";
            }
        }

        private void on_clear_filters(object sender, RoutedEventArgs args)
        {
            if (filters.Count > 0)
            {
                filters = new List<BC.Filter>();
                _apply_filters();
            }
        }

        private void on_remove_filter(object sender, RoutedEventArgs args)
        {
            int idx;
            try
            {
                idx = Convert.ToInt32(((Button)sender).Tag, Py.Inv);
            }
            catch (Exception)
            {
                return;
            }
            if (0 <= idx && idx < filters.Count)
            {
                filters.RemoveAt(idx);
                _apply_filters();
            }
        }

        private void on_select_column(object sender, RoutedEventArgs args)
        {
            DataGridColumn col = null;
            try
            {
                if (GridValues.CurrentCell.IsValid)
                    col = GridValues.CurrentCell.Column;
            }
            catch (Exception)
            {
                col = null;
            }
            if (col == null)
            {
                foreach (DataGridCellInfo ci in GridValues.SelectedCells)
                {
                    col = ci.Column;
                    break;
                }
            }
            if (col == null)
            {
                StatusText.Text = "Click a cell in the column first.";
                return;
            }
            _sync += 1;
            try
            {
                GridValues.SelectedCells.Clear();
                foreach (object item in GridValues.Items)
                    GridValues.SelectedCells.Add(new DataGridCellInfo(item, col));
            }
            finally
            {
                _sync -= 1;
            }
            _status();
        }

        private void on_change(object sender, RoutedEventArgs args)
        {
            var (pl, param, err) = plan();
            if (pl == null)
            {
                StatusText.Text = err;
                return;
            }
            if (pl.Targets.Count == 0)
            {
                StatusText.Text = BC.PlanText(pl, param) + " Nothing to change.";
                return;
            }
            var done = new List<BC.Target>();
            var failed = new List<(BC.Target tg, string why)>();
            using (var t = new Transaction(_m.Doc, Brand.Text(Py.Fmt("pyMEP: Bulk change '{0}' ({1})",
                                                                     param.Label, pl.Targets.Count))))
            {
                RevitUtil.Quiet(t);
                t.Start();
                try
                {
                    foreach (BC.Target tg in pl.Targets)
                    {
                        Element owner = _m.GetElement(tg.Owner);
                        Parameter prm = null;
                        try
                        {
                            prm = _m.FindParam(owner, param);
                        }
                        catch (Exception)
                        {
                            prm = null;
                        }
                        if (prm == null)
                        {
                            failed.Add((tg, "parameter not found"));
                            continue;
                        }
                        if (prm.IsReadOnly)
                        {
                            failed.Add((tg, "read-only on this element"));
                            continue;
                        }
                        var (ok, why) = ParamRw.WriteParam(prm, param, pl.New);
                        if (ok)
                            done.Add(tg);
                        else
                            failed.Add((tg, why));
                    }
                    t.Commit();
                }
                catch (Exception ex)
                {
                    try
                    {
                        t.RollBack();
                    }
                    catch (Exception) { }
                    StatusText.Text = Py.Fmt("Failed, nothing changed: {0}", ex.Message);
                    return;
                }
            }
            _refresh_after(param, done.Concat(failed.Select(fl => fl.tg)).ToList());
            foreach (BC.Target tg in done)
                Log.Add((param.Label, tg.Owner, tg.Old, Py.Get(values, (tg.Rows[0], param.Key), null), "changed"));
            foreach (var (tg, why) in failed)
                Log.Add((param.Label, tg.Owner, tg.Old, pl.New, Py.Fmt("FAILED: {0}", why)));
            Changes += done.Count;
            string what = param.Scope == BC.TYPE ? "type(s)" : "element(s)";
            string msg = Py.Fmt("Changed '{0}' on {1} {2}.", param.Label, done.Count, what);
            if (failed.Count > 0)
                msg += Py.Fmt(" {0} failed - {1}.", failed.Count, failed[0].why);
            StatusText.Text = msg;
            TxtLog.Text = Py.Fmt("{0} value(s) changed this session - Ctrl+Z in Revit undoes "
                                 + "one Change at a time.", Changes);
        }

        /// <summary>Read the written values back into the grid.</summary>
        private void _refresh_after(BC.Param param, List<BC.Target> targets)
        {
            string key = param.Key;
            (string vpath, string spath) pp;
            if (!paths.TryGetValue(key, out pp))
                pp = (null, null);
            List<long> rids;
            if (param.Scope == BC.TYPE)
            {
                var owners = new HashSet<long?>(targets.Select(tg => tg.Owner));
                foreach (long? o in owners)
                    _type_values.Remove((o, key));
                rids = view_rows.Where(r => owners.Contains(r.TypeId)).Select(r => r.Id).ToList();
            }
            else
            {
                rids = targets.SelectMany(tg => tg.Rows).ToList();
            }
            foreach (long rid in rids)
            {
                values.Remove((rid, key));
                string v = value(rid, key);
                if (pp.vpath != null && datarows.ContainsKey(rid))
                {
                    datarows[rid][pp.vpath] = v != null ? v : "";
                    datarows[rid][pp.spath] = BC.SortKey(v);
                }
            }
            _status();
        }

        private void on_close(object sender, RoutedEventArgs args)
        {
            try
            {
                ViewSchedule sch = schedule();
                if (sch != null)
                    settings[BulkChangeCommand.S_SCHEDULE] = Py.Fmt("{0}", sch.Name);
                if (cats != null)
                {
                    settings[BulkChangeCommand.S_CATEGORY] = category();
                    settings[BulkChangeCommand.S_FAMILY] = family();
                    settings[BulkChangeCommand.S_TYPE] = type_name();
                }
                _remember();
                settings[BulkChangeCommand.S_PARAMS] = remembered;
                Config.SaveSettings(settings);
            }
            catch (Exception) { }
            Close();
        }
    }
}
