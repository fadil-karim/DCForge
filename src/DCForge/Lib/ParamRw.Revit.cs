using System;
using System.Collections.Generic;
using System.Numerics;
using Autodesk.Revit.DB;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// The Revit half of pymep_param_rw.py: reading a parameter the way
    /// Properties shows it and writing text back by storage type.
    /// </summary>
    public static partial class ParamRw
    {
        /// <summary>True for a Yes/No parameter (an Integer parameter whose data type is spec.bool).</summary>
        public static bool IsYesno(Parameter p)
        {
            Definition d = p.Definition;
            // "GetDataType" (2022+), then "GetSpecTypeId" (2021, still there in 2022)
            try
            {
                ForgeTypeId sp = d.GetDataType();
                if (sp != null && !string.IsNullOrEmpty(sp.TypeId))
                    return Py.In("spec.bool", sp.TypeId);
            }
            catch (Exception) { }
#if !REVIT2023_OR_GREATER
#pragma warning disable CS0618
            try
            {
                ForgeTypeId sp = d.GetSpecTypeId();
                if (sp != null && !string.IsNullOrEmpty(sp.TypeId))
                    return Py.In("spec.bool", sp.TypeId);
            }
            catch (Exception) { }
            try                                                 // <= 2020
            {
                return d.ParameterType.ToString() == "YesNo";
            }
            catch (Exception)
            {
                return false;
            }
#pragma warning restore CS0618
#else
            // <= 2020: Definition.ParameterType no longer exists - the Python's
            // attribute lookup failed there and it answered False
            return false;
#endif
        }

        /// <summary>The unit Properties shows a measured parameter in, or null.</summary>
        public static ForgeTypeId DisplayUnit(Parameter p)
        {
            try                                    // Revit 2021+
            {
                ForgeTypeId u = p.GetUnitTypeId();
                if (u != null && !string.IsNullOrEmpty(u.TypeId))
                    return u;
            }
            catch (Exception) { }
            // Revit <= 2020 (p.DisplayUnitType) does not exist in any year built here
            return null;
        }

        /// <summary>
        /// {name: {"storage": "String"/"Integer"/"Double"/"ElementId",
        /// "readonly": bool, "yesno": bool}} over the parameters of (a sample
        /// of) the elements. Writable on any element counts.
        /// </summary>
        public static Dictionary<string, ParamInfo> ParamCatalog(IList<Element> elements, int cap = PARAM_CAP)
        {
            var cat = new Dictionary<string, ParamInfo>();
            foreach (Element el in Py.Slice(new List<Element>(elements), 0, cap))
            {
                ParameterSet @params;
                try
                {
                    @params = el.Parameters;
                }
                catch (Exception)
                {
                    continue;
                }
                foreach (Parameter p in @params)
                {
                    string name, st;
                    try
                    {
                        name = U(p.Definition.Name);
                        st = StorageName(p.StorageType.ToString());
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    if (st == "None" || string.IsNullOrEmpty(name))
                        continue;
                    ParamInfo info;
                    if (!cat.TryGetValue(name, out info))
                    {
                        cat[name] = new ParamInfo(st, p.IsReadOnly, st == "Integer" && IsYesno(p));
                    }
                    else if (info.Readonly && !p.IsReadOnly)
                    {
                        info.Readonly = false;
                    }
                }
            }
            return cat;
        }

        /// <summary>
        /// An element's name - also for family symbols, whose Name property
        /// IronPython sometimes cannot reach directly.
        /// </summary>
        public static string ElementName(Element el)
        {
            if (el == null)
                return "";
            try
            {
                // el.Name raised AttributeError under IronPython on types, rooms, spaces and areas (a
                // setter-only Name): those names come from the type-name parameters or are "" - kept as pyMEP behaved.
                return U(RevitUtil.IpyName(el));
            }
            catch (Exception) { }
            foreach (BuiltInParameter bip in new[] { BuiltInParameter.SYMBOL_NAME_PARAM, BuiltInParameter.ALL_MODEL_TYPE_NAME })
            {
                try
                {
                    Parameter p = el.get_Parameter(bip);
                    if (p != null && p.HasValue)
                    {
                        string s = p.AsString();
                        return U(!string.IsNullOrEmpty(s) ? s : "");
                    }
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return "";
        }

        /// <summary>A parameter's value as Properties shows it.</summary>
        public static string AsText(Parameter p, Document doc)
        {
            try
            {
                if (!p.HasValue)
                    return "";
                string st = StorageName(p.StorageType.ToString());
                if (st == "String")
                {
                    string s = p.AsString();
                    return U(!string.IsNullOrEmpty(s) ? s : "");
                }
                if (st == "Integer")
                {
                    string vs = p.AsValueString();
                    return !string.IsNullOrEmpty(vs) ? U(vs) : U(p.AsInteger());
                }
                if (st == "Double")
                {
                    string vs = p.AsValueString();
                    return !string.IsNullOrEmpty(vs) ? U(vs) : U(p.AsDouble());
                }
                if (st == "ElementId")
                {
                    ElementId eid = p.AsElementId();
                    if (eid == null || RevitUtil.IdValue(eid) < 0)
                        return "";
                    Element @ref = doc.GetElement(eid);
                    return @ref != null ? ElementName(@ref) : U(RevitUtil.IdValue(eid));
                }
            }
            catch (Exception) { }
            return "";
        }

        /// <summary>(ok, why) after writing text into p according to its storage type.</summary>
        public static (bool ok, string why) WriteParam(Parameter p, IParamInfo info, object text)
        {
            string st = info.Storage;
            string t = U(text);
            try
            {
                if (st == "String")
                    return p.Set(t) ? (true, "") : (false, "Set refused");
                if (st == "Integer")
                {
                    bool ok;
                    BigInteger? v;
                    string why;
                    if (info.Yesno)
                    {
                        var yn = CsvParams.ToYesno(t);
                        ok = yn.ok; v = yn.value; why = yn.why;
                    }
                    else
                    {
                        var ti = CsvParams.ToInteger(t);
                        ok = ti.ok; v = ti.value; why = ti.why;
                    }
                    if (!ok)
                        return (false, why);
                    // int(v) past Int32 is a long, and IronPython hands a long to Set(double): Revit refuses
                    // that on an Integer parameter ("Set refused") - kept as pyMEP behaved. A long past the
                    // double range raised OverflowError in that conversion.
                    if (v.Value < int.MinValue || v.Value > int.MaxValue)
                    {
                        double d = (double)v.Value;
                        if (double.IsInfinity(d))
                            throw new OverflowException("Value was either too large or too small for a Double.");
                        return p.Set(d) ? (true, "") : (false, "Set refused");
                    }
                    return p.Set((int)v.Value) ? (true, "") : (false, "Set refused");
                }
                if (st == "Double")
                {
                    try
                    {
                        if (p.SetValueString(t))      // parsed in the project's units
                            return (true, "");
                    }
                    catch (Exception) { }
                    double? n = CsvParams.ToNumber(t);
                    if (n == null)
                        return (false, "not a number");
                    double v = n.Value;
                    ForgeTypeId unit = DisplayUnit(p);
                    if (unit != null)
                        v = UnitUtils.ConvertToInternalUnits(v, unit);
                    return p.Set(v) ? (true, "") : (false, "Set refused");
                }
            }
            catch (Exception ex)
            {
                return (false, U(ex.Message));
            }
            return (false, Py.Fmt("parameter type {0} cannot be set from text", st));
        }
    }
}
