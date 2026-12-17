using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The COBie and Uniclass dialog (port of the CobieWindow class of
    /// lib/pymep_cobie_ui.py, XAML lib/pymep_cobie.xaml); the rule maths
    /// lives in Cobie, the Revit side in CobieRevit.
    ///
    /// CobieWindow(categories, rules, params, boundNames, state, loadTables)
    ///   categories   model category names present in the document
    ///   rules        the project's saved rules (list of dicts)
    ///   params       per-parameter kind / type overrides
    ///   boundNames   parameter names already bound in the project
    ///   state        {'scope', 'bind', 'write_blanks', 'folder'} remembered
    ///   loadTables   callable(folder) -> ({code: title}, info text)
    ///
    /// Result is null (cancelled) or {action: 'dry' | 'apply', rules,
    /// params, scope, bind, write_blanks, folder, table}.
    /// </summary>
    public partial class CobieWindow : Window
    {
        /// <summary>What the dialog hands back (the Python result dict).</summary>
        public sealed class CobieResult
        {
            public string Action;
            public List<JObj> Rules;
            public JObj Params;
            public string Scope;
            public bool Bind;
            public bool WriteBlanks;
            public string Folder;
            public Dictionary<string, string> Table;
        }

        public CobieResult Result;

        private bool _ready;
        private readonly List<string> _categories = new List<string>();
        private List<JObj> _rules = new List<JObj>();
        private JObj _params = new JObj();
        private readonly HashSet<string> _bound = new HashSet<string>(StringComparer.Ordinal);
        private readonly Func<string, (Dictionary<string, string> Table, string Info)> _loadTables;
        private Dictionary<string, string> _table = new Dictionary<string, string>(StringComparer.Ordinal);
        private int? _editing;                                     // index being edited, null = adding
        private string _axis = "Pr";
        private List<string[]> _values = new List<string[]>();    // editor working list of [name, template]
        private List<(string Code, string Title)> _codes = new List<(string Code, string Title)>();   // shown in LstCodes

        private static string Txt(object v)
        {
            return Py.Strip(Py.Fmt("{0}", v ?? ""));
        }

        public CobieWindow(IEnumerable<string> categories, IEnumerable<JObj> rules, JObj @params,
                           IEnumerable<string> boundNames, JObj state,
                           Func<string, (Dictionary<string, string> Table, string Info)> loadTables)
        {
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            _ready = false;
            var cats = new List<string>();
            foreach (string c in categories ?? Enumerable.Empty<string>())
            {
                string t = Txt(c);
                if (t.Length > 0 && !cats.Contains(t)) cats.Add(t);
            }
            _categories = Py.Sorted(cats, s => s.ToLowerInvariant());
            _rules = Cobie.CleanRules(rules == null ? null : new JArr(rules.Cast<object>()));
            _params = Cobie.NormaliseParams(@params);
            _bound = new HashSet<string>(boundNames ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            _loadTables = loadTables;
            _table = new Dictionary<string, string>(StringComparer.Ordinal);
            _editing = null;
            _axis = "Pr";
            _values = new List<string[]>();
            _codes = new List<(string Code, string Title)>();
            state = state ?? new JObj();
            object scope = state.Get("scope");
            try
            {
                if (Equals(scope, Cobie.SCOPE_VIEW))
                    RbScopeView.IsChecked = true;
                else if (Equals(scope, Cobie.SCOPE_SELECTION))
                    RbScopeSelection.IsChecked = true;
                else
                    RbScopeModel.IsChecked = true;
                ChkBind.IsChecked = Py.Truthy(state.Get("bind", true));
                ChkWriteBlanks.IsChecked = Py.Truthy(state.Get("write_blanks", false));
                TxtTablesFolder.Text = Txt(state.Get("folder"));
                foreach (string k in Cobie.KINDS) CmbParamKind.Items.Add(k);
                foreach (string t in Cobie.TYPES) CmbParamType.Items.Add(t);
            }
            catch (Exception)
            {
            }
            FillCats();
            RefreshRules();
            RefreshParams();
            HideEditor();
            if (Txt(TxtTablesFolder.Text).Length > 0) DoLoadTables();
            _ready = true;
        }

        // -- categories ----------------------------------------------------------

        private void FillCats(IEnumerable<object> ticked = null)
        {
            var low = new HashSet<string>((ticked ?? Enumerable.Empty<object>()).Select(c => ((string)c).ToLowerInvariant()),
                                          StringComparer.Ordinal);
            try
            {
                LstCats.Items.Clear();
                foreach (string name in _categories)
                {
                    var cb = new CheckBox();
                    cb.Content = name;
                    cb.IsChecked = low.Contains(name.ToLowerInvariant());
                    LstCats.Items.Add(cb);
                }
            }
            catch (Exception)
            {
            }
        }

        private List<string> TickedCats()
        {
            var res = new List<string>();
            try
            {
                foreach (object item in LstCats.Items)
                {
                    var cb = (CheckBox)item;
                    if (cb.IsChecked == true) res.Add(Txt(cb.Content));
                }
            }
            catch (Exception)
            {
            }
            return res;
        }

        // -- rule list -------------------------------------------------------------

        private void RefreshRules(int select = -1)
        {
            try
            {
                LstRules.Items.Clear();
                foreach (JObj r in _rules) LstRules.Items.Add(Cobie.RuleLabel(r));
                if (0 <= select && select < _rules.Count) LstRules.SelectedIndex = select;
            }
            catch (Exception)
            {
            }
            RefreshParams();
        }

        private int? Selected()
        {
            int i;
            try
            {
                i = LstRules.SelectedIndex;
            }
            catch (Exception)
            {
                return null;
            }
            if (i < 0 || i >= _rules.Count) return null;
            return i;
        }

        private void on_rule_add(object sender, RoutedEventArgs args)
        {
            _editing = null;
            ShowEditor(Cobie.StarterRule());
        }

        private void on_rule_edit(object sender, RoutedEventArgs args)
        {
            int? i = Selected();
            if (i == null)
            {
                StatusText.Text = "Pick a rule in the list first.";
                return;
            }
            _editing = i;
            ShowEditor(_rules[i.Value]);
        }

        private void on_rule_remove(object sender, RoutedEventArgs args)
        {
            int? i = Selected();
            if (i == null) return;
            _rules.RemoveAt(i.Value);
            HideEditor();
            RefreshRules(Math.Min(i.Value, _rules.Count - 1));
        }

        private void on_rule_up(object sender, RoutedEventArgs args)
        {
            int? s = Selected();
            if (s == null || s == 0) return;
            int i = s.Value;
            JObj a = _rules[i];
            _rules[i] = _rules[i - 1];
            _rules[i - 1] = a;
            RefreshRules(i - 1);
        }

        private void on_rule_down(object sender, RoutedEventArgs args)
        {
            int? s = Selected();
            if (s == null || s >= _rules.Count - 1) return;
            int i = s.Value;
            JObj a = _rules[i];
            _rules[i] = _rules[i + 1];
            _rules[i + 1] = a;
            RefreshRules(i + 1);
        }

        private void on_rule_toggle(object sender, RoutedEventArgs args)
        {
            int? i = Selected();
            if (i == null) return;
            _rules[i.Value]["enabled"] = !Py.Truthy(_rules[i.Value].Get("enabled", true));
            RefreshRules(i.Value);
        }

        // -- editor ----------------------------------------------------------------

        private static string Uni(JObj r, string axis, string key)
        {
            return (string)((JObj)((JObj)r["uniclass"])[axis])[key];
        }

        private void ShowEditor(JObj rule)
        {
            JObj r = Cobie.NormaliseRule(rule) ?? Cobie.StarterRule();
            try
            {
                string name = (string)r["name"];
                TxtRuleName.Text = (name != "(unnamed)" && name != "(all elements)") ? name : "";
                FillCats((JArr)r["categories"]);
                TxtFamily.Text = (string)r["family"];
                TxtType.Text = (string)r["type"];
                TxtSystem.Text = (string)r["system"];
                ChkRegex.IsChecked = Py.Truthy(r["regex"]);
                TxtPr.Text = Uni(r, "Pr", "code");
                TxtPrTitle.Text = Uni(r, "Pr", "title");
                TxtSs.Text = Uni(r, "Ss", "code");
                TxtSsTitle.Text = Uni(r, "Ss", "title");
                TxtEf.Text = Uni(r, "EF", "code");
                TxtEfTitle.Text = Uni(r, "EF", "title");
                // sorted(r["values"].items()): by name, then template
                _values = Py.Sorted(((JObj)r["values"]).Select(kv => (kv.Key, (string)kv.Value)).ToList())
                            .Select(kv => new[] { kv.Item1, kv.Item2 }).ToList();
                RefreshValues();
                TxtValueParam.Text = "";
                TxtValueTemplate.Text = "";
                TxtRuleStatus.Text = "";
                BtnRuleSave.Content = _editing != null ? "Save" : "Add to list";
                PnlRuleEditor.Visibility = Visibility.Visible;
            }
            catch (Exception)
            {
            }
            RefreshCodes();
        }

        private void HideEditor()
        {
            try
            {
                PnlRuleEditor.Visibility = Visibility.Collapsed;
            }
            catch (Exception)
            {
            }
            _editing = null;
        }

        private (JObj Rule, string Error) ReadEditor()
        {
            var values = new JArr();
            foreach (string[] pair in _values) values.Add((pair[0], pair[1]));
            var rule = new JObj
            {
                { "name", Txt(TxtRuleName.Text) },
                { "categories", JArr.From(TickedCats()) },
                { "family", Txt(TxtFamily.Text) },
                { "type", Txt(TxtType.Text) },
                { "system", Txt(TxtSystem.Text) },
                { "regex", ChkRegex.IsChecked == true },
                {
                    "uniclass", new JObj
                    {
                        { "Pr", new JObj { { "code", Txt(TxtPr.Text) }, { "title", Txt(TxtPrTitle.Text) } } },
                        { "Ss", new JObj { { "code", Txt(TxtSs.Text) }, { "title", Txt(TxtSsTitle.Text) } } },
                        { "EF", new JObj { { "code", Txt(TxtEf.Text) }, { "title", Txt(TxtEfTitle.Text) } } },
                    }
                },
                { "values", values },
                { "enabled", true },
            };
            if (_editing != null && _editing < _rules.Count)
                rule["enabled"] = _rules[_editing.Value].Get("enabled", true);
            foreach (string axis in Cobie.AXES)
            {
                string code = (string)((JObj)((JObj)rule["uniclass"])[axis])["code"];
                if (code.Length > 0 && Cobie.TableOf(code) != axis)
                    return (null, Py.Fmt("'{0}' is not a {1} code (expected {1}_...).", code, axis));
            }
            JObj norm = Cobie.NormaliseRule(rule);
            if (norm == null) return (null, "A pattern is not a valid regular expression.");
            if (((JObj)norm["values"]).Count == 0)
                return (null, "Add at least one value to write (or the standard set).");
            return (norm, "");
        }

        private void on_rule_save(object sender, RoutedEventArgs args)
        {
            var (rule, err) = ReadEditor();
            if (rule == null)
            {
                TxtRuleStatus.Text = err;
                return;
            }
            int sel;
            if (_editing != null && _editing < _rules.Count)
            {
                _rules[_editing.Value] = rule;
                sel = _editing.Value;
            }
            else
            {
                _rules.Add(rule);
                sel = _rules.Count - 1;
            }
            HideEditor();
            RefreshRules(sel);
        }

        private void on_rule_cancel(object sender, RoutedEventArgs args)
        {
            HideEditor();
        }

        // -- values ------------------------------------------------------------------

        private void RefreshValues(int select = -1)
        {
            try
            {
                LstValues.Items.Clear();
                foreach (string[] pair in _values) LstValues.Items.Add(Py.Fmt("{0}  =  {1}", pair[0], pair[1]));
                if (0 <= select && select < _values.Count) LstValues.SelectedIndex = select;
            }
            catch (Exception)
            {
            }
        }

        private void on_value_pick(object sender, SelectionChangedEventArgs args)
        {
            if (LstValues == null || TxtValueTemplate == null) return;   // fired while the window is being built
            int i;
            try
            {
                i = LstValues.SelectedIndex;
            }
            catch (Exception)
            {
                return;
            }
            if (i < 0 || i >= _values.Count) return;
            TxtValueParam.Text = _values[i][0];
            TxtValueTemplate.Text = _values[i][1];
        }

        private void on_value_set(object sender, RoutedEventArgs args)
        {
            string name = Txt(TxtValueParam.Text);
            string template = Txt(TxtValueTemplate.Text);
            if (name.Length == 0)
            {
                TxtRuleStatus.Text = "Type the parameter name first.";
                return;
            }
            for (int i = 0; i < _values.Count; i++)
            {
                if (_values[i][0] == name)
                {
                    _values[i][1] = template;
                    RefreshValues(i);
                    return;
                }
            }
            _values.Add(new[] { name, template });
            RefreshValues(_values.Count - 1);
        }

        private void on_value_remove(object sender, RoutedEventArgs args)
        {
            int i;
            try
            {
                i = LstValues.SelectedIndex;
            }
            catch (Exception)
            {
                return;
            }
            if (i < 0 || i >= _values.Count) return;
            _values.RemoveAt(i);
            RefreshValues(Math.Min(i, _values.Count - 1));
        }

        private void on_value_defaults(object sender, RoutedEventArgs args)
        {
            _values = Cobie.DEFAULT_VALUES.Select(d => new[] { d.Name, d.Template }).ToList();
            RefreshValues();
        }

        // -- Uniclass codes --------------------------------------------------------

        private (TextBox Code, TextBox Title) AxisBoxes()
        {
            switch (_axis)
            {
                case "Pr": return (TxtPr, TxtPrTitle);
                case "Ss": return (TxtSs, TxtSsTitle);
                case "EF": return (TxtEf, TxtEfTitle);
                default: throw new KeyNotFoundException(_axis);
            }
        }

        private void Find(string axis)
        {
            _axis = axis;
            try
            {
                TextBox codeBox = AxisBoxes().Code;
                TxtCodeSearch.Text = codeBox.Text;
                TxtCodeSearch.Focus();
            }
            catch (Exception)
            {
            }
            RefreshCodes();
        }

        private void on_find_pr(object sender, RoutedEventArgs args) { Find("Pr"); }

        private void on_find_ss(object sender, RoutedEventArgs args) { Find("Ss"); }

        private void on_find_ef(object sender, RoutedEventArgs args) { Find("EF"); }

        private void on_code_search(object sender, TextChangedEventArgs args)
        {
            if (_ready) RefreshCodes();
        }

        private void RefreshCodes()
        {
            List<(string Code, string Title)> entries = Cobie.CodesForAxis(_table, _axis);
            string query;
            try
            {
                query = TxtCodeSearch.Text;
            }
            catch (Exception)
            {
                query = "";
            }
            _codes = entries.Count > 0 ? Cobie.SearchCodes(entries, query) : new List<(string Code, string Title)>();
            try
            {
                LstCodes.Items.Clear();
                foreach (var e in _codes) LstCodes.Items.Add(Py.Fmt("{0}    {1}", e.Code, e.Title));
                if (_table.Count == 0)
                    TxtCodeAxis.Text = "no table loaded (tab 3)";
                else if (entries.Count == 0)
                    TxtCodeAxis.Text = Py.Fmt("{0}: no codes in the loaded tables", _axis);
                else
                    TxtCodeAxis.Text = Py.Fmt("{0}: {1} of {2} code(s)", _axis, _codes.Count, entries.Count);
            }
            catch (Exception)
            {
            }
        }

        private void on_code_pick(object sender, SelectionChangedEventArgs args)
        {
            if (LstCodes == null) return;      // fired while the window is being built
            int i;
            try
            {
                i = LstCodes.SelectedIndex;
            }
            catch (Exception)
            {
                return;
            }
            if (i < 0 || i >= _codes.Count) return;
            var (code, title) = _codes[i];
            try
            {
                var (codeBox, titleBox) = AxisBoxes();
                codeBox.Text = code;
                titleBox.Text = title;
            }
            catch (Exception)
            {
            }
        }

        // -- parameters tab ----------------------------------------------------------

        private List<string> ParamNames()
        {
            return Cobie.ParametersIn(_rules.Where(r => Py.Truthy(r.Get("enabled", true))).ToList());
        }

        private void RefreshParams(int select = -1)
        {
            List<string> names = ParamNames();
            bool bind;
            try
            {
                bind = ChkBind.IsChecked == true;
            }
            catch (Exception)
            {
                bind = true;
            }
            try
            {
                LstParams.Items.Clear();
                foreach (string n in names)
                {
                    string state;
                    if (_bound.Contains(n))
                        state = "bound in project";
                    else if (bind)
                        state = "not bound - will be created";
                    else
                        state = "NOT bound - nothing will be written";
                    LstParams.Items.Add(Py.Fmt("{0}   |   {1}   |   {2}   |   {3}",
                                               n, Cobie.ParamKind(n, _params), Cobie.ParamType(n, _params), state));
                }
                if (0 <= select && select < names.Count) LstParams.SelectedIndex = select;
                TxtParamInfo.Text = Py.Fmt("{0} parameter(s) written by the rules, {1} already bound in this project.",
                                           names.Count, names.Count(n => _bound.Contains(n)));
            }
            catch (Exception)
            {
            }
        }

        private string SelectedParam()
        {
            List<string> names = ParamNames();
            int i;
            try
            {
                i = LstParams.SelectedIndex;
            }
            catch (Exception)
            {
                return null;
            }
            if (i < 0 || i >= names.Count) return null;
            return names[i];
        }

        private void on_param_pick(object sender, SelectionChangedEventArgs args)
        {
            if (LstParams == null || CmbParamType == null) return;   // fired while the window is being built
            string name = SelectedParam();
            if (name == null) return;
            try
            {
                TxtParamName.Text = name;
                CmbParamKind.SelectedItem = Cobie.ParamKind(name, _params);
                CmbParamType.SelectedItem = Cobie.ParamType(name, _params);
            }
            catch (Exception)
            {
            }
        }

        private void on_param_apply(object sender, RoutedEventArgs args)
        {
            string name = SelectedParam();
            if (name == null)
            {
                StatusText.Text = "Pick a parameter in the list first.";
                return;
            }
            object kind, ptype;
            try
            {
                kind = CmbParamKind.SelectedItem;
                ptype = CmbParamType.SelectedItem;
            }
            catch (Exception)
            {
                return;
            }
            var entry = new JObj();
            if (kind is string && Cobie.KINDS.Contains((string)kind)) entry["kind"] = kind;
            if (ptype is string && Cobie.TYPES.Contains((string)ptype)) entry["type"] = ptype;
            _params[name] = entry;
            int i = ParamNames().IndexOf(name);
            RefreshParams(i);
        }

        // -- tables tab ----------------------------------------------------------------

        private void on_browse_tables(object sender, RoutedEventArgs args)
        {
            string folder;
            try
            {
                folder = Forms.PickFolder();
            }
            catch (Exception)
            {
                folder = null;
            }
            if (!string.IsNullOrEmpty(folder))
            {
                TxtTablesFolder.Text = folder;
                DoLoadTables();
            }
        }

        private void on_load_tables(object sender, RoutedEventArgs args)
        {
            DoLoadTables();
        }

        private void DoLoadTables()
        {
            string folder = Txt(TxtTablesFolder.Text);
            Dictionary<string, string> table;
            string info;
            try
            {
                (table, info) = _loadTables(folder);
            }
            catch (Exception ex)
            {
                table = new Dictionary<string, string>(StringComparer.Ordinal);
                info = Py.Fmt("Could not read the folder: {0}", ex.Message);
            }
            _table = table ?? new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                TxtTablesInfo.Text = info;
            }
            catch (Exception)
            {
            }
            RefreshCodes();
        }

        // -- rule files ------------------------------------------------------------------

        private void on_import(object sender, RoutedEventArgs args)
        {
            string path = Forms.PickFile("json");
            if (string.IsNullOrEmpty(path)) return;
            List<JObj> rules;
            JObj prms;
            try
            {
                // io.open(path, "r", encoding="utf-8").read(): strict UTF-8, universal newlines
                string text = new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path))
                    .Replace("\r\n", "\n").Replace('\r', '\n');
                (rules, prms) = Cobie.RulesFromJson(text);
            }
            catch (Exception ex)
            {
                StatusText.Text = Brand.Text(Py.Fmt("Could not read the rule set: {0}", ex.Message));
                return;
            }
            _rules = rules;
            _params = prms;
            HideEditor();
            RefreshRules();
            StatusText.Text = Py.Fmt("Loaded {0} rule(s) from {1}.", rules.Count, Path.GetFileName(path));
        }

        private void on_export(object sender, RoutedEventArgs args)
        {
            string path = Forms.SaveFile(fileExt: "json", defaultName: Cobie.RULES_FILENAME);
            if (string.IsNullOrEmpty(path)) return;
            if (!path.ToLowerInvariant().EndsWith(".json", StringComparison.Ordinal)) path += ".json";
            try
            {
                PyFile.Write(path, Py.Fmt("{0}", Cobie.RulesToJson(_rules, _params)), "\n");
                StatusText.Text = Py.Fmt("Saved {0} rule(s) to {1}.", _rules.Count, Path.GetFileName(path));
            }
            catch (Exception ex)
            {
                StatusText.Text = Brand.Text(Py.Fmt("Could not write the rule set: {0}", ex.Message));
            }
        }

        // -- go ------------------------------------------------------------------------------

        private string Scope()
        {
            try
            {
                if (RbScopeView.IsChecked == true) return Cobie.SCOPE_VIEW;
                if (RbScopeSelection.IsChecked == true) return Cobie.SCOPE_SELECTION;
            }
            catch (Exception)
            {
            }
            return Cobie.SCOPE_MODEL;
        }

        private void Finish(string action)
        {
            var live = _rules.Where(r => Py.Truthy(r.Get("enabled", true))).ToList();
            if (live.Count == 0)
            {
                StatusText.Text = "Add at least one rule (and switch it on).";
                return;
            }
            Result = new CobieResult
            {
                Action = action,
                Rules = new List<JObj>(_rules),
                Params = new JObj(_params),
                Scope = Scope(),
                Bind = ChkBind.IsChecked == true,
                WriteBlanks = ChkWriteBlanks.IsChecked == true,
                Folder = Txt(TxtTablesFolder.Text),
                Table = new Dictionary<string, string>(_table, StringComparer.Ordinal),
            };
            Close();
        }

        private void on_dry(object sender, RoutedEventArgs args) { Finish("dry"); }

        private void on_apply(object sender, RoutedEventArgs args) { Finish("apply"); }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Result = null;
            Close();
        }
    }
}
