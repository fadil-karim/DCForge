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
using FilteredElementCollector = Autodesk.Revit.DB.FilteredElementCollector;
using Level = Autodesk.Revit.DB.Level;
using PipeType = Autodesk.Revit.DB.Plumbing.PipeType;
using PipingSystemType = Autodesk.Revit.DB.Plumbing.PipingSystemType;

namespace DCAccelerate.UI
{
    /// <summary>
    /// Place Pipes - the one setup window (the PipesWindow class of
    /// 01_Civil3DConversion.panel/02_PlacePipes.pushbutton/script.py over
    /// lib/pymep_place_pipes.xaml): the dashboard export with its layers and
    /// per-layer worksets, pipe type / system type / segment / host level,
    /// the coordinate source, the vertical datum and the layer-named system
    /// type option.
    /// </summary>
    public partial class PlacePipesWindow : Window
    {
        public const string ACTIVE = "(active workset)";
        public const string SEG_ROUTE = "(leave to the pipe type's routing preferences)";
        public const string COORD_MODEL = "Model's Revit coordinates (Manage > Coordinates)";
        public const string COORD_SETTINGS = "pyMEP Settings offsets (E/N/Z/rotation)";
        public const string DATUM_SETTINGS = "(numeric Z offset from Settings / coordinates)";

        /// <summary>What the dialog hands back (the Python's result dict).</summary>
        public sealed class PlaceResult
        {
            public List<string> Layers;
            public Dictionary<string, string> WsMap;
            public string PipeType;
            public string SystemType;
            /// <summary>"" = leave to the pipe type's routing preferences.</summary>
            public string Segment;
            public string Level;
            public bool LayerSystems;
            public bool PreferModel;
            /// <summary>"" = the numeric Z offset from Settings.</summary>
            public string DatumLevel;
        }

        private readonly List<string> _worksets;
        private readonly JObj _savedMap;
        private readonly List<Level> _levels;
        private readonly List<string> _levelNames;

        /// <summary>win.result: null when cancelled.</summary>
        public PlaceResult Result { get; private set; }
        /// <summary>The export's meta (ReadPipesExport), null until one is loaded.</summary>
        public JObj Meta { get; private set; }
        /// <summary>The export's reader rows, null until one is loaded.</summary>
        public List<JObj> Rows { get; private set; }
        public List<string> Notes { get; private set; }
        public string ExportPath { get; private set; }
        /// <summary>Rectangular duct-bank rows in the loaded export.</summary>
        public int SkippedBox { get; private set; }

        private static void FillNames(ComboBox combo, IList<string> names, string preferred)
        {
            combo.Items.Clear();
            foreach (string n in names)
                combo.Items.Add(n);
            if (!string.IsNullOrEmpty(preferred) && names.Contains(preferred))
                combo.SelectedItem = preferred;
            else if (combo.Items.Count != 0)
                combo.SelectedIndex = 0;
        }

        public PlacePipesWindow(Document doc, List<string> worksets, JObj savedMap, bool hasGeoref,
                                string defaultPt, string defaultSt, string defaultLvl, string defaultSeg)
        {
            _worksets = worksets;
            _savedMap = savedMap;
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            Meta = null;
            Rows = null;
            Notes = new List<string>();
            ExportPath = null;
            SkippedBox = 0;
            CmbWorkset.Items.Clear();
            CmbWorkset.Items.Add(ACTIVE);
            foreach (string w in worksets)
                CmbWorkset.Items.Add(w);
            CmbWorkset.SelectedIndex = 0;
            CmbCoords.Items.Clear();
            CmbCoords.Items.Add(COORD_MODEL);
            CmbCoords.Items.Add(Brand.Text(COORD_SETTINGS));
            CmbCoords.SelectedIndex = hasGeoref ? 0 : 1;
            FillNames(CmbPipeType, LandXmlPlace2.ListTypeNames(doc, typeof(PipeType)), defaultPt);
            FillNames(CmbSystemType, LandXmlPlace2.ListTypeNames(doc, typeof(PipingSystemType)), defaultSt);
            List<string> segNames = PipeSizes.ListPipeSegments(doc).Select(s => s.name).ToList();
            CmbSegment.Items.Clear();
            CmbSegment.Items.Add(SEG_ROUTE);
            foreach (string n in segNames)
                CmbSegment.Items.Add(n);
            if (!string.IsNullOrEmpty(defaultSeg) && segNames.Contains(defaultSeg))
                CmbSegment.SelectedItem = defaultSeg;
            else
                CmbSegment.SelectedIndex = 0;
            _levels = Py.Sorted(new FilteredElementCollector(doc).OfClass(typeof(Level)).ToElements().Cast<Level>(),
                                lv => lv.Elevation);
            _levelNames = _levels.Select(lv => RevitUtil.SafeName(lv)).ToList();
            FillNames(CmbLevel, _levelNames, defaultLvl);
            // vertical datum: the level the export's site levels sit ABOVE.
            // Default: the remembered pick, else a level named like 'datum',
            // else the numeric-Z behaviour of before.
            object rememberedRaw = Config.LoadSettings().Get("landxml_datum_level");
            string remembered = Py.Truthy(rememberedRaw) ? Py.Str(rememberedRaw) : "";
            CmbDatum.Items.Clear();
            CmbDatum.Items.Add(DATUM_SETTINGS);
            foreach (string n in _levelNames)
                CmbDatum.Items.Add(n);
            if (remembered.Length != 0 && _levelNames.Contains(remembered))
                CmbDatum.SelectedItem = remembered;
            else if (remembered == DATUM_SETTINGS)
                CmbDatum.SelectedIndex = 0;
            else
            {
                List<string> datumish = _levelNames.Where(n => Py.In("datum", n.ToLowerInvariant())).ToList();
                if (datumish.Count != 0)
                    CmbDatum.SelectedItem = datumish[0];
                else
                    CmbDatum.SelectedIndex = 0;
            }
            StatusText.Text = "Pick a dashboard MODEL or PIPES export " +
                              "to begin.";
        }

