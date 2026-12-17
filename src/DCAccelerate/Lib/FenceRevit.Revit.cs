using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DCAccelerate.Core;
using DCAccelerate.Framework;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// A terrain item: a HOST element, or a (RevitLinkInstance, element) pair
    /// for terrain living in a loaded link (the Python's element-or-tuple).
    /// An Element converts to a host item implicitly, so every function that
    /// took either in the Python takes a TerrainItem here.
    /// </summary>
    public sealed class TerrainItem
    {
        public readonly RevitLinkInstance Link;   // null for a host element
        public readonly Element Element;

        public TerrainItem(RevitLinkInstance link, Element element)
        {
            Link = link;
            Element = element;
        }

        /// <summary>isinstance(t, tuple): the item lives in a link.</summary>
        public bool IsLinked { get { return Link != null; } }

        public static implicit operator TerrainItem(Element element)
        {
            return element == null ? null : new TerrainItem(null, element);
        }
    }

    /// <summary>
    /// Fence - the Revit-bound half shared by the Fence and Update Fence
    /// buttons (port of lib/pymep_fence_revit.py): tessellation, the terrain
    /// ray-cast, and placing / moving the instances. The caller owns the
    /// Transaction; every function here is fail-soft per instance and reports
    /// what happened. Pure parts: src/DCAccelerate.Core/Lib/FenceRevit*.cs.
    /// </summary>
    public static partial class FenceRevit
    {
        /// <summary>The element's Name; "?" when it cannot be read.</summary>
        public static string ElementName(Element el)
        {
            try
            {
                string n = el.Name;
                if (!string.IsNullOrEmpty(n)) return n;
            }
            catch (Exception) { }
            try
            {
                // Element.Name.__get__(el): the base Element's name
                return ((Element)el).Name;
            }
            catch (Exception)
            {
                return "?";
            }
        }

        /// <summary>getattr(BuiltInCategory, name) when the running Revit has it.</summary>
        private static bool TryCat(string name, out BuiltInCategory cat)
        {
            cat = BuiltInCategory.INVALID;
            if (string.IsNullOrEmpty(name) || !Enum.IsDefined(typeof(BuiltInCategory), name)) return false;
            cat = (BuiltInCategory)Enum.Parse(typeof(BuiltInCategory), name);
            return true;
        }

        private static HashSet<long> CatIds(IEnumerable<string> catNames)
        {
            var outSet = new HashSet<long>();
            foreach (string n in catNames ?? Enumerable.Empty<string>())
            {
                BuiltInCategory bic;
                if (TryCat(n, out bic)) outSet.Add(RevitUtil.CatValue(bic));
            }
            return outSet;
        }

        /// <summary>
        /// [(label, symbol)] sorted - point-placeable families, optionally
        /// limited to the given BuiltInCategory names (e.g. the fence post /
        /// foundation category lists in Fence). Two-level families (structural
        /// columns) count as placeable too - they place from a base level.
        /// </summary>
        public static List<(string Label, FamilySymbol Symbol)> PlaceableSymbols(Document doc, IEnumerable<string> categories = null)
        {
            HashSet<long> want = CatIds(categories);
            var outList = new List<(string Label, FamilySymbol Symbol)>();
            foreach (FamilySymbol fs in new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)))
            {
                try
                {
                    Family fam = fs.Family;
                    string placement = fam.FamilyPlacementType.ToString();
                    if (placement != "OneLevelBased" && placement != "WorkPlaneBased" && placement != "TwoLevelsBased")
                        continue;
                    if (want.Count > 0)
                    {
                        Category cat = fs.Category;
                        if (cat == null || !want.Contains(RevitUtil.IdValue(cat.Id))) continue;
                    }
                    outList.Add((Py.Fmt("{} : {}", ElementName(fam), ElementName(fs)), fs));
                }
                catch (Exception)
                {
                    continue;
                }
            }
            Py.Sort(outList, t => t.Label.ToLowerInvariant());
            return outList;
        }

        public static FamilySymbol SymbolByLabel(Document doc, string label, IEnumerable<string> categories = null)
        {
            if (string.IsNullOrEmpty(label)) return null;
            foreach (var t in PlaceableSymbols(doc, categories))
            {
                if (t.Label == label) return t.Symbol;
            }
            return null;
        }

        /// <summary>
        /// [(label, symbol)] like PlaceableSymbols but WITHOUT the
        /// placement-type filter - the nested / shared types a COLUMN SIZE
        /// family-type parameter points at show up here.
        /// </summary>
        public static List<(string Label, FamilySymbol Symbol)> AllSymbols(Document doc, IEnumerable<string> categories = null)
        {
            HashSet<long> want = CatIds(categories);
            var outList = new List<(string Label, FamilySymbol Symbol)>();
            foreach (FamilySymbol fs in new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)))
            {
                try
                {
                    if (want.Count > 0)
                    {
                        Category cat = fs.Category;
                        if (cat == null || !want.Contains(RevitUtil.IdValue(cat.Id))) continue;
                    }
                    outList.Add((Py.Fmt("{} : {}", ElementName(fs.Family), ElementName(fs)), fs));
                }
                catch (Exception)
                {
                    continue;
                }
            }
            Py.Sort(outList, t => t.Label.ToLowerInvariant());
            return outList;
        }

        /// <summary>'Family : Type' of a family type element; its plain name when it has no family.</summary>
        private static string FamTypeLabel(Element el)
        {
            try
            {
                // el.Family: only a family symbol has one (AttributeError otherwise)
                var fs = el as FamilySymbol;
                if (fs == null) return ElementName(el);
                return Py.Fmt("{} : {}", ElementName(fs.Family), ElementName(el));
            }
            catch (Exception)
            {
                return ElementName(el);
            }
        }

        /// <summary>
        /// The FamilyType parameter's id - read off an EXISTING instance of
        /// the family when one stands in the model, else off a TEMPORARY
        /// instance placed and rolled straight back.
        /// </summary>
        private static ElementId FamilyTypeParamId(Document doc, FamilySymbol symbol, string paramName)
        {
            long famId = RevitUtil.IdValue(symbol.Family.Id);
            foreach (FamilyInstance inst in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)))
            {
                try
                {
                    if (RevitUtil.IdValue(inst.Symbol.Family.Id) != famId) continue;
                    Parameter par = inst.LookupParameter(paramName);
                    return par != null ? par.Id : null;
                }
                catch (Exception)
                {
                    continue;
                }
            }
            // no instance yet: probe with a rolled-back placement
            var t = new Transaction(doc, Brand.Text("pyMEP column size probe"));
            ElementId pid;
            try
            {
                t.Start();
                if (!symbol.IsActive)
                {
                    symbol.Activate();
                    doc.Regenerate();
                }
                List<Level> lvls = SortedLevels(doc);
                FamilyInstance inst = doc.Create.NewFamilyInstance(
                    new XYZ(0, 0, 0), symbol, lvls.Count > 0 ? lvls[0] : (Level)null, StructuralTypeOf(symbol));
                Parameter par = inst.LookupParameter(paramName);
                pid = par != null ? par.Id : null;
            }
            catch (Exception)
            {
                pid = null;
            }
            finally
            {
                try { t.RollBack(); }
                catch (Exception) { }
                t.Dispose();
            }
            return pid;
        }

        /// <summary>
        /// The family's writable INSTANCE parameter names (number / length /
        /// text) - read off an existing instance when one stands in the model,
        /// else off a TEMPORARY instance placed and rolled straight back.
        /// Sorted for a dropdown.
        /// </summary>
        public static List<string> FamilyInstanceParams(Document doc, FamilySymbol symbol)
        {
            if (symbol == null) return new List<string>();
            var names = new List<string>();

            void Scan(Element inst)
            {
                ParameterSet pars;
                try { pars = inst.Parameters; }
                catch (Exception) { return; }
                foreach (Parameter par in pars)
                {
                    try
                    {
                        if (par.IsReadOnly) continue;
                        if (par.StorageType != StorageType.Double && par.StorageType != StorageType.Integer &&
                            par.StorageType != StorageType.String)
                            continue;
                        string nm = par.Definition.Name;
                        if (!string.IsNullOrEmpty(nm) && !names.Contains(nm)) names.Add(nm);
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
            }

            long famId = RevitUtil.IdValue(symbol.Family.Id);
            FamilyInstance found = null;
            foreach (FamilyInstance inst in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)))
            {
                try
                {
                    if (RevitUtil.IdValue(inst.Symbol.Family.Id) == famId)
                    {
                        found = inst;
                        break;
                    }
                }
                catch (Exception)
                {
                    continue;
                }
            }
            if (found != null)
            {
                Scan(found);
            }
            else
            {
                var t = new Transaction(doc, Brand.Text("pyMEP parameter probe"));
                try
                {
                    t.Start();
                    if (!symbol.IsActive)
                    {
                        symbol.Activate();
                        doc.Regenerate();
                    }
                    List<Level> lvls = SortedLevels(doc);
                    Scan(doc.Create.NewFamilyInstance(
                        new XYZ(0, 0, 0), symbol, lvls.Count > 0 ? lvls[0] : (Level)null, StructuralTypeOf(symbol)));
                }
                catch (Exception) { }
                finally
                {
                    try { t.RollBack(); }
                    catch (Exception) { }
                    t.Dispose();
                }
            }
            return Py.Sorted(names, x => x.ToLowerInvariant());
        }

        /// <summary>
        /// The VALID values of the family's FamilyType parameter (the post's
        /// COLUMN SIZE options) - pulled from the FAMILY itself, so the
        /// dropdown shows exactly what the family offers. Empty when the
        /// family has no such parameter.
        /// </summary>
        public static List<string> FamilyTypeOptions(Document doc, FamilySymbol symbol, string paramName)
        {
            if (symbol == null) return new List<string>();
            try
            {
                ElementId pid = FamilyTypeParamId(doc, symbol, paramName);
                if (pid == null) return new List<string>();
                var labels = new List<string>();
                foreach (ElementId eid in symbol.Family.GetFamilyTypeParameterValues(pid))
                {
                    Element el = doc.GetElement(eid);
                    if (el != null) labels.Add(FamTypeLabel(el));
                }
                // sorted(set(labels), key=lower)
                return Py.Sorted(labels.Distinct().ToList(), x => x.ToLowerInvariant());
            }
            catch (Exception)
            {
                return new List<string>();
            }
        }

        /// <summary>The CurveElement's line style name ("" when unreadable).</summary>
        public static string LineStyleName(Element el)
        {
            try
            {
                return ((CurveElement)el).LineStyle.Name ?? "";
            }
            catch (Exception)
            {
                return "";
            }
        }

        /// <summary>
        /// Column families place as structural COLUMNS, foundations as
        /// FOOTINGS - everything else non-structural.
        /// </summary>
        private static StructuralType StructuralTypeOf(FamilySymbol symbol)
        {
            try
            {
                long cid = RevitUtil.IdValue(symbol.Category.Id);
                if (cid == RevitUtil.CatValue(BuiltInCategory.OST_StructuralColumns)) return StructuralType.Column;
                if (cid == RevitUtil.CatValue(BuiltInCategory.OST_StructuralFoundation)) return StructuralType.Footing;
            }
            catch (Exception) { }
            return StructuralType.NonStructural;
        }

        public static View3D FindView3d(Document doc)
        {
            if (doc.ActiveView is View3D av && !av.IsTemplate) return av;
            foreach (View3D v in new FilteredElementCollector(doc).OfClass(typeof(View3D)))
            {
                if (!v.IsTemplate) return v;
            }
            return null;
        }

        public static ReferenceIntersector MakeIntersector(View3D view3d, bool links = false)
        {
            var ri = new ReferenceIntersector(view3d);
            ri.TargetType = FindReferenceTarget.Face;
            if (links)
            {
                try { ri.FindReferencesInRevitLinks = true; }
                catch (Exception) { }
            }
            return ri;
        }

        /// <summary>The line element's curve as [(x, y, z)] - null when it has no geometry.</summary>
        public static List<(double X, double Y, double Z)> Tessellate(CurveElement lineEl)
        {
            Curve curve = lineEl.GeometryCurve;
            if (curve == null) return null;
            return curve.Tessellate().Select(p => (p.X, p.Y, p.Z)).ToList();
        }

        /// <summary>
        /// Just above the given elements' bounding boxes - ReferenceIntersector
        /// silently misses when the origin is kilometres from the geometry.
        /// Accepts host elements AND linked terrain items.
        /// </summary>
        public static double RayStartZ(IEnumerable<TerrainItem> elements)
        {
            var tops = new List<double>();
            foreach (TerrainItem el in elements)
            {
                try
                {
                    var bb = TBbox(el);
                    if (bb != null) tops.Add(bb.Value.Max.Z);
                }
                catch (Exception) { }
            }
            return RayStartZFromTops(tops);
        }

        /// <summary>
        /// The terrain's TOP surface under a straight-down ray - smallest
        /// proximity among hits on the terrain element(s) only.
        /// <paramref name="terrainId"/> is one KEY or a collection of them: a
        /// host element id (long), or a (link instance id, linked element id)
        /// pair (a (long, long) tuple) for terrain living in a loaded link (the
        /// intersector must then be built with links=true).
        /// </summary>
        public static XYZ TopmostHit(Document doc, ReferenceIntersector ri, XYZ origin, object terrainId)
        {
            ICollection<object> ids;
            if (terrainId is ICollection<object> many) ids = many;
            else ids = new object[] { terrainId };         // one key (a host id or one link-terrain pair)
            IList<ReferenceWithContext> refs = ri.Find(origin, new XYZ(0, 0, -1));
            if (refs == null || refs.Count == 0) return null;
            ReferenceWithContext best = null;
            foreach (ReferenceWithContext rc in refs)
            {
                if (rc.Proximity <= MIN_HIT_PROXIMITY) continue;
                Reference reference = rc.GetReference();
                Element el = doc.GetElement(reference.ElementId);
                object key;
                if (el is RevitLinkInstance)
                    key = (RevitUtil.IdValue(reference.ElementId), RevitUtil.IdValue(reference.LinkedElementId));
                else
                    key = RevitUtil.IdValue(reference.ElementId);
                if (!ids.Any(k => Equals(k, key))) continue;
                if (best == null || rc.Proximity < best.Proximity) best = rc;
            }
            if (best == null) return null;
            return best.GetReference().GlobalPoint;
        }

        // -----------------------------------------------------------------
        // terrain items - a HOST element, or a (RevitLinkInstance, element)
        // pair for terrain living in a loaded link. Every consumer goes
        // through these helpers so the two walk the same paths.
        // -----------------------------------------------------------------

        /// <summary>The terrain element itself, wherever it lives.</summary>
        public static Element TerrainEl(TerrainItem t)
        {
            return t.Element;
        }

        /// <summary>The RevitLinkInstance carrying a linked terrain, else null.</summary>
        public static RevitLinkInstance TerrainLink(TerrainItem t)
        {
            return t.Link;
        }

        /// <summary>The TopmostHit key: a host element id (long), or a (link instance id, linked element id) pair.</summary>
        public static object TerrainKey(TerrainItem t)
        {
            if (t.IsLinked) return (RevitUtil.IdValue(t.Link.Id), RevitUtil.IdValue(t.Element.Id));
            return RevitUtil.IdValue(t.Element.Id);
        }

        public static HashSet<object> TerrainKeys(IEnumerable<TerrainItem> terrains)
        {
            return new HashSet<object>(terrains.Select(TerrainKey));
        }

        /// <summary>True when any terrain lives in a link - the intersector then needs links=true.</summary>
        public static bool AnyLinked(IEnumerable<TerrainItem> terrains)
        {
            return terrains.Any(t => t.IsLinked);
        }

        /// <summary>
        /// The registry uid: a host UniqueId, or 'linkUid::elementUid' for
        /// linked terrain - TerrainByUid resolves both.
        /// </summary>
        public static string TerrainUid(TerrainItem t)
        {
            if (t.IsLinked) return Py.Fmt("{}::{}", t.Link.UniqueId, t.Element.UniqueId);
            return t.Element.UniqueId;
        }

        /// <summary>The terrain item a stored uid means, or null when it (or its link) is gone / unloaded.</summary>
        public static TerrainItem TerrainByUid(Document doc, object uidObj)
        {
            string uid = Py.Truthy(uidObj) ? Py.Str(uidObj) : "";
            if (Py.In("::", uid))
            {
                int cut = uid.IndexOf("::", StringComparison.Ordinal);
                string liUid = uid.Substring(0, cut), elUid = uid.Substring(cut + 2);
                Element li;
                try { li = doc.GetElement(liUid); }
                catch (Exception) { li = null; }
                if (li is RevitLinkInstance link)
                {
                    Document ldoc = link.GetLinkDocument();
                    if (ldoc != null)
                    {
                        Element el = ldoc.GetElement(elUid);
                        if (el != null) return new TerrainItem(link, el);
                    }
                }
                return null;
            }
            try
            {
                return doc.GetElement(uid);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The name shown for a terrain item - linked ones carry their link's title so the report says where they live.</summary>
        public static string TerrainDisplay(TerrainItem t)
        {
            string nm = ElementName(TerrainEl(t));
            RevitLinkInstance li = TerrainLink(t);
            if (li != null)
            {
                try
                {
                    nm = Py.Fmt("{} ({})", nm, li.GetLinkDocument().Title);
                }
                catch (Exception)
                {
                    nm = Py.Fmt("{} (link)", nm);
                }
            }
            return nm;
        }

        /// <summary>
        /// ((min x,y,z), (max x,y,z)) in HOST coordinates - a linked element's
        /// box goes through its link's transform (axis-aligned envelope of
        /// the transformed corners).
        /// </summary>
        private static ((double X, double Y, double Z) Min, (double X, double Y, double Z) Max)? TBbox(TerrainItem t)
        {
            Element el = TerrainEl(t);
            BoundingBoxXYZ bb = el.get_BoundingBox(null);
            if (bb == null) return null;
            if (!t.IsLinked)
                return ((bb.Min.X, bb.Min.Y, bb.Min.Z), (bb.Max.X, bb.Max.Y, bb.Max.Z));
            Transform tf = t.Link.GetTotalTransform();
            var xs = new List<double>();
            var ys = new List<double>();
            var zs = new List<double>();
            foreach (double x in new[] { bb.Min.X, bb.Max.X })
            {
                foreach (double y in new[] { bb.Min.Y, bb.Max.Y })
                {
                    foreach (double z in new[] { bb.Min.Z, bb.Max.Z })
                    {
                        XYZ q = tf.OfPoint(new XYZ(x, y, z));
                        xs.Add(q.X);
                        ys.Add(q.Y);
                        zs.Add(q.Z);
                    }
                }
            }
            return ((xs.Min(), ys.Min(), zs.Min()), (xs.Max(), ys.Max(), zs.Max()));
        }

        public static HashSet<long> TerrainCatIds(IEnumerable<string> names = null)
        {
            var outSet = new HashSet<long>();
            foreach (string n in names ?? TERRAIN_CAT_NAMES)
            {
                BuiltInCategory bic;
                if (TryCat(n, out bic)) outSet.Add(RevitUtil.CatValue(bic));
            }
            return outSet;
        }

        /// <summary>
        /// Every element of the terrain categories: host elements, plus - with
        /// <paramref name="links"/> - (link instance, element) items from every
        /// LOADED link.
        /// </summary>
        public static List<TerrainItem> TerrainElements(Document doc, IEnumerable<string> names = null, bool links = false)
        {
            var outList = new List<TerrainItem>();
            var docs = new List<(RevitLinkInstance Li, Document D)> { (null, doc) };
            if (links)
            {
                try
                {
                    foreach (RevitLinkInstance li in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)))
                    {
                        Document ldoc = li.GetLinkDocument();
                        if (ldoc != null) docs.Add((li, ldoc));
                    }
                }
                catch (Exception) { }
            }
            string[] catNames = (names ?? TERRAIN_CAT_NAMES).ToArray();
            foreach (var ld in docs)
            {
                foreach (string n in catNames)
                {
                    BuiltInCategory bic;
                    if (!TryCat(n, out bic)) continue;
                    try
                    {
                        foreach (Element el in new FilteredElementCollector(ld.D).OfCategory(bic).WhereElementIsNotElementType())
                            outList.Add(ld.Li == null ? (TerrainItem)el : new TerrainItem(ld.Li, el));
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
            }
            return outList;
        }

        /// <summary>
        /// The terrain-category elements whose NAME matches any of the stored
        /// config names (case-insensitive) - every element carrying the name
        /// matches, so 'the topo called X' can be several pieces, in the host
        /// model and (with <paramref name="links"/>) in loaded links too.
        /// Returns (items, missing names).
        /// </summary>
        public static (List<TerrainItem> Found, List<string> Missing) TerrainsByName(Document doc, IEnumerable<object> names,
                                                                                    bool links = false)
        {
            Dictionary<string, string> want = WantedNames(names);
            var found = new List<TerrainItem>();
            var hit = new HashSet<string>();
            foreach (TerrainItem t in TerrainElements(doc, links: links))
            {
                string key = Py.Strip(ElementName(TerrainEl(t))).ToLowerInvariant();
                if (want.ContainsKey(key))
                {
                    found.Add(t);
                    hit.Add(key);
                }
            }
            // [want[k] for k in want if k not in hit] - in insertion order here
            var missing = want.Keys.Where(k => !hit.Contains(k)).Select(k => want[k]).ToList();
            return (found, missing);
        }

        private static (double MinX, double MinY, double MaxX, double MaxY)? ElBbox2d(TerrainItem t)
        {
            try
            {
                var bb = TBbox(t);
                if (bb == null) return null;
                return (bb.Value.Min.X, bb.Value.Min.Y, bb.Value.Max.X, bb.Value.Max.Y);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// AUTO terrain: every Toposolid / Topography element whose plan
        /// footprint overlaps the lines' footprint (bounding boxes, with a
        /// small margin), searching loaded links too when
        /// <paramref name="links"/>. Over-inclusion is harmless - the ray-cast
        /// only ever lands on the surfaces that are really under a station.
        /// </summary>
        public static List<TerrainItem> AutoTerrains(Document doc, IEnumerable<IList<(double X, double Y, double Z)>> polys,
                                                     bool links = false)
        {
            var linesBb = Fence.Bbox2d(polys);
            if (linesBb == null) return new List<TerrainItem>();
            double margin = Mm2Ft(AUTO_TERRAIN_MARGIN_MM);
            var outList = new List<TerrainItem>();
            foreach (TerrainItem t in TerrainElements(doc, AUTO_TERRAIN_CAT_NAMES, links))
            {
                if (Fence.BoxesOverlap2d(linesBb, ElBbox2d(t), margin)) outList.Add(t);
            }
            return outList;
        }

        /// <summary>
        /// ALIGN TO FLOORS: every floor whose TYPE name matches
        /// <paramref name="typeName"/> (case-insensitive) and whose plan
        /// footprint overlaps the lines - host model plus loaded links when
        /// <paramref name="links"/>. <paramref name="polys"/> null skips the
        /// footprint test.
        /// </summary>
        public static List<TerrainItem> FloorsOfType(Document doc, object typeName,
                                                     IEnumerable<IList<(double X, double Y, double Z)>> polys,
                                                     bool links = false)
        {
            string want = Py.Strip(Py.Truthy(typeName) ? Py.Str(typeName) : "").ToLowerInvariant();
            if (want.Length == 0) return new List<TerrainItem>();
            List<IList<(double X, double Y, double Z)>> polyList = polys == null ? null : polys.ToList();
            var linesBb = polyList != null && polyList.Count > 0 ? Fence.Bbox2d(polyList) : null;
            double margin = Mm2Ft(AUTO_TERRAIN_MARGIN_MM);
            var outList = new List<TerrainItem>();
            foreach (TerrainItem t in TerrainElements(doc, new[] { "OST_Floors" }, links))
            {
                Element el = TerrainEl(t);
                string nm;
                try
                {
                    Element tel = el.Document.GetElement(el.GetTypeId());
                    nm = Py.Strip(ElementName(tel)).ToLowerInvariant();
                }
                catch (Exception)
                {
                    continue;
                }
                if (nm != want) continue;
                if (linesBb != null && !Fence.BoxesOverlap2d(linesBb, ElBbox2d(t), margin)) continue;
                outList.Add(t);
            }
            return outList;
        }

        /// <summary>Every floor TYPE name in the host model and loaded links - the editor's ALIGN TO FLOORS dropdown.</summary>
        public static List<string> FloorTypeNames(Document doc, bool links = true)
        {
            var names = new HashSet<string>();
            var docs = new List<Document> { doc };
            if (links)
            {
                try
                {
                    foreach (RevitLinkInstance li in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)))
                    {
                        Document ldoc = li.GetLinkDocument();
                        if (ldoc != null) docs.Add(ldoc);
                    }
                }
                catch (Exception) { }
            }
            foreach (Document d in docs)
            {
                try
                {
                    foreach (Element ft in new FilteredElementCollector(d).OfCategory(BuiltInCategory.OST_Floors)
                                                                          .WhereElementIsElementType())
                    {
                        string nm = Py.Strip(ElementName(ft));
                        if (nm.Length > 0) names.Add(nm);
                    }
                }
                catch (Exception) { }
            }
            return Py.Sorted(names);
        }

        /// <summary>
        /// Pick ONE terrain item in the view. With <paramref name="links"/>
        /// the pick starts INSIDE loaded links (ESC drops through to a host
        /// pick); without it, host only. Returns a terrain item or null.
        /// </summary>
        public static TerrainItem PickTerrain(UIDocument uidoc, Document doc, bool links = false)
        {
            HashSet<long> cats = TerrainCatIds();
            var host = new PickFilter(e => cats.Contains(RevitUtil.IdValue(e.Category.Id)));
            var linked = new PickFilter(
                e => true,                  // the reference decides
                (r, p) =>
                {
                    var li = doc.GetElement(r.ElementId) as RevitLinkInstance;
                    if (li == null) return false;
                    Element el = li.GetLinkDocument().GetElement(r.LinkedElementId);
                    return cats.Contains(RevitUtil.IdValue(el.Category.Id));
                });
            if (links)
            {
                try
                {
                    Reference r = uidoc.Selection.PickObject(
                        ObjectType.LinkedElement, linked,
                        "Pick the TERRAIN inside a LINK - or press ESC to pick in this model instead");
                    var li = (RevitLinkInstance)doc.GetElement(r.ElementId);
                    Element el = li.GetLinkDocument().GetElement(r.LinkedElementId);
                    if (el != null) return new TerrainItem(li, el);
                }
                catch (Exception) { }
            }
            try
            {
                Reference r = uidoc.Selection.PickObject(
                    ObjectType.Element, host, "Pick the TERRAIN (toposolid / topography / floor / roof)");
                return doc.GetElement(r.ElementId);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// The terrain items a config asks for: (items, note). Empty items
        /// means the CALLER should fall back to picking - the note says why
        /// (also logged when items were found). Honours the config's ALIGN TO
        /// (topo / floors of one type) and its INCLUDE LINKED FILES switch.
        /// </summary>
        public static (List<TerrainItem> Items, string Note) ResolveTerrains(
            Document doc, IDictionary<string, object> cfg, IEnumerable<IList<(double X, double Y, double Z)>> polys)
        {
            bool links = Py.Truthy(Get(cfg, "link_terrain"));
            string lk = links ? " incl. links" : "";
            if (Py.Strip(S(Get(cfg, "align_to"))).ToLowerInvariant() == Fence.ALIGN_FLOORS)
            {
                string ft = Py.Strip(S(Get(cfg, "floor_type")));
                if (ft.Length == 0)
                    return (new List<TerrainItem>(), "ALIGN TO FLOORS is set but no floor type is chosen - pick the terrain instead");
                List<TerrainItem> els = FloorsOfType(doc, ft, polys, links);
                if (els.Count == 0)
                    return (new List<TerrainItem>(), Py.Fmt("no '{}' floors under the lines{} - pick the terrain instead", ft, lk));
                return (els, Py.Fmt("floors of type '{}': {} piece(s){}", ft, els.Count, lk));
            }
            string mode = Py.Strip(S(Get(cfg, "terrain_mode"))).ToLowerInvariant();
            if (mode == Fence.TERRAIN_AUTO)
            {
                List<TerrainItem> els = AutoTerrains(doc, polys, links);
                if (els.Count == 0)
                    return (new List<TerrainItem>(), Py.Fmt("AUTO terrain found no topo under the lines{} - pick it instead", lk));
                return (els, Py.Fmt("AUTO terrain{}: {}", lk,
                                    string.Join(", ", Py.Sorted(els.Select(TerrainDisplay).Distinct().ToList()))));
            }
            if (mode == Fence.TERRAIN_NAMED)
            {
                object namesObj = Get(cfg, "terrains");
                var names = Py.Truthy(namesObj)
                    ? ((System.Collections.IEnumerable)namesObj).Cast<object>().ToList()
                    : new List<object>();
                if (names.Count == 0) return (new List<TerrainItem>(), "the config names no terrain - pick it instead");
                var byName = TerrainsByName(doc, names, links);
                string note = Py.Fmt("config terrain{}: {}", lk, string.Join(", ", names.Select(Py.Str)));
                if (byName.Missing.Count > 0)
                    note += Py.Fmt(" (NOT in the model: {})", string.Join(", ", byName.Missing));
                if (byName.Found.Count == 0) return (new List<TerrainItem>(), note + " - pick it instead");
                return (byName.Found, note);
            }
            return (new List<TerrainItem>(), "");
        }

        public static List<Level> SortedLevels(Document doc)
        {
            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().ToList();
            return Py.Sorted(levels, l => l.Elevation);
        }

        public static Level LevelFor(IList<Level> levels, double z)
        {
            Level best = null;
            foreach (Level l in levels)
            {
                if (l.Elevation <= z + 1e-6) best = l;
            }
            return best ?? (levels.Count > 0 ? levels[0] : null);
        }

        /// <summary>Millimetres -> internal feet, through Revit's own conversion (mm2ft).</summary>
        public static double Mm2Ft(double mm)
        {
            return UnitUtils.ConvertToInternalUnits(mm, UnitTypeId.Millimeters);
        }

        /// <summary>Internal feet -> millimetres, through Revit's own conversion.</summary>
        private static double Ft2Mm(double ft)
        {
            return UnitUtils.ConvertFromInternalUnits(ft, UnitTypeId.Millimeters);
        }

        /// <summary>
        /// The family type's 'Diameter' parameter (internal feet) - null when
        /// the family has no such parameter or it is not set. This is what
        /// sizes the touching circles in Fence Network.
        /// </summary>
        public static double? SymbolDiameterFt(FamilySymbol symbol)
        {
            if (symbol == null) return null;
            foreach (string nm in new[] { "Diameter", "diameter", "DIA", "Dia" })
            {
                try
                {
                    Parameter par = symbol.LookupParameter(nm);
                    if (par != null && par.HasValue)
                    {
                        double v = par.AsDouble();
                        if (v != 0.0 && v > 0) return v;
                    }
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return null;
        }
    }
}
