using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;
using CS = DCAccelerate.Lib.ChamberSections;
using L = DCAccelerate.Lib.ChamberPlansLogic;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Chamber Drawing Setup > Chamber Plans (port of
    /// 04_Chambers.panel/01_ChamberPlans.pushbutton/script.py): a scope box
    /// and / or an exactly cropped plan view per chamber, named after the
    /// chamber's Mark. Also run headless by Sheets Full Pipeline: options in
    /// PipelineHandoff.Pipe["plans"], summary to PipelineHandoff.Pipe["out_plans"].
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed partial class ChamberPlansCommand : DcaCommand
    {
        private static readonly ViewType[] PLAN_TYPES =
        {
            ViewType.FloorPlan, ViewType.CeilingPlan, ViewType.EngineeringPlan, ViewType.AreaPlan,
        };

        /// <summary>A family type the dialog offers: its label, type id and placed instances.</summary>
        internal sealed class TypeOption
        {
            public string Label;
            public long TypeId;
            public List<FamilyInstance> Insts;
        }

        /// <summary>What the dialog (or the pipeline) hands the run - the script's result dict.</summary>
        internal sealed class PlansResult
        {
            public List<Element> Chambers;
            public string Source;
            public Element Seed;
            public string Template;
            public string Workset;
        }

        // ---- run state (module globals of the script), set up in Run() ----
        private Dictionary<string, object> _pipe;
        private IDictionary<string, object> _headless;
        internal View _view;
        private Output _out;
        internal Dictionary<string, Element> SbByName;
        internal List<string> SeedNames;
        internal Dictionary<string, WorksetId> Worksets;
        internal List<string> WorksetNames;
        private Dictionary<string, View> _planTemplates;
        internal HashSet<string> ViewNames;
        internal List<string> TemplateChoices;
        internal string SrcKind;
        private bool _srcLocked;
        private bool _preferFresh;
        internal Level SrcLevel;
        private double? _cutZ;
        private bool _useTrueNorth;
        private double _upRef;
        internal string UpLabel;
        /// <summary>The extents state the preview and the run read; the dialog updates it.</summary>
        internal L.Extents Ext;
        internal JObj Sizing;

        // run results
        private string _tmplMode;
        private ElementId _tmplId;
        private Dictionary<ViewFamily, List<ElementId>> _planVftByFamily;
        private List<(string name, string why)> _templateNotes;

        protected override void Run()
        {
            // Sheets Full Pipeline drives this script headless: it leaves its
            // options in the hand-off dictionary and reads the outcome back
            // from the same place.
            _pipe = PipelineHandoff.PipeOrEmpty;
            object rawHeadless = Py.Get(_pipe, "plans", null);
            _headless = Py.Truthy(rawHeadless) ? (IDictionary<string, object>)rawHeadless : null;

            _view = _headless != null ? (View)HeadlessItem("view") : Doc.ActiveView;
            _out = Script.GetOutput();

            // -----------------------------------------------------------------
            // Pre-flight: a plan view must be active
            // -----------------------------------------------------------------
            if (_view == null || !PLAN_TYPES.Contains(_view.ViewType))
            {
                Forms.Alert("Open a PLAN view first.\n\n" +
                            "This tool creates a scope box per chamber and duplicates the " +
                            "active plan for each chamber scope box.", exitscript: true);
                throw Script.Exit();
            }

            // -----------------------------------------------------------------
            // 1. What the dialog offers: scope boxes (the seed), chamber types
            //    and the selection, plan view templates; and what the active
            //    view is.
            // -----------------------------------------------------------------
            var scopeBoxes = new List<Element>();
            foreach (Element el in new FilteredElementCollector(Doc)
                         .OfCategory(BuiltInCategory.OST_VolumeOfInterest)
                         .WhereElementIsNotElementType())
                scopeBoxes.Add(el);

            // No scope box in the project only rules out the scope-box route;
            // the exact-crop route needs none.
            SbByName = new Dictionary<string, Element>(StringComparer.Ordinal);
            foreach (Element sb in scopeBoxes) Py.SetDefault(SbByName, ElemName(sb), sb);
            SeedNames = Py.Sorted(SbByName.Keys, s => s.ToLowerInvariant());

            // User worksets (workshared models only) for the boxes made or moved.
            Worksets = new Dictionary<string, WorksetId>(StringComparer.Ordinal);
            try
            {
                if (Doc.IsWorkshared)
                    foreach (Workset ws in new FilteredWorksetCollector(Doc).OfKind(WorksetKind.UserWorkset))
                        Py.SetDefault(Worksets, ws.Name, ws.Id);
            }
            catch (Exception)
            {
                Worksets = new Dictionary<string, WorksetId>(StringComparer.Ordinal);
            }
            WorksetNames = Py.Sorted(Worksets.Keys, s => s.ToLowerInvariant());

            List<FamilyInstance> selInsts = SelectedFamilyInstances();

            var instByTypeid = new Dictionary<long, List<FamilyInstance>>();
            var symByTypeid = new Dictionary<long, Element>();
            foreach (Element e in new FilteredElementCollector(Doc).OfClass(typeof(FamilyInstance))
                         .WhereElementIsNotElementType().ToElements())
            {
                var fi = (FamilyInstance)e;
                if (LocPoint(fi) == null) continue;
                ElementId tid = fi.GetTypeId();
                if (tid == null || tid == ElementId.InvalidElementId) continue;
                long key = RevitUtil.IdValue(tid);
                Py.SetDefault(instByTypeid, key, new List<FamilyInstance>());
                instByTypeid[key].Add(fi);
                if (!symByTypeid.ContainsKey(key)) symByTypeid[key] = Doc.GetElement(tid);
            }

            if (instByTypeid.Count == 0)
            {
                Forms.Alert("No placed point-based family instances found.", exitscript: true);
                throw Script.Exit();
            }

            var typeOptions = new List<TypeOption>();
            foreach (var kv in instByTypeid)
            {
                Element sym = Py.Get(symByTypeid, kv.Key, null);
                if (sym == null) continue;
                typeOptions.Add(new TypeOption
                {
                    Label = Py.Fmt("{0}   ({1} placed)", TypeLabel(sym), kv.Value.Count),
                    TypeId = kv.Key,
                    Insts = kv.Value,
                });
            }
            typeOptions = Py.Sorted(typeOptions, d => d.Label.ToLowerInvariant());

            _planTemplates = new Dictionary<string, View>(StringComparer.Ordinal);   // name -> template view (plan kinds only)
            ViewNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (Element e in new FilteredElementCollector(Doc).OfClass(typeof(View)))
            {
                var v = (View)e;
                string nm = ElemName(v);
                bool isTmpl;
                try { isTmpl = v.IsTemplate; }
                catch (Exception) { isTmpl = false; }
                if (isTmpl)
                {
                    try
                    {
                        if (PLAN_TYPES.Contains(v.ViewType) && !string.IsNullOrEmpty(nm) && nm != "?")
                            Py.SetDefault(_planTemplates, nm, v);
                    }
                    catch (Exception) { }
                    continue;
                }
                if (!string.IsNullOrEmpty(nm) && nm != "?") ViewNames.Add(nm);
            }
            TemplateChoices = new List<string> { CS.PLANS_TEMPLATE_ACTIVE, CS.PLANS_TEMPLATE_NONE };
            TemplateChoices.AddRange(Py.Sorted(_planTemplates.Keys, s => s.ToLowerInvariant()));

            // How the plan views will be made. Duplicating a callout / dependent /
            // assembly view gives another view of the same kind, which cannot
            // carry a scope box, so those get FRESH plans on the active plan's
            // level instead.
            SrcKind = SourceKind(_view);
            _srcLocked = false;
            try
            {
                Parameter sp = ScopeParam(_view);
                _srcLocked = sp != null && sp.IsReadOnly;
            }
            catch (Exception) { _srcLocked = false; }
            _preferFresh = (SrcKind != "plain plan") || _srcLocked;
            SrcLevel = null;
            try { SrcLevel = _view.GenLevel; }
            catch (Exception) { SrcLevel = null; }

            // The plan's cut plane and the seed's height decide how low a box can go.
            _cutZ = CutPlaneZ(_view);

            // What counts as 'up' for the box rotation: True North when the
            // active plan is oriented that way, else Project North.
            _useTrueNorth = PlanTrueNorth(_view);
            _upRef = _useTrueNorth ? TrueNorthAngle() : 0.0;
            UpLabel = L.UpLabel(_useTrueNorth, _upRef);

            // Extents state the preview and the run read. The dialog updates
            // these as the user changes the controls, then the run takes the
            // final values.
            Ext = new L.Extents
            {
                Mode = CS.EXTENTS_CROP, CropSizeMode = CS.SIZE_FIXED, CropWFt = 0.0, CropDFt = 0.0,
                CropParamX = "", CropParamY = "", CropClearFt = 0.0,
            };

            // -----------------------------------------------------------------
            // 3. The dialog (or the pipeline's options)
            // -----------------------------------------------------------------
            JObj settings = Config.LoadSettings();
            Sizing = CS.SizeSettings(settings);
            PlansResult result;
            if (_headless != null)
            {
                // Options from the pipeline; everything it does not say comes
                // from the values this dialog last remembered.
                JObj rem = CS.PlansSettings(settings);
                Ext.Mode = HeadlessText("extents") ?? (string)rem["extents"];
                Ext.CropSizeMode = HeadlessText("size_mode") ?? (string)Sizing["mode"];
                Ext.CropWFt = Py.Float(rem["width"]) / L.FT;
                Ext.CropDFt = Py.Float(rem["depth"]) / L.FT;
                Ext.CropParamX = (string)Sizing["px"];
                Ext.CropParamY = (string)Sizing["py"];
                Ext.CropClearFt = Py.Float(Sizing["clear"]) / L.FT;
                Element hSeed = null;
                if (Ext.Mode == CS.EXTENTS_SCOPE)
                {
                    string sn = CS.PickSeedName(SeedNames, HeadlessText("seed") ?? (string)rem["seed"]);
                    hSeed = sn != null ? Py.Get(SbByName, sn, null) : null;
                    if (hSeed == null) Ext.Mode = CS.EXTENTS_CROP;     // nothing to copy: exact crop instead
                }
                string tl = HeadlessText("template") ?? (string)rem["template"];
                if (!TemplateChoices.Contains(tl)) tl = CS.PLANS_TEMPLATE_ACTIVE;
                object rawWs = Py.Get(_headless, "workset", null);
                string ws = rawWs == null ? (string)rem["workset"] : HeadlessValueText(rawWs);
                var chambers = new List<Element>();
                foreach (object o in (IEnumerable)HeadlessItem("chambers")) chambers.Add((Element)o);
                result = new PlansResult
                {
                    Chambers = chambers, Source = "(pipeline)", Seed = hSeed, Template = tl,
                    Workset = ws != null && Worksets.ContainsKey(ws) ? ws : "",
                };
            }
            else
            {
                var win = new ChamberPlansWindow(this, typeOptions, selInsts.Cast<Element>().ToList(),
                                                 CS.PlansSettings(settings));
                win.ShowDialog();
                if (win.Result == null) throw Script.Exit();
                result = win.Result;
            }

            Element seed = result.Seed;
            List<Element> targetInstances = result.Chambers;
            string pickedTypeLabel = result.Source;
            string tmplLabel = result.Template;
            string worksetName = !string.IsNullOrEmpty(result.Workset) ? result.Workset : "";
            WorksetId worksetId = Py.Get(Worksets, worksetName, null);
            if (tmplLabel == CS.PLANS_TEMPLATE_ACTIVE)
            {
                _tmplMode = "active";
                _tmplId = null;
            }
            else if (tmplLabel == CS.PLANS_TEMPLATE_NONE)
            {
                _tmplMode = "none";
                _tmplId = null;
            }
            else
            {
                _tmplMode = "named";
                _tmplId = _planTemplates[tmplLabel].Id;
            }

            try
            {
                settings[CS.SETTINGS_PLANS_TEMPLATE] = tmplLabel;
                settings[CS.SETTINGS_PLANS_EXTENTS] = Ext.Mode;
                settings[CS.SETTINGS_PLANS_WORKSET] = worksetName;
                if (seed != null) settings[CS.SETTINGS_PLANS_SEED] = ElemName(seed);
                if (Ext.Mode == CS.EXTENTS_CROP)
                {
                    settings[CS.SETTINGS_SIZE_MODE] = Ext.CropSizeMode;
                    if (Ext.CropSizeMode == CS.SIZE_PARAMS)
                    {
                        settings[CS.SETTINGS_SIZE_PARAM_X] = Ext.CropParamX;
                        settings[CS.SETTINGS_SIZE_PARAM_Y] = Ext.CropParamY;
                        settings[CS.SETTINGS_SIZE_CLEAR] = Ext.CropClearFt * L.FT;
                    }
                    else
                    {
                        settings[CS.SETTINGS_PLANS_WIDTH] = Ext.CropWFt * L.FT;
                        settings[CS.SETTINGS_PLANS_DEPTH] = Ext.CropDFt * L.FT;
                    }
                }
                Config.SaveSettings(settings);
            }
            catch (Exception) { }

            JobSet js = BuildJobs(targetInstances, seed);
            if (js.Jobs.Count == 0)
            {
                Forms.Alert(Py.Fmt("None of the {0} chamber(s) has a Mark.\n\n" +
                                   "Scope boxes and plan views are named from the chamber's " +
                                   "instance parameter 'Mark'. Populate it, then run again.",
                                   targetInstances.Count), exitscript: true);
                throw Script.Exit();
            }

            // -----------------------------------------------------------------
            // 4. Plan-view makers (ChamberPlansCommand.Views.cs)
            // -----------------------------------------------------------------
            _planVftByFamily = new Dictionary<ViewFamily, List<ElementId>>();
            foreach (Element e in new FilteredElementCollector(Doc).OfClass(typeof(ViewFamilyType)))
            {
                try
                {
                    var vft = (ViewFamilyType)e;
                    Py.SetDefault(_planVftByFamily, vft.ViewFamily, new List<ElementId>()).Add(vft.Id);
                }
                catch (Exception) { continue; }
            }

            // -----------------------------------------------------------------
            // 5. One transaction, 6. the report (ChamberPlansCommand.Make.cs)
            // -----------------------------------------------------------------
            MakeAndReport(js, seed, worksetName, worksetId, pickedTypeLabel, tmplLabel);
        }

        // _HEADLESS["key"]: a missing key raises KeyError as the script's subscript does.
        private object HeadlessItem(string key)
        {
            object v;
            if (!_headless.TryGetValue(key, out v)) throw new KeyError(key);
            return v;
        }

        // _HEADLESS.get("key") or <fallback>: null when absent or blank, so the caller's ?? takes the fallback.
        private string HeadlessText(string key)
        {
            object v = Py.Get(_headless, key, null);
            if (!Py.Truthy(v)) return null;
            return HeadlessValueText(v);
        }

        private static string HeadlessValueText(object v)
        {
            return v as string ?? Py.Str(v);
        }
    }
}
