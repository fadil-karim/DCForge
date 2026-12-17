using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using Document = Autodesk.Revit.DB.Document;
using FamilySymbol = Autodesk.Revit.DB.FamilySymbol;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The Fence Configs EDITOR: one configuration's values (port of
    /// ConfigEditWindow in 03_Fencing.panel/00_FenceConfigs.pushbutton/script.py,
    /// XAML lib/pymep_fence_config_edit.xaml). <see cref="Result"/> is null on
    /// cancel - the caller persists.
    /// </summary>
    public partial class FenceConfigEditWindow : Window
    {
        private const string NONE_LABEL = FenceConfigsLogic.NONE_LABEL;

        private readonly Document _doc;
        private readonly List<string> _floorLabels;
        private readonly List<string> _postLabels;
        private readonly List<string> _foundLabels;
        private readonly List<string> _panelLabels;
        // column size options come from the SELECTED post family - lists
        // that are refilled in place, so the search + red-tint handlers follow
        private readonly List<string> _colsizeLabels = new List<string>();
        private readonly List<string> _endColsizeLabels = new List<string>();
        private readonly Dictionary<string, List<string>> _colsizeCache = new Dictionary<string, List<string>>();
        private readonly Dictionary<string, string> _last = new Dictionary<string, string>();   // last real pick per combo, survives filters
        private readonly HashSet<string> _modelTerrains;
        private readonly List<string> _terrainLabels;
        private readonly List<string> _styleNames;
        private HashSet<string> _terrSel = new HashSet<string>();
        // getattr(self, "_terr_busy", True): busy until the constructor says otherwise
        private bool _terrBusy = true;

        /// <summary>The editor's values on Save; null = cancelled.</summary>
        public FenceConfigsLogic.EditResult Result { get; private set; }

        public FenceConfigEditWindow(Document doc, string title, string name, IDictionary<string, object> cfg,
                                     List<string> postLabels, List<string> foundLabels, List<string> styleNames,
                                     List<string> panelLabels, List<string> terrainLabels,
                                     List<string> floorLabels = null)
        {
            InitializeComponent();
            Wpf.Setup(this);
            _doc = doc;
            _floorLabels = new List<string>(floorLabels ?? new List<string>());
            Result = null;
            _postLabels = postLabels;
            _foundLabels = foundLabels;
            _panelLabels = panelLabels;
            Title = title;
            TxtTitle.Text = title;
            TxtName.Text = name;
            TxtSpacing.Text = Py.Fmt("{:g}", cfg["spacing_mm"]);
            TxtRotation.Text = Py.Fmt("{:g}", cfg["rotation_deg"]);
            ChkEnds.IsChecked = Py.Truthy(cfg["endpoints"]);
            FillPick(CmbPost, postLabels, "");
            FillPick(CmbFoundation, foundLabels, "");
            SelectPick(CmbPost, Str(cfg["post"]));
            SelectPick(CmbFoundation, Str(cfg["foundation"]));
            FillPick(CmbEndPost, postLabels, "");
            FillPick(CmbEndFoundation, foundLabels, "");
            SelectPick(CmbEndPost, Str(cfg["end_post"]));
            SelectPick(CmbEndFoundation, Str(cfg["end_foundation"]));
            RefreshColsize(CmbPost, CmbColSize, _colsizeLabels, Str(cfg["post_col_size"]));
            RefreshColsize(CmbEndPost, CmbEndColSize, _endColsizeLabels, Str(cfg["end_post_col_size"]));
            CmbPost.SelectionChanged += OnPostChanged;
            CmbEndPost.SelectionChanged += OnEndPostChanged;
            TxtPostFndDepth.Text = Str(cfg["post_fnd_depth"]);
            TxtPostHeight.Text = Str(cfg["post_height"]);
            TxtEndPostFndDepth.Text = Str(cfg["end_post_fnd_depth"]);
            TxtEndPostHeight.Text = Str(cfg["end_post_height"]);
            TxtFndEmbed.Text = Str(cfg["fnd_embedment"]);
            TxtFndDia.Text = Str(cfg["fnd_diameter"]);
            TxtFndDepth.Text = Str(cfg["fnd_depth"]);
            TxtEndFndEmbed.Text = Str(cfg["end_fnd_embedment"]);
            TxtEndFndDia.Text = Str(cfg["end_fnd_diameter"]);
            TxtEndFndDepth.Text = Str(cfg["end_fnd_depth"]);
            FillPick(CmbPanel, panelLabels, "");
            SelectPick(CmbPanel, Str(cfg["panel"]));
            TxtPanelParam.Text = Str(cfg["panel_width_param"]);
            TxtEastParam.Text = OrText(Py.Get(cfg, "easting_param"), Fence.EASTING_PARAM);
            TxtNorthParam.Text = OrText(Py.Get(cfg, "northing_param"), Fence.NORTHING_PARAM);
            ChkSameEnds.IsChecked = Py.Truthy(cfg["same_end_posts"]);
            ChkSameFnds.IsChecked = Py.Truthy(cfg["same_end_foundations"]);
            on_same_ends(null, null);
            on_same_fnds(null, null);
            CmbLineStyle.Items.Clear();
            CmbLineStyle.Items.Add(NONE_LABEL);
            foreach (string nm2 in styleNames) CmbLineStyle.Items.Add(nm2);
            SelectPick(CmbLineStyle, Str(cfg["line_style"]));
            ChkEndPriority.IsChecked = Py.Truthy(cfg["end_priority"]);
            // terrain: mode radios + the multi-select name list (stored names
            // missing from this model stay listed so they survive - shown RED)
            List<string> stored = FenceConfigsLogic.StoredTerrains(cfg);
            _modelTerrains = new HashSet<string>(terrainLabels);
            _terrainLabels = FenceConfigsLogic.TerrainLabels(terrainLabels, stored);
            _terrSel = new HashSet<string>(stored);
            _terrBusy = false;
            string mode = FenceConfigsLogic.EditorTerrainMode(cfg);
            RbTerrainPick.IsChecked = mode == Fence.TERRAIN_PICK;
            RbTerrainNamed.IsChecked = mode == Fence.TERRAIN_NAMED;
            RbTerrainAuto.IsChecked = mode != Fence.TERRAIN_PICK && mode != Fence.TERRAIN_NAMED;
            FillTerrains("");
            on_terrain_mode(null, null);
            // align to + linked files
            bool floors = FenceConfigsLogic.EditorAlignFloors(cfg);
            RbAlignFloors.IsChecked = floors;
            RbAlignTopo.IsChecked = !floors;
            CmbFloorType.Items.Clear();
            object ftRaw = Py.Get(cfg, "floor_type");
            string ftStored = Py.Truthy(ftRaw) ? Py.Str(ftRaw) : "";
            foreach (string nm in FenceConfigsLogic.FloorTypeItems(_floorLabels, ftStored))
                CmbFloorType.Items.Add(nm);
            if (ftStored.Length > 0)
                CmbFloorType.SelectedItem = ftStored;
            else if (CmbFloorType.Items.Count > 0)
                CmbFloorType.SelectedIndex = 0;
            ChkLinkTerrain.IsChecked = Py.Truthy(Py.Get(cfg, "link_terrain"));
            on_align_to(null, null);
            // RED marks any pick that is NOT in this model any more
            _styleNames = new List<string>(styleNames);
            var tinted = new (ComboBox Combo, List<string> Labels)[]
            {
                (CmbPost, _postLabels),
                (CmbEndPost, _postLabels),
                (CmbFoundation, _foundLabels),
                (CmbEndFoundation, _foundLabels),
                (CmbPanel, _panelLabels),
                (CmbColSize, _colsizeLabels),
                (CmbEndColSize, _endColsizeLabels),
                (CmbLineStyle, _styleNames),
            };
            foreach (var t in tinted)
            {
                ComboBox combo = t.Combo;
                List<string> labels = t.Labels;
                combo.SelectionChanged += (s, a) => TintKnown(combo, labels);
                TintKnown(combo, labels);
            }
        }

        /// <summary>A config value as text (the stored values are strings already).</summary>
        private static string Str(object v)
        {
            return v == null ? "" : Py.Str(v);
        }

        private static string OrText(object v, string dflt)
        {
            return Py.Truthy(v) ? Py.Str(v) : dflt;
        }

        // ---- family pickers (post + foundation share the behaviour) --------

        private static void FillPick(ComboBox combo, IEnumerable<string> labels, string needle)
        {
            combo.Items.Clear();
            foreach (string item in FenceConfigsLogic.PickItems(labels, needle)) combo.Items.Add(item);
            combo.SelectedIndex = 0;
        }

        private static void SelectPick(ComboBox combo, string label)
        {
            if (string.IsNullOrEmpty(label))
            {
                combo.SelectedIndex = 0;
                return;
            }
            for (int i = 0; i < combo.Items.Count; i++)
            {
                if (Py.Str(combo.Items[i]) == label)
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            // saved on another model / filtered away - show it anyway
            combo.Items.Add(label);
            combo.SelectedIndex = combo.Items.Count - 1;
        }

        private static string Picked(ComboBox combo)
        {
            return FenceConfigsLogic.Picked(combo.SelectedItem);
        }

        /// <summary>
        /// RED when the current pick is NOT in this model any more (saved on
        /// another model, or renamed / deleted since) - the value is kept,
        /// the colour says re-pick.
        /// </summary>
        private static void TintKnown(ComboBox combo, List<string> labels)
        {
            try
            {
                bool bad = FenceConfigsLogic.IsUnknownPick(combo.SelectedItem, labels);
                combo.Foreground = bad ? Brushes.Red : Brushes.Black;
                combo.ToolTip = bad ? FenceConfigsLogic.NOT_IN_MODEL_REPICK : null;
            }
            catch (Exception) { }
        }

        /// <summary>
        /// Typing NARROWS the list and jumps the pick to the first match (so
        /// the combo visibly changes); clearing the box restores the full list
        /// and the last real pick. The dropdown is NOT opened - that would
        /// steal the keyboard from the search box mid-word.
        /// </summary>
        private void ApplySearch(ComboBox combo, List<string> labels, TextBox box, string key)
        {
            string needle = Py.Strip(box.Text ?? "");
            string current = Picked(combo);
            if (current.Length > 0) _last[key] = current;
            FillPick(combo, labels, needle);
            string last;
            _last.TryGetValue(key, out last);
            var items = new List<string>();
            foreach (object it in combo.Items) items.Add(Py.Str(it));
            combo.SelectedIndex = FenceConfigsLogic.SearchIndex(items, current, last, needle);
            try
            {
                if (!box.IsKeyboardFocusWithin)
                {
                    box.Focus();
                    box.CaretIndex = (box.Text ?? "").Length;
                }
            }
            catch (Exception) { }
        }

        private void on_post_search(object sender, RoutedEventArgs args)
        {
            if (CmbPost == null || _postLabels == null) return;
            try { ApplySearch(CmbPost, _postLabels, TxtPostSearch, "post"); }
            catch (Exception) { }
        }

        private void on_found_search(object sender, RoutedEventArgs args)
        {
            if (CmbFoundation == null || _foundLabels == null) return;
            try { ApplySearch(CmbFoundation, _foundLabels, TxtFoundSearch, "fnd"); }
            catch (Exception) { }
        }

        private void on_end_post_search(object sender, RoutedEventArgs args)
        {
            if (CmbEndPost == null || _postLabels == null) return;
            try { ApplySearch(CmbEndPost, _postLabels, TxtEndPostSearch, "end_post"); }
            catch (Exception) { }
        }

        private void on_panel_search(object sender, RoutedEventArgs args)
        {
            if (CmbPanel == null || _panelLabels == null) return;
            try { ApplySearch(CmbPanel, _panelLabels, TxtPanelSearch, "panel"); }
            catch (Exception) { }
        }

        private void on_end_found_search(object sender, RoutedEventArgs args)
        {
            if (CmbEndFoundation == null || _foundLabels == null) return;
            try { ApplySearch(CmbEndFoundation, _foundLabels, TxtEndFoundSearch, "end_fnd"); }
            catch (Exception) { }
        }

        /// <summary>
        /// Re-pull the COLUMN SIZE options from the family picked in
        /// <paramref name="postCombo"/> - the dropdown shows exactly what the
        /// family offers.
        /// </summary>
        private void RefreshColsize(ComboBox postCombo, ComboBox csCombo, List<string> labelsList, string keep = null)
        {
            try
            {
                if (keep == null) keep = Picked(csCombo);
                string lbl = Picked(postCombo);
                List<string> opts;
                if (!_colsizeCache.TryGetValue(lbl, out opts))
                {
                    FamilySymbol sym = lbl.Length > 0
                        ? FenceRevit.SymbolByLabel(_doc, lbl, Fence.POST_CATEGORIES)
                        : null;
                    opts = FenceRevit.FamilyTypeOptions(_doc, sym, Fence.COL_SIZE_PARAM);
                    _colsizeCache[lbl] = opts;
                }
                // labels_list[:] = opts
                var copy = new List<string>(opts);
                labelsList.Clear();
                labelsList.AddRange(copy);
                FillPick(csCombo, labelsList, "");
                SelectPick(csCombo, keep);
            }
            catch (Exception) { }
        }

        private void OnPostChanged(object sender, SelectionChangedEventArgs args)
        {
            RefreshColsize(CmbPost, CmbColSize, _colsizeLabels);
        }

        private void OnEndPostChanged(object sender, SelectionChangedEventArgs args)
        {
            RefreshColsize(CmbEndPost, CmbEndColSize, _endColsizeLabels);
        }

        private void on_colsize_search(object sender, RoutedEventArgs args)
        {
            if (CmbColSize == null) return;
            try { ApplySearch(CmbColSize, _colsizeLabels, TxtColSizeSearch, "colsize"); }
            catch (Exception) { }
        }

        private void on_end_colsize_search(object sender, RoutedEventArgs args)
        {
            if (CmbEndColSize == null) return;
            try { ApplySearch(CmbEndColSize, _endColsizeLabels, TxtEndColSizeSearch, "end_colsize"); }
            catch (Exception) { }
        }

        /// <summary>HIDE what is not needed (collapsed, not greyed).</summary>
        private static void ShowEl(UIElement panel, bool on)
        {
            try
            {
                panel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception)
            {
                panel.IsEnabled = on;
            }
        }

        private void on_same_ends(object sender, RoutedEventArgs args)
        {
            // fires while the layout loads (IsChecked in the XAML), before the panel exists
            if (PnlEndPost == null || ChkSameEnds == null) return;
            try { ShowEl(PnlEndPost, ChkSameEnds.IsChecked != true); }
            catch (Exception) { }
        }

        private void on_same_fnds(object sender, RoutedEventArgs args)
        {
            if (PnlEndFound == null || ChkSameFnds == null) return;
            try { ShowEl(PnlEndFound, ChkSameFnds.IsChecked != true); }
            catch (Exception) { }
        }

        // ---- terrain (mode radios + multi-select name list) ----------------

        /// <summary>
        /// Rebuild the list to the filter, re-ticking the names in the
        /// selection set - names NOT in this model show RED.
        /// </summary>
        private void FillTerrains(string needle)
        {
            _terrBusy = true;
            try
            {
                LstTerrains.Items.Clear();
                foreach (string lbl in FenceConfigsLogic.TerrainItems(_terrainLabels, needle))
                {
                    var it = new ListBoxItem();
                    it.Content = lbl;
                    if (!_modelTerrains.Contains(lbl))
                    {
                        it.Foreground = Brushes.Red;
                        it.ToolTip = FenceConfigsLogic.NOT_IN_MODEL;
                    }
                    LstTerrains.Items.Add(it);
                }
                foreach (ListBoxItem it in LstTerrains.Items.Cast<ListBoxItem>().ToList())
                {
                    if (_terrSel.Contains(Py.Str(it.Content))) LstTerrains.SelectedItems.Add(it);
                }
            }
            finally
            {
                _terrBusy = false;
            }
        }

        private void on_terrain_search(object sender, RoutedEventArgs args)
        {
            if (_terrainLabels == null || TxtTerrainSearch == null) return;
            try { FillTerrains(TxtTerrainSearch.Text); }
            catch (Exception) { }
        }

        /// <summary>
        /// Keep the selection SET in step: ticks made through any filter
        /// accumulate, unticking only drops what is visible.
        /// </summary>
        private void on_terrain_pick(object sender, RoutedEventArgs args)
        {
            if (_terrBusy) return;
            try
            {
                var visible = LstTerrains.Items.Cast<ListBoxItem>().Select(it => Py.Str(it.Content)).ToList();
                var picked = LstTerrains.SelectedItems.Cast<ListBoxItem>().Select(it => Py.Str(it.Content)).ToList();
                _terrSel = FenceConfigsLogic.TerrainSelection(_terrSel, visible, picked);
                if (picked.Count > 0 && RbTerrainNamed.IsChecked != true)
                    RbTerrainNamed.IsChecked = true;
            }
            catch (Exception) { }
        }

        private void on_terrain_mode(object sender, RoutedEventArgs args)
        {
            if (PnlTerrains == null || RbTerrainNamed == null) return;
            try { ShowEl(PnlTerrains, RbTerrainNamed.IsChecked == true); }
            catch (Exception) { }
        }

        /// <summary>
        /// FLOORS hides the topo modes (they mean nothing for a floor-type
        /// drape) and shows the type dropdown; TOPO the reverse.
        /// </summary>
        private void on_align_to(object sender, RoutedEventArgs args)
        {
            // RbAlignTopo is checked in the XAML: fires before the rest exists
            if (RbAlignFloors == null || CmbFloorType == null || PnlTopoModes == null) return;
            try
            {
                bool floors = RbAlignFloors.IsChecked == true;
                ShowEl(CmbFloorType, floors);
                ShowEl(PnlTopoModes, !floors);
            }
            catch (Exception) { }
        }

        // ---- save / cancel -------------------------------------------------

        private void on_save(object sender, RoutedEventArgs args)
        {
            var f = new FenceConfigsLogic.EditFields
            {
                Name = TxtName.Text,
                SpacingText = TxtSpacing.Text,
                RotationText = TxtRotation.Text,
                Endpoints = ChkEnds.IsChecked == true,
                Post = Picked(CmbPost),
                Foundation = Picked(CmbFoundation),
                SamePosts = ChkSameEnds.IsChecked == true,
                SameFnds = ChkSameFnds.IsChecked == true,
                EndPost = Picked(CmbEndPost),
                EndFoundation = Picked(CmbEndFoundation),
                TerrainAuto = RbTerrainAuto.IsChecked == true,
                TerrainNamed = RbTerrainNamed.IsChecked == true,
                TerrainLabels = _terrainLabels,
                TerrainSelection = _terrSel,
                AlignFloors = RbAlignFloors.IsChecked == true,
                FloorTypeItem = CmbFloorType.SelectedItem,
                LineStyle = Picked(CmbLineStyle),
                EndPriority = ChkEndPriority.IsChecked == true,
                Panel = Picked(CmbPanel),
                PanelParamText = TxtPanelParam.Text,
                EastParamText = TxtEastParam.Text,
                NorthParamText = TxtNorthParam.Text,
                LinkTerrain = ChkLinkTerrain.IsChecked == true,
                PostColSize = Picked(CmbColSize),
                PostFndDepthText = TxtPostFndDepth.Text,
                PostHeightText = TxtPostHeight.Text,
                EndPostColSize = Picked(CmbEndColSize),
                EndPostFndDepthText = TxtEndPostFndDepth.Text,
                EndPostHeightText = TxtEndPostHeight.Text,
                FndEmbedText = TxtFndEmbed.Text,
                FndDiaText = TxtFndDia.Text,
                FndDepthText = TxtFndDepth.Text,
                EndFndEmbedText = TxtEndFndEmbed.Text,
                EndFndDiaText = TxtEndFndDia.Text,
                EndFndDepthText = TxtEndFndDepth.Text,
            };
            var saved = FenceConfigsLogic.Save(f);
            if (saved.Error != null)
            {
                StatusText.Text = saved.Error;
                return;
            }
            Result = saved.Result;
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Result = null;
            Close();
        }
    }
}
