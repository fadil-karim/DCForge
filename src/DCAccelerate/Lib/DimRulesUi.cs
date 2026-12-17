using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// lib/pymep_dim_rules_ui.py - the reference-plane dimension RULE LIST
    /// shared by the Dimension Section dialog and the pipeline's Dimensions
    /// tab: a list box of rules, a '+' that opens an editor, Edit / Remove,
    /// and the editor's Add-to-list / Cancel.
    ///
    /// A rule is either a reference-plane string (axis, numbers, chain /
    /// direct, skip, inside) or a pipe / conduit / duct centreline string
    /// (categories, column spacing above the bank, row spacing left of it);
    /// the editor shows one set of fields or the other.
    ///
    /// The window must carry these named controls (same names in both XAMLs):
    ///   LstRules, BtnRuleAdd, BtnRuleEdit, BtnRuleRemove, PnlRuleEditor,
    ///   RbKindPlanes, RbKindPipes, PnlPlanesFields, PnlPipesFields,
    ///   RbAxisZ, RbAxisX, RbAxisY, TxtSpec, RbRuleChain, RbRuleDirect,
    ///   ChkRuleSkip, ChkRuleInside, ChkCatPipe, ChkCatConduit, ChkCatDuct,
    ///   ChkPipeCols, ChkPipeRows, ChkPipeSetout, TxtSetoutAcross, TxtSetoutUp,
    ///   TxtRuleStatus, BtnRuleSave, BtnRuleCancel
    /// and, for the named SETS of dimensions (a rule list saved under a name,
    /// picked from a dropdown):
    ///   CmbDimSet, BtnSetSave, BtnSetDelete, PnlSetSave, TxtSetName,
    ///   BtnSetSaveOk, BtnSetSaveCancel, TxtSetStatus
    /// and forward its on_rule_* / on_kind_changed / on_set_* handlers to the
    /// matching methods here. Sets are written to the settings file the moment
    /// they are saved or deleted, so they survive a cancelled dialog.
    ///
    /// The rule maths lives in ChamberSections. The controls are looked up by
    /// name on the window (FindName), which is what the Python's attribute
    /// access did; a control that is missing raises inside the same try
    /// blocks the Python had.
    /// </summary>
    public static class DimRulesUi
    {
        public sealed class RuleList
        {
            /// <summary>The window (or any element of it) that carries the named controls.</summary>
            public FrameworkElement Win { get; private set; }

            /// <summary>The settings dict the named sets are stored in.</summary>
            public JObj Settings { get; private set; }

            /// <summary>The rule list as it stands: normalised rules (JObj), in list-box order.</summary>
            public JArr Rules { get; private set; }

            private readonly Action<JObj> _save;      // callable(settings) writing the file
            private int? _editing;                    // index being edited, null = adding
            private bool _loading;                    // true while a set is being loaded

            public RuleList(FrameworkElement win, IEnumerable<object> rules, JObj settings = null,
                            Action<JObj> save = null)
            {
                Win = win;
                Settings = settings != null ? settings : new JObj();
                _save = save;
                Rules = new JArr();
                if (rules != null)
                {
                    foreach (object r in rules)
                    {
                        JObj n = ChamberSections.NormaliseRule(r);
                        if (n != null) Rules.Add(n);
                    }
                }
                _editing = null;
                _loading = false;
                Refresh();
                HideEditor();
                HideSetSave();
                FillSets(ChamberSections.MatchingDimSet(ChamberSections.DimSets(Settings), Rules));
            }

            // -- the named controls ------------------------------------------------
            // Each returns null for a control the window does not carry (or one of
            // another kind); using it then throws, as the missing attribute did.

            private ToggleButton Toggle(string name)
            {
                return Win.FindName(name) as ToggleButton;
            }

            private Selector Picker(string name)
            {
                return Win.FindName(name) as Selector;
            }

            private UIElement Element(string name)
            {
                return Win.FindName(name) as UIElement;
            }

            private TextBox Box(string name)
            {
                return Win.FindName(name) as TextBox;
            }

            // w.<name>.Text = text, for a TextBlock (the status lines) or a TextBox
            private void SetText(string name, string text)
            {
                object ctl = Win.FindName(name);
                var block = ctl as TextBlock;
                if (block != null)
                {
                    block.Text = text;
                    return;
                }
                ((TextBox)ctl).Text = text;
            }

            // -- list ------------------------------------------------------------
            public void Refresh(int select = -1)
            {
                try
                {
                    Selector lst = Picker("LstRules");
                    lst.Items.Clear();
                    foreach (object r in Rules) lst.Items.Add(ChamberSections.RuleLabel(r));
                    if (0 <= select && select < Rules.Count) lst.SelectedIndex = select;
                }
                catch (Exception)
                {
                }
            }

            private int? Selected()
            {
                int i;
                try
                {
                    i = Picker("LstRules").SelectedIndex;
                }
                catch (Exception)
                {
                    return null;
                }
                if (i < 0 || i >= Rules.Count) return null;
                return i;
            }

            // -- editor ------------------------------------------------------------
            public void ShowEditor(object rule = null)
            {
                JObj r = Py.Truthy(rule) ? ChamberSections.NormaliseRule(rule) : null;
                if (r == null)
                {
                    r = new JObj
                    {
                        { "kind", ChamberSections.RULE_PLANES }, { "axis", "z" }, { "spec", "1-" },
                        { "mode", ChamberSections.Z_CHAIN }, { "skip", true }, { "inside", true },
                    };
                }
                bool pipes = (string)r["kind"] == ChamberSections.RULE_PIPES;
                JObj planes = !pipes
                    ? r
                    : new JObj
                    {
                        { "axis", "z" }, { "spec", "1-" }, { "mode", ChamberSections.Z_CHAIN },
                        { "skip", true }, { "inside", true },
                    };
                JObj cent = pipes ? r : ChamberSections.PipesRule();
                try
                {
                    (pipes ? Toggle("RbKindPipes") : Toggle("RbKindPlanes")).IsChecked = true;
                    string axis = (string)planes["axis"];
                    (axis == "z" ? Toggle("RbAxisZ") : axis == "x" ? Toggle("RbAxisX") : Toggle("RbAxisY")).IsChecked = true;
                    Box("TxtSpec").Text = (string)planes["spec"];
                    ((string)planes["mode"] == ChamberSections.Z_CHAIN ? Toggle("RbRuleChain") : Toggle("RbRuleDirect"))
                        .IsChecked = true;
                    Toggle("ChkRuleSkip").IsChecked = Py.Truthy(planes["skip"]);
                    Toggle("ChkRuleInside").IsChecked = Py.Truthy(planes["inside"]);
                    var cats = (JArr)cent["cats"];
                    Toggle("ChkCatPipe").IsChecked = cats.Contains("pipe");
                    Toggle("ChkCatConduit").IsChecked = cats.Contains("conduit");
                    Toggle("ChkCatDuct").IsChecked = cats.Contains("duct");
                    Toggle("ChkPipeCols").IsChecked = Py.Truthy(cent["cols"]);
                    Toggle("ChkPipeRows").IsChecked = Py.Truthy(cent["rows"]);
                    Toggle("ChkPipeSetout").IsChecked = Py.Truthy(cent["setout"]);
                    Box("TxtSetoutAcross").Text = Py.Truthy(cent["across"]) ? (string)cent["across"] : "x1, y1";
                    Box("TxtSetoutUp").Text = Py.Truthy(cent["up"]) ? (string)cent["up"] : "z1";
                    SetText("TxtRuleStatus", "");
                    SyncKind();
                    ((ContentControl)Win.FindName("BtnRuleSave")).Content = _editing != null ? "Save" : "Add to list";
                    Element("PnlRuleEditor").Visibility = Visibility.Visible;
                }
                catch (Exception)
                {
                }
            }

            public void HideEditor()
            {
                try
                {
                    Element("PnlRuleEditor").Visibility = Visibility.Collapsed;
                }
                catch (Exception)
                {
                }
                _editing = null;
            }

            private string Kind()
            {
                try
                {
                    if (Toggle("RbKindPipes").IsChecked == true) return ChamberSections.RULE_PIPES;
                }
                catch (Exception)
                {
                }
                return ChamberSections.RULE_PLANES;
            }

            /// <summary>Show the plane fields or the centreline fields.</summary>
            public void SyncKind()
            {
                bool pipes = Kind() == ChamberSections.RULE_PIPES;
                try
                {
                    Element("PnlPlanesFields").Visibility = pipes ? Visibility.Collapsed : Visibility.Visible;
                    Element("PnlPipesFields").Visibility = pipes ? Visibility.Visible : Visibility.Collapsed;
                }
                catch (Exception)
                {
                }
            }

            public void OnKindChanged()
            {
                SyncKind();
            }

            private (JObj rule, string err) ReadEditor()
            {
                if (Kind() == ChamberSections.RULE_PIPES)
                {
                    var cats = new JArr();
                    bool cols, rows, setout;
                    string across, upward;
                    try
                    {
                        if (Toggle("ChkCatPipe").IsChecked == true) cats.Add("pipe");
                        if (Toggle("ChkCatConduit").IsChecked == true) cats.Add("conduit");
                        if (Toggle("ChkCatDuct").IsChecked == true) cats.Add("duct");
                        cols = Toggle("ChkPipeCols").IsChecked == true;
                        rows = Toggle("ChkPipeRows").IsChecked == true;
                        setout = Toggle("ChkPipeSetout").IsChecked == true;
                        across = Py.Strip(Box("TxtSetoutAcross").Text ?? "");
                        upward = Py.Strip(Box("TxtSetoutUp").Text ?? "");
                    }
                    catch (Exception)
                    {
                        cols = rows = setout = false;
                        across = upward = "";
                    }
                    if (cats.Count == 0) return (null, "Tick at least one of pipes, conduits, ducts.");
                    if (setout)
                    {
                        var pa = ChamberSections.ParsePlaneNames(across);
                        var pu = ChamberSections.ParsePlaneNames(upward);
                        if (pa == null || pu == null)
                            return (null, "Setting-out planes: an axis and a number, like x1, y1 across and z1 up.");
                        if (pa.Count == 0 && pu.Count == 0)
                            return (null, "Setting-out: type a plane across (x1, y1) and / or up (z1), or untick it.");
                    }
                    if (!(cols || rows || setout))
                        return (null, "Tick the column string, the row string or the setting-out.");
                    return (ChamberSections.PipesRule(cats, cols, rows, setout, across, upward), "");
                }
                string axis = "z";
                try
                {
                    if (Toggle("RbAxisX").IsChecked == true) axis = "x";
                    else if (Toggle("RbAxisY").IsChecked == true) axis = "y";
                }
                catch (Exception)
                {
                }
                string spec = "";
                try
                {
                    spec = Py.Strip(Box("TxtSpec").Text ?? "");
                }
                catch (Exception)
                {
                }
                if (ChamberSections.ParsePlaneSpec(spec) == null)
                    return (null, "Numbers: use 1-5, 1- (to the highest), all, or a list like 2,3,5.");
                // these three are read outside any try in the Python too
                var rule = new JObj
                {
                    { "axis", axis },
                    { "spec", spec.Length > 0 ? spec : "all" },
                    { "mode", Toggle("RbRuleDirect").IsChecked == true ? ChamberSections.Z_DIRECT : ChamberSections.Z_CHAIN },
                    { "skip", Toggle("ChkRuleSkip").IsChecked == true },
                    { "inside", Toggle("ChkRuleInside").IsChecked == true },
                };
                return (ChamberSections.NormaliseRule(rule), "");
            }

            // -- handlers the window forwards to --------------------------------------
            public void OnAdd()
            {
                _editing = null;
                ShowEditor();
            }

            public void OnEdit()
            {
                int? i = Selected();
                if (i == null)
                {
                    try
                    {
                        SetText("TxtRuleStatus", "Pick a rule in the list first.");
                    }
                    catch (Exception)
                    {
                    }
                    return;
                }
                _editing = i;
                ShowEditor(Rules[i.Value]);
            }

            public void OnRemove()
            {
                int? i = Selected();
                if (i == null) return;
                Rules.RemoveAt(i.Value);
                HideEditor();
                Refresh(Math.Min(i.Value, Rules.Count - 1));
                MarkCustom();
            }

            public void OnSave()
            {
                var read = ReadEditor();
                if (read.rule == null)
                {
                    try
                    {
                        SetText("TxtRuleStatus", read.err);
                    }
                    catch (Exception)
                    {
                    }
                    return;
                }
                int sel;
                if (_editing != null && _editing.Value < Rules.Count)
                {
                    Rules[_editing.Value] = read.rule;
                    sel = _editing.Value;
                }
                else
                {
                    Rules.Add(read.rule);
                    sel = Rules.Count - 1;
                }
                HideEditor();
                Refresh(sel);
                MarkCustom();
            }

            public void OnCancel()
            {
                HideEditor();
            }

            // -- named sets -------------------------------------------------------------
            public JObj Sets()
            {
                return ChamberSections.DimSets(Settings);
            }

            /// <summary>The name picked in the dropdown, null for '(custom)'.</summary>
            public string SelectedSet()
            {
                int i;
                object item;
                try
                {
                    Selector cmb = Picker("CmbDimSet");
                    i = cmb.SelectedIndex;
                    item = cmb.SelectedItem;
                }
                catch (Exception)
                {
                    return null;
                }
                if (i <= 0 || item == null) return null;
                string name = Py.Fmt("{0}", item);
                return Sets().ContainsKey(name) ? name : null;
            }

            /// <summary>
            /// Rebuild the dropdown: '(custom)' first, then the saved names;
            /// select a name, or '(custom)' when null / unknown.
            /// </summary>
            public void FillSets(string select = null)
            {
                _loading = true;
                try
                {
                    Selector cmb = Picker("CmbDimSet");
                    cmb.Items.Clear();
                    cmb.Items.Add(ChamberSections.CUSTOM_SET_LABEL);
                    List<string> names = ChamberSections.DimSetNames(Sets());
                    foreach (string n in names) cmb.Items.Add(n);
                    bool known = select != null && names.Contains(select);
                    cmb.SelectedIndex = known ? names.IndexOf(select) + 1 : 0;
                    Element("BtnSetDelete").IsEnabled = known;
                }
                catch (Exception)
                {
                }
                _loading = false;
            }

            /// <summary>The list no longer equals the chosen set: show '(custom)'.</summary>
            public void MarkCustom()
            {
                if (_loading) return;
                _loading = true;
                try
                {
                    Selector cmb = Picker("CmbDimSet");
                    if (cmb.SelectedIndex != 0) cmb.SelectedIndex = 0;
                    Element("BtnSetDelete").IsEnabled = false;
                }
                catch (Exception)
                {
                }
                _loading = false;
            }

            /// <summary>Replace the rule list with the saved set.</summary>
            public void LoadSet(string name)
            {
                JObj one = name == null ? null : Sets().Get(name) as JObj;
                if (one == null) return;
                _loading = true;
                var rules = new JArr();
                foreach (object r in (JArr)one["rules"]) rules.Add(new JObj((JObj)r));
                Rules = rules;
                HideEditor();
                HideSetSave();
                Refresh();
                try
                {
                    Element("BtnSetDelete").IsEnabled = true;
                    SetText("TxtSetStatus", "");
                }
                catch (Exception)
                {
                }
                _loading = false;
            }

            public void ShowSetSave()
            {
                try
                {
                    string picked = SelectedSet();
                    TextBox name = Box("TxtSetName");
                    name.Text = string.IsNullOrEmpty(picked) ? "" : picked;
                    SetText("TxtSetStatus", "");
                    Element("PnlSetSave").Visibility = Visibility.Visible;
                    name.Focus();
                    name.SelectAll();
                }
                catch (Exception)
                {
                }
            }

            public void HideSetSave()
            {
                try
                {
                    Element("PnlSetSave").Visibility = Visibility.Collapsed;
                }
                catch (Exception)
                {
                }
            }

            private void Status(string text)
            {
                try
                {
                    SetText("TxtSetStatus", text);
                }
                catch (Exception)
                {
                }
            }

            private bool Write()
            {
                if (_save == null) return true;
                try
                {
                    _save(Settings);
                    return true;
                }
                catch (Exception ex)
                {
                    Status(Py.Fmt("Could not write the settings file: {0}", ex.Message));
                    return false;
                }
            }

            public void OnSetChanged()
            {
                if (_loading) return;
                string name = SelectedSet();
                if (name == null)
                {
                    try
                    {
                        Element("BtnSetDelete").IsEnabled = false;
                    }
                    catch (Exception)
                    {
                    }
                    return;
                }
                LoadSet(name);
            }

            public void OnSetSave()
            {
                ShowSetSave();
            }

            public void OnSetSaveOk()
            {
                string typed;
                try
                {
                    typed = Box("TxtSetName").Text;
                }
                catch (Exception)
                {
                    typed = "";
                }
                var stored = ChamberSections.StoreDimSet(Settings, typed, Rules);
                if (stored.name == null)
                {
                    Status("Give the set a name.");
                    return;
                }
                if (!Write()) return;
                HideSetSave();
                FillSets(stored.name);
                Status(Py.Fmt("Set '{0}' {1}.", stored.name, stored.replaced ? "replaced" : "saved"));
            }

            public void OnSetSaveCancel()
            {
                HideSetSave();
            }

            public void OnSetDelete()
            {
                string name = SelectedSet();
                if (name == null)
                {
                    Status("Pick a saved set to delete.");
                    return;
                }
                if (!ChamberSections.DropDimSet(Settings, name)) return;
                if (!Write()) return;
                FillSets(null);
                Status(Py.Fmt("Set '{0}' deleted - the list below is kept.", name));
            }
        }
    }
}
