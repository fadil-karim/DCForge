using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The Revit half of pymep_vt_deserialize: rebuilds ParameterFilterElements
    /// and view templates from the JSON of VtSchema. Filters first, then
    /// templates. Same-name items are updated IN PLACE (SetCategories /
    /// SetElementFilter, template state re-applied) so existing view
    /// assignments keep working - never delete-and-recreate. Fail-soft: every
    /// item imports inside its own try and lands in results as created /
    /// updated / skipped / degraded / failed with a reason.
    /// </summary>
    public static partial class VtDeserialize
    {
        // ---------------------------------------------------------------
        // JSON helpers (Python dict / list semantics)
        // ---------------------------------------------------------------

        private static JObj D(object v) { return VtSchema.AsDict(v); }

        /// <summary>x or {} - a falsy value becomes an empty dict.</summary>
        private static JObj DOr(object v) { return Py.Truthy(v) ? D(v) : new JObj(); }

        private static IEnumerable<object> It(object v) { return VtSchema.Iter(v); }

        /// <summary>d.get(key) or default, as text (a non-text value prints the way str() does).</summary>
        private static string TextOr(JObj d, string key, string dflt)
        {
            object v = d.Get(key);
            return Py.Truthy(v) ? (v as string ?? Py.Str(v)) : dflt;
        }

        /// <summary>A JSON value as text for an API name lookup: text as is, a falsy value null, anything else str().</summary>
        private static string Txt(object v)
        {
            if (v == null) return null;
            return v as string ?? Py.Str(v);
        }

        /// <summary>getattr(EnumType, name): the member, or raises like the Python did.</summary>
        private static T EnumAttr<T>(object name) where T : struct
        {
            var s = name as string;
            if (s != null && Enum.GetNames(typeof(T)).Contains(s))
                return (T)Enum.Parse(typeof(T), s);
            throw new InvalidOperationException(Py.Fmt("type object '{}' has no attribute '{}'", typeof(T).Name, name));
        }

        /// <summary>getattr(EnumType, name, None).</summary>
        private static T? EnumAttrOrNull<T>(string name) where T : struct
        {
            if (name != null && Enum.GetNames(typeof(T)).Contains(name))
                return (T)Enum.Parse(typeof(T), name);
            return null;
        }

        private static Color ColorOf(object lst)
        {
            var l = (System.Collections.IList)lst;
            return new Color(VtSchema.PyByte(l[0]), VtSchema.PyByte(l[1]), VtSchema.PyByte(l[2]));
        }

        private static JObj Row(string item, string kind)
        {
            return VtSerialize.ResultRow(item, kind, "failed", "");
        }

        // ---------------------------------------------------------------
        // parameter + element resolution
        // ---------------------------------------------------------------

        /// <summary>
        /// ElementId for a schema parameter identity, or raises with the
        /// reason. Order: built-in enum name; shared by GUID then name;
        /// project by name.
        /// </summary>
        public static ElementId ResolveParameter(Document doc, JObj pdict)
        {
            object kind = pdict.Get("kind");
            if (Equals(kind, "builtin"))
            {
                long? v = VtCompat.BipId(pdict.Get("id"));
                if (v == null)
                    throw new ValueError(Py.Fmt("this Revit has no built-in parameter {}", pdict.Get("id")));
                return VtCompat.MakeId(v.Value);
            }
            if (Equals(kind, "shared"))
            {
                object g = pdict.Get("guid");
                string wantGuid = Py.Truthy(g) ? ((string)g).ToLowerInvariant() : "";
                ElementId byName = null;
                foreach (SharedParameterElement sp in new FilteredElementCollector(doc).OfClass(typeof(SharedParameterElement)))
                {
                    try
                    {
                        if (sp.GuidValue.ToString().ToLowerInvariant() == wantGuid) return sp.Id;
                        if (Equals(sp.Name, pdict.Get("name")) && byName == null) byName = sp.Id;
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
                if (byName != null) return byName;
                throw new ValueError(Py.Fmt("shared parameter '{}' ({}) not in this model",
                                            pdict.Get("name"), pdict.Get("guid")));
            }
            if (Equals(kind, "project"))
            {
                foreach (ParameterElement pe in new FilteredElementCollector(doc).OfClass(typeof(ParameterElement)))
                {
                    try
                    {
                        if (pe is SharedParameterElement) continue;
                        if (Equals(pe.Name, pdict.Get("name"))) return pe.Id;
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
                throw new ValueError(Py.Fmt("project parameter '{}' not in this model", pdict.Get("name")));
            }
            throw new ValueError(Py.Fmt("unknown parameter kind '{}'", kind));
        }

        /// <summary>
        /// ElementId for a {'category', 'name'} reference (levels, rooms, types,
        /// ...). A reference with a 'family' names a type and is looked up among
        /// the types; one without, among the instances first, then - when it has
        /// a category - among the types. An element matches only when it would be
        /// written as the same reference (ElementRefMatches), and only a single
        /// match resolves: none, or two of one name, raises.
        /// </summary>
        public static ElementId ResolveElementRef(Document doc, JObj reference)
        {
            long? bic = Py.Truthy(reference.Get("category")) ? VtCompat.BicId(reference.Get("category")) : null;
            object name = reference.Get("name");
            bool typeRef = reference.ContainsKey("family");

            // the elements of the collector the reference names: the first of them, and whether there were more
            (ElementId first, bool more) Scan(FilteredElementCollector collector, bool typeFallback)
            {
                ElementId first = null;
                foreach (Element el in collector)
                {
                    try
                    {
                        if (!Equals(el.Name, name)) continue;
                        // the collector already holds only the reference's category, whatever enum alias names it
                        string category = bic != null ? (string)reference.Get("category") : VtSerialize.RefCategory(el);
                        if (!ElementRefMatches(reference, category, el.Name, VtSerialize.RefFamily(el), typeFallback))
                            continue;
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    if (first != null) return (first, true);
                    first = el.Id;
                }
                return (first, false);
            }

            FilteredElementCollector Collect(bool typesOnly)
            {
                var col = new FilteredElementCollector(doc);
                if (bic != null) col = col.OfCategoryId(VtCompat.MakeId(bic.Value));
                return typesOnly ? col.WhereElementIsElementType() : col.WhereElementIsNotElementType();
            }

            var (found, more) = Scan(Collect(typeRef), false);
            if (found == null && !typeRef && bic != null)
                (found, more) = Scan(Collect(true), true);
            if (found != null && !more) return found;
            object cat = reference.Get("category");
            throw new ValueError(Py.Fmt("no element named '{}' in category {}", name,
                                        Py.Truthy(cat) ? cat : "(any)"));
        }

        // ---------------------------------------------------------------
        // rules + element filters
        // ---------------------------------------------------------------
        public static FilterRule BuildRule(Document doc, JObj rdict)
        {
            ElementId pid = ResolveParameter(doc, DOr(rdict.Get("parameter")));
            object kind = rdict.Get("rule");
            FilterRule rule;
            if (Equals(kind, "has_value"))
            {
                rule = VtCompat.CreateHasValueRule(pid, true);
            }
            else if (Equals(kind, "has_no_value"))
            {
                rule = VtCompat.CreateHasValueRule(pid, false);
            }
            else if (Equals(kind, "string"))
            {
                rule = VtCompat.CreateStringRule(pid, rdict.Get("evaluator"), TextOr(rdict, "value", ""));
            }
            else if (Equals(kind, "double"))
            {
                object v = rdict.Get("value");
                object eps = rdict.Get("epsilon");
                rule = VtCompat.CreateDoubleRule(pid, rdict.Get("evaluator"),
                                                 Py.Truthy(v) ? v : 0.0, Py.Truthy(eps) ? eps : 1e-6);
            }
            else if (Equals(kind, "integer"))
            {
                object v = rdict.Get("value");
                rule = VtCompat.CreateIntegerRule(pid, rdict.Get("evaluator"), Py.Truthy(v) ? v : 0L);
            }
            else if (Equals(kind, "element_id"))
            {
                ElementId target = ResolveElementRef(doc, DOr(rdict.Get("value")));
                rule = VtCompat.CreateElementIdRule(pid, rdict.Get("evaluator"), target);
            }
            else
            {
                throw new ValueError(Py.Fmt("unknown rule kind '{}'", kind));
            }
            if (Py.Truthy(rdict.Get("inverted")))
                rule = new FilterInverseRule(rule);
            return rule;
        }

        public static ElementFilter BuildElementFilter(Document doc, JObj node)
        {
            object logic = node.Get("logic");
            if (Equals(logic, "rules"))
            {
                var lst = new List<FilterRule>();
                foreach (object r in It(node.Get("rules", new JArr())))
                    lst.Add(BuildRule(doc, D(r)));
                return new ElementParameterFilter(lst);
            }
            if (Equals(logic, "and") || Equals(logic, "or"))
            {
                var kids = new List<ElementFilter>();
                foreach (object c in It(node.Get("children", new JArr())))
                    kids.Add(BuildElementFilter(doc, D(c)));
                return Equals(logic, "and") ? (ElementFilter)new LogicalAndFilter(kids) : new LogicalOrFilter(kids);
            }
            throw new ValueError(Py.Fmt("unknown logic '{}'", logic));
        }

        private static List<ElementId> CategoryIds(JObj fdict)
        {
            var ids = new List<ElementId>();
            foreach (object nm in It(fdict.Get("categories", new JArr())))
            {
                long? v = VtCompat.BicId(nm);
                if (v == null)
                    throw new ValueError(Py.Fmt("this Revit has no category {}", nm));
                ids.Add(VtCompat.MakeId(v.Value));
            }
            return ids;
        }

        /// <summary>
        /// {'item', 'kind', 'status', 'reason'} - creates or updates ONE
        /// ParameterFilterElement. Unresolvable rules skip the whole filter,
        /// never alter its logic.
        /// </summary>
        public static JObj ImportFilter(Document doc, JObj fdict, bool updateExisting = true)
        {
            string name = TextOr(fdict, "name", "(unnamed)");
            JObj row = Row(name, "filter");
            try
            {
                ParameterFilterElement existing = null;
                foreach (ParameterFilterElement pfe in new FilteredElementCollector(doc).OfClass(typeof(ParameterFilterElement)))
                {
                    if (pfe.Name == name)
                    {
                        existing = pfe;
                        break;
                    }
                }
                List<ElementId> cats = CategoryIds(fdict);
                ElementFilter ef = null;
                if (Py.Truthy(fdict.Get("element_filter")))
                    ef = BuildElementFilter(doc, D(fdict["element_filter"]));
                if (existing != null)
                {
                    if (!updateExisting)
                    {
                        row["status"] = "skipped";
                        row["reason"] = "already exists (skip existing chosen)";
                        return row;
                    }
                    existing.SetCategories(cats);
                    if (ef != null)
                        existing.SetElementFilter(ef);
                    row["status"] = "updated";
                    return row;
                }
                if (ef != null)
                    ParameterFilterElement.Create(doc, name, cats, ef);
                else
                    ParameterFilterElement.Create(doc, name, cats);
                row["status"] = "created";
                return row;
            }
            catch (Exception ex)
            {
                row["status"] = "skipped";
                row["reason"] = ex.Message;
                return row;
            }
        }

        // ---------------------------------------------------------------
        // override graphic settings
        // ---------------------------------------------------------------

        /// <summary>
        /// dict -> OverrideGraphicSettings, applying ONLY set values. Pattern
        /// names go through the mapping first; missing patterns drop that one
        /// piece with a note (degraded).
        /// </summary>
        public static OverrideGraphicSettings BuildOgs(Document doc, object dObj, List<string> notes, string where,
                                                       IDictionary<string, object> mapping = null)
        {
            var ogs = new OverrideGraphicSettings();
            if (!Py.Truthy(dObj)) return ogs;
            JObj d = D(dObj);
            if (Py.Truthy(d.Get("halftone")))
                ogs.SetHalftone(true);
            if (Py.Truthy(d.Get("transparency")))
                ogs.SetSurfaceTransparency(VtSchema.PyInt32(d["transparency"]));
            if (Py.Truthy(d.Get("detail_level")))
            {
                try
                {
                    ogs.SetDetailLevel(EnumAttr<ViewDetailLevel>(d["detail_level"]));
                }
                catch (Exception)
                {
                    notes.Add(Py.Fmt("{}: unknown detail level {}", where, d["detail_level"]));
                }
            }

            void Lines(object subObj, Action<int> setWeight, Action<Color> setColor, Action<ElementId> setPattern)
            {
                if (!Py.Truthy(subObj)) return;
                JObj sub = D(subObj);
                if (sub.Get("weight") != null)
                    setWeight(VtSchema.PyInt32(sub["weight"]));
                if (Py.Truthy(sub.Get("color")))
                    setColor(ColorOf(sub["color"]));
                if (Py.Truthy(sub.Get("pattern")))
                {
                    string nm = MapName(mapping, "line_patterns", Txt(sub["pattern"]));
                    ElementId pid = VtCompat.LinePatternByName(doc, nm);
                    if (pid == null)
                        notes.Add(Py.Fmt("{}: line pattern '{}' not in this model", where, nm));
                    else
                        setPattern(pid);
                }
            }

            void Fills(object subObj, Action<ElementId> setPattern, Action<Color> setColor, Action<bool> setVisible)
            {
                if (!Py.Truthy(subObj)) return;
                JObj sub = D(subObj);
                if (Py.Truthy(sub.Get("pattern")))
                {
                    string nm = MapName(mapping, "fill_patterns", Txt(sub["pattern"]));
                    ElementId pid = VtCompat.FillPatternByName(doc, nm);
                    if (pid == null)
                        notes.Add(Py.Fmt("{}: fill pattern '{}' not in this model", where, nm));
                    else
                        setPattern(pid);
                }
                if (Py.Truthy(sub.Get("color")))
                    setColor(ColorOf(sub["color"]));
                if (sub.Get("visible") is bool vis && !vis)       // `is False`
                    setVisible(false);
            }

            Lines(d.Get("projection_lines"), w => ogs.SetProjectionLineWeight(w),
                  c => ogs.SetProjectionLineColor(c), p => ogs.SetProjectionLinePatternId(p));
            Lines(d.Get("cut_lines"), w => ogs.SetCutLineWeight(w),
                  c => ogs.SetCutLineColor(c), p => ogs.SetCutLinePatternId(p));
            Fills(d.Get("surface_fg"), p => ogs.SetSurfaceForegroundPatternId(p),
                  c => ogs.SetSurfaceForegroundPatternColor(c), v => ogs.SetSurfaceForegroundPatternVisible(v));
            Fills(d.Get("surface_bg"), p => ogs.SetSurfaceBackgroundPatternId(p),
                  c => ogs.SetSurfaceBackgroundPatternColor(c), v => ogs.SetSurfaceBackgroundPatternVisible(v));
            Fills(d.Get("cut_fg"), p => ogs.SetCutForegroundPatternId(p),
                  c => ogs.SetCutForegroundPatternColor(c), v => ogs.SetCutForegroundPatternVisible(v));
            Fills(d.Get("cut_bg"), p => ogs.SetCutBackgroundPatternId(p),
                  c => ogs.SetCutBackgroundPatternColor(c), v => ogs.SetCutBackgroundPatternVisible(v));
            return ogs;
        }

        // ---------------------------------------------------------------
        // view template creation
        // ---------------------------------------------------------------
        private static ViewFamilyType ViewFamilyTypeOf(Document doc, string familyName)
        {
            ViewFamily? fam = EnumAttrOrNull<ViewFamily>(familyName);
            if (fam == null) return null;
            foreach (ViewFamilyType vft in new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)))
            {
                try
                {
                    if (vft.ViewFamily == fam.Value) return vft;
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return null;
        }

        private static Level FirstLevel(Document doc)
        {
            foreach (Level lvl in new FilteredElementCollector(doc).OfClass(typeof(Level)))
                return lvl;
            return null;
        }

        /// <summary>
        /// (template_view, temp_view_id_or_null) or raises. Plans / 3D /
        /// drafting come from a throwaway view; sections &amp; elevations borrow
        /// an existing view of the family as donor (they cannot be created
        /// without host geometry).
        /// </summary>
        private static (View template, ElementId tempId) MakeTemplateForFamily(Document doc, string viewFamily, string name)
        {
            View temp;
            string planFamily;
            if (PLAN_FAMILIES.TryGetValue(viewFamily, out planFamily))
            {
                ViewFamilyType vft = ViewFamilyTypeOf(doc, planFamily);
                Level lvl = FirstLevel(doc);
                if (vft == null || lvl == null)
                    throw new ValueError(Py.Fmt("no {} view type / level to create from", viewFamily));
                temp = ViewPlan.Create(doc, vft.Id, lvl.Id);
            }
            else if (viewFamily == "ThreeD")
            {
                ViewFamilyType vft = ViewFamilyTypeOf(doc, "ThreeDimensional");
                if (vft == null)
                    throw new ValueError("no 3D view type in this model");
                temp = View3D.CreateIsometric(doc, vft.Id);
            }
            else if (viewFamily == "DraftingView")
            {
                ViewFamilyType vft = ViewFamilyTypeOf(doc, "Drafting");
                if (vft == null)
                    throw new ValueError("no drafting view type in this model");
                temp = ViewDrafting.Create(doc, vft.Id);
            }
            else
            {
                // sections / elevations / details: borrow an existing view
                View donor = null;
                foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)))
                {
                    try
                    {
                        if (!v.IsTemplate && v.ViewType.ToString() == viewFamily && v.CanUseTemporaryVisibilityModes())
                        {
                            donor = v;
                            break;
                        }
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
                if (donor == null)
                    throw new ValueError(Py.Fmt("no existing {} view to create the template from - make one and re-run",
                                                viewFamily));
                View dt = donor.CreateViewTemplate();
                dt.Name = name;
                return (dt, null);
            }
            View tmpl = temp.CreateViewTemplate();
            tmpl.Name = name;
            return (tmpl, temp.Id);
        }

        /// <summary>A dict keyed by (category, subcategory) tuples, insertion-ordered.</summary>
        private sealed class KeyedRows
        {
            public readonly List<(object, object)> Keys = new List<(object, object)>();
            public readonly Dictionary<(object, object), object> Map = new Dictionary<(object, object), object>();

            public void Set((object, object) key, object value)
            {
                if (!Map.ContainsKey(key)) Keys.Add(key);
                Map[key] = value;
            }
        }

        /// <summary>
        /// Write the FULL serialized state onto the template - creation
        /// inherits the donor view's state, so nothing is assumed. Names go
        /// through mapping (levels, patterns, filters, phase filters).
        /// </summary>
        private static void ApplyTemplateState(Document doc, View view, JObj tdict,
                                               IDictionary<string, ElementId> filterIdsByName, List<string> notes,
                                               IDictionary<string, object> mapping = null)
        {
            object name = tdict.Get("name");
            JObj props = DOr(tdict.Get("properties"));
            if (Py.Truthy(props.Get("scale")))
            {
                try
                {
                    view.Scale = VtSchema.PyInt32(props["scale"]);
                }
                catch (Exception)
                {
                    notes.Add("scale not applied");
                }
            }
            foreach (var (key, setter) in new[]
                     {
                         ("detail_level", "DetailLevel"), ("discipline", "Discipline"),
                         ("parts_visibility", "PartsVisibility"), ("display_style", "DisplayStyle"),
                     })
            {
                object val = props.Get(key);
                if (!Py.Truthy(val)) continue;
                try
                {
                    switch (setter)
                    {
                        case "DetailLevel": view.DetailLevel = EnumAttr<ViewDetailLevel>(val); break;
                        case "Discipline": view.Discipline = EnumAttr<ViewDiscipline>(val); break;
                        case "PartsVisibility": view.PartsVisibility = EnumAttr<PartsVisibility>(val); break;
                        default: view.DisplayStyle = EnumAttr<DisplayStyle>(val); break;
                    }
                }
                catch (Exception)
                {
                    notes.Add(Py.Fmt("{} '{}' not applied", key, val));
                }
            }

            // category visibility: full pass - serialized entries hide, every
            // other built-in (sub)category shows, so donor state never bleeds
            var hidden = new KeyedRows();
            foreach (object ro in It(tdict.Get("category_visibility", new JArr())))
            {
                JObj r = D(ro);
                hidden.Set((r.Get("category"), r.Get("subcategory")), true);
            }
            var over = new KeyedRows();
            foreach (object ro in It(tdict.Get("category_overrides", new JArr())))
            {
                JObj r = D(ro);
                over.Set((r.Get("category"), r.Get("subcategory")), Py.Truthy(r.Get("overrides")) ? r.Get("overrides") : new JObj());
            }
            var defaultOgs = new OverrideGraphicSettings();
            List<Category> cats;
            try
            {
                cats = doc.Settings.Categories.Cast<Category>().ToList();
            }
            catch (Exception)
            {
                cats = new List<Category>();
            }
            foreach (Category cat in cats)
            {
                string nm = VtCompat.BicName(cat.Id);
                if (string.IsNullOrEmpty(nm)) continue;
                var targets = new List<(ElementId, (object, object))> { (cat.Id, (nm, null)) };
                try
                {
                    foreach (Category sub in cat.SubCategories)
                        targets.Add((sub.Id, (nm, sub.Name)));
                }
                catch (Exception) { }
                foreach (var (cid, key) in targets)
                {
                    try
                    {
                        object h;
                        view.SetCategoryHidden(cid, hidden.Map.TryGetValue(key, out h) && Py.Truthy(h));
                    }
                    catch (Exception) { }
                    try
                    {
                        object o;
                        if (over.Map.TryGetValue(key, out o))
                            view.SetCategoryOverrides(cid, BuildOgs(doc, o, notes, Py.Fmt("{} {}", name, key), mapping));
                        else
                            view.SetCategoryOverrides(cid, defaultOgs);
                    }
                    catch (Exception) { }
                }
            }
            // serialized custom subcategories that never matched a target
            var known = new HashSet<(object, object)>();
            foreach (Category cat in cats)
            {
                string nm = VtCompat.BicName(cat.Id);
                if (string.IsNullOrEmpty(nm)) continue;
                known.Add((nm, null));
                try
                {
                    foreach (Category sub in cat.SubCategories)
                        known.Add((nm, sub.Name));
                }
                catch (Exception) { }
            }
            // (the Python walked its dicts in hash order; here insertion order)
            foreach (var key in hidden.Keys.Concat(over.Keys))
            {
                if (!known.Contains(key))
                    notes.Add(Py.Fmt("subcategory {}/{} not in this model - entry skipped", key.Item1, key.Item2));
            }

            // filters: serialized set becomes THE set - extras come off. Every
            // file name goes through the mapping before resolution.
            var wantNames = new List<string>();
            var wantRows = new Dictionary<string, JObj>();
            JObj wantNull = null;
            bool hasNull = false;
            foreach (object ro in It(tdict.Get("filters", new JArr())))
            {
                JObj r = D(ro);
                string mapped = MapName(mapping, "filters", Txt(r.Get("name")));
                if (mapped == null)
                {
                    hasNull = true;
                    wantNull = r;
                    continue;
                }
                if (!wantRows.ContainsKey(mapped)) wantNames.Add(mapped);
                wantRows[mapped] = r;
            }
            try
            {
                foreach (ElementId fid in view.GetFilters().ToList())
                {
                    Element fel = doc.GetElement(fid);
                    string fname = fel != null ? fel.Name : null;
                    bool wanted = fname == null ? hasNull : wantRows.ContainsKey(fname);
                    if (!wanted)
                    {
                        try
                        {
                            view.RemoveFilter(fid);
                        }
                        catch (Exception) { }
                    }
                }
            }
            catch (Exception) { }
            var ordered = new List<(string, JObj)>();
            if (hasNull) ordered.Add((null, wantNull));                 // None sorts first
            foreach (string n in Py.Sorted(wantNames)) ordered.Add((n, wantRows[n]));
            foreach (var (fname, row) in ordered)
            {
                ElementId fid;
                if (fname == null || !filterIdsByName.TryGetValue(fname, out fid) || fid == null)
                {
                    notes.Add(Py.Fmt("filter '{}' not in the model (import it too) - not attached", fname));
                    continue;
                }
                try
                {
                    if (!view.GetFilters().Contains(fid))
                        view.AddFilter(fid);
                    view.SetFilterOverrides(fid, BuildOgs(doc, DOr(row.Get("overrides")), notes,
                                                          Py.Fmt("{} filter {}", name, fname), mapping));
                    if (row.Get("visible") != null)
                        view.SetFilterVisibility(fid, Py.Truthy(row["visible"]));
                    if (row.Get("enabled") != null)
                    {
                        try
                        {
                            view.SetIsFilterEnabled(fid, Py.Truthy(row["enabled"]));
                        }
                        catch (Exception) { }
                    }
                }
                catch (Exception ex)
                {
                    notes.Add(Py.Fmt("filter '{}' not applied: {}", fname, ex.Message));
                }
            }

            object vrData = tdict.Get("view_range");
            if (Py.Truthy(vrData) && view is ViewPlan plan)
            {
                try
                {
                    PlanViewRange vr = plan.GetViewRange();
                    // (the Python walked this dict in hash order; here file order)
                    foreach (var kv in D(vrData))
                    {
                        string planeName;
                        if (!VIEW_RANGE_PLANES.TryGetValue(kv.Key, out planeName)) continue;
                        var plane = (PlanViewPlane)Enum.Parse(typeof(PlanViewPlane), planeName);
                        JObj entry = D(kv.Value);
                        if (entry.Get("special") != null)
                        {
                            vr.SetLevelId(plane, VtCompat.MakeId(VtSchema.PyInt(entry["special"])));
                        }
                        else if (Py.Truthy(entry.Get("level")))
                        {
                            string lname = MapName(mapping, "levels", Txt(entry["level"]));
                            ElementId lid = null;
                            foreach (Level lvl in new FilteredElementCollector(doc).OfClass(typeof(Level)))
                            {
                                if (lvl.Name == lname)
                                {
                                    lid = lvl.Id;
                                    break;
                                }
                            }
                            if (lid == null)
                            {
                                notes.Add(Py.Fmt("view range: no level '{}' - plane kept as is", lname));
                                continue;
                            }
                            vr.SetLevelId(plane, lid);
                        }
                        if (entry.Get("offset") != null)
                            vr.SetOffset(plane, Py.Float(entry["offset"]));
                    }
                    plan.SetViewRange(vr);
                }
                catch (Exception ex)
                {
                    notes.Add(Py.Fmt("view range not applied: {}", ex.Message));
                }
            }

            if (Py.Truthy(tdict.Get("phase_filter")))
            {
                try
                {
                    string pfName = MapName(mapping, "phase_filters", Txt(tdict["phase_filter"]));
                    ElementId target = null;
                    foreach (PhaseFilter pf in new FilteredElementCollector(doc).OfClass(typeof(PhaseFilter)))
                    {
                        if (pf.Name == pfName)
                        {
                            target = pf.Id;
                            break;
                        }
                    }
                    if (target == null)
                    {
                        notes.Add(Py.Fmt("phase filter '{}' not in this model", pfName));
                    }
                    else
                    {
                        Parameter p = view.get_Parameter(BuiltInParameter.VIEW_PHASE_FILTER);
                        if (p != null && !p.IsReadOnly)
                            p.Set(target);
                    }
                }
                catch (Exception)
                {
                    notes.Add("phase filter not applied");
                }
            }

            // the uncontrolled-parameter list goes LAST - it decides what the
            // template controls from here on
            try
            {
                var ids = new List<ElementId>();
                foreach (object nm in It(tdict.Get("uncontrolled_params", new JArr())))
                {
                    long? v = VtCompat.BipId(nm);
                    if (v == null)
                    {
                        notes.Add(Py.Fmt("uncontrolled param {} unknown here", nm));
                        continue;
                    }
                    ids.Add(VtCompat.MakeId(v.Value));
                }
                view.SetNonControlledTemplateParameterIds(ids);
            }
            catch (Exception) { }
        }

        /// <summary>
        /// {'item', 'kind', 'status', 'reason'} - creates or updates ONE view
        /// template and applies the full serialized state (names via mapping).
        /// </summary>
        public static JObj ImportTemplate(Document doc, JObj tdict, IDictionary<string, ElementId> filterIdsByName,
                                          bool updateExisting = true, IDictionary<string, object> mapping = null)
        {
            string name = TextOr(tdict, "name", "(unnamed)");
            string family = TextOr(tdict, "view_family", "");
            JObj row = Row(name, "template");
            var notes = new List<string>();
            try
            {
                View existing = null;
                foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)))
                {
                    try
                    {
                        if (v.IsTemplate && v.Name == name)
                        {
                            existing = v;
                            break;
                        }
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
                if (existing != null)
                {
                    if (existing.ViewType.ToString() != family)
                    {
                        row["status"] = "skipped";
                        row["reason"] = Py.Fmt("a '{}' template of this name exists (file wants {})",
                                               VtSchema.FamilyLabel(existing.ViewType.ToString()),
                                               VtSchema.FamilyLabel(family));
                        return row;
                    }
                    if (!updateExisting)
                    {
                        row["status"] = "skipped";
                        row["reason"] = "already exists (skip existing chosen)";
                        return row;
                    }
                    ApplyTemplateState(doc, existing, tdict, filterIdsByName, notes, mapping);
                    row["status"] = notes.Count > 0 ? "degraded" : "updated";
                    row["reason"] = string.Join("; ", notes);
                    return row;
                }

                var (tmpl, tempId) = MakeTemplateForFamily(doc, family, name);
                try
                {
                    ApplyTemplateState(doc, tmpl, tdict, filterIdsByName, notes, mapping);
                }
                finally
                {
                    if (tempId != null)
                    {
                        try
                        {
                            doc.Delete(tempId);
                        }
                        catch (Exception) { }
                    }
                }
                row["status"] = notes.Count > 0 ? "degraded" : "created";
                row["reason"] = string.Join("; ", notes);
                return row;
            }
            catch (Exception ex)
            {
                row["reason"] = ex.Message;
                return row;
            }
        }

        /// <summary>
        /// {'item','kind','status','reason'} - creates the level or, with
        /// update chosen, moves an existing one's elevation (moving a level
        /// moves what sits on it - the report says so).
        /// </summary>
        public static JObj ImportLevel(Document doc, JObj ldict, bool updateExisting = true,
                                       IDictionary<string, object> mapping = null)
        {
            string name = TextOr(ldict, "name", "(unnamed)");
            JObj row = Row(name, "level");
            string mapped = MapName(mapping, "levels", name);
            if (mapped != name)
            {
                row["status"] = "mapped";
                row["reason"] = Py.Fmt("references redirect to level '{}' - not imported", mapped);
                return row;
            }
            try
            {
                object e = ldict.Get("elevation_ft");
                // IronPython's float(None) fails with this .NET message
                if (e == null) throw new InvalidOperationException("Object reference not set to an instance of an object.");
                double elev = Py.Float(e);
                Level existing = null;
                foreach (Level lvl in new FilteredElementCollector(doc).OfClass(typeof(Level)))
                {
                    if (lvl.Name == name)
                    {
                        existing = lvl;
                        break;
                    }
                }
                if (existing != null)
                {
                    if (Math.Abs(existing.Elevation - elev) < 1e-9)
                    {
                        row["status"] = "updated";
                        row["reason"] = "already at this elevation";
                        return row;
                    }
                    if (!updateExisting)
                    {
                        row["status"] = "skipped";
                        row["reason"] = "exists at a different elevation (skip existing chosen)";
                        return row;
                    }
                    existing.Elevation = elev;
                    row["status"] = "updated";
                    row["reason"] = "elevation MOVED to match the file - everything hosted on it moved too";
                    return row;
                }
                Level created = Level.Create(doc, elev);
                try
                {
                    created.Name = name;
                }
                catch (Exception)
                {
                    row["status"] = "degraded";
                    row["reason"] = Py.Fmt("created but the name '{}' could not be set", name);
                    return row;
                }
                row["status"] = "created";
                return row;
            }
            catch (Exception ex)
            {
                row["reason"] = ex.Message;
                return row;
            }
        }

        public static JObj ImportFillPattern(Document doc, JObj d, bool updateExisting = true,
                                             IDictionary<string, object> mapping = null)
        {
            string name = TextOr(d, "name", "(unnamed)");
            JObj row = Row(name, "fill_pattern");
            string mapped = MapName(mapping, "fill_patterns", name);
            if (mapped != name)
            {
                row["status"] = "mapped";
                row["reason"] = Py.Fmt("references redirect to fill pattern '{}' - not imported", mapped);
                return row;
            }
            try
            {
                object tg = d.Get("target");
                object or = d.Get("orientation");
                FillPatternTarget target = EnumAttr<FillPatternTarget>(Py.Truthy(tg) ? tg : "Drafting");
                FillPatternHostOrientation orientation =
                    EnumAttr<FillPatternHostOrientation>(Py.Truthy(or) ? or : "ToView");
                var pat = new FillPattern(name, target, orientation);
                var grids = new List<FillGrid>();
                foreach (object go in It(VtSchema.OrEmpty(d.Get("grids"))))
                {
                    JObj g = D(go);
                    var fg = new FillGrid();
                    fg.Angle = Py.Float(Py.Truthy(g.Get("angle")) ? g.Get("angle") : 0.0);
                    object oo = g.Get("origin");
                    var o = (System.Collections.IList)(Py.Truthy(oo) ? oo : new JArr { 0.0, 0.0 });
                    fg.Origin = new UV(Py.Float(o[0]), Py.Float(o[1]));
                    fg.Offset = Py.Float(Py.Truthy(g.Get("offset")) ? g.Get("offset") : 0.0);
                    fg.Shift = Py.Float(Py.Truthy(g.Get("shift")) ? g.Get("shift") : 0.0);
                    var segs = new List<double>();
                    foreach (object s in It(VtSchema.OrEmpty(g.Get("segments"))))
                        segs.Add(Py.Float(s));
                    fg.SetSegments(segs);
                    grids.Add(fg);
                }
                pat.SetFillGrids(grids);
                FillPatternElement existing = null;
                foreach (FillPatternElement fpe in new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)))
                {
                    try
                    {
                        FillPattern p = fpe.GetFillPattern();
                        if (p.Name == name && p.Target == target)
                        {
                            existing = fpe;
                            break;
                        }
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
                if (existing != null)
                {
                    if (!updateExisting)
                    {
                        row["status"] = "skipped";
                        row["reason"] = "already exists (skip existing chosen)";
                        return row;
                    }
                    existing.SetFillPattern(pat);
                    row["status"] = "updated";
                    return row;
                }
                FillPatternElement.Create(doc, pat);
                row["status"] = "created";
                return row;
            }
            catch (Exception ex)
            {
                row["reason"] = ex.Message;
                return row;
            }
        }

        public static JObj ImportLinePattern(Document doc, JObj d, bool updateExisting = true,
                                             IDictionary<string, object> mapping = null)
        {
            string name = TextOr(d, "name", "(unnamed)");
            JObj row = Row(name, "line_pattern");
            string mapped = MapName(mapping, "line_patterns", name);
            if (mapped != name)
            {
                row["status"] = "mapped";
                row["reason"] = Py.Fmt("references redirect to line pattern '{}' - not imported", mapped);
                return row;
            }
            try
            {
                var pat = new LinePattern(name);
                var segs = new List<LinePatternSegment>();
                foreach (object so in It(VtSchema.OrEmpty(d.Get("segments"))))
                {
                    JObj s = D(so);
                    object ty = s.Get("type");
                    LinePatternSegmentType stype = EnumAttr<LinePatternSegmentType>(Py.Truthy(ty) ? ty : "Dash");
                    object len = s.Get("length");
                    segs.Add(new LinePatternSegment(stype, Py.Float(Py.Truthy(len) ? len : 0.0)));
                }
                pat.SetSegments(segs);
                LinePatternElement existing = null;
                foreach (LinePatternElement lpe in new FilteredElementCollector(doc).OfClass(typeof(LinePatternElement)))
                {
                    try
                    {
                        if (lpe.Name == name)
                        {
                            existing = lpe;
                            break;
                        }
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
                if (existing != null)
                {
                    if (!updateExisting)
                    {
                        row["status"] = "skipped";
                        row["reason"] = "already exists (skip existing chosen)";
                        return row;
                    }
                    existing.SetLinePattern(pat);
                    row["status"] = "updated";
                    return row;
                }
                LinePatternElement.Create(doc, pat);
                row["status"] = "created";
                return row;
            }
            catch (Exception ex)
            {
                row["reason"] = ex.Message;
                return row;
            }
        }

        private static Category LinesCategory(Document doc)
        {
            long? want = VtCompat.BicId("OST_Lines");
            foreach (Category cat in doc.Settings.Categories)
            {
                try
                {
                    if (want.HasValue && VtCompat.IdValue(cat.Id) == want.Value) return cat;
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return null;
        }

        /// <summary>
        /// {'item','kind','status','reason'} - creates or updates one line
        /// style (a Lines subcategory): projection weight, color and line
        /// pattern by name. A pattern missing from the model degrades that one
        /// setting with a note.
        /// </summary>
        public static JObj ImportLineStyle(Document doc, JObj d, bool updateExisting = true,
                                           IDictionary<string, object> mapping = null)
        {
            string name = TextOr(d, "name", "(unnamed)");
            JObj row = Row(name, "line_style");
            var notes = new List<string>();
            try
            {
                Category linesCat = LinesCategory(doc);
                if (linesCat == null)
                {
                    row["reason"] = "no Lines category in this model";
                    return row;
                }
                Category existing = null;
                foreach (Category sub in linesCat.SubCategories)
                {
                    try
                    {
                        if (sub.Name == name)
                        {
                            existing = sub;
                            break;
                        }
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
                bool created = false;
                if (existing == null)
                {
                    existing = doc.Settings.Categories.NewSubcategory(linesCat, name);
                    created = true;
                }
                else if (!updateExisting)
                {
                    row["status"] = "skipped";
                    row["reason"] = "already exists (skip existing chosen)";
                    return row;
                }
                if (d.Get("weight") != null)
                {
                    try
                    {
                        existing.SetLineWeight(VtSchema.PyInt32(d["weight"]), GraphicsStyleType.Projection);
                    }
                    catch (Exception)
                    {
                        notes.Add("weight not applied");
                    }
                }
                if (Py.Truthy(d.Get("color")))
                {
                    try
                    {
                        existing.LineColor = ColorOf(d["color"]);
                    }
                    catch (Exception)
                    {
                        notes.Add("color not applied");
                    }
                }
                if (Py.Truthy(d.Get("pattern")))
                {
                    string nm = MapName(mapping, "line_patterns", Txt(d["pattern"]));
                    ElementId pid = VtCompat.LinePatternByName(doc, nm);
                    if (pid == null)
                    {
                        notes.Add(Py.Fmt("line pattern '{}' not in this model", nm));
                    }
                    else
                    {
                        try
                        {
                            existing.SetLinePatternId(pid, GraphicsStyleType.Projection);
                        }
                        catch (Exception)
                        {
                            notes.Add("pattern not applied");
                        }
                    }
                }
                row["status"] = notes.Count > 0 ? "degraded" : (created ? "created" : "updated");
                row["reason"] = string.Join("; ", notes);
                return row;
            }
            catch (Exception ex)
            {
                row["reason"] = ex.Message;
                return row;
            }
        }

        /// <summary>{name: ElementId} of every rule-based filter in the model.</summary>
        public static Dictionary<string, ElementId> FilterIdsByName(Document doc)
        {
            var output = new Dictionary<string, ElementId>();
            foreach (ParameterFilterElement pfe in new FilteredElementCollector(doc).OfClass(typeof(ParameterFilterElement)))
            {
                try
                {
                    output[pfe.Name] = pfe.Id;
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return output;
        }

        private static void OgsPatternMisses(Document doc, object ogsDict, HashSet<object> fileFills,
                                             HashSet<object> fileLines, string dep, Action<string, object, string> need)
        {
            if (!Py.Truthy(ogsDict)) return;
            JObj od = D(ogsDict);
            foreach (string key in new[] { "projection_lines", "cut_lines" })
            {
                object nm = DOr(od.Get(key)).Get("pattern");
                if (Py.Truthy(nm) && !fileLines.Contains(nm) && VtCompat.LinePatternByName(doc, nm as string) == null)
                    need("line pattern", nm, dep);
            }
            foreach (string key in new[] { "surface_fg", "surface_bg", "cut_fg", "cut_bg" })
            {
                object nm = DOr(od.Get(key)).Get("pattern");
                if (Py.Truthy(nm) && !fileFills.Contains(nm) && VtCompat.FillPatternByName(doc, nm as string) == null)
                    need("fill pattern", nm, dep);
            }
        }

        /// <summary>
        /// DRY check of a loaded file against THIS model - nothing is
        /// modified. needs is the transfer's SHOPPING LIST, keyed by each
        /// MISSING THING itself: {"kind", "name", "needed_by": [labels],
        /// "get": how to obtain it} - either re-export a section from the
        /// source model or create / load / bind something in this model first.
        /// issues is everything else that cannot import cleanly (version
        /// mismatches, same-name clashes, missing view types). The real import
        /// stays fail-soft; this is the up-front view.
        /// </summary>
        public static (List<JObj> needs, List<(string kind, string item, string reason)> issues) Preflight(
            Document doc, JObj data)
        {
            var issues = new List<(string kind, string item, string reason)>();
            var needs = new Dictionary<(string, object), JObj>();
            var order = new List<(string, object)>();

            void Need(string kind, object name, string dep)
            {
                var key = (kind, name);
                JObj row;
                if (!needs.TryGetValue(key, out row))
                {
                    string get;
                    row = new JObj
                    {
                        { "kind", kind }, { "name", name }, { "needed_by", new JArr() },
                        { "get", NEED_GET.TryGetValue(kind, out get) ? get : "" },
                    };
                    needs[key] = row;
                    order.Add(key);
                }
                var neededBy = (JArr)row["needed_by"];
                if (!neededBy.Contains(dep)) neededBy.Add(dep);
            }

            var modelFilters = new HashSet<object>(FilterIdsByName(doc).Keys);
            var fileFilters = new HashSet<object>();

            void Walk(object nodeObj, string name)
            {
                string dep = Py.Fmt("filter '{}'", name);
                if (!Py.Truthy(nodeObj)) return;
                JObj node = D(nodeObj);
                if (Equals(node.Get("logic"), "rules"))
                {
                    foreach (object ro in It(VtSchema.OrEmpty(node.Get("rules"))))
                    {
                        JObj r = D(ro);
                        JObj pd = DOr(r.Get("parameter"));
                        try
                        {
                            ResolveParameter(doc, pd);
                        }
                        catch (Exception ex)
                        {
                            object pkind = pd.Get("kind");
                            if (Equals(pkind, "shared"))
                                Need("shared parameter",
                                     Py.Fmt("{} (GUID {})", TextOr(pd, "name", "?"), TextOr(pd, "guid", "?")), dep);
                            else if (Equals(pkind, "project"))
                                Need("project parameter", TextOr(pd, "name", "?"), dep);
                            else
                                issues.Add(("filter", name, ex.Message));
                        }
                        if (Equals(r.Get("rule"), "element_id"))
                        {
                            JObj v = DOr(r.Get("value"));
                            try
                            {
                                ResolveElementRef(doc, v);
                            }
                            catch (Exception)
                            {
                                Need("rule target", Py.Fmt("{} ({})", TextOr(v, "name", "?"),
                                                           TextOr(v, "category", "any category")), dep);
                            }
                        }
                    }
                }
                else
                {
                    foreach (object c in It(VtSchema.OrEmpty(node.Get("children"))))
                        Walk(c, name);
                }
            }

            foreach (object fo in It(VtSchema.OrEmpty(data.Get("filters"))))
            {
                JObj f = D(fo);
                string name = TextOr(f, "name", "?");
                fileFilters.Add(name);
                foreach (object nm in It(VtSchema.OrEmpty(f.Get("categories"))))
                {
                    if (VtCompat.BicId(nm) == null)
                        issues.Add(("filter", name, Py.Fmt("category {} unknown in this Revit", nm)));
                }
                Walk(f.Get("element_filter"), name);
            }

            var fileFills = new HashSet<object>(It(VtSchema.OrEmpty(data.Get("fill_patterns"))).Select(p => D(p).Get("name")));
            var fileLines = new HashSet<object>(It(VtSchema.OrEmpty(data.Get("line_patterns"))).Select(p => D(p).Get("name")));
            var fileLevels = new HashSet<object>(It(VtSchema.OrEmpty(data.Get("levels"))).Select(l => D(l).Get("name")));
            var modelLevels = new HashSet<object>();
            foreach (Level lvl in new FilteredElementCollector(doc).OfClass(typeof(Level)))
            {
                try
                {
                    modelLevels.Add(lvl.Name);
                }
                catch (Exception)
                {
                    continue;
                }
            }
            var modelPhaseFilters = new HashSet<object>();
            foreach (PhaseFilter pf in new FilteredElementCollector(doc).OfClass(typeof(PhaseFilter)))
            {
                try
                {
                    modelPhaseFilters.Add(pf.Name);
                }
                catch (Exception)
                {
                    continue;
                }
            }

            // this model's (sub)categories - the apply pass skips unknown
            // entries, so the gap must be visible BEFORE the import
            var knownSubcats = new HashSet<(object, object)>();
            try
            {
                foreach (Category cat in doc.Settings.Categories)
                {
                    string nm = VtCompat.BicName(cat.Id);
                    if (string.IsNullOrEmpty(nm)) continue;
                    knownSubcats.Add((nm, null));
                    try
                    {
                        foreach (Category sub in cat.SubCategories)
                            knownSubcats.Add((nm, sub.Name));
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception)
            {
                knownSubcats = null;
            }

            foreach (object to in It(VtSchema.OrEmpty(data.Get("view_templates"))))
            {
                JObj t = D(to);
                string name = TextOr(t, "name", "?");
                string dep = Py.Fmt("template '{}'", name);
                string family = TextOr(t, "view_family", "");
                View existing = null;
                foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)))
                {
                    try
                    {
                        if (v.IsTemplate && v.Name == name)
                        {
                            existing = v;
                            break;
                        }
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
                if (existing != null)
                {
                    if (existing.ViewType.ToString() != family)
                        issues.Add(("template", name, Py.Fmt("a '{}' template of this name exists - will be skipped",
                                                             VtSchema.FamilyLabel(existing.ViewType.ToString()))));
                }
                else
                {
                    string planFamily;
                    if (PLAN_FAMILIES.TryGetValue(family, out planFamily))
                    {
                        if (ViewFamilyTypeOf(doc, planFamily) == null || FirstLevel(doc) == null)
                            issues.Add(("template", name, Py.Fmt("no {} view type / level to create from",
                                                                 VtSchema.FamilyLabel(family))));
                    }
                    else if (family == "ThreeD")
                    {
                        if (ViewFamilyTypeOf(doc, "ThreeDimensional") == null)
                            issues.Add(("template", name, "no 3D view type in this model"));
                    }
                    else if (family == "DraftingView")
                    {
                        if (ViewFamilyTypeOf(doc, "Drafting") == null)
                            issues.Add(("template", name, "no drafting view type in this model"));
                    }
                    else
                    {
                        View donor = null;
                        foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)))
                        {
                            try
                            {
                                if (!v.IsTemplate && v.ViewType.ToString() == family)
                                {
                                    donor = v;
                                    break;
                                }
                            }
                            catch (Exception)
                            {
                                continue;
                            }
                        }
                        if (donor == null)
                            Need("donor view", VtSchema.FamilyLabel(family), dep);
                    }
                }
                foreach (object fname in VtSchema.FiltersUsedBy(t))
                {
                    if (!fileFilters.Contains(fname) && !modelFilters.Contains(fname))
                        Need("filter", fname, dep);
                }
                foreach (object ro in It(VtSchema.OrEmpty(t.Get("category_overrides"))))
                    OgsPatternMisses(doc, D(ro).Get("overrides"), fileFills, fileLines, dep, Need);
                foreach (object ro in It(VtSchema.OrEmpty(t.Get("filters"))))
                    OgsPatternMisses(doc, D(ro).Get("overrides"), fileFills, fileLines, dep, Need);
                if (knownSubcats != null)
                {
                    var rows = It(VtSchema.OrEmpty(t.Get("category_visibility")))
                        .Concat(It(VtSchema.OrEmpty(t.Get("category_overrides"))));
                    foreach (object ro in rows)
                    {
                        JObj r = D(ro);
                        object cnm = r.Get("category");
                        object sub = Py.Truthy(r.Get("subcategory")) ? r.Get("subcategory") : null;
                        if (cnm == null || knownSubcats.Contains((cnm, sub))) continue;
                        if (Py.Truthy(sub))
                            Need("subcategory", Py.Fmt("{}/{}", cnm, sub), dep);
                        else
                            issues.Add(("template", name, Py.Fmt("category {} not in this model - its entries will be skipped", cnm)));
                    }
                }
                foreach (var kv in DOr(t.Get("view_range")))
                {
                    object lvl = D(kv.Value).Get("level");
                    if (Py.Truthy(lvl) && !fileLevels.Contains(lvl) && !modelLevels.Contains(lvl))
                        Need("level", lvl, dep);
                }
                object pfn = t.Get("phase_filter");
                if (Py.Truthy(pfn) && !modelPhaseFilters.Contains(pfn))
                    Need("phase filter", pfn, dep);
            }

            foreach (object so in It(VtSchema.OrEmpty(data.Get("line_styles"))))
            {
                JObj d = D(so);
                object nm = d.Get("pattern");
                if (Py.Truthy(nm) && !fileLines.Contains(nm) && VtCompat.LinePatternByName(doc, nm as string) == null)
                    Need("line pattern", nm, Py.Fmt("line style '{}'", TextOr(d, "name", "?")));
            }

            // issues dedupe (keep order); needs sort by kind then name
            return FinishPreflight(order.Select(k => needs[k]), issues);
        }
    }
}
