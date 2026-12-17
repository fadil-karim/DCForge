using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using Document = Autodesk.Revit.DB.Document;
using Element = Autodesk.Revit.DB.Element;
using FamilySymbol = Autodesk.Revit.DB.FamilySymbol;
using FilteredElementCollector = Autodesk.Revit.DB.FilteredElementCollector;
using Level = Autodesk.Revit.DB.Level;
using Transaction = Autodesk.Revit.DB.Transaction;

namespace DCAccelerate.UI
{
    /// <summary>
    /// Place Structures - the ONE setup window (the PlaceWindow class of
    /// run_place in lib/pymep_dashboard.py over lib/pymep_place_structures.xaml):
    /// export, layers + per-layer worksets, category-first family pickers with
    /// the L/W/H/DIA mapping and the vertical origin, coordinates, vertical
    /// datum and the layer-named system type option.
    /// </summary>
    public partial class PlaceStructuresWindow : Window
    {
        /// <summary>One shape's family pick (the Python's (lbl, sym, pm, origin) tuple).</summary>
        public sealed class FamChoice
        {
            public string Label;
            public FamilySymbol Symbol;
            /// <summary>{key: parameter name or null}, null when the probe found nothing (automatic name matching).</summary>
            public Dictionary<string, string> ParamMap;
            /// <summary>'base' / 'top' / 'center', null = auto-detect.</summary>
            public string Anchor;
        }

        /// <summary>What the dialog hands back (the Python's result dict).</summary>
        public sealed class PlaceResult
        {
            public string Path;
            public JObj Meta;
            public List<Dashboard.StructRow> Rows;
            public List<string> Layers;
            public Dictionary<string, string> WsMap;
            /// <summary>'box' / 'cyl' -> the family pick, for the shapes present.</summary>
            public Dictionary<string, FamChoice> Fams;
            public bool AssignSys;
            public bool PreferModel;
            public string DatumLevel;
        }

        /// <summary>self.result - null when the window was cancelled.</summary>
        public PlaceResult Result;
        public JObj Meta;
        public List<Dashboard.StructRow> Rows;
        public string ExportPath;

        private readonly Document _doc;
        private readonly IList<string> _worksets;
        private readonly IDictionary<string, object> _savedMap;
        private readonly string _shape;

        private List<string> _order = new List<string>();     // layer names in list order
        private Dictionary<string, List<(string label, FamilySymbol sym)>> _cats =
            new Dictionary<string, List<(string label, FamilySymbol sym)>>();   // category -> [(label, sym)]
        private readonly List<FamilySymbol> _boxSyms = new List<FamilySymbol>();
        private readonly List<FamilySymbol> _cylSyms = new List<FamilySymbol>();

        // the Settings entry of the coordinates combo mentions the product:
        // shown under today's name, remembered under pyMEP's (the saved
        // default is shared with pyMEP)
        private static readonly string CoordSettingsShown = Brand.Text(Dashboard.COORD_SETTINGS);

        public PlaceStructuresWindow(Document doc, IList<string> worksets, IDictionary<string, object> savedMap,
                                     bool hasGeoref, string shape = null)
        {
            _doc = doc;
            _worksets = worksets ?? new List<string>();
            _savedMap = savedMap ?? new JObj();
            _shape = shape;
            InitializeComponent();
            Wpf.Setup(this);

            CmbWorkset.Items.Clear();
            CmbWorkset.Items.Add(Dashboard.ACTIVE);
            foreach (string w in _worksets) CmbWorkset.Items.Add(w);
            CmbWorkset.SelectedIndex = 0;
            foreach (ComboBox combo in new[] { CmbBoxOrigin, CmbCylOrigin })
            {
                combo.Items.Clear();
                foreach (string o in Dashboard.ORIGIN_ITEMS) combo.Items.Add(o);
                combo.SelectedIndex = 0;
            }
            CmbCoords.Items.Clear();
            CmbCoords.Items.Add(Dashboard.COORD_MODEL);
            CmbCoords.Items.Add(CoordSettingsShown);
            CmbCoords.SelectedIndex = hasGeoref ? 0 : 1;
            // vertical datum: the level the export's site levels sit ABOVE
            // (same convention + remembered pick as Place Pipes)
            List<string> lvlNames = Py.Sorted(new FilteredElementCollector(doc).OfClass(typeof(Level)).ToElements()
                                                  .Cast<Level>(), lv => lv.Elevation)
                                      .Select(lv => RevitUtil.SafeName(lv)).ToList();
            CmbDatum.Items.Clear();
            CmbDatum.Items.Add(Dashboard.DATUM_SETTINGS);
            foreach (string n in lvlNames) CmbDatum.Items.Add(n);
            string remembered;
            try
            {
                object v = Config.LoadSettings().Get("landxml_datum_level");
                remembered = Py.Truthy(v) ? Py.Str(v) : "";
            }
            catch (Exception)
            {
                remembered = "";
            }
            (int index, string item) datum = Dashboard.DatumDefault(lvlNames, remembered);
            if (datum.item != null) CmbDatum.SelectedItem = datum.item;
            else CmbDatum.SelectedIndex = datum.index;
            FillCategories();
            RestoreDefaults();
            StatusText.Text = "Pick a dashboard MODEL or STRUCTS export to begin.";
        }

