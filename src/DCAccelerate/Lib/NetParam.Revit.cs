using System;
using System.Collections.Generic;
using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_net_param.py (the names live in
    // src/DCAccelerate.Core/Lib/NetParam.cs).
    public static partial class NetParam
    {
        /// <summary>(definition, binding) already in the project for PARAM_NAME.</summary>
        public static (Definition definition, Binding binding) FindBinding(Document doc)
        {
            try
            {
                DefinitionBindingMapIterator it = doc.ParameterBindings.ForwardIterator();
                it.Reset();
                while (it.MoveNext())
                {
                    try
                    {
                        if (it.Key.Name == PARAM_NAME)
                            return (it.Key, (Binding)it.Current);
                    }
                    catch (Exception) { continue; }
                }
            }
            catch (Exception) { }
            return (null, null);
        }

        public static CategorySet CategorySet(Document doc)
        {
            Autodesk.Revit.ApplicationServices.Application app = doc.Application;
            CategorySet cats = app.Create.NewCategorySet();
            foreach (string name in CATS)
            {
                try
                {
                    var bic = (BuiltInCategory)Enum.Parse(typeof(BuiltInCategory), name);
                    Category cat = doc.Settings.Categories.get_Item(bic);
                    if (cat != null)
                        cats.Insert(cat);
                }
                catch (Exception) { continue; }
            }
            return cats;
        }

        /// <summary>
        /// The shared-parameter definition, from a throwaway shared-param
        /// file carrying our fixed GUID. Restores the user's shared-parameter
        /// file path afterwards.
        /// </summary>
        public static Definition ExternalDefinition(Document doc)
        {
            Autodesk.Revit.ApplicationServices.Application app = doc.Application;
            string prev = null;
            try
            {
                prev = app.SharedParametersFilename;
            }
            catch (Exception) { }
            string path = MkSTemp(".txt", "pymep_shared_");
            try
            {
                app.SharedParametersFilename = path;
                DefinitionFile spf = app.OpenSharedParameterFile();
                if (spf == null) return null;
                DefinitionGroup group = null;
                try
                {
                    group = spf.Groups.get_Item("pyMEP");
                }
                catch (Exception) { group = null; }
                if (group == null)
                    group = spf.Groups.Create("pyMEP");
                ExternalDefinitionCreationOptions opts;
                try
                {
                    opts = new ExternalDefinitionCreationOptions(
                        PARAM_NAME, SpecTypeId.String.Text);
                }
                catch (Exception)
                {
#if REVIT2023_OR_GREATER
                    // ParameterType left the API in 2023: there the Python's fallback import fails and the error surfaces
                    throw;
#else
#pragma warning disable CS0618
                    opts = new ExternalDefinitionCreationOptions(
                        PARAM_NAME, ParameterType.Text);
#pragma warning restore CS0618
#endif
                }
                opts.GUID = new Guid(PARAM_GUID);
                return group.Definitions.Create(opts);
            }
            finally
            {
                try
                {
                    if (prev != null)
                        app.SharedParametersFilename = prev;
                }
                catch (Exception) { }
                try
                {
                    File.Delete(path);
                }
                catch (Exception) { }
            }
        }

        /// <summary>
        /// Bind PARAM_NAME to the pipe/fitting/node categories as an
        /// instance parameter under Identity Data (extending an existing
        /// binding with any missing category). True when the parameter is
        /// usable afterwards; never raises into a modelling run.
        /// </summary>
        public static bool EnsureNetworkParam(Document doc)
        {
            try
            {
                Autodesk.Revit.ApplicationServices.Application app = doc.Application;
                (Definition have, Binding binding) = FindBinding(doc);
                CategorySet want = CategorySet(doc);
                if (have != null && binding != null)
                {
                    bool missing = false;
                    try
                    {
                        foreach (Category c in want)
                        {
                            if (!((ElementBinding)binding).Categories.Contains(c))
                            {
                                missing = true;
                                break;
                            }
                        }
                    }
                    catch (Exception) { missing = false; }
                    if (!missing)
                        return true;
                    try
                    {
                        foreach (Category c in ((ElementBinding)binding).Categories)
                            want.Insert(c);
                    }
                    catch (Exception) { }
                }
                InstanceBinding ib = app.Create.NewInstanceBinding(want);
                var t = new Transaction(doc, Brand.Text("Bind pyMEP_Network parameter"));
                t.Start();
                try
                {
                    bool ok = false;
                    if (have != null)
                    {
                        try
                        {
                            ok = doc.ParameterBindings.ReInsert(have, ib);
                        }
                        catch (Exception) { ok = false; }
                    }
                    if (!ok)
                    {
                        Definition edef = have != null
                            ? have : ExternalDefinition(doc);
                        if (edef == null)
                        {
                            t.RollBack();
                            return false;
                        }
                        try
                        {
                            ok = doc.ParameterBindings.Insert(
                                edef, ib, GroupTypeId.IdentityData);
                        }
                        catch (Exception)
                        {
#if REVIT2025_OR_GREATER
                            // BuiltInParameterGroup left the API in 2025: there the Python's fallback import fails too
                            throw;
#else
#pragma warning disable CS0618
                            ok = doc.ParameterBindings.Insert(
                                edef, ib, BuiltInParameterGroup.PG_IDENTITY_DATA);
#pragma warning restore CS0618
#endif
                        }
                    }
                    t.Commit();
                    return ok;
                }
                catch (Exception)
                {
                    try
                    {
                        t.RollBack();
                    }
                    catch (Exception) { }
                    return false;
                }
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// Write <paramref name="network"/> into PARAM_NAME on every element
        /// that carries it (null entries and paramless elements are skipped
        /// silently). Returns how many were stamped. txn = false when the
        /// caller already holds an open transaction.
        /// </summary>
        public static int StampNetwork(Document doc, IEnumerable<Element> elements, string network, bool txn = true)
        {
            var els = new List<Element>();
            foreach (Element e in elements)
                if (e != null) els.Add(e);
            network = Py.Strip(network ?? "");
            if (els.Count == 0 || network.Length == 0)
                return 0;
            Transaction t = null;
            if (txn)
            {
                t = new Transaction(doc, Brand.Text("Stamp network name"));
                t.Start();
            }
            int n = 0;
            try
            {
                foreach (Element e in els)
                {
                    try
                    {
                        Parameter p = e.LookupParameter(PARAM_NAME);
                        if (p != null && !p.IsReadOnly)
                        {
                            p.Set(network);
                            n += 1;
                        }
                    }
                    catch (Exception) { continue; }
                }
                if (t != null)
                    t.Commit();
            }
            catch (Exception)
            {
                if (t != null)
                {
                    try
                    {
                        t.RollBack();
                    }
                    catch (Exception) { }
                }
                return 0;
            }
            return n;
        }

        // p.ConnectorManager: the elements that have one of their own (a family instance does not: the Python skips it)
        private static ConnectorManager OwnConnectorManager(Element p)
        {
            var curve = p as MEPCurve;
            if (curve != null) return curve.ConnectorManager;
            var system = p as MEPSystem;
            if (system != null) return system.ConnectorManager;
#if REVIT2026_OR_GREATER
            var analytical = p as Autodesk.Revit.DB.Structure.AnalyticalElement;
            if (analytical != null) return analytical.ConnectorManager;
#endif
            return ((FabricationPart)p).ConnectorManager;
        }

        /// <summary>
        /// The family instances hanging off these pipes' connectors - the
        /// couplings/reducers/tees Revit inserted on its own, so a stamp
        /// covers them too.
        /// </summary>
        public static List<FamilyInstance> WithConnectedFittings(IEnumerable<Element> pipes)
        {
            var res = new List<FamilyInstance>();
            var seen = new HashSet<long>();
            foreach (Element p in pipes)
            {
                if (p == null)
                    continue;
                ConnectorSet conns;
                try
                {
                    conns = OwnConnectorManager(p).Connectors;
                }
                catch (Exception) { continue; }
                foreach (Connector c in conns)
                {
                    try
                    {
                        foreach (Connector r in c.AllRefs)
                        {
                            var o = r.Owner as FamilyInstance;
                            if (o != null)
                            {
                                long key = RevitUtil.IdValue(o.Id);
                                if (!seen.Contains(key))
                                {
                                    seen.Add(key);
                                    res.Add(o);
                                }
                            }
                        }
                    }
                    catch (Exception) { continue; }
                }
            }
            return res;
        }

        /// <summary>A node's network name IS its type name.</summary>
        public static string NodeNetworkName(Element node)
        {
            try
            {
                return RevitUtil.SafeName(((FamilyInstance)node).Symbol);
            }
            catch (Exception) { return ""; }
        }

        /// <summary>The element's stamped network name, '' when none.</summary>
        public static string NetworkValue(Element el)
        {
            try
            {
                Parameter p = el.LookupParameter(PARAM_NAME);
                if (p != null && p.HasValue)
                    return Py.Strip(p.AsString() ?? "");
            }
            catch (Exception) { }
            return "";
        }

        /// <summary>
        /// {network: [elements]} over every pipe / fitting / instance whose
        /// PARAM_NAME carries a non-empty value - the model-side network map
        /// the dashboard reads.
        /// </summary>
        public static Dictionary<string, List<Element>> CollectByNetwork(Document doc)
        {
            var res = new Dictionary<string, List<Element>>();
            foreach (Type cls in new[] { typeof(Pipe), typeof(FamilyInstance) })
            {
                foreach (Element e in new FilteredElementCollector(doc).OfClass(cls))
                {
                    try
                    {
                        Parameter p = e.LookupParameter(PARAM_NAME);
                        if (p == null || !p.HasValue)
                            continue;
                        string v = Py.Strip(p.AsString() ?? "");
                        if (v.Length > 0)
                            Py.SetDefault(res, v, new List<Element>()).Add(e);
                    }
                    catch (Exception) { continue; }
                }
            }
            return res;
        }
    }
}
