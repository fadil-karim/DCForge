using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// The Revit half of pymep_vt_serialize: turns ParameterFilterElements
    /// and view templates of the active model into the version-agnostic JSON
    /// of VtSchema. Fail-soft: every item serializes inside its own try and
    /// lands in the results list as exported / skipped / degraded with a
    /// reason - one broken item never aborts the run. Selection filters are
    /// out of scope (their element ids mean nothing in another model) and are
    /// reported skipped.
    /// </summary>
    public static partial class VtSerialize
    {
        // ---------------------------------------------------------------
        // parameters + rules
        // ---------------------------------------------------------------

        /// <summary>
        /// {'kind': 'builtin'|'shared'|'project', ...} or raises with the
        /// reason (the whole filter is skipped - never silently altered).
        /// </summary>
        private static JObj ParamIdentity(Document doc, ElementId paramId)
        {
            long v = VtCompat.IdValue(paramId);
            if (v < 0)
            {
#if REVIT2024_OR_GREATER
                // pyMEP bug kept: from 2024 id_value() hands IronPython an Int64, which bip_name() does not take
                // for an int and passes back to id_value() - AttributeError, so every built-in-parameter rule
                // fails its filter on Revit 2024+. Set KEEP_INT64_BUG to false to export them.
                if (KEEP_INT64_BUG)
                    throw new InvalidOperationException("'Int64' object has no attribute 'IntegerValue'");
#endif
                string name = VtCompat.BipName(v);
                if (string.IsNullOrEmpty(name))
                    throw new ValueError(Py.Fmt("built-in parameter id {} has no enum name in this Revit", v));
                return new JObj { { "kind", "builtin" }, { "id", name } };
            }
            Element el = doc.GetElement(paramId);
            var sp = el as SharedParameterElement;
            if (sp != null)
                return new JObj { { "kind", "shared" }, { "guid", sp.GuidValue.ToString() }, { "name", sp.Name } };
            var pe = el as ParameterElement;
            if (pe != null)
                return new JObj { { "kind", "project" }, { "name", pe.Name } };
            throw new ValueError(Py.Fmt("parameter id {} is neither built-in, shared nor project", v));
        }

#if REVIT2024_OR_GREATER
        /// <summary>See ParamIdentity: pyMEP's built-in-parameter export failure on Revit 2024+.</summary>
        private static readonly bool KEEP_INT64_BUG = true;
#endif

        /// <summary>Cross-model reference for an ElementId rule value: category enum name + element name.</summary>
        private static JObj ElementRef(Document doc, ElementId eid)
        {
            Element el = doc.GetElement(eid);
            if (el == null)
                throw new ValueError(Py.Fmt("id rule points at element {} which no longer exists", VtCompat.IdValue(eid)));
            Category cat = el.Category;
            string cname = cat != null ? VtCompat.BicName(cat.Id) : null;
            string name;
            try
            {
                // el.Name raised AttributeError under IronPython on a type, room, space or area (a setter-only
                // Name), so a rule pointing at one ends in "has no name" - kept as pyMEP behaved.
                name = RevitUtil.IpyName(el);
            }
            catch (Exception)
            {
                name = null;
            }
            if (string.IsNullOrEmpty(name))
                throw new ValueError(Py.Fmt("id rule target {} has no name", VtCompat.IdValue(eid)));
            return new JObj { { "category", cname }, { "name", name } };
        }

        private static JObj SerializeRule(Document doc, FilterRule rule)
        {
            bool inverted = false;
            var inv = rule as FilterInverseRule;
            if (inv != null)
            {
                inverted = true;
                rule = inv.GetInnerRule();
            }
            if (rule is HasValueFilterRule hv)
                return new JObj
                {
                    { "parameter", ParamIdentity(doc, hv.GetRuleParameter()) },
                    { "rule", "has_value" }, { "inverted", inverted },
                };
            if (rule is HasNoValueFilterRule hnv)
                return new JObj
                {
                    { "parameter", ParamIdentity(doc, hnv.GetRuleParameter()) },
                    { "rule", "has_no_value" }, { "inverted", inverted },
                };
            if (rule is FilterStringRule sr)
            {
                string ev = EvaluatorWord(VtSchema.STRING_EVALUATORS, sr.GetEvaluator().GetType().Name);
                if (ev == null)
                    throw new ValueError(Py.Fmt("unknown string evaluator {}", sr.GetEvaluator().GetType().Name));
                return new JObj
                {
                    { "parameter", ParamIdentity(doc, sr.GetRuleParameter()) },
                    { "rule", "string" }, { "evaluator", ev },
                    { "value", sr.RuleString }, { "inverted", inverted },
                };
            }
            if (rule is FilterDoubleRule dr)
            {
                string ev = EvaluatorWord(VtSchema.NUMERIC_EVALUATORS, dr.GetEvaluator().GetType().Name);
                if (ev == null)
                    throw new ValueError(Py.Fmt("unknown double evaluator {}", dr.GetEvaluator().GetType().Name));
                return new JObj
                {
                    { "parameter", ParamIdentity(doc, dr.GetRuleParameter()) },
                    { "rule", "double" }, { "evaluator", ev },
                    { "value", dr.RuleValue }, { "epsilon", dr.Epsilon },
                    { "inverted", inverted },
                };
            }
            // id rules BEFORE integer rules: an ElementId value leaking into
            // the JSON as an integer-rule would poison dumps() - the id rule
            // match must win any isinstance overlap
            if (rule is FilterElementIdRule ir)
            {
                string ev = EvaluatorWord(VtSchema.NUMERIC_EVALUATORS, ir.GetEvaluator().GetType().Name);
                if (ev == null)
                    throw new ValueError(Py.Fmt("unknown id evaluator {}", ir.GetEvaluator().GetType().Name));
                return new JObj
                {
                    { "parameter", ParamIdentity(doc, ir.GetRuleParameter()) },
                    { "rule", "element_id" }, { "evaluator", ev },
                    { "value", ElementRef(doc, ir.RuleValue) },
                    { "inverted", inverted },
                };
            }
            if (rule is FilterIntegerRule nr)
            {
                string ev = EvaluatorWord(VtSchema.NUMERIC_EVALUATORS, nr.GetEvaluator().GetType().Name);
                if (ev == null)
                    throw new ValueError(Py.Fmt("unknown integer evaluator {}", nr.GetEvaluator().GetType().Name));
                return new JObj
                {
                    { "parameter", ParamIdentity(doc, nr.GetRuleParameter()) },
                    { "rule", "integer" }, { "evaluator", ev },
                    { "value", (long)nr.RuleValue }, { "inverted", inverted },
                };
            }
            throw new ValueError(Py.Fmt("unsupported rule type {}", rule.GetType().Name));
        }

        private static string EvaluatorWord(IReadOnlyDictionary<string, string> table, string cls)
        {
            string w;
            return table.TryGetValue(cls, out w) ? w : null;
        }

        private static JObj WalkElementFilter(Document doc, ElementFilter ef)
        {
            if (ef is LogicalAndFilter || ef is LogicalOrFilter)
            {
                string logic = ef is LogicalAndFilter ? "and" : "or";
                var children = new JArr();
                foreach (ElementFilter c in ((ElementLogicalFilter)ef).GetFilters())
                    children.Add(WalkElementFilter(doc, c));
                return new JObj { { "logic", logic }, { "children", children } };
            }
            if (ef is ElementParameterFilter epf)
            {
                var rules = new JArr();
                foreach (FilterRule r in epf.GetRules()) rules.Add(SerializeRule(doc, r));
                return new JObj { { "logic", "rules" }, { "rules", rules } };
            }
            throw new ValueError(Py.Fmt("unsupported nested filter type {}", ef.GetType().Name));
        }

        /// <summary>
        /// (filter_dict, null) or (null, reason). Any unresolvable piece fails
        /// the WHOLE filter - never exported with altered logic.
        /// </summary>
        public static (JObj filter, string reason) SerializeFilter(Document doc, Element pfe)
        {
            try
            {
                var p = pfe as ParameterFilterElement;
                if (p == null)       // pfe.GetCategories() raised AttributeError on anything else
                    throw new InvalidOperationException(Py.Fmt("'{}' object has no attribute 'GetCategories'", pfe.GetType().Name));
                var cats = new List<string>();
                foreach (ElementId cid in p.GetCategories())
                {
                    string nm = VtCompat.BicName(cid);
                    if (nm == null)
                        return (null, Py.Fmt("category id {} is not a built-in category", VtCompat.IdValue(cid)));
                    cats.Add(nm);
                }
                var output = new JObj
                {
                    { "name", p.Name },
                    { "categories", new JArr(Py.Sorted(cats).Cast<object>()) },
                    { "element_filter", null },
                };
                ElementFilter ef = p.GetElementFilter();
                if (ef != null)
                    output["element_filter"] = WalkElementFilter(doc, ef);
                return (output, null);
            }
            catch (Exception ex)
            {
                return (null, ex.Message);
            }
        }

        // ---------------------------------------------------------------
        // override graphic settings
        // ---------------------------------------------------------------
        private static JArr ColorList(Color color)
        {
            try
            {
                if (color != null && color.IsValid)
                    return new JArr { (long)color.Red, (long)color.Green, (long)color.Blue };
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>
        /// OverrideGraphicSettings -> dict; unset pieces stay out (weight -1 /
        /// invalid color / invalid pattern id are 'not set').
        /// </summary>
        public static JObj SerializeOgs(Document doc, OverrideGraphicSettings ogs)
        {
            var output = new JObj();
            try
            {
                if (ogs.Halftone) output["halftone"] = true;
            }
            catch (Exception) { }
            try
            {
                if (ogs.Transparency != 0) output["transparency"] = (long)ogs.Transparency;
            }
            catch (Exception) { }
            try
            {
                string dl = ogs.DetailLevel.ToString();
                if (dl != "Undefined") output["detail_level"] = dl;
            }
            catch (Exception) { }

            JObj Lines(int weight, Color color, ElementId patternId)
            {
                var d = new JObj();
                if (weight != -1) d["weight"] = (long)weight;
                JArr c = ColorList(color);
                if (c != null) d["color"] = c;
                string p = VtCompat.LinePatternName(doc, patternId);
                if (p != null) d["pattern"] = p;
                return d;
            }

            JObj Fills(ElementId patternId, Color color, bool visible)
            {
                var d = new JObj();
                string p = VtCompat.FillPatternName(doc, patternId);
                if (p != null) d["pattern"] = p;
                JArr c = ColorList(color);
                if (c != null) d["color"] = c;
                if (!visible) d["visible"] = false;
                return d;
            }

            try
            {
                JObj d = Lines(ogs.ProjectionLineWeight, ogs.ProjectionLineColor, ogs.ProjectionLinePatternId);
                if (d.Count > 0) output["projection_lines"] = d;
            }
            catch (Exception) { }
            try
            {
                JObj d = Lines(ogs.CutLineWeight, ogs.CutLineColor, ogs.CutLinePatternId);
                if (d.Count > 0) output["cut_lines"] = d;
            }
            catch (Exception) { }
            try
            {
                JObj d = Fills(ogs.SurfaceForegroundPatternId, ogs.SurfaceForegroundPatternColor,
                               ogs.IsSurfaceForegroundPatternVisible);
                if (d.Count > 0) output["surface_fg"] = d;
            }
            catch (Exception) { }
            try
            {
                JObj d = Fills(ogs.SurfaceBackgroundPatternId, ogs.SurfaceBackgroundPatternColor,
                               ogs.IsSurfaceBackgroundPatternVisible);
                if (d.Count > 0) output["surface_bg"] = d;
            }
            catch (Exception) { }
            try
            {
                JObj d = Fills(ogs.CutForegroundPatternId, ogs.CutForegroundPatternColor,
                               ogs.IsCutForegroundPatternVisible);
                if (d.Count > 0) output["cut_fg"] = d;
            }
            catch (Exception) { }
            try
            {
                JObj d = Fills(ogs.CutBackgroundPatternId, ogs.CutBackgroundPatternColor,
                               ogs.IsCutBackgroundPatternVisible);
                if (d.Count > 0) output["cut_bg"] = d;
            }
            catch (Exception) { }
            return output;
        }

        // ---------------------------------------------------------------
        // view templates
        // ---------------------------------------------------------------

        /// <summary>[(Category, bic_name)] for the model's built-in categories.</summary>
        private static List<(Category cat, string name)> BuiltinCategories(Document doc)
        {
            var output = new List<(Category, string)>();
            try
            {
                foreach (Category cat in doc.Settings.Categories)
                {
                    string nm = VtCompat.BicName(cat.Id);
                    if (!string.IsNullOrEmpty(nm)) output.Add((cat, nm));
                }
            }
            catch (Exception) { }
            return output;
        }

        private static (string, string) CategoryKey(object row)
        {
            var d = (JObj)row;
            return ((string)d["category"], (string)d["subcategory"] ?? "");
        }

        /// <summary>
        /// One view template -> dict; per-piece failures land in notes (the
        /// template still exports with what worked).
        /// </summary>
        public static JObj SerializeTemplate(Document doc, View view, List<string> notes)
        {
            var uncontrolled = new JArr();
            var catVisibility = new JArr();
            var catOverrides = new JArr();
            var filters = new JArr();
            var props = new JObj();
            var t = new JObj
            {
                { "name", view.Name },
                { "view_family", view.ViewType.ToString() },
                { "properties", props },
                { "uncontrolled_params", uncontrolled },
                { "category_visibility", catVisibility },
                { "category_overrides", catOverrides },
                { "filters", filters },
            };

            var propGetters = new (string key, Func<object> fn)[]
            {
                ("scale", () => (long)view.Scale),
                ("detail_level", () => view.DetailLevel.ToString()),
                ("discipline", () => view.Discipline.ToString()),
                ("parts_visibility", () => view.PartsVisibility.ToString()),
                ("display_style", () => view.DisplayStyle.ToString()),
            };
            foreach (var pg in propGetters)
            {
                try
                {
                    props[pg.key] = pg.fn();
                }
                catch (Exception) { }
            }

            try
            {
                foreach (ElementId pid in view.GetNonControlledTemplateParameterIds())
                {
                    string nm = VtCompat.BipName(pid);
                    if (!string.IsNullOrEmpty(nm))
                        uncontrolled.Add(nm);
                    else
                        notes.Add(Py.Fmt("{}: uncontrolled project-param id {} cannot cross models - dropped",
                                         view.Name, VtCompat.IdValue(pid)));
                }
                Py.Sort(uncontrolled, x => (string)x);
            }
            catch (Exception) { }

            JObj defaultOgs = SerializeOgs(doc, new OverrideGraphicSettings());
            foreach (var (cat, nm) in BuiltinCategories(doc))
            {
                try
                {
                    if (view.GetCategoryHidden(cat.Id))
                        catVisibility.Add(new JObj { { "category", nm }, { "subcategory", null }, { "hidden", true } });
                }
                catch (Exception) { }
                try
                {
                    JObj ogs = SerializeOgs(doc, view.GetCategoryOverrides(cat.Id));
                    if (ogs.Count > 0 && !VtSchema.PyEq(ogs, defaultOgs))
                        catOverrides.Add(new JObj { { "category", nm }, { "subcategory", null }, { "overrides", ogs } });
                }
                catch (Exception) { }
                try
                {
                    foreach (Category sub in cat.SubCategories)
                    {
                        try
                        {
                            if (view.GetCategoryHidden(sub.Id))
                                catVisibility.Add(new JObj { { "category", nm }, { "subcategory", sub.Name }, { "hidden", true } });
                        }
                        catch (Exception) { }
                        try
                        {
                            JObj ogs = SerializeOgs(doc, view.GetCategoryOverrides(sub.Id));
                            if (ogs.Count > 0 && !VtSchema.PyEq(ogs, defaultOgs))
                                catOverrides.Add(new JObj { { "category", nm }, { "subcategory", sub.Name }, { "overrides", ogs } });
                        }
                        catch (Exception) { }
                    }
                }
                catch (Exception) { }
            }
            Py.Sort(catVisibility, CategoryKey);
            Py.Sort(catOverrides, CategoryKey);

            try
            {
                foreach (ElementId fid in view.GetFilters())
                {
                    Element fel = doc.GetElement(fid);
                    if (fel is SelectionFilterElement)
                    {
                        notes.Add(Py.Fmt("{}: selection filter '{}' cannot cross models - dropped", view.Name, fel.Name));
                        continue;
                    }
                    var row = new JObj { { "name", fel.Name } };
                    try
                    {
                        row["enabled"] = view.GetIsFilterEnabled(fid);
                    }
                    catch (Exception) { }
                    try
                    {
                        row["visible"] = view.GetFilterVisibility(fid);
                    }
                    catch (Exception) { }
                    try
                    {
                        row["overrides"] = SerializeOgs(doc, view.GetFilterOverrides(fid));
                    }
                    catch (Exception)
                    {
                        row["overrides"] = new JObj();
                    }
                    filters.Add(row);
                }
                Py.Sort(filters, d => (string)((JObj)d)["name"]);
            }
            catch (Exception) { }

            if (view is ViewPlan plan)
            {
                try
                {
                    PlanViewRange vr = plan.GetViewRange();
                    var ranges = new JObj();
                    foreach (var (key, planeName) in VIEW_RANGE_PLANES)
                    {
                        var plane = (PlanViewPlane)Enum.Parse(typeof(PlanViewPlane), planeName);
                        ElementId lid = vr.GetLevelId(plane);
                        long v = VtCompat.IdValue(lid);
                        var entry = new JObj { { "offset", vr.GetOffset(plane) } };
                        if (v < 0)
                        {
                            entry["special"] = v;
                        }
                        else
                        {
                            Element lvl = doc.GetElement(lid);
                            entry["level"] = lvl != null ? lvl.Name : null;
                        }
                        ranges[key] = entry;
                    }
                    t["view_range"] = ranges;
                }
                catch (Exception) { }
            }

            try
            {
                Parameter p = view.get_Parameter(BuiltInParameter.VIEW_PHASE_FILTER);
                if (p != null && p.HasValue)
                {
                    Element pf = doc.GetElement(p.AsElementId());
                    if (pf != null) t["phase_filter"] = pf.Name;
                }
            }
            catch (Exception) { }

            return t;
        }

        // ---------------------------------------------------------------
        // levels + patterns
        // ---------------------------------------------------------------

        /// <summary>{'name', 'elevation_ft'} - internal feet, identical across Revit versions.</summary>
        public static JObj SerializeLevel(Level level)
        {
            return new JObj { { "name", level.Name }, { "elevation_ft", level.Elevation } };
        }

        /// <summary>
        /// (dict, null) or (null, reason). The solid fill is built-in
        /// everywhere - reported, never exported.
        /// </summary>
        public static (JObj pattern, string reason) SerializeFillPattern(FillPatternElement fpe)
        {
            try
            {
                FillPattern pat = fpe.GetFillPattern();
                if (pat.IsSolidFill) return (null, "the solid fill is built-in everywhere");
                var grids = new JArr();
                foreach (FillGrid g in pat.GetFillGrids())
                {
                    UV origin = g.Origin;
                    grids.Add(new JObj
                    {
                        { "angle", g.Angle },
                        { "origin", new JArr { origin.U, origin.V } },
                        { "offset", g.Offset },
                        { "shift", g.Shift },
                        { "segments", new JArr(g.GetSegments().Cast<object>()) },
                    });
                }
                return (new JObj
                {
                    { "name", pat.Name },
                    { "target", pat.Target.ToString() },
                    { "orientation", pat.HostOrientation.ToString() },
                    { "grids", grids },
                }, null);
            }
            catch (Exception ex)
            {
                return (null, ex.Message);
            }
        }

        /// <summary>The model's Lines category (OST_Lines) - language-independent lookup by built-in id.</summary>
        public static Category LinesCategory(Document doc)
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

        /// <summary>The line styles: every subcategory of the Lines category, sorted by name.</summary>
        public static List<Category> LineStyleSubcategories(Document doc)
        {
            Category cat = LinesCategory(doc);
            if (cat == null) return new List<Category>();
            try
            {
                return Py.Sorted(cat.SubCategories.Cast<Category>(), s => s.Name);
            }
            catch (Exception)
            {
                return new List<Category>();
            }
        }

        /// <summary>(dict, null) or (null, reason): name + projection weight + color + line pattern name.</summary>
        public static (JObj style, string reason) SerializeLineStyle(Document doc, Category subcat)
        {
            try
            {
                var d = new JObj { { "name", subcat.Name } };
                try
                {
                    int? w = subcat.GetLineWeight(GraphicsStyleType.Projection);
                    if (w != null) d["weight"] = (long)w.Value;
                }
                catch (Exception) { }
                JArr c = ColorList(subcat.LineColor);
                if (c != null) d["color"] = c;
                try
                {
                    string p = VtCompat.LinePatternName(doc, subcat.GetLinePatternId(GraphicsStyleType.Projection));
                    if (p != null) d["pattern"] = p;
                }
                catch (Exception) { }
                return (d, null);
            }
            catch (Exception ex)
            {
                return (null, ex.Message);
            }
        }

        /// <summary>(dict, null) or (null, reason). Solid is built-in.</summary>
        public static (JObj pattern, string reason) SerializeLinePattern(LinePatternElement lpe)
        {
            try
            {
                LinePattern pat = lpe.GetLinePattern();
                var segs = new JArr();
                foreach (LinePatternSegment s in pat.GetSegments())
                    segs.Add(new JObj { { "type", s.Type.ToString() }, { "length", s.Length } });
                return (new JObj { { "name", lpe.Name }, { "segments", segs } }, null);
            }
            catch (Exception ex)
            {
                return (null, ex.Message);
            }
        }

        // ---------------------------------------------------------------
        // whole document
        // ---------------------------------------------------------------

        /// <summary>Rule-based filter ids the given templates reference.</summary>
        public static List<ElementId> ReferencedFilterIds(Document doc, IEnumerable<View> views)
        {
            var seen = new List<ElementId>();
            foreach (View view in views)
            {
                try
                {
                    foreach (ElementId fid in view.GetFilters())
                    {
                        if (doc.GetElement(fid) is ParameterFilterElement && !seen.Contains(fid))
                            seen.Add(fid);
                    }
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return seen;
        }

        private static string NameOr(Element e)
        {
            return e != null ? e.Name : "?";     // getattr(x, "Name", "?")
        }

        /// <summary>
        /// (data, results): the JSON-ready dict for the picked templates plus
        /// any standalone filters. includeReferenced also pulls in every filter
        /// the picked templates reference (off when the caller's filters
        /// section is unticked - templates then export without their filters
        /// and the import notes each missing one). results rows:
        /// {'item', 'kind', 'status', 'reason'}.
        /// </summary>
        public static (JObj data, List<JObj> results) ExportDocument(
            Document doc, IEnumerable<View> templateViews, IEnumerable<Element> extraFilterElements,
            bool includeReferenced = true, IEnumerable<Level> levels = null,
            IEnumerable<FillPatternElement> fillPatterns = null, IEnumerable<LinePatternElement> linePatterns = null,
            IEnumerable<Category> lineStyles = null)
        {
            var views = templateViews != null ? templateViews.ToList() : new List<View>();
            var results = new List<JObj>();
            var (ver, build) = VtCompat.RevitVersion(doc);
            JObj data = VtSchema.MakeDocument(ver, build);
            var dataFilters = (JArr)data["filters"];
            var dataTemplates = (JArr)data["view_templates"];
            var dataLevels = (JArr)data["levels"];
            var dataFills = (JArr)data["fill_patterns"];
            var dataLines = (JArr)data["line_patterns"];
            var dataStyles = (JArr)data["line_styles"];

            var filterEls = new List<Element>();
            var seenIds = new HashSet<long>();
            if (includeReferenced)
            {
                foreach (ElementId fid in ReferencedFilterIds(doc, views))
                {
                    filterEls.Add(doc.GetElement(fid));
                    seenIds.Add(VtCompat.IdValue(fid));
                }
            }
            foreach (Element fel in extraFilterElements ?? Enumerable.Empty<Element>())
            {
                if (!seenIds.Contains(VtCompat.IdValue(fel.Id)))
                {
                    filterEls.Add(fel);
                    seenIds.Add(VtCompat.IdValue(fel.Id));
                }
            }

            foreach (Element fel in filterEls)
            {
                if (fel is SelectionFilterElement)
                {
                    results.Add(ResultRow(fel.Name, "filter", "skipped",
                                          "selection filter - element ids mean nothing in another model"));
                    continue;
                }
                var (d, reason) = SerializeFilter(doc, fel);
                if (d == null)
                {
                    results.Add(ResultRow(fel.Name, "filter", "skipped", reason));
                }
                else
                {
                    dataFilters.Add(d);
                    results.Add(ResultRow(fel.Name, "filter", "exported", ""));
                }
            }
            Py.Sort(dataFilters, d => ((JObj)d)["name"]);

            foreach (View view in views)
            {
                var notes = new List<string>();
                try
                {
                    JObj t = SerializeTemplate(doc, view, notes);
                    dataTemplates.Add(t);
                    results.Add(ResultRow(view.Name, "template", notes.Count > 0 ? "degraded" : "exported",
                                          string.Join("; ", notes)));
                }
                catch (Exception ex)
                {
                    results.Add(ResultRow(view.Name, "template", "skipped", ex.Message));
                }
            }
            Py.Sort(dataTemplates, d => ((JObj)d)["name"]);

            foreach (Level lvl in levels ?? Enumerable.Empty<Level>())
            {
                try
                {
                    dataLevels.Add(SerializeLevel(lvl));
                    results.Add(ResultRow(lvl.Name, "level", "exported", ""));
                }
                catch (Exception ex)
                {
                    results.Add(ResultRow(NameOr(lvl), "level", "skipped", ex.Message));
                }
            }
            Py.Sort(dataLevels, d => ((JObj)d)["name"]);

            foreach (FillPatternElement fpe in fillPatterns ?? Enumerable.Empty<FillPatternElement>())
            {
                var (d, reason) = SerializeFillPattern(fpe);
                if (d == null)
                {
                    results.Add(ResultRow(NameOr(fpe), "fill_pattern", "skipped", reason));
                }
                else
                {
                    dataFills.Add(d);
                    results.Add(ResultRow(d["name"], "fill_pattern", "exported", ""));
                }
            }
            Py.Sort(dataFills, d => (((JObj)d)["name"], Py.Truthy(((JObj)d).Get("target")) ? ((JObj)d).Get("target") : ""));

            foreach (LinePatternElement lpe in linePatterns ?? Enumerable.Empty<LinePatternElement>())
            {
                var (d, reason) = SerializeLinePattern(lpe);
                if (d == null)
                {
                    results.Add(ResultRow(NameOr(lpe), "line_pattern", "skipped", reason));
                }
                else
                {
                    dataLines.Add(d);
                    results.Add(ResultRow(d["name"], "line_pattern", "exported", ""));
                }
            }
            Py.Sort(dataLines, d => ((JObj)d)["name"]);

            foreach (Category sub in lineStyles ?? Enumerable.Empty<Category>())
            {
                var (d, reason) = SerializeLineStyle(doc, sub);
                if (d == null)
                {
                    results.Add(ResultRow(sub != null ? sub.Name : "?", "line_style", "skipped", reason));
                }
                else
                {
                    dataStyles.Add(d);
                    results.Add(ResultRow(d["name"], "line_style", "exported", ""));
                }
            }
            Py.Sort(dataStyles, d => ((JObj)d)["name"]);
            return (data, results);
        }
    }
}