        // ---- export ----
        private void on_browse(object sender, RoutedEventArgs args)
        {
            string path = Forms.PickFile("json", title: "Pick a dashboard MODEL or STRUCTS export (.json)");
            if (string.IsNullOrEmpty(path)) return;
            JObj meta;
            List<Dashboard.StructRow> rows;
            try
            {
                (meta, rows) = Dashboard.ReadExport(path);
            }
            catch (Exception ex)
            {
                Forms.Alert(Py.Fmt("Could not read the export:\n\n{}", ex.Message));
                return;
            }
            if (!string.IsNullOrEmpty(_shape))
                rows = rows.Where(r => r.Shape == _shape).ToList();
            else
                rows = rows.Where(r => r.Shape == "box" || r.Shape == "cyl").ToList();
            if (rows.Count == 0)
            {
                Forms.Alert(Py.Fmt("The export contains no placeable structures (scope was: {}).", meta.Get("scope")));
                return;
            }
            ExportPath = path;
            Meta = meta;
            Rows = rows;
            TxtExport.Text = path;
            var exportMap = meta.Get("workset_map") as JObj;   // a map, or nothing
            var items = new ArrayList();
            List<Dashboard.LayerTally> tally = Dashboard.TallyLayers(rows);
            _order = tally.Select(t => t.Layer).ToList();
            foreach (Dashboard.LayerTally t in tally)
            {
                var row = new Hashtable();
                row["layer"] = t.Layer;
                row["box"] = Dashboard.CountCell(t.Box);
                row["cyl"] = Dashboard.CountCell(t.Cyl);
                row["workset"] = Dashboard.LayerWorkset(t.Layer, exportMap, _savedMap, _worksets);
                items.Add(row);
            }
            LstLayers.ItemsSource = items;
            LstLayers.SelectAll();
            object source = meta.Get("source");
            StatusText.Text = Brand.Text(Py.Fmt("{} structures across {} layers - {}", rows.Count, _order.Count,
                                                Py.Truthy(source) ? source : ""));
        }

        // ---- worksets ----
        private void on_assign_ws(object sender, RoutedEventArgs args)
        {
            object pick = CmbWorkset.SelectedItem;
            if (pick == null || LstLayers.ItemsSource == null) return;
            string ws = Py.Str(pick) == Dashboard.ACTIVE ? "" : Py.Str(pick);
            foreach (object row in LstLayers.SelectedItems)
                ((Hashtable)row)["workset"] = ws;
            LstLayers.Items.Refresh();
        }

        // ---- families ----
        private void FillCategories()
        {
            _cats = Dashboard.ListChamberSymbolsByCategory(_doc);
            List<string> names = Py.Sorted(_cats.Keys, s => s.ToLowerInvariant());
            foreach (ComboBox combo in new[] { CmbBoxCat, CmbCylCat })
            {
                object sel = combo.SelectedItem;
                combo.Items.Clear();
                foreach (string c in names) combo.Items.Add(c);
                if (sel != null && names.Contains(Py.Str(sel)))
                    combo.SelectedItem = Py.Str(sel);
            }
        }

        private void FillFams(ComboBox catCombo, ComboBox famCombo, List<FamilySymbol> store)
        {
            store.Clear();
            famCombo.Items.Clear();
            object cname = catCombo.SelectedItem;
            if (cname == null) return;
            List<(string label, FamilySymbol sym)> entries;
            if (!_cats.TryGetValue(Py.Str(cname), out entries)) entries = new List<(string label, FamilySymbol sym)>();
            foreach ((string lbl, FamilySymbol sym) in entries)
            {
                store.Add(sym);
                famCombo.Items.Add(lbl);
            }
            if (famCombo.Items.Count > 0)
                famCombo.SelectedIndex = 0;
        }

        private void on_box_cat_changed(object sender, SelectionChangedEventArgs args)
        {
            if (CmbBoxFam == null) return;   // fired while the XAML loads
            FillFams(CmbBoxCat, CmbBoxFam, _boxSyms);
        }

        private void on_cyl_cat_changed(object sender, SelectionChangedEventArgs args)
        {
            if (CmbCylFam == null) return;
            FillFams(CmbCylCat, CmbCylFam, _cylSyms);
        }

