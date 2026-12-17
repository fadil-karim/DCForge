using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// COBie / Uniclass - the Revit-bound half shared by the two COBie
    /// buttons (port of lib/pymep_cobie_revit.py): facts about an element,
    /// the parameter a name resolves to on it (instance first, then type),
    /// reading and writing values, binding missing shared parameters. The
    /// pure tail (Uniclass CSV tables, CSV reports) is in
    /// src/DCAccelerate.Core/Lib/CobieRevit.cs.
    ///
    /// Revit 2022-2027 all have the ForgeTypeId API (SpecTypeId /
    /// GroupTypeId), which is the branch pyMEP took whenever it was present;
    /// its ParameterType / BuiltInParameterGroup fallback only ran on Revit
    /// 2021 and older, which DCAccelerate does not build for.
    /// </summary>
    public static partial class CobieRevit
    {
        /// <summary>A parameter to bind: its name, 'instance' / 'type', 'text' / 'yesno'.</summary>
        public sealed class ParamSpec
        {
            public string Name;
            public string Kind;
            public string Type;

            public ParamSpec(string name, string kind, string type)
            {
                Name = name;
                Kind = kind;
                Type = type;
            }
        }

        private static readonly string[] SYSTEM_BIPS =
        {
            "RBS_PIPING_SYSTEM_TYPE_PARAM", "RBS_DUCT_SYSTEM_TYPE_PARAM",
            "RBS_SYSTEM_NAME_PARAM", "RBS_SYSTEM_CLASSIFICATION_PARAM",
        };

        private static readonly string[] LEVEL_BIPS =
        {
            "FAMILY_LEVEL_PARAM", "RBS_START_LEVEL_PARAM", "LEVEL_PARAM",
            "SCHEDULE_LEVEL_PARAM", "INSTANCE_REFERENCE_LEVEL_PARAM",
        };

        private static ForgeTypeId IDENTITY_GROUP { get { return GroupTypeId.IdentityData; } }

        // -----------------------------------------------------------------
        // what is in the document
        // -----------------------------------------------------------------

        /// <summary>
        /// {name: Category} of the model categories that have elements in
        /// the document and can carry bound parameters.
        /// </summary>
        public static Dictionary<string, Category> ModelCategories(Document doc)
        {
            var res = new Dictionary<string, Category>(StringComparer.Ordinal);
            foreach (Element el in new FilteredElementCollector(doc).WhereElementIsNotElementType())
            {
                Category cat;
                string name;
                try
                {
                    cat = el.Category;
                    if (cat == null || cat.CategoryType != CategoryType.Model || !cat.AllowsBoundParameters)
                        continue;
                    name = Text(cat.Name);
                }
                catch (Exception)
                {
                    continue;
                }
                if (name.Length > 0 && !res.ContainsKey(name)) res[name] = cat;
            }
            return res;
        }

        private static Dictionary<string, (Definition Definition, Binding Binding)> Bindings(Document doc)
        {
            var res = new Dictionary<string, (Definition Definition, Binding Binding)>(StringComparer.Ordinal);
            try
            {
                DefinitionBindingMapIterator it = doc.ParameterBindings.ForwardIterator();
                it.Reset();
                while (it.MoveNext())
                {
                    try
                    {
                        res[Text(it.Key.Name)] = (it.Key, (Binding)it.Current);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
            catch (Exception)
            {
            }
            return res;
        }

        public static HashSet<string> BoundParameterNames(Document doc)
        {
            return new HashSet<string>(Bindings(doc).Keys, StringComparer.Ordinal);
        }

        /// <summary>
        /// The model elements the rules run over. categoryNames: names to
        /// keep, or null for every model category.
        /// </summary>
        public static List<Element> ElementsInScope(Document doc, UIDocument uidoc, string scope,
                                                    IEnumerable<string> categoryNames)
        {
            List<Element> pool;
            if (scope == Cobie.SCOPE_SELECTION)
                pool = uidoc.Selection.GetElementIds().Select(i => doc.GetElement(i)).ToList();
            else if (scope == Cobie.SCOPE_VIEW)
                pool = new FilteredElementCollector(doc, doc.ActiveView.Id).WhereElementIsNotElementType().ToList();
            else
                pool = new FilteredElementCollector(doc).WhereElementIsNotElementType().ToList();
            HashSet<string> wanted = null;
            if (categoryNames != null)
                wanted = new HashSet<string>(categoryNames.Select(c => Text(c).ToLowerInvariant()), StringComparer.Ordinal);
            var res = new List<Element>();
            foreach (Element el in pool)
            {
                if (el == null || el is ElementType) continue;
                try
                {
                    Category cat = el.Category;
                    if (cat == null || cat.CategoryType != CategoryType.Model) continue;
                    if (wanted != null && !wanted.Contains(Text(cat.Name).ToLowerInvariant())) continue;
                }
                catch (Exception)
                {
                    continue;
                }
                res.Add(el);
            }
            return res;
        }

        // -----------------------------------------------------------------
        // facts and parameters
        // -----------------------------------------------------------------

        private static string ParamText(Element el, BuiltInParameter bip)
        {
            try
            {
                Parameter p = el.get_Parameter(bip);
                if (p == null || !p.HasValue) return "";
                string s;
                try
                {
                    s = p.AsValueString();
                }
                catch (Exception)
                {
                    s = null;
                }
                if (string.IsNullOrEmpty(s))
                {
                    try
                    {
                        s = p.AsString();
                    }
                    catch (Exception)
                    {
                        s = null;
                    }
                }
                return Text(s);
            }
            catch (Exception)
            {
                return "";
            }
        }

        private static string FirstText(Element el, IEnumerable<string> bipNames)
        {
            foreach (string n in bipNames)
            {
                // getattr(BuiltInParameter, n, None): a name this Revit does not have is skipped
                BuiltInParameter bip;
                if (!Enum.TryParse(n, false, out bip)) continue;
                string s = ParamText(el, bip);
                if (s.Length > 0) return s;
            }
            return "";
        }

        public static Element TypeOf(Document doc, Element el)
        {
            try
            {
                ElementId tid = el.GetTypeId();
                if (tid == null || tid == ElementId.InvalidElementId) return null;
                return doc.GetElement(tid);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>{category, family, type, system, level, mark, id} for the rules.</summary>
        public static JObj ElementFacts(Document doc, Element el)
        {
            string cat;
            try
            {
                cat = el.Category != null ? Text(el.Category.Name) : "";
            }
            catch (Exception)
            {
                cat = "";
            }
            Element t = TypeOf(doc, el);
            string family;
            try
            {
                var fi = el as FamilyInstance;
                if (fi != null)
                    family = Text(RevitUtil.SafeName(fi.Symbol.Family));
                else if (t != null)
                    family = Text((t as ElementType)?.FamilyName ?? "");   // getattr(t, "FamilyName", u"")
                else
                    family = "";
            }
            catch (Exception)
            {
                family = "";
            }
            string typeName = "";
            if (t != null)
            {
                try
                {
                    typeName = Text(RevitUtil.SafeName(t));
                }
                catch (Exception)
                {
                    typeName = "";
                }
            }
            return new JObj
            {
                { "category", cat },
                { "family", family },
                { "type", typeName },
                { "system", FirstText(el, SYSTEM_BIPS) },
                { "level", FirstText(el, LEVEL_BIPS) },
                { "mark", ParamText(el, BuiltInParameter.ALL_MODEL_MARK) },
                { "id", RevitUtil.IdValue(el.Id) },
            };
        }

        /// <summary>
        /// (where, Parameter, holder): where is 'instance' or 'type' for a
        /// writable parameter, 'readonly' when it exists but cannot be set,
        /// null when the element has no such parameter anywhere.
        /// </summary>
        public static (string Where, Parameter Param, Element Holder) FindParam(Document doc, Element el, string name)
        {
            Parameter p;
            try
            {
                p = el.LookupParameter(name);
            }
            catch (Exception)
            {
                p = null;
            }
            if (p != null && !p.IsReadOnly) return ("instance", p, el);
            Parameter ro = p;
            Element t = TypeOf(doc, el);
            if (t != null)
            {
                Parameter tp;
                try
                {
                    tp = t.LookupParameter(name);
                }
                catch (Exception)
                {
                    tp = null;
                }
                if (tp != null && !tp.IsReadOnly) return ("type", tp, t);
                if (tp != null && ro == null) ro = tp;
            }
            if (ro != null) return ("readonly", ro, el);
            return (null, null, null);
        }

        /// <summary>
        /// The parameter a name resolves to for READING (instance first,
        /// then type), read-only or not; null when absent.
        /// </summary>
        public static Parameter ReadParam(Document doc, Element el, string name)
        {
            return FindParam(doc, el, name).Param;
        }

        public static string CurrentText(Parameter param)
        {
            try
            {
                StorageType st = param.StorageType;
                if (st == StorageType.String) return Text(param.AsString());
                if (st == StorageType.Integer) return param.HasValue ? Py.Fmt("{0}", param.AsInteger()) : "";
                if (st == StorageType.Double) return param.HasValue ? Py.Fmt("{0}", param.AsDouble()) : "";
                return Text(param.AsValueString());
            }
            catch (Exception)
            {
                return "";
            }
        }

        /// <summary>
        /// The rule's value as it will compare with CurrentText: yes / no
        /// becomes 1 / 0 for an integer parameter.
        /// </summary>
        public static string WantedText(Parameter param, string value)
        {
            StorageType st;
            try
            {
                st = param.StorageType;
            }
            catch (Exception)
            {
                return value;
            }
            if (st == StorageType.Integer)
            {
                int? yn = Cobie.ToYesno(value);
                if (yn != null) return Py.Fmt("{0}", yn.Value);
                try
                {
                    return new BigInteger(IntOfFloat(value)).ToString(Py.Inv);
                }
                catch (Exception)
                {
                    return value;
                }
            }
            if (st == StorageType.Double)
            {
                try
                {
                    return Py.Fmt("{0}", Py.Float(value));
                }
                catch (Exception)
                {
                    return value;
                }
            }
            return value;
        }

        /// <summary>
        /// int(float(value)) as a whole-valued double: ValueError for text that
        /// is no number, OverflowError (here an OverflowException) for inf / nan.
        /// </summary>
        private static double IntOfFloat(string value)
        {
            double f = Py.Float(value);
            if (double.IsNaN(f) || double.IsInfinity(f))
                throw new OverflowException("cannot convert float infinity or NaN to integer");
            return Math.Truncate(f);
        }

        /// <summary>(ok, detail) - the value into the parameter by storage type.</summary>
        public static (bool Ok, string Detail) WriteText(Parameter param, string value)
        {
            try
            {
                StorageType st = param.StorageType;
                if (st == StorageType.String)
                    return (param.Set(Py.Fmt("{0}", value)), "");
                if (st == StorageType.Integer)
                {
                    int? yn = Cobie.ToYesno(value);
                    double n;
                    if (yn != null)
                    {
                        n = yn.Value;
                    }
                    else
                    {
                        try
                        {
                            n = IntOfFloat(value);
                        }
                        catch (Exception)
                        {
                            return (false, Py.Fmt("'{0}' is not yes/no or a number", value));
                        }
                    }
                    // an Integer parameter holds 32 bits
                    if (n > int.MaxValue)
                        return (false, Py.Fmt("'{0}' is too large for an Integer parameter", value));
                    if (n < int.MinValue)
                        return (false, Py.Fmt("'{0}' is too small for an Integer parameter", value));
                    return (param.Set((int)n), "");
                }
                if (st == StorageType.Double)
                {
                    double d;
                    try
                    {
                        d = Py.Float(value);
                    }
                    catch (Exception)
                    {
                        return (false, Py.Fmt("'{0}' is not a number", value));
                    }
                    return (param.Set(d), "");
                }
                return (false, "parameter holds an element id");
            }
            catch (Exception ex)
            {
                return (false, Py.Fmt("{0}", ex.Message));
            }
        }

        // -----------------------------------------------------------------
        // binding shared parameters
        // -----------------------------------------------------------------

        private static ExternalDefinitionCreationOptions CreationOptions(string name, string ptype)
        {
            ExternalDefinitionCreationOptions opts;
            try
            {
                ForgeTypeId spec = ptype == "text" ? SpecTypeId.String.Text : SpecTypeId.Boolean.YesNo;
                opts = new ExternalDefinitionCreationOptions(name, spec);
            }
            catch (Exception)
            {
                opts = null;
            }
            // the ParameterType fallback of pyMEP only ran on Revit 2021 and older
            if (opts == null) throw new RuntimeError("no way to describe a shared parameter on this Revit");
            try
            {
                opts.GUID = new Guid(Cobie.ParamGuid(name));
            }
            catch (Exception)
            {
            }
            try
            {
                opts.UserModifiable = true;
                opts.Visible = true;
            }
            catch (Exception)
            {
            }
            return opts;
        }

        /// <summary>
        /// The tool's own shared parameter file beside the settings; the
        /// user's file is put back afterwards (by EnsureParameters).
        /// </summary>
        private static (DefinitionFile DefFile, string Previous) SharedFile(Application app)
        {
            string @base = Environment.GetEnvironmentVariable("APPDATA");
            if (string.IsNullOrEmpty(@base))
                @base = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string folder = Path.Combine(@base, Brand.DataFolderName);
            if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, SPF_NAME);
            if (!File.Exists(path)) PyFile.Write(path, "");
            string previous;
            try
            {
                previous = app.SharedParametersFilename;
            }
            catch (Exception)
            {
                previous = null;
            }
            app.SharedParametersFilename = path;
            DefinitionFile deffile = app.OpenSharedParameterFile();
            if (deffile == null) throw new RuntimeError(Py.Fmt("Revit could not open {0}", path));
            return (deffile, previous);
        }

        /// <summary>
        /// Bind every spec {name, kind, type} that is not yet bound in the
        /// document to the given Category objects; extend the categories of
        /// one that is. Call inside an open Transaction. Returns rows
        /// (name, status, detail) with status created / extended / exists /
        /// FAILED.
        /// </summary>
        public static List<(string Name, string Status, string Detail)> EnsureParameters(
            Document doc, IList<ParamSpec> specs, IEnumerable<Category> categories)
        {
            var rows = new List<(string Name, string Status, string Detail)>();
            Application app = doc.Application;
            CategorySet cats = app.Create.NewCategorySet();
            var usable = new List<Category>();
            foreach (Category cat in categories ?? Enumerable.Empty<Category>())
            {
                try
                {
                    if (cat != null && cat.AllowsBoundParameters)
                    {
                        cats.Insert(cat);
                        usable.Add(cat);
                    }
                }
                catch (Exception)
                {
                }
            }
            if (usable.Count == 0)
                return specs.Select(s => (s.Name, "FAILED", "no bindable category to bind to")).ToList();
            var existing = Bindings(doc);
            DefinitionFile deffile = null;
            string previous = null;
            if (specs.Any(s => !existing.ContainsKey(s.Name)))
            {
                try
                {
                    var sf = SharedFile(app);
                    deffile = sf.DefFile;
                    previous = sf.Previous;
                }
                catch (Exception ex)
                {
                    foreach (ParamSpec s in specs)
                    {
                        if (existing.ContainsKey(s.Name))
                            rows.Add((s.Name, "exists", "already bound"));
                        else
                            rows.Add((s.Name, "FAILED", Py.Fmt("shared parameter file: {0}", ex.Message)));
                    }
                    return rows;
                }
            }
            try
            {
                DefinitionGroup group = null;
                if (deffile != null)
                {
                    try
                    {
                        group = deffile.Groups.get_Item(Cobie.PARAM_GROUP);
                    }
                    catch (Exception)
                    {
                        group = null;
                    }
                    if (group == null) group = deffile.Groups.Create(Cobie.PARAM_GROUP);
                }
                foreach (ParamSpec spec in specs)
                {
                    string name = spec.Name;
                    if (existing.ContainsKey(name))
                    {
                        var (definition, binding) = existing[name];
                        try
                        {
                            // binding.Categories: an InstanceBinding / TypeBinding
                            CategorySet have = ((ElementBinding)binding).Categories;
                            int added = 0;
                            foreach (Category cat in usable)
                            {
                                if (!have.Contains(cat))
                                {
                                    have.Insert(cat);
                                    added += 1;
                                }
                            }
                            if (added > 0)
                            {
                                bool ok = doc.ParameterBindings.ReInsert(definition, binding, IDENTITY_GROUP);
                                rows.Add((name, ok ? "extended" : "FAILED", Py.Fmt("{0} more category(ies)", added)));
                            }
                            else
                            {
                                rows.Add((name, "exists", "already bound"));
                            }
                        }
                        catch (Exception ex)
                        {
                            rows.Add((name, "exists", Py.Fmt("binding not extended: {0}", ex.Message)));
                        }
                        continue;
                    }
                    try
                    {
                        Definition ext;
                        try
                        {
                            ext = group.Definitions.get_Item(name);
                        }
                        catch (Exception)
                        {
                            ext = null;
                        }
                        if (ext == null) ext = group.Definitions.Create(CreationOptions(name, spec.Type));
                        Binding binding;
                        if (spec.Kind == "instance")
                            binding = app.Create.NewInstanceBinding(cats);
                        else
                            binding = app.Create.NewTypeBinding(cats);
                        bool ok = doc.ParameterBindings.Insert(ext, binding, IDENTITY_GROUP);
                        rows.Add((name, ok ? "created" : "FAILED", Py.Fmt("{0} {1}", spec.Kind, spec.Type)));
                    }
                    catch (Exception ex)
                    {
                        rows.Add((name, "FAILED", Py.Fmt("{0}", ex.Message)));
                    }
                }
            }
            finally
            {
                if (!string.IsNullOrEmpty(previous))
                {
                    try
                    {
                        app.SharedParametersFilename = previous;
                    }
                    catch (Exception)
                    {
                    }
                }
            }
            return rows;
        }
    }
}
