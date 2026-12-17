using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_dashboard.py, part 1: family discovery, the
    // parameter / vertical-origin probes, the per-layer types and the
    // transform solver on a real document. The placement is in
    // Dashboard.Place.Revit.cs, the button flow in Dashboard.Run.Revit.cs.
    public static partial class Dashboard
    {
        // Curtain-wall system types (mullion profiles, system panels) are
        // FamilySymbol-class but can never be point-placed as a chamber.
        private static HashSet<long> _curtainCatIds;

        private static HashSet<long> CurtainCatIds()
        {
            if (_curtainCatIds == null)
            {
                var ids = new HashSet<long>();
                foreach (string bic in new[] { "OST_CurtainWallMullions", "OST_CurtainWallPanels",
                                               "OST_CurtainWallMullionsCut", "OST_Curtain_Systems" })
                {
                    // getattr(BuiltInCategory, name) - a name this Revit lacks is skipped
                    BuiltInCategory cat;
                    if (Enum.TryParse(bic, false, out cat) && Enum.IsDefined(typeof(BuiltInCategory), cat))
                        ids.Add(RevitUtil.CatValue(cat));
                }
                _curtainCatIds = ids;
            }
            return _curtainCatIds;
        }

        /// <summary>
        /// StructuresPlace.ListFamilySymbols minus curtain-wall system types
        /// and curve/view/adaptive families that cannot take point placement.
        /// </summary>
        public static List<(string label, FamilySymbol sym)> ListChamberSymbols(Document doc)
        {
            var output = new List<(string label, FamilySymbol sym)>();
            foreach ((string lbl, FamilySymbol sym) in StructuresPlace.ListFamilySymbols(doc))
            {
                try
                {
                    Category cat = sym.Category;
                    if (cat != null && CurtainCatIds().Contains(RevitUtil.IdValue(cat.Id)))
                        continue;
                }
                catch (Exception)
                {
                }
                try
                {
                    if (BAD_PLACEMENT.Contains(sym.Family.FamilyPlacementType.ToString()))
                        continue;
                }
                catch (Exception)
                {
                    // can't tell - keep it, placement errors will report
                }
                output.Add((lbl, sym));
            }
            return output;
        }

        /// <summary>
        /// {category name: [(label, symbol), ...]} of every point-placeable
        /// family type, for the category-first picker.
        /// </summary>
        public static Dictionary<string, List<(string label, FamilySymbol sym)>> ListChamberSymbolsByCategory(Document doc)
        {
            var cats = new Dictionary<string, List<(string label, FamilySymbol sym)>>();
            foreach ((string lbl, FamilySymbol sym) in ListChamberSymbols(doc))
            {
                string cname;
                try
                {
                    Category cat = sym.Category;
                    cname = cat != null ? cat.Name : "(no category)";
                }
                catch (Exception)
                {
                    cname = "(no category)";
                }
                List<(string label, FamilySymbol sym)> lst;
                if (!cats.TryGetValue(cname, out lst))
                {
                    lst = new List<(string label, FamilySymbol sym)>();
                    cats[cname] = lst;
                }
                lst.Add((lbl, sym));
            }
            return cats;
        }

        // ------------------------------------------------------------------
        // family parameter probing (for the L/W/H/DIA mapping prompts)
        // ------------------------------------------------------------------

        private static Level FirstLevel(Document doc)
        {
            foreach (Element l in new FilteredElementCollector(doc).OfClass(typeof(Level)))
                return (Level)l;
            return null;
        }

        /// <summary>
        /// A throwaway instance of <paramref name="symbol"/> at the origin:
        /// on the first level when that works, else free.
        /// </summary>
        private static FamilyInstance ProbeInstance(Document doc, FamilySymbol symbol, Level lvl)
        {
            try
            {
                StructuresPlace.Activate(doc, symbol);
            }
            catch (Exception)
            {
            }
            FamilyInstance inst = null;
            if (lvl != null)
            {
                try
                {
                    inst = doc.Create.NewFamilyInstance(new XYZ(0, 0, 0), symbol, lvl, StructuralType.NonStructural);
                }
                catch (Exception)
                {
                    inst = null;
                }
            }
            if (inst == null)
                inst = doc.Create.NewFamilyInstance(new XYZ(0, 0, 0), symbol, StructuralType.NonStructural);
            return inst;
        }

        /// <summary>
        /// Names of the writable, Double-storage INSTANCE parameters of
        /// <paramref name="symbol"/> - found by creating a temporary instance
        /// inside a transaction that is rolled back (nothing stays in the
        /// model). Falls back to reading an existing instance of the same
        /// type. Sorted.
        /// </summary>
        public static List<string> ProbeInstanceParamNames(Document doc, FamilySymbol symbol)
        {
            var names = new HashSet<string>();

            Action<Element> harvest = inst =>
            {
                foreach (Parameter p in inst.Parameters)
                {
                    try
                    {
                        if (p.IsReadOnly) continue;
                        if (p.StorageType != StorageType.Double) continue;
                        string nm = p.Definition.Name;
                        if (!string.IsNullOrEmpty(nm)) names.Add(nm);
                    }
                    catch (Exception)
                    {
                    }
                }
            };

            Level lvl = FirstLevel(doc);
            var t = new Transaction(doc, Brand.Text("Probe family params"));
            t.Start();
            try
            {
                FamilyInstance inst = ProbeInstance(doc, symbol, lvl);
                try
                {
                    doc.Regenerate();
                }
                catch (Exception)
                {
                }
                harvest(inst);
            }
            catch (Exception)
            {
            }
            finally
            {
                try
                {
                    t.RollBack();
                }
                catch (Exception)
                {
                }
            }

            if (names.Count == 0)
            {
                try
                {
                    foreach (Element el in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)))
                    {
                        try
                        {
                            if (((FamilyInstance)el).Symbol.Id == symbol.Id)
                            {
                                harvest(el);
                                break;
                            }
                        }
                        catch (Exception)
                        {
                        }
                    }
                }
                catch (Exception)
                {
                }
            }
            return Py.Sorted(names);
        }

        /// <summary>
        /// Where the family's insertion point sits vertically: drive its
        /// height parameter to <paramref name="testHM"/> on a throwaway
        /// instance (inside a transaction that is ALWAYS rolled back -
        /// nothing stays in the model), then read the bounding box around the
        /// placement point.
        ///
        /// Returns (anchor, detail): 'base' - bbox ~ [0, +H], family grows UP;
        /// 'top' - bbox ~ [-H, 0], family grows DOWN; 'center' - bbox ~
        /// [-H/2, +H/2], origin at mid-height; (null, reason) - could not
        /// tell (param not drivable, no bounding box, creation failed, ...).
        /// </summary>
        public static (string anchor, string detail) DetectVerticalAnchor(Document doc, FamilySymbol symbol,
                                                                         string hParamName, double testHM = 3.0)
        {
            Level lvl = FirstLevel(doc);
            var t = new Transaction(doc, Brand.Text("Probe family vertical origin"));
            t.Start();
            try
            {
                FamilyInstance inst = ProbeInstance(doc, symbol, lvl);

                bool drove = false;
                foreach (Parameter p in inst.GetParameters(hParamName))
                {
                    try
                    {
                        if (p.IsReadOnly || p.StorageType != StorageType.Double) continue;
                        if (p.Set(RevitUtil.Mm2Ft(testHM * 1000.0))) drove = true;
                    }
                    catch (Exception)
                    {
                    }
                }
                if (!drove)
                    return (null, Py.Fmt("height parameter '{}' is not drivable on an instance", hParamName));
                try
                {
                    doc.Regenerate();
                }
                catch (Exception)
                {
                }
                BoundingBoxXYZ bb = inst.get_BoundingBox(null);
                if (bb == null)
                    return (null, "the probe instance has no bounding box");
                double baseZ = 0.0;
                try
                {
                    baseZ = ((LocationPoint)inst.Location).Point.Z;
                }
                catch (Exception)
                {
                }
                double bot = (bb.Min.Z - baseZ) * 0.3048;
                double top = (bb.Max.Z - baseZ) * 0.3048;
                return ClassifyAnchor(bot, top, testHM);
            }
            catch (Exception ex)
            {
                return (null, Py.Fmt("probe failed: {}", ex.Message));
            }
            finally
            {
                try
                {
                    t.RollBack();
                }
                catch (Exception)
                {
                }
            }
        }

        /// <summary>
        /// Can the family's height actually be DRIVEN on an instance? Places
        /// a throwaway instance (transaction always rolled back), then looks
        /// for a writable Double instance parameter under any of
        /// <paramref name="hNames"/>. Returns (ok, name_or_null, reason).
        /// </summary>
        public static (bool ok, string name, string reason) ProbeHeightWritable(Document doc, FamilySymbol symbol,
                                                                               IList<string> hNames)
        {
            Level lvl = FirstLevel(doc);
            var t = new Transaction(doc, Brand.Text("Probe chamber height parameter"));
            t.Start();
            try
            {
                FamilyInstance inst = ProbeInstance(doc, symbol, lvl);
                string foundRo = null;
                foreach (string nm in hNames)
                {
                    IList<Parameter> plist;
                    try
                    {
                        plist = inst.GetParameters(nm);
                    }
                    catch (Exception)
                    {
                        plist = null;
                    }
                    if (plist == null || plist.Count == 0) continue;
                    foreach (Parameter p in plist)
                    {
                        try
                        {
                            if (p.StorageType != StorageType.Double) continue;
                            if (p.IsReadOnly)
                            {
                                foundRo = nm;
                                continue;
                            }
                            return (true, nm, "");
                        }
                        catch (Exception)
                        {
                        }
                    }
                }
                if (!string.IsNullOrEmpty(foundRo))
                    return (false, foundRo, Py.Fmt("'{}' exists on the instance but is read-only or formula-driven", foundRo));
                return (false, null, Py.Fmt("no instance parameter named {} on a placed instance",
                                            string.Join(" / ", hNames)));
            }
            catch (Exception ex)
            {
                return (false, null, Py.Fmt("probe failed: {}", ex.Message));
            }
            finally
            {
                try
                {
                    t.RollBack();
                }
                catch (Exception)
                {
                }
            }
        }

        // ------------------------------------------------------------------
        // per-layer types
        // ------------------------------------------------------------------

        /// <summary>
        /// One FamilySymbol per layer, named after the layer, duplicated from
        /// <paramref name="baseSymbol"/>. Existing types of the same family
        /// are reused. Returns {layer: FamilySymbol} (layers in sorted
        /// order). Runs its own transaction.
        /// </summary>
        public static Dictionary<string, FamilySymbol> EnsureLayerTypes(Document doc, FamilySymbol baseSymbol,
                                                                        IEnumerable<string> layers, Action<string> log = null)
        {
            Family fam = baseSymbol.Family;
            var existing = new Dictionary<string, FamilySymbol>();
            foreach (ElementId sid in fam.GetFamilySymbolIds())
            {
                var s = doc.GetElement(sid) as FamilySymbol;
                string nm = LandXmlPlace2.ElName(s);
                if (!string.IsNullOrEmpty(nm)) existing[nm] = s;
            }

            var output = new Dictionary<string, FamilySymbol>();
            var made = new List<string>();
            var t = new Transaction(doc, Brand.Text("Dashboard layer types"));
            t.Start();
            try
            {
                foreach (string layer in Py.Sorted(new HashSet<string>(layers)))
                {
                    string tname = TypeNameForLayer(layer);
                    FamilySymbol sym = Py.Get(existing, tname);
                    if (sym == null)
                    {
                        try
                        {
                            sym = (FamilySymbol)baseSymbol.Duplicate(tname);
                            existing[tname] = sym;
                            made.Add(tname);
                        }
                        catch (Exception)
                        {
                            // name raced into existence / duplicate - re-scan
                            foreach (ElementId sid in fam.GetFamilySymbolIds())
                            {
                                Element s = doc.GetElement(sid);
                                if (LandXmlPlace2.ElName(s) == tname)
                                {
                                    sym = s as FamilySymbol;
                                    break;
                                }
                            }
                        }
                    }
                    if (sym == null)
                        throw new RuntimeError(Py.Fmt("Could not create or find type '{}'.", tname));
                    output[layer] = sym;
                }
                t.Commit();
            }
            catch (Exception)
            {
                t.RollBack();
                throw;
            }
            Say(log, Py.Fmt("Types: **{}** created ({}), **{}** reused.",
                            made.Count, made.Count > 0 ? string.Join(", ", made) : "-", output.Count - made.Count));
            return output;
        }

        /// <summary>
        /// Like StructuresPlace.SetNamedParamLengthM, but when a name matches
        /// it writes EVERY writable Double parameter carrying that name -
        /// family parameter and same-named project parameter both receive the
        /// value, so duplicated definitions can never disagree. Returns the
        /// matched name or null.
        /// </summary>
        public static string SetAllNamedLengthM(Element inst, IEnumerable<string> names, object valueM)
        {
            foreach (string nm in names)
            {
                IList<Parameter> plist;
                try
                {
                    plist = inst.GetParameters(nm);
                }
                catch (Exception)
                {
                    plist = null;
                }
                if (plist == null || plist.Count == 0) continue;
                bool wrote = false;
                foreach (Parameter p in plist)
                {
                    try
                    {
                        if (p == null || p.IsReadOnly) continue;
                        if (p.StorageType != StorageType.Double) continue;
                        p.Set(RevitUtil.Mm2Ft(StructuresPlace.Times1000(valueM)));
                        wrote = true;
                    }
                    catch (Exception)
                    {
                    }
                }
                if (wrote) return nm;
            }
            return null;
        }

        // ------------------------------------------------------------------
        // transform solving on a real document
        // ------------------------------------------------------------------

        /// <summary>SolvePoints against the document's own georeference (see the Core overload).</summary>
        public static (List<SolvedPoint> pts, string mode, (double e, double n, double z, double rot) offs) SolvePoints(
            Document doc, IList<StructRow> rows, Action<string> log = null,
            (double e, double n, double z, double rot)? forceOffset = null, bool preferModel = false,
            double? offZM = null, bool datumFromLevel = false)
        {
            return SolvePoints(new LandXmlPlace2.SurveyDoc(doc), rows, log, forceOffset, preferModel, offZM,
                               datumFromLevel);
        }
    }
}