        // ---- parameter mapping (probed when the family changes) ----
        private void FillParams(ComboBox famCombo, List<FamilySymbol> store, IList<(ComboBox combo, string key)> comboKeys)
        {
            FamilySymbol sym = null;
            int i = famCombo.SelectedIndex;
            if (0 <= i && i < store.Count) sym = store[i];
            List<string> names = sym != null ? Dashboard.ProbeInstanceParamNames(_doc, sym) : new List<string>();
            foreach ((ComboBox combo, string key) in comboKeys)
            {
                combo.Items.Clear();
                combo.Items.Add(Dashboard.SKIP_PARAM);
                List<string> ordered = Dashboard.OrderParamNames(names, key);
                foreach (string n in ordered) combo.Items.Add(n);
                combo.SelectedIndex = Dashboard.ParamDefaultIndex(ordered, key);
            }
        }

        private void on_box_fam_changed(object sender, SelectionChangedEventArgs args)
        {
            if (CmbBoxL == null || CmbBoxW == null || CmbBoxH == null) return;
            FillParams(CmbBoxFam, _boxSyms, new[] { (CmbBoxL, "L"), (CmbBoxW, "W"), (CmbBoxH, "H") });
        }

        private void on_cyl_fam_changed(object sender, SelectionChangedEventArgs args)
        {
            if (CmbCylDia == null || CmbCylH == null) return;
            FillParams(CmbCylFam, _cylSyms, new[] { (CmbCylDia, "DIA"), (CmbCylH, "H") });
        }

        private static string ParamPick(ComboBox combo)
        {
            object v = combo.SelectedItem;
            if (v == null || Py.Str(v) == Dashboard.SKIP_PARAM) return null;
            return Py.Str(v);
        }

        private static string OriginPick(ComboBox combo)
        {
            object v = combo.SelectedItem;
            return v != null ? Py.Get(Dashboard.ORIGIN_VALUES, Py.Str(v)) : null;
        }

        // ---- remembered defaults (last successful Place) ----
        private List<(string key, ComboBox combo)> ComboMap()
        {
            return new List<(string key, ComboBox combo)>
            {
                ("box_cat", CmbBoxCat), ("box_fam", CmbBoxFam),
                ("box_l", CmbBoxL), ("box_w", CmbBoxW),
                ("box_h", CmbBoxH), ("box_origin", CmbBoxOrigin),
                ("cyl_cat", CmbCylCat), ("cyl_fam", CmbCylFam),
                ("cyl_dia", CmbCylDia), ("cyl_h", CmbCylH),
                ("cyl_origin", CmbCylOrigin),
                ("coords", CmbCoords),
            };
        }

        private void RestoreDefaults()
        {
            object raw;
            try
            {
                raw = Config.LoadSettings().Get("place_structs_defaults");
            }
            catch (Exception)
            {
                raw = null;
            }
            var d = raw as JObj;
            if (d == null || d.Count == 0) return;

            Action<ComboBox, object> sel = (combo, val) =>
            {
                if (!Py.Truthy(val)) return;
                // str(item) == val: a stored value that is not text never matched
                string want = val as string;
                if (want == null) return;
                for (int i = 0; i < combo.Items.Count; i++)
                {
                    string have = Py.Str(combo.Items[i]);
                    if (have == want || (combo == CmbCoords && want == Dashboard.COORD_SETTINGS && have == CoordSettingsShown))
                    {
                        combo.SelectedIndex = i;
                        return;
                    }
                }
            };
            // categories first (they cascade-fill the family combos), then
            // families (they cascade-probe the params), then the param/origin
            // overrides on top
            Dictionary<string, ComboBox> map = ComboMap().ToDictionary(kv => kv.key, kv => kv.combo);
            foreach (string key in new[] { "box_cat", "cyl_cat", "box_fam", "cyl_fam",
                                           "box_l", "box_w", "box_h", "box_origin",
                                           "cyl_dia", "cyl_h", "cyl_origin", "coords" })
                sel(map[key], d.Get(key));
            try
            {
                if (d.Get("assign_sys") != null)
                    ChkSystemType.IsChecked = Py.Truthy(d.Get("assign_sys"));
            }
            catch (Exception)
            {
            }
        }

        private void SaveDefaults()
        {
            try
            {
                JObj s = Config.LoadSettings();
                var d = new JObj();
                foreach ((string key, ComboBox combo) in ComboMap())
                {
                    object v = combo.SelectedItem;
                    string text = v != null ? Py.Str(v) : "";
                    if (combo == CmbCoords && text == CoordSettingsShown) text = Dashboard.COORD_SETTINGS;
                    d[key] = text;
                }
                d["assign_sys"] = ChkSystemType.IsChecked == true;
                s["place_structs_defaults"] = d;
                Config.SaveSettings(s);
            }
            catch (Exception)
            {
            }
        }

