using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // Revit half of ProjectSetup.pushbutton/setup_lib.py: the four stages.
    // (The pure half - constants, config reading, the config built from a
    // dashboard export - is src/DCAccelerate.Core/Lib/ProjectSetupLib.cs.)
    public static partial class ProjectSetupLib
    {
        // Pipe-relevant MEPSystemClassification members the config may name:
        // DomesticColdWater, DomesticHotWater, Sanitary, Vent, FireProtectWet,
        // FireProtectDry, FireProtectPreaction, FireProtectOther,
        // SupplyHydronic, ReturnHydronic, OtherPipe.

        // ---------------------------------------------------------------------------
        // shared helpers
        // ---------------------------------------------------------------------------

        /// <summary>Element name ("" when it has none or cannot be read).</summary>
        private static string ElName(Element el)
        {
            try
            {
                return el.Name ?? "";
            }
            catch (Exception)
            {
                return "";
            }
        }

        /// <summary>
        /// Case-insensitive enum member lookup; null when absent. (The Python
        /// searched dir() of the enum type; only the member names are
        /// searched here - dir() also listed the methods every enum has.)
        /// </summary>
        private static T? EnumMember<T>(object name) where T : struct
        {
            string want = Key(name);
            foreach (string n in Enum.GetNames(typeof(T)))
            {
                if (n.StartsWith("_", StringComparison.Ordinal))
                    continue;
                if (n.ToLowerInvariant() == want)
                    return (T)Enum.Parse(typeof(T), n);
            }
            return null;
        }

        /// <summary>getattr(EnumType, name, None): an exact (case-sensitive) member name.</summary>
        private static T? EnumAttr<T>(string name) where T : struct
        {
            if (string.IsNullOrEmpty(name) || !Enum.GetNames(typeof(T)).Contains(name))
                return null;
            return (T)Enum.Parse(typeof(T), name);
        }

        /// <summary>Color(int(rgb[0]), int(rgb[1]), int(rgb[2])) - a channel outside 0-255 raises.</summary>
        private static Color ToColor(object rgb)
        {
            return new Color(checked((byte)PyInt(PyIndex(rgb, 0))),
                             checked((byte)PyInt(PyIndex(rgb, 1))),
                             checked((byte)PyInt(PyIndex(rgb, 2))));
        }

        // ---------------------------------------------------------------------------
        // stage 1 - worksets
        // ---------------------------------------------------------------------------
        public static void StageWorksets(Document doc, JObj config, List<ResultRow> results)
        {
            string stage = "Worksets";
            object names = Py.Truthy(config.Get("worksets")) ? config.Get("worksets") : new JArr();
            if (!doc.IsWorkshared)
            {
                AddRow(results, stage, "(all)", WARNING,
                       "model is not workshared - stage skipped");
                return;
            }
            var existing = new HashSet<string>();
            foreach (Workset ws in new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset))
                existing.Add(Key(ws.Name));
            using (var t = new Transaction(doc, Brand.Text("Project Setup - worksets")))
            {
                t.Start();
                try
                {
                    foreach (object name in PyIter(names))
                    {
                        string label = Py.Str(name);
                        if (existing.Contains(Key(label)))
                        {
                            AddRow(results, stage, label, SKIPPED);
                            continue;
                        }
                        try
                        {
                            Workset.Create(doc, label);
                            existing.Add(Key(label));
                            AddRow(results, stage, label, CREATED);
                        }
                        catch (Exception ex)
                        {
                            AddRow(results, stage, label, FAILED, ex.Message);
                        }
                    }
                    t.Commit();
                }
                catch (Exception ex)
                {
                    t.RollBack();
                    AddRow(results, stage, "(stage)", FAILED, ex.Message);
                }
            }
        }

        // ---------------------------------------------------------------------------
        // stage 2 - piping system types (duplicate a donor of the same
        // classification - PipingSystemType has no Create and SystemClassification
        // is read-only, so donor + Duplicate is the only viable route)
        // ---------------------------------------------------------------------------

        /// <summary>True when the abbreviation stuck via any route.</summary>
        private static bool SetAbbreviation(Element newType, string abbr)
        {
            // MEPSystemType.Abbreviation (read/write): the cleanest route when present
            try
            {
                ((MEPSystemType)newType).Abbreviation = abbr;
                return true;
            }
            catch (Exception) { }
            // RBS_SYSTEM_ABBREVIATION_PARAM: the abbreviation BIP on piping system TYPES
            foreach (string bipName in new[] { "RBS_SYSTEM_ABBREVIATION_PARAM" })
            {
                BuiltInParameter? bip = EnumAttr<BuiltInParameter>(bipName);
                if (bip == null)
                    continue;
                try
                {
                    Parameter p = newType.get_Parameter(bip.Value);
                    if (p != null && !p.IsReadOnly)
                    {
                        p.Set(abbr);
                        return true;
                    }
                }
                catch (Exception) { }
            }
            try
            {
                Parameter p = newType.LookupParameter("Abbreviation");
                if (p != null && !p.IsReadOnly)
                {
                    p.Set(abbr);
                    return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        public static void StagePipingSystems(Document doc, JObj config, List<ResultRow> results)
        {
            string stage = "Piping systems";
            object groups = Py.Truthy(config.Get("piping_systems")) ? config.Get("piping_systems") : new JArr();

            var existing = new Dictionary<string, Element>();      // lower name -> PipingSystemType (any classification)
            var donors = new Dictionary<int, PipingSystemType>();  // int(classification) -> first donor of that class
            foreach (PipingSystemType pst in new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType)))
            {
                string nm = Key(ElName(pst));
                if (nm.Length > 0 && !existing.ContainsKey(nm))
                    existing[nm] = pst;
                try
                {
                    int ckey = (int)pst.SystemClassification;
                    if (!donors.ContainsKey(ckey))
                        donors[ckey] = pst;
                }
                catch (Exception) { }
            }

            using (var t = new Transaction(doc, Brand.Text("Project Setup - piping systems")))
            {
                t.Start();
                try
                {
                    foreach (object grp in PyIter(groups))
                    {
                        object clsValue = PyGet(grp, "classification");
                        string clsName = Py.Str(Py.Truthy(clsValue) ? clsValue : "");
                        object sysValue = PyGet(grp, "systems");
                        object systems = Py.Truthy(sysValue) ? sysValue : new JArr();
                        MEPSystemClassification? cls = EnumMember<MEPSystemClassification>(clsName);
                        if (cls == null)
                        {
                            foreach (object s in PyIter(systems))
                            {
                                object sn = PyGet(s, "name");
                                AddRow(results, stage, Py.Str(Py.Truthy(sn) ? sn : "?"), FAILED,
                                       Py.Fmt("unknown classification '{}'", clsName));
                            }
                            continue;
                        }
                        PipingSystemType donor;
                        if (!donors.TryGetValue((int)cls.Value, out donor))
                        {
                            foreach (object s in PyIter(systems))
                            {
                                object sn = PyGet(s, "name");
                                AddRow(results, stage, Py.Str(Py.Truthy(sn) ? sn : "?"), FAILED,
                                       Py.Fmt("no donor system type of classification {} in " +
                                              "model - load one from the template", clsName));
                            }
                            continue;
                        }
                        foreach (object s in PyIter(systems))
                        {
                            object nv = PyGet(s, "name");
                            string name = Py.Strip(Py.Str(Py.Truthy(nv) ? nv : ""));
                            if (name.Length == 0)
                            {
                                AddRow(results, stage, "(unnamed)", FAILED,
                                       "system entry with no name");
                                continue;
                            }
                            if (existing.ContainsKey(Key(name)))
                            {
                                AddRow(results, stage, name, SKIPPED);
                                continue;
                            }
                            try
                            {
                                ElementType newType = donor.Duplicate(name);
                                existing[Key(name)] = newType;
                                string detail = "";
                                object abbr = PyGet(s, "abbreviation");
                                if (Py.Truthy(abbr) && !SetAbbreviation(newType, Py.Str(abbr)))
                                    detail = "created, but the abbreviation could " +
                                             "not be set";
                                // Per-system "color": PipingSystemType exposes no
                                // clean line-colour API member; the view-template
                                // filter overrides are the primary colouring
                                // mechanism, so the config colour is left for those.
                                AddRow(results, stage, name, CREATED, detail);
                            }
                            catch (Exception ex)
                            {
                                AddRow(results, stage, name, FAILED, ex.Message);
                            }
                        }
                    }
                    t.Commit();
                }
                catch (Exception ex)
                {
                    t.RollBack();
                    AddRow(results, stage, "(stage)", FAILED, ex.Message);
                }
            }
        }

        // ---------------------------------------------------------------------------
        // stage 3 - view filters
        // ---------------------------------------------------------------------------
        private static readonly Dictionary<string, string> TEXT_FACTORIES = new Dictionary<string, string>
        {
            { "equals", "CreateEqualsRule" },
            { "not_equals", "CreateNotEqualsRule" },
            { "contains", "CreateContainsRule" },
            { "not_contains", "CreateNotContainsRule" },
            { "begins_with", "CreateBeginsWithRule" },
        };

        private static readonly Dictionary<string, string> NUM_FACTORIES = new Dictionary<string, string>
        {
            { "equals", "CreateEqualsRule" },
            { "greater", "CreateGreaterRule" },
            { "less", "CreateLessRule" },
        };

        /// <summary>
        /// ElementId for a rule's parameter string: BuiltInParameter member
        /// name first, else a project/shared parameter from the binding map.
        /// </summary>
        private static ElementId ParamId(Document doc, object pname)
        {
            BuiltInParameter? bip = EnumAttr<BuiltInParameter>(Py.Str(Py.Truthy(pname) ? pname : ""));
            if (bip != null)
                return new ElementId(bip.Value);
            try
            {
                DefinitionBindingMapIterator it = doc.ParameterBindings.ForwardIterator();
                while (it.MoveNext())
                {
                    Definition d = it.Key;
                    try
                    {
                        if (d != null && Key(d.Name) == Key(pname))
                        {
                            // Definition.Id: only an InternalDefinition has one (AttributeError -> next)
                            var internalDef = d as InternalDefinition;
                            if (internalDef == null)
                                continue;
                            return internalDef.Id;
                        }
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>
        /// Revit 2023+ removed the trailing caseSensitive bool from the
        /// string-rule factory methods; older builds require it.
        /// </summary>
        private static FilterRule TextRule(string facName, ElementId pid, string sval)
        {
#if REVIT2023_OR_GREATER
            switch (facName)
            {
                case "CreateEqualsRule": return ParameterFilterRuleFactory.CreateEqualsRule(pid, sval);
                case "CreateNotEqualsRule": return ParameterFilterRuleFactory.CreateNotEqualsRule(pid, sval);
                case "CreateContainsRule": return ParameterFilterRuleFactory.CreateContainsRule(pid, sval);
                case "CreateNotContainsRule": return ParameterFilterRuleFactory.CreateNotContainsRule(pid, sval);
                default: return ParameterFilterRuleFactory.CreateBeginsWithRule(pid, sval);
            }
#else
            switch (facName)
            {
                case "CreateEqualsRule": return ParameterFilterRuleFactory.CreateEqualsRule(pid, sval, false);
                case "CreateNotEqualsRule": return ParameterFilterRuleFactory.CreateNotEqualsRule(pid, sval, false);
                case "CreateContainsRule": return ParameterFilterRuleFactory.CreateContainsRule(pid, sval, false);
                case "CreateNotContainsRule": return ParameterFilterRuleFactory.CreateNotContainsRule(pid, sval, false);
                default: return ParameterFilterRuleFactory.CreateBeginsWithRule(pid, sval, false);
            }
#endif
        }

        private static FilterRule MakeRule(ElementId pid, object rule, object value)
        {
            string r = Key(rule);
            if (value is bool)
                throw new ValueError("boolean rule values are not supported");
            // isinstance(value, (int, float)): a JSON whole number beyond 32 bits
            // is a Python long, which is neither - it takes the text route below
            bool isInt = value is long l && l >= int.MinValue && l <= int.MaxValue;
            if (isInt || value is double)
            {
                string facName;
                if (!NUM_FACTORIES.TryGetValue(r, out facName))
                    throw new ValueError(Py.Fmt("rule '{}' is not supported for numbers", rule));
                if (isInt)
                {
                    int iv = (int)(long)value;
                    switch (facName)
                    {
                        case "CreateEqualsRule": return ParameterFilterRuleFactory.CreateEqualsRule(pid, iv);
                        case "CreateGreaterRule": return ParameterFilterRuleFactory.CreateGreaterRule(pid, iv);
                        default: return ParameterFilterRuleFactory.CreateLessRule(pid, iv);
                    }
                }
                double dv = (double)value;
                switch (facName)
                {
                    case "CreateEqualsRule": return ParameterFilterRuleFactory.CreateEqualsRule(pid, dv, 1e-6);
                    case "CreateGreaterRule": return ParameterFilterRuleFactory.CreateGreaterRule(pid, dv, 1e-6);
                    default: return ParameterFilterRuleFactory.CreateLessRule(pid, dv, 1e-6);
                }
            }
            string textFac;
            if (!TEXT_FACTORIES.TryGetValue(r, out textFac))
                throw new ValueError(Py.Fmt("rule '{}' is not supported for text", rule));
            return TextRule(textFac, pid, Py.Str(value));
        }

        public static void StageFilters(Document doc, JObj config, List<ResultRow> results)
        {
            string stage = "View filters";
            object entries = Py.Truthy(config.Get("filters")) ? config.Get("filters") : new JArr();
            var existing = new HashSet<string>();
            foreach (ParameterFilterElement f in new FilteredElementCollector(doc).OfClass(typeof(ParameterFilterElement)))
                existing.Add(Key(ElName(f)));
            using (var t = new Transaction(doc, Brand.Text("Project Setup - view filters")))
            {
                t.Start();
                try
                {
                    foreach (object e in PyIter(entries))
                    {
                        object nv = PyGet(e, "name");
                        string name = Py.Strip(Py.Str(Py.Truthy(nv) ? nv : ""));
                        if (name.Length == 0)
                        {
                            AddRow(results, stage, "(unnamed)", FAILED,
                                   "filter entry with no name");
                            continue;
                        }
                        if (existing.Contains(Key(name)))
                        {
                            AddRow(results, stage, name, SKIPPED);
                            continue;
                        }
                        try
                        {
                            var catIds = new List<ElementId>();
                            object cats = PyGet(e, "categories");
                            foreach (object cname in PyIter(Py.Truthy(cats) ? cats : new JArr()))
                            {
                                BuiltInCategory? bic = EnumAttr<BuiltInCategory>(Py.Str(cname));
                                if (bic == null)
                                    throw new ValueError(Py.Fmt("unknown category '{}'", cname));
                                catIds.Add(new ElementId(bic.Value));
                            }
                            if (catIds.Count == 0)
                                throw new ValueError("no categories given");
                            var rules = new List<FilterRule>();
                            object rls = PyGet(e, "rules");
                            foreach (object rl in PyIter(Py.Truthy(rls) ? rls : new JArr()))
                            {
                                ElementId pid = ParamId(doc, PyGet(rl, "parameter"));
                                if (pid == null)
                                    throw new ValueError(Py.Fmt("unknown parameter '{}'", PyGet(rl, "parameter")));
                                rules.Add(MakeRule(pid, PyGet(rl, "rule"), PyGet(rl, "value")));
                            }
                            if (rules.Count == 0)
                                throw new ValueError("no rules given");
                            // multiple rules AND together inside one
                            // ElementParameterFilter (kept consistent throughout)
                            ParameterFilterElement.Create(doc, name, catIds, new ElementParameterFilter(rules));
                            existing.Add(Key(name));
                            AddRow(results, stage, name, CREATED);
                        }
                        catch (Exception ex)
                        {
                            AddRow(results, stage, name, FAILED, ex.Message);
                        }
                    }
                    t.Commit();
                }
                catch (Exception ex)
                {
                    t.RollBack();
                    AddRow(results, stage, "(stage)", FAILED, ex.Message);
                }
            }
        }

        // ---------------------------------------------------------------------------
        // stage 4 - view templates (no create-blank API: scratch view ->
        // CreateViewTemplate -> rename -> delete the scratch)
        // ---------------------------------------------------------------------------
        private static ViewFamilyType FirstVft(Document doc, ViewFamily fam)
        {
            foreach (ViewFamilyType vft in new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)))
            {
                try
                {
                    if (vft.ViewFamily == fam)
                        return vft;
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return null;
        }

        /// <summary>
        /// The solid FillPatternElement by IsSolidFill - never by the
        /// localised name 'Solid fill'.
        /// </summary>
        private static ElementId SolidFillId(Document doc)
        {
            foreach (FillPatternElement fp in new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)))
            {
                try
                {
                    if (fp.GetFillPattern().IsSolidFill)
                        return fp.Id;
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return null;
        }

        private static void ApplyTemplateSettings(Document doc, View tmpl, object e,
                                                  Dictionary<string, ParameterFilterElement> filtersByName,
                                                  Dictionary<string, WorksetId> wsIds,
                                                  ElementId solidId, List<string> warnings)
        {
            if (Py.Truthy(PyGet(e, "scale")))
            {
                try
                {
                    tmpl.Scale = checked((int)PyInt(PySub(e, "scale")));
                }
                catch (Exception ex)
                {
                    warnings.Add(Py.Fmt("scale: {}", ex.Message));
                }
            }
            object dl = PyGet(e, "detail_level");
            if (Py.Truthy(dl))
            {
                ViewDetailLevel? m = EnumMember<ViewDetailLevel>(dl);
                if (m == null)
                    warnings.Add(Py.Fmt("unknown detail_level '{}'", dl));
                else
                {
                    try
                    {
                        tmpl.DetailLevel = m.Value;
                    }
                    catch (Exception ex)
                    {
                        warnings.Add(Py.Fmt("detail_level: {}", ex.Message));
                    }
                }
            }
            object disc = PyGet(e, "discipline");
            if (Py.Truthy(disc))
            {
                ViewDiscipline? m = EnumMember<ViewDiscipline>(disc);
                if (m == null)
                    warnings.Add(Py.Fmt("unknown discipline '{}'", disc));
                else
                {
                    try
                    {
                        tmpl.Discipline = m.Value;
                    }
                    catch (Exception ex)
                    {
                        warnings.Add(Py.Fmt("discipline: {}", ex.Message));
                    }
                }
            }

            object fes = PyGet(e, "filters");
            foreach (object fe in PyIter(Py.Truthy(fes) ? fes : new JArr()))
            {
                object fv = PyGet(fe, "filter");
                string fname = Py.Str(Py.Truthy(fv) ? fv : "");
                ParameterFilterElement pfe;
                if (!filtersByName.TryGetValue(Key(fname), out pfe))
                {
                    warnings.Add(Py.Fmt("filter '{}' not found", fname));
                    continue;
                }
                try
                {
                    try
                    {
                        tmpl.AddFilter(pfe.Id);
                    }
                    catch (Exception) { }   // already applied to this view
                    tmpl.SetFilterVisibility(pfe.Id, Py.Truthy(PyGet(fe, "visible", true)));
                    var ogs = new OverrideGraphicSettings();
                    if (Py.Truthy(PyGet(fe, "projection_line_color")))
                        ogs.SetProjectionLineColor(ToColor(PySub(fe, "projection_line_color")));
                    if (Py.Truthy(PyGet(fe, "cut_line_color")))
                        ogs.SetCutLineColor(ToColor(PySub(fe, "cut_line_color")));
                    if (Py.Truthy(PyGet(fe, "solid_fill_color")))
                    {
                        if (solidId != null)
                        {
                            ogs.SetSurfaceForegroundPatternId(solidId);
                            ogs.SetSurfaceForegroundPatternColor(ToColor(PySub(fe, "solid_fill_color")));
                        }
                        else
                            warnings.Add("no solid fill pattern in the model");
                    }
                    if (PyGet(fe, "halftone") != null)
                        ogs.SetHalftone(Py.Truthy(PyGet(fe, "halftone")));
                    tmpl.SetFilterOverrides(pfe.Id, ogs);
                }
                catch (Exception ex)
                {
                    warnings.Add(Py.Fmt("filter '{}': {}", fname, ex.Message));
                }
            }

            // "all_worksets_visible": every user workset in the model turned on
            // - the full-model companion of the per-workset isolation templates.
            if (Py.Truthy(PyGet(e, "all_worksets_visible")))
            {
                if (!doc.IsWorkshared)
                    warnings.Add("workset visibility skipped - model not " +
                                 "workshared");
                else
                {
                    foreach (string wkey in wsIds.Keys.ToList())
                    {
                        try
                        {
                            tmpl.SetWorksetVisibility(wsIds[wkey], WorksetVisibility.Visible);
                        }
                        catch (Exception ex)
                        {
                            warnings.Add(Py.Fmt("workset '{}': {}", wkey, ex.Message));
                        }
                    }
                }
            }

            // "solo_workset": ONLY this workset visible - every other user
            // workset in the model (not just config ones) is hidden. Used by the
            // dashboard-export flow's per-workset isolation templates.
            object solo = PyGet(e, "solo_workset");
            if (Py.Truthy(solo))
            {
                if (!doc.IsWorkshared)
                    warnings.Add("solo workset skipped - model not workshared");
                else if (!wsIds.ContainsKey(Key(solo)))
                    warnings.Add(Py.Fmt("workset '{}' not found", solo));
                else
                {
                    foreach (string wkey in wsIds.Keys.ToList())
                    {
                        WorksetVisibility vis = wkey == Key(solo) ? WorksetVisibility.Visible
                                                                  : WorksetVisibility.Hidden;
                        try
                        {
                            tmpl.SetWorksetVisibility(wsIds[wkey], vis);
                        }
                        catch (Exception ex)
                        {
                            warnings.Add(Py.Fmt("workset '{}': {}", wkey, ex.Message));
                        }
                    }
                }
            }

            object wsvValue = PyGet(e, "workset_visibility");
            object wsv = Py.Truthy(wsvValue) ? wsvValue : new JObj();
            if (Py.Truthy(wsv) && !doc.IsWorkshared)
                warnings.Add("workset visibility skipped - model not workshared");
            else if (Py.Truthy(wsv))
            {
                foreach (object wname in PyIter(wsv))
                {
                    WorksetId wid;
                    if (!wsIds.TryGetValue(Key(wname), out wid))
                    {
                        warnings.Add(Py.Fmt("workset '{}' not found", wname));
                        continue;
                    }
                    WorksetVisibility? m = EnumMember<WorksetVisibility>(PySub(wsv, wname));
                    if (m == null)
                    {
                        warnings.Add(Py.Fmt("unknown workset visibility '{}'", PySub(wsv, wname)));
                        continue;
                    }
                    try
                    {
                        tmpl.SetWorksetVisibility(wid, m.Value);
                    }
                    catch (Exception ex)
                    {
                        warnings.Add(Py.Fmt("workset '{}': {}", wname, ex.Message));
                    }
                }
            }
        }

        public static void StageViewTemplates(Document doc, JObj config, List<ResultRow> results)
        {
            string stage = "View templates";
            object entries = Py.Truthy(config.Get("view_templates")) ? config.Get("view_templates") : new JArr();

            var existing = new HashSet<string>();
            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)))
            {
                try
                {
                    if (v.IsTemplate)
                        existing.Add(Key(ElName(v)));
                }
                catch (Exception)
                {
                    continue;
                }
            }
            var filtersByName = new Dictionary<string, ParameterFilterElement>();
            foreach (ParameterFilterElement f in new FilteredElementCollector(doc).OfClass(typeof(ParameterFilterElement)))
                filtersByName[Key(ElName(f))] = f;
            var wsIds = new Dictionary<string, WorksetId>();
            if (doc.IsWorkshared)
            {
                foreach (Workset ws in new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset))
                    wsIds[Key(ws.Name)] = ws.Id;
            }
            ElementId solidId = SolidFillId(doc);

            using (var t = new Transaction(doc, Brand.Text("Project Setup - view templates")))
            {
                t.Start();
                try
                {
                    foreach (object e in PyIter(entries))
                    {
                        object nv = PyGet(e, "name");
                        string name = Py.Strip(Py.Str(Py.Truthy(nv) ? nv : ""));
                        if (name.Length == 0)
                        {
                            AddRow(results, stage, "(unnamed)", FAILED,
                                   "template entry with no name");
                            continue;
                        }
                        if (existing.Contains(Key(name)))
                        {
                            AddRow(results, stage, name, SKIPPED);
                            continue;
                        }
                        View scratch = null;
                        try
                        {
                            object bv = PyGet(e, "base_view_type");
                            string @base = Py.Str(Py.Truthy(bv) ? bv : "FloorPlan");
                            if (Key(@base) == "threed")
                            {
                                ViewFamilyType vft = FirstVft(doc, ViewFamily.ThreeDimensional);
                                if (vft == null)
                                    throw new ValueError("no 3D ViewFamilyType in model");
                                scratch = View3D.CreateIsometric(doc, vft.Id);
                            }
                            else
                            {
                                ViewFamilyType vft = FirstVft(doc, ViewFamily.FloorPlan);
                                Level lvl = null;
                                foreach (Level l in new FilteredElementCollector(doc).OfClass(typeof(Level)))
                                {
                                    lvl = l;
                                    break;
                                }
                                if (vft == null || lvl == null)
                                    throw new ValueError("no floor-plan ViewFamilyType or " +
                                                         "no Level in the model");
                                scratch = ViewPlan.Create(doc, vft.Id, lvl.Id);
                            }

                            View tmpl = scratch.CreateViewTemplate();
                            try
                            {
                                tmpl.Name = name;
                            }
                            catch (Exception)
                            {
                                // never leave an orphan auto-named template behind
                                try
                                {
                                    doc.Delete(tmpl.Id);
                                }
                                catch (Exception) { }
                                throw;
                            }

                            var warnings = new List<string>();
                            ApplyTemplateSettings(doc, tmpl, e, filtersByName, wsIds, solidId, warnings);

                            doc.Delete(scratch.Id);
                            scratch = null;
                            existing.Add(Key(name));
                            AddRow(results, stage, name, CREATED, string.Join("; ", warnings));
                        }
                        catch (Exception ex)
                        {
                            if (scratch != null)
                            {
                                try
                                {
                                    doc.Delete(scratch.Id);
                                }
                                catch (Exception) { }
                            }
                            AddRow(results, stage, name, FAILED, ex.Message);
                        }
                    }
                    t.Commit();
                }
                catch (Exception ex)
                {
                    t.RollBack();
                    AddRow(results, stage, "(stage)", FAILED, ex.Message);
                }
            }
        }

        /// <summary>
        /// Fixed run order: filters can reference system names; templates
        /// reference filters and worksets.
        /// </summary>
        public static readonly (string name, Action<Document, JObj, List<ResultRow>> fn)[] STAGES =
        {
            ("Worksets", StageWorksets),
            ("Piping systems", StagePipingSystems),
            ("View filters", StageFilters),
            ("View templates", StageViewTemplates),
        };
    }
}