        private void on_browse(object sender, RoutedEventArgs args)
        {
            string path = Forms.PickFile(fileExt: "json",
                                         title: "Pick a dashboard MODEL or PIPES export (.json)");
            if (string.IsNullOrEmpty(path))
                return;
            JObj meta;
            List<JObj> rows;
            List<string> notes;
            try
            {
                (meta, rows, notes) = DashboardPipes.ReadPipesExport(path);
            }
            catch (Exception ex) when (!(ex is ScriptExit))
            {
                Forms.Alert(Py.Fmt("Could not read the export:\n\n{}", ex.Message));
                return;
            }
            // {layer: placeable pipes}, in first-seen order
            var layPlace = new Dictionary<object, int>();
            var layOrder = new List<object>();
            int skippedBox = 0;
            foreach (JObj r in rows)
            {
                if (Py.Truthy(r["is_circular"]))
                {
                    object lay = r["layer"];
                    if (!layPlace.ContainsKey(lay))
                    {
                        layPlace[lay] = 0;
                        layOrder.Add(lay);
                    }
                    layPlace[lay] = layPlace[lay] + 1;
                }
                else
                {
                    skippedBox += 1;
                }
            }
            if (layPlace.Count == 0)
            {
                Forms.Alert("No placeable (circular) pipes in this export.");
                return;
            }
            ExportPath = path;
            Meta = meta;
            Rows = rows;
            Notes = notes;
            SkippedBox = skippedBox;
            TxtExport.Text = path;
            var exportMap = meta.Get("workset_map") as IDictionary<string, object> ?? new JObj();
            var items = new ArrayList();
            // sorted by s.lower() (a layer that is not text sorts by its str())
            foreach (object lay in Py.Sorted(layOrder, s => Py.Str(s).ToLowerInvariant()))
            {
                object wsRaw = null;
                var layKey = lay as string;
                if (layKey != null)
                {
                    wsRaw = Py.Get(exportMap, layKey, null);
                    if (!Py.Truthy(wsRaw)) wsRaw = Py.Get(_savedMap, layKey, null);
                }
                string ws = Py.Truthy(wsRaw) ? Py.Str(wsRaw) : "";
                if (ws.Length != 0 && _worksets.Count != 0 && !_worksets.Contains(ws))
                    ws = "";
                var row = new Hashtable();
                row["layer"] = lay;
                row["pipes"] = Py.Str(layPlace[lay]);
                row["workset"] = ws;
                items.Add(row);
            }
            LstLayers.ItemsSource = items;
            LstLayers.SelectAll();
            object source = meta.Get("source");
            StatusText.Text = Py.Fmt("{} placeable pipes across {} layers" +
                                     "{} - {}",
                                     layPlace.Values.Sum(), layPlace.Count,
                                     skippedBox != 0 ? Py.Fmt(", {} duct-bank rows skipped", skippedBox) : "",
                                     Py.Truthy(source) ? source : "");
        }

        private void on_assign_ws(object sender, RoutedEventArgs args)
        {
            object pick = CmbWorkset.SelectedItem;
            if (pick == null || LstLayers.ItemsSource == null)
                return;
            string ws = Py.Str(pick) == ACTIVE ? "" : Py.Str(pick);
            foreach (Hashtable row in LstLayers.SelectedItems)
                row["workset"] = ws;
            LstLayers.Items.Refresh();
        }

        private void on_place(object sender, RoutedEventArgs args)
        {
            if (Rows == null || Rows.Count == 0)
            {
                Forms.Alert("Pick a dashboard export first.");
                return;
            }
            var chosen = new List<string>();
            foreach (Hashtable row in LstLayers.SelectedItems)
                chosen.Add(Py.Str(row["layer"]));
            if (chosen.Count == 0)
            {
                Forms.Alert("Select at least one layer in the list.");
                return;
            }
            if (CmbPipeType.SelectedItem == null)
            {
                Forms.Alert("This project has no pipe types - load one first.");
                return;
            }
            if (CmbSystemType.SelectedItem == null)
            {
                Forms.Alert("This project has no piping system types.");
                return;
            }
            if (CmbLevel.SelectedItem == null)
            {
                Forms.Alert("This project has no levels.");
                return;
            }
            var chosenSet = new HashSet<string>(chosen);
            var wsMap = new Dictionary<string, string>();
            foreach (Hashtable row in LstLayers.ItemsSource)
            {
                if (chosenSet.Contains(Py.Str(row["layer"])))
                {
                    object w = row["workset"];
                    wsMap[Py.Str(row["layer"])] = Py.Truthy(w) ? Py.Str(w) : "";
                }
            }
            string seg = Py.Str(CmbSegment.SelectedItem);
            object datumItem = CmbDatum.SelectedItem;
            string datum = Py.Truthy(datumItem) ? Py.Str(datumItem) : DATUM_SETTINGS;
            Result = new PlaceResult
            {
                Layers = chosen,
                WsMap = wsMap,
                PipeType = Py.Str(CmbPipeType.SelectedItem),
                SystemType = Py.Str(CmbSystemType.SelectedItem),
                Segment = seg == SEG_ROUTE ? "" : seg,
                Level = Py.Str(CmbLevel.SelectedItem),
                LayerSystems = ChkLayerSystems.IsChecked == true,
                PreferModel = Py.Str(CmbCoords.SelectedItem) == COORD_MODEL,
                DatumLevel = datum == DATUM_SETTINGS ? "" : datum,
            };
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Close();
        }
    }
}
