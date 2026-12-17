using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// CAD Coordination > Copy CAD Lines (port of
    /// 15_CADCoordination.panel/01_CopyCADLines.pushbutton/script.py): copy
    /// the lines of a linked or imported CAD into Revit as detail lines or
    /// model lines, layer by layer, in a chosen line style.
    ///
    /// The CAD instance is the one selected before the click, else the only
    /// one in the active view, else picked. Its geometry is read with every
    /// curve's layer (the graphics style the CAD gives it), blocks included.
    /// Every line is laid flat on the target plane - lines, arcs, circles and
    /// flat splines keep their shape, a polyline becomes its segments and a
    /// curve with heights straight segments in plan. One transaction; the new
    /// lines are left selected and the output lists them by layer.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class CopyCADLinesCommand : DcaCommand
    {
        private static readonly string[] DETAIL_VIEWS =
            { "FloorPlan", "CeilingPlan", "EngineeringPlan", "AreaPlan", "DraftingView" };

        private View _view;
        private readonly Dictionary<long, string> _layerNames = new Dictionary<long, string>();

        /// <summary>CadFilter: only CAD instances can be picked.</summary>
        private sealed class CadFilter : ISelectionFilter
        {
            public bool AllowElement(Element el) { return el is ImportInstance; }
            public bool AllowReference(Reference reference, XYZ pt) { return false; }
        }

        protected override void Run()
        {
            Output output = Script.GetOutput();
            _view = Doc.ActiveView;
            View view = _view;

            // -----------------------------------------------------------------
            // 1. The CAD: selected, the only one in the view, or picked
            // -----------------------------------------------------------------
            ImportInstance cad = FindCad();
            if (cad == null) throw Script.Exit();
            string cadName = Py.Fmt("{0}", cad.Category != null ? cad.Category.Name : "CAD");
            string cadKind = cad.IsLinked ? "linked" : "imported";

            // -----------------------------------------------------------------
            // 2. Its curves, with their layers
            // -----------------------------------------------------------------
            List<(string Layer, GeometryObject Geo)> curves = ReadCurves(cad);
            if (curves.Count == 0)
            {
                Forms.Alert(Py.Fmt("{0} has no lines Revit can read (a link that is not loaded, or only solids " +
                                   "and text).", cadName), exitscript: true);
                throw Script.Exit();
            }
            var counts = new Dictionary<string, int>();
            foreach (var lc in curves) counts[lc.Layer] = Py.Get(counts, lc.Layer, 0) + 1;

            // -----------------------------------------------------------------
            // 3. Line styles and levels
            // -----------------------------------------------------------------
            var styles = new Dictionary<string, GraphicsStyle>();
            try
            {
                foreach (Category sub in Doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines).SubCategories)
                {
                    GraphicsStyle gs = sub.GetGraphicsStyle(GraphicsStyleType.Projection);
                    if (gs != null) styles[Py.Fmt("{0}", sub.Name)] = gs;
                }
            }
            catch (Exception)
            {
            }
            List<string> styleNames = CadLines.UsableStyles(styles.Keys.ToList());
            if (styleNames.Count == 0)
            {
                Forms.Alert("The model has no line styles to give the lines.", exitscript: true);
                throw Script.Exit();
            }
            List<Level> levels = Py.Sorted(new FilteredElementCollector(Doc).OfClass(typeof(Level)).Cast<Level>(),
                                           l => l.Elevation);
            if (levels.Count == 0)
            {
                Forms.Alert("The model has no levels.", exitscript: true);
                throw Script.Exit();
            }
            bool detailOk = DETAIL_VIEWS.Contains(Py.Fmt("{0}", view.ViewType));
            JObj settings = Config.LoadSettings();

            // -----------------------------------------------------------------
            // 4. The dialog
            // -----------------------------------------------------------------
            var win = new CadLinesWindow(cadName, cadKind, curves.Count, counts, styleNames, levels, view,
                                         detailOk, settings);
            win.ShowDialog();
            CadLinesWindow.Choice choice = win.Result;
            if (choice == null) throw Script.Exit();
            try
            {
                settings[CadLines.SETTINGS_LAYERS] = new JArr(choice.Layers.Cast<object>());
                settings[CadLines.SETTINGS_STYLE] = choice.Style;
                settings[CadLines.SETTINGS_MODE] = choice.Mode;
                if (choice.Level != null) settings[CadLines.SETTINGS_LEVEL] = choice.Level.Name;
                Config.SaveSettings(settings);
            }
            catch (Exception)
            {
            }

            // -----------------------------------------------------------------
            // 5. Make the lines
            // -----------------------------------------------------------------
            double minLen = 0.0026;
            try
            {
                minLen = Doc.Application.ShortCurveTolerance;
            }
            catch (Exception)
            {
            }
            var geoApi = new RevitGeometry();

            var wanted = new HashSet<string>(choice.Layers);
            GraphicsStyle style = Py.Get(styles, choice.Style, null);
            var made = new Dictionary<string, int>();
            var failed = new Dictionary<string, int>();
            var shortOnes = new Dictionary<string, int>();
            var why = new Dictionary<string, int>();
            var newIds = new List<ElementId>();
            bool? styleOk = null;
            var t = new Transaction(Doc, Brand.Text(Py.Fmt("pyMEP: Copy CAD lines ({0})", cadName)));
            RevitUtil.Quiet(t);
            t.Start();
            try
            {
                double z;
                Func<Curve, CurveElement> make;
                if (choice.Mode == "model")
                {
                    SketchPlane sp = SketchPlane.Create(Doc, choice.Level.Id);
                    z = sp.GetPlane().Origin.Z;
                    make = c => Doc.Create.NewModelCurve(c, sp);
                }
                else
                {
                    z = DetailPlaneZ();
                    make = c => Doc.Create.NewDetailCurve(view, c);
                }
                foreach (var lc in curves)
                {
                    string lay = lc.Layer;
                    if (!wanted.Contains(lay)) continue;
                    List<GeometryObject> pieces;
                    try
                    {
                        pieces = CopyCADLinesLogic.FlatCurves(geoApi, lc.Geo, z, minLen);
                    }
                    catch (Exception ex)
                    {
                        failed[lay] = Py.Get(failed, lay, 0) + 1;
                        Py.SetDefault(why, ex.Message, 0);
                        why[ex.Message] += 1;
                        continue;
                    }
                    if (pieces.Count == 0)
                    {
                        shortOnes[lay] = Py.Get(shortOnes, lay, 0) + 1;
                        continue;
                    }
                    foreach (GeometryObject c in pieces)
                    {
                        CurveElement el;
                        try
                        {
                            el = make((Curve)c);
                        }
                        catch (Exception ex)
                        {
                            failed[lay] = Py.Get(failed, lay, 0) + 1;
                            why[ex.Message] = Py.Get(why, ex.Message, 0) + 1;
                            continue;
                        }
                        if (style != null)
                        {
                            if (styleOk == null)
                            {
                                try
                                {
                                    long want = RevitUtil.IdValue(style.Id);
                                    styleOk = el.GetLineStyleIds().Any(i => RevitUtil.IdValue(i) == want);
                                }
                                catch (Exception)
                                {
                                    styleOk = true;
                                }
                            }
                            if (styleOk == true)
                            {
                                try
                                {
                                    el.LineStyle = style;
                                }
                                catch (Exception)
                                {
                                }
                            }
                        }
                        newIds.Add(el.Id);
                        made[lay] = Py.Get(made, lay, 0) + 1;
                    }
                }
                t.Commit();
            }
            catch (Exception ex) when (!(ex is ScriptExit))
            {
                t.RollBack();
                Forms.Alert(Py.Fmt("Failed, nothing made:\n\n{0}", ex.Message), exitscript: true);
                throw Script.Exit();
            }

            try
            {
                if (newIds.Count > 0) UiDoc.Selection.SetElementIds(newIds);
            }
            catch (Exception)
            {
            }

            string where = choice.Mode == "model"
                ? Py.Fmt("model lines on level {0}", choice.Level.Name)
                : Py.Fmt("detail lines in '{0}'", view.Name);
            output.PrintMd("### Copy CAD Lines");
            output.PrintMd(Py.Fmt("**CAD:** {0} ({1})  |  **Made:** {2} {3}  |  **Line style:** {4}{5}",
                                  cadName, cadKind, newIds.Count, where, choice.Style,
                                  styleOk == false ? " (not allowed for these lines - left as Revit's default)" : ""));
            output.PrintTable(CadLines.ReportRows(made, failed, shortOnes),
                              new[] { "Layer", "Lines made", "Failed", "Too short" });
            if (why.Count > 0)
            {
                output.PrintMd("**Why some failed:** " + string.Join("; ",
                    Py.Sorted(why.ToList(), kv => -kv.Value).Take(5).Select(kv => Py.Fmt("{0} ({1})", kv.Key, kv.Value))));
            }
            if (newIds.Count == 0)
            {
                Forms.Alert("No lines were made from the ticked layers - see the output window for why.",
                            title: "Copy CAD Lines");
            }
        }

        // ---------------------------------------------------------------------
        // 1. The CAD
        // ---------------------------------------------------------------------
        private ImportInstance FindCad()
        {
            List<ImportInstance> sel = UiDoc.Selection.GetElementIds()
                .Select(i => Doc.GetElement(i)).OfType<ImportInstance>().ToList();
            if (sel.Count == 1) return sel[0];
            List<ImportInstance> inView;
            try
            {
                inView = new FilteredElementCollector(Doc, _view.Id).OfClass(typeof(ImportInstance))
                    .Cast<ImportInstance>().ToList();
            }
            catch (Exception)
            {
                inView = new List<ImportInstance>();
            }
            if (inView.Count == 1) return inView[0];
            Reference r;
            try
            {
                r = UiDoc.Selection.PickObject(ObjectType.Element, new CadFilter(), "Pick the linked or imported CAD");
            }
            catch (Exception)
            {
                return null;
            }
            // doc.GetElement(ref.ElementId) - the filter only lets CAD instances through
            return Doc.GetElement(r.ElementId) as ImportInstance;
        }

        // ---------------------------------------------------------------------
        // 2. Its curves, with their layers
        // ---------------------------------------------------------------------
        private string LayerOf(GeometryObject obj)
        {
            ElementId sid;
            long key;
            try
            {
                sid = obj.GraphicsStyleId;
                key = RevitUtil.IdValue(sid);
            }
            catch (Exception)
            {
                return CadLines.NO_LAYER;
            }
            if (!_layerNames.ContainsKey(key))
            {
                string name = CadLines.NO_LAYER;
                try
                {
                    var gs = Doc.GetElement(sid) as GraphicsStyle;
                    if (gs != null && gs.GraphicsStyleCategory != null)
                        name = Py.Fmt("{0}", gs.GraphicsStyleCategory.Name);
                }
                catch (Exception)
                {
                }
                _layerNames[key] = name;
            }
            return _layerNames[key];
        }

        /// <summary>[(layer, Curve or PolyLine)] in model coordinates.</summary>
        private List<(string Layer, GeometryObject Geo)> ReadCurves(ImportInstance inst)
        {
            var opt = new Options();
            try
            {
                if (inst.ViewSpecific) opt.View = (View)Doc.GetElement(inst.OwnerViewId);
            }
            catch (Exception)
            {
            }
            var res = new List<(string, GeometryObject)>();

            void Walk(GeometryElement geo, int depth)
            {
                if (geo == null || depth > 12) return;
                foreach (GeometryObject obj in geo)
                {
                    if (obj is GeometryInstance gi)
                    {
                        GeometryElement sub;
                        try
                        {
                            sub = gi.GetInstanceGeometry();
                        }
                        catch (Exception)
                        {
                            continue;
                        }
                        // the Python walked inside the same try: a failure below skips just this instance
                        try
                        {
                            Walk(sub, depth + 1);
                        }
                        catch (Exception)
                        {
                        }
                    }
                    else if (obj is Curve || obj is PolyLine)
                    {
                        res.Add((LayerOf(obj), obj));
                    }
                }
            }

            Walk(inst.get_Geometry(opt), 0);
            return res;
        }

        // ---------------------------------------------------------------------
        // 5. Make the lines
        // ---------------------------------------------------------------------

        /// <summary>
        /// The height detail lines in this view take: tried with a probe
        /// line, from the view's own sketch plane, its level and its origin.
        /// </summary>
        private double DetailPlaneZ()
        {
            View view = _view;
            var cands = new List<double>();
            try
            {
                if (view.SketchPlane != null) cands.Add(view.SketchPlane.GetPlane().Origin.Z);
            }
            catch (Exception)
            {
            }
            try
            {
                if (view.GenLevel != null) cands.Add(view.GenLevel.Elevation);
            }
            catch (Exception)
            {
            }
            try
            {
                cands.Add(view.Origin.Z);
            }
            catch (Exception)
            {
            }
            cands.Add(0.0);
            var seen = new List<double>();
            foreach (double z in cands)
            {
                if (seen.Any(s => Math.Abs(z - s) < 1e-9)) continue;
                seen.Add(z);
                try
                {
                    DetailCurve probe = Doc.Create.NewDetailCurve(view, Line.CreateBound(new XYZ(0, 0, z), new XYZ(1, 0, z)));
                    Doc.Delete(probe.Id);
                    return z;
                }
                catch (Exception)
                {
                    continue;
                }
            }
            throw new ValueError(Py.Fmt("'{0}' does not take detail lines", view.Name));
        }

        /// <summary>flat_curves' view of the Revit geometry API.</summary>
        private sealed class RevitGeometry : CopyCADLinesLogic.IGeometry<GeometryObject>
        {
            private static (double X, double Y, double Z) T(XYZ p) { return (p.X, p.Y, p.Z); }

            public bool IsPolyLine(GeometryObject geo) { return geo is PolyLine; }

            public IList<(double X, double Y, double Z)> GetCoordinates(GeometryObject polyLine)
            {
                return ((PolyLine)polyLine).GetCoordinates().Select(T).ToList();
            }

            public bool IsBound(GeometryObject curve) { return ((Curve)curve).IsBound; }

            public bool IsArc(GeometryObject curve) { return curve is Arc; }

            public (double X, double Y, double Z) Center(GeometryObject arc) { return T(((Arc)arc).Center); }

            public double Radius(GeometryObject arc) { return ((Arc)arc).Radius; }

            public IList<(double X, double Y, double Z)> Tessellate(GeometryObject curve)
            {
                return ((Curve)curve).Tessellate().Select(T).ToList();
            }

            public double Length(GeometryObject curve) { return ((Curve)curve).Length; }

            public GeometryObject CreateTranslated(GeometryObject curve, double dz)
            {
                return ((Curve)curve).CreateTransformed(Transform.CreateTranslation(new XYZ(0, 0, dz)));
            }

            public GeometryObject LineCreateBound((double X, double Y, double Z) a, (double X, double Y, double Z) b)
            {
                return Line.CreateBound(new XYZ(a.X, a.Y, a.Z), new XYZ(b.X, b.Y, b.Z));
            }

            public GeometryObject ArcCreate(double x, double y, double z, double radius, double startAngle, double endAngle)
            {
                return Arc.Create(Plane.CreateByNormalAndOrigin(XYZ.BasisZ, new XYZ(x, y, z)), radius, startAngle, endAngle);
            }
        }
    }
}