        private void on_load_rfa(object sender, RoutedEventArgs args)
        {
            string rfa = Forms.PickFile("rfa", title: "Pick the chamber family (.rfa)");
            if (string.IsNullOrEmpty(rfa)) return;
            var t = new Transaction(_doc, Brand.Text("Load dashboard family"));
            t.Start();
            try
            {
                bool ok = _doc.LoadFamily(rfa);
                t.Commit();
                StatusText.Text = Py.Fmt("Loaded {} ({}).", rfa, ok ? "ok" : "already loaded / unchanged");
            }
            catch (Exception ex)
            {
                t.RollBack();
                Forms.Alert(Py.Fmt("Could not load:\n{}", ex.Message));
                return;
            }
            FillCategories();
        }

        // ---- bottom bar ----
        private static (string label, FamilySymbol sym) ChosenSymbol(ComboBox famCombo, List<FamilySymbol> store)
        {
            int i = famCombo.SelectedIndex;
            if (i < 0 || i >= store.Count) return (null, null);
            return (Py.Str(famCombo.SelectedItem), store[i]);
        }

        private void on_place(object sender, RoutedEventArgs args)
        {
            if (Rows == null || Rows.Count == 0)
            {
                Forms.Alert("Pick a dashboard export first.");
                return;
            }
            var chosen = new List<string>();
            foreach (object row in LstLayers.SelectedItems) chosen.Add(Py.Str(((Hashtable)row)["layer"]));
            if (chosen.Count == 0)
            {
                Forms.Alert("Select at least one layer in the list.");
                return;
            }
            var chosenSet = new HashSet<string>(chosen);
            List<Dashboard.StructRow> selRows = Rows.Where(r => chosenSet.Contains(r.Layer)).ToList();
            var shapesHere = new HashSet<string>(selRows.Select(r => r.Shape));
            var fams = new Dictionary<string, FamChoice>();
            if (shapesHere.Contains("box"))
            {
                (string lbl, FamilySymbol sym) = ChosenSymbol(CmbBoxFam, _boxSyms);
                if (sym == null)
                {
                    Forms.Alert("Pick a category + family for the BOX chambers.");
                    return;
                }
                var pm = new Dictionary<string, string>
                {
                    { "L", ParamPick(CmbBoxL) }, { "W", ParamPick(CmbBoxW) }, { "H", ParamPick(CmbBoxH) },
                };
                if (CmbBoxH.Items.Count <= 1)
                    pm = null;   // probe found nothing - auto name match
                fams["box"] = new FamChoice { Label = lbl, Symbol = sym, ParamMap = pm, Anchor = OriginPick(CmbBoxOrigin) };
            }
            if (shapesHere.Contains("cyl"))
            {
                (string lbl, FamilySymbol sym) = ChosenSymbol(CmbCylFam, _cylSyms);
                if (sym == null)
                {
                    Forms.Alert("Pick a category + family for the CYLINDRICAL chambers.");
                    return;
                }
                var pm = new Dictionary<string, string>
                {
                    { "DIA", ParamPick(CmbCylDia) }, { "H", ParamPick(CmbCylH) },
                };
                if (CmbCylH.Items.Count <= 1)
                    pm = null;   // probe found nothing - auto name match
                fams["cyl"] = new FamChoice { Label = lbl, Symbol = sym, ParamMap = pm, Anchor = OriginPick(CmbCylOrigin) };
            }
            var wsMap = new Dictionary<string, string>();
            foreach (object o in (IEnumerable)LstLayers.ItemsSource)
            {
                var row = (Hashtable)o;
                if (chosenSet.Contains(Py.Str(row["layer"])))
                    wsMap[Py.Str(row["layer"])] = Py.Truthy(row["workset"]) ? Py.Str(row["workset"]) : "";
            }
            object datumItem = CmbDatum.SelectedItem;
            string datum = Py.Truthy(datumItem) ? Py.Str(datumItem) : Dashboard.DATUM_SETTINGS;
            Result = new PlaceResult
            {
                Path = ExportPath,
                Meta = Meta,
                Rows = selRows,
                Layers = chosen,
                WsMap = wsMap,
                Fams = fams,
                AssignSys = ChkSystemType.IsChecked == true,
                PreferModel = Py.Str(CmbCoords.SelectedItem) == Dashboard.COORD_MODEL,
                DatumLevel = datum == Dashboard.DATUM_SETTINGS ? "" : datum,
            };
            SaveDefaults();
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Close();
        }
    }
}
