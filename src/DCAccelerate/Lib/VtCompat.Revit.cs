using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The Revit half of pymep_vt_compat: ids, enum name/id maps, filter-rule
    /// construction and pattern lookups. The Python probed the API with
    /// try/except / hasattr; here each Revit year compiles the branch it has.
    /// </summary>
    public static partial class VtCompat
    {
        public static long IdValue(ElementId eid)
        {
            return RevitUtil.IdValue(eid);          // .Value (2024+) / .IntegerValue
        }

        public static ElementId MakeId(long value)
        {
            return RevitUtil.MakeId(value);         // ElementId(Int64) 2024+, ElementId(int) before
        }

        /// <summary>(VersionNumber, VersionBuild) of the running Revit; ("", "") when unreadable.</summary>
        public static (string version, string build) RevitVersion(Document doc)
        {
            try
            {
                var app = doc.Application;
                return (app.VersionNumber, app.VersionBuild);
            }
            catch (Exception)
            {
                return ("", "");
            }
        }

        // ---------------------------------------------------------------
        // enum name <-> id maps, built once from the running API
        // ---------------------------------------------------------------
        private static Dictionary<string, long> _BIC_BY_NAME;
        private static Dictionary<long, string> _BIC_BY_ID;
        private static Dictionary<string, long> _BIP_BY_NAME;
        private static Dictionary<long, string> _BIP_BY_ID;

        public static (Dictionary<string, long> byName, Dictionary<long, string> byId) BicMaps()
        {
            if (_BIC_BY_NAME == null)
            {
                var m = EnumMaps(typeof(BuiltInCategory));
                _BIC_BY_ID = m.byId;
                _BIC_BY_NAME = m.byName;
            }
            return (_BIC_BY_NAME, _BIC_BY_ID);
        }

        public static (Dictionary<string, long> byName, Dictionary<long, string> byId) BipMaps()
        {
            if (_BIP_BY_NAME == null)
            {
                var m = EnumMaps(typeof(BuiltInParameter));
                _BIP_BY_ID = m.byId;
                _BIP_BY_NAME = m.byName;
            }
            return (_BIP_BY_NAME, _BIP_BY_ID);
        }

        /// <summary>BuiltInCategory enum name for a category ElementId; null for non-builtin categories.</summary>
        public static string BicName(ElementId categoryId)
        {
            return BicName(IdValue(categoryId));
        }

        /// <summary>BuiltInCategory enum name for a category id number; null for non-builtin categories.</summary>
        public static string BicName(long categoryId)
        {
            string n;
            return BicMaps().byId.TryGetValue(categoryId, out n) ? n : null;
        }

        /// <summary>Category id number for a BuiltInCategory enum name; null when the running Revit does not know it.</summary>
        public static long? BicId(object name)
        {
            var s = name as string;
            long v;
            return s != null && BicMaps().byName.TryGetValue(s, out v) ? v : (long?)null;
        }

        public static string BipName(ElementId paramId)
        {
            return BipName(IdValue(paramId));
        }

        public static string BipName(long paramId)
        {
            string n;
            return BipMaps().byId.TryGetValue(paramId, out n) ? n : null;
        }

        public static long? BipId(object name)
        {
            var s = name as string;
            long v;
            return s != null && BipMaps().byName.TryGetValue(s, out v) ? v : (long?)null;
        }

        // ---------------------------------------------------------------
        // filter rule construction (string rules changed signature in 2023)
        // ---------------------------------------------------------------

        /// <summary>
        /// A FilterStringRule for the schema evaluator word. Revit 2023+ has the
        /// two-argument factory (the Python tried it first); 2022 only has the
        /// one with the trailing case-sensitivity bool - case-sensitive, Revit's
        /// old default.
        /// </summary>
        public static FilterRule CreateStringRule(ElementId paramId, object evaluator, string value)
        {
            string fname = FactoryName(STRING_FACTORY, evaluator);
            if (fname == null)
                throw new ValueError(Py.Fmt("unknown string evaluator '{}'", evaluator));
            switch (fname)
            {
#if REVIT2023_OR_GREATER
                case "CreateEqualsRule": return ParameterFilterRuleFactory.CreateEqualsRule(paramId, value);
                case "CreateContainsRule": return ParameterFilterRuleFactory.CreateContainsRule(paramId, value);
                case "CreateBeginsWithRule": return ParameterFilterRuleFactory.CreateBeginsWithRule(paramId, value);
                case "CreateEndsWithRule": return ParameterFilterRuleFactory.CreateEndsWithRule(paramId, value);
                case "CreateGreaterRule": return ParameterFilterRuleFactory.CreateGreaterRule(paramId, value);
                case "CreateGreaterOrEqualRule": return ParameterFilterRuleFactory.CreateGreaterOrEqualRule(paramId, value);
                case "CreateLessRule": return ParameterFilterRuleFactory.CreateLessRule(paramId, value);
                default: return ParameterFilterRuleFactory.CreateLessOrEqualRule(paramId, value);
#else
                case "CreateEqualsRule": return ParameterFilterRuleFactory.CreateEqualsRule(paramId, value, true);
                case "CreateContainsRule": return ParameterFilterRuleFactory.CreateContainsRule(paramId, value, true);
                case "CreateBeginsWithRule": return ParameterFilterRuleFactory.CreateBeginsWithRule(paramId, value, true);
                case "CreateEndsWithRule": return ParameterFilterRuleFactory.CreateEndsWithRule(paramId, value, true);
                case "CreateGreaterRule": return ParameterFilterRuleFactory.CreateGreaterRule(paramId, value, true);
                case "CreateGreaterOrEqualRule": return ParameterFilterRuleFactory.CreateGreaterOrEqualRule(paramId, value, true);
                case "CreateLessRule": return ParameterFilterRuleFactory.CreateLessRule(paramId, value, true);
                default: return ParameterFilterRuleFactory.CreateLessOrEqualRule(paramId, value, true);
#endif
            }
        }

        /// <summary>A FilterDoubleRule: float(value), float(epsilon).</summary>
        public static FilterRule CreateDoubleRule(ElementId paramId, object evaluator, object value, object epsilon)
        {
            string fname = FactoryName(NUMERIC_FACTORY, evaluator);
            if (fname == null)
                throw new ValueError(Py.Fmt("unknown double evaluator '{}'", evaluator));
            double v = Py.Float(value);
            double eps = Py.Float(epsilon);
            switch (fname)
            {
                case "CreateEqualsRule": return ParameterFilterRuleFactory.CreateEqualsRule(paramId, v, eps);
                case "CreateGreaterRule": return ParameterFilterRuleFactory.CreateGreaterRule(paramId, v, eps);
                case "CreateGreaterOrEqualRule": return ParameterFilterRuleFactory.CreateGreaterOrEqualRule(paramId, v, eps);
                case "CreateLessRule": return ParameterFilterRuleFactory.CreateLessRule(paramId, v, eps);
                default: return ParameterFilterRuleFactory.CreateLessOrEqualRule(paramId, v, eps);
            }
        }

        /// <summary>A FilterIntegerRule: int(value).</summary>
        public static FilterRule CreateIntegerRule(ElementId paramId, object evaluator, object value)
        {
            string fname = FactoryName(NUMERIC_FACTORY, evaluator);
            if (fname == null)
                throw new ValueError(Py.Fmt("unknown integer evaluator '{}'", evaluator));
            int v = VtSchema.PyInt32(value);
            switch (fname)
            {
                case "CreateEqualsRule": return ParameterFilterRuleFactory.CreateEqualsRule(paramId, v);
                case "CreateGreaterRule": return ParameterFilterRuleFactory.CreateGreaterRule(paramId, v);
                case "CreateGreaterOrEqualRule": return ParameterFilterRuleFactory.CreateGreaterOrEqualRule(paramId, v);
                case "CreateLessRule": return ParameterFilterRuleFactory.CreateLessRule(paramId, v);
                default: return ParameterFilterRuleFactory.CreateLessOrEqualRule(paramId, v);
            }
        }

        /// <summary>A FilterElementIdRule pointing at target_id.</summary>
        public static FilterRule CreateElementIdRule(ElementId paramId, object evaluator, ElementId targetId)
        {
            string fname = FactoryName(NUMERIC_FACTORY, evaluator);
            if (fname == null)
                throw new ValueError(Py.Fmt("unknown id evaluator '{}'", evaluator));
            switch (fname)
            {
                case "CreateEqualsRule": return ParameterFilterRuleFactory.CreateEqualsRule(paramId, targetId);
                case "CreateGreaterRule": return ParameterFilterRuleFactory.CreateGreaterRule(paramId, targetId);
                case "CreateGreaterOrEqualRule": return ParameterFilterRuleFactory.CreateGreaterOrEqualRule(paramId, targetId);
                case "CreateLessRule": return ParameterFilterRuleFactory.CreateLessRule(paramId, targetId);
                default: return ParameterFilterRuleFactory.CreateLessOrEqualRule(paramId, targetId);
            }
        }

        public static FilterRule CreateHasValueRule(ElementId paramId, bool present)
        {
            if (present)
                return ParameterFilterRuleFactory.CreateHasValueParameterRule(paramId);
            return ParameterFilterRuleFactory.CreateHasNoValueParameterRule(paramId);
        }

        // ---------------------------------------------------------------
        // pattern lookups
        // ---------------------------------------------------------------

        /// <summary>
        /// FillPatternElement id by display name (drafting or model), the solid
        /// fill matched by its IsSolidFill flag too. Null when missing.
        /// </summary>
        public static ElementId FillPatternByName(Document doc, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            foreach (FillPatternElement fp in new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)))
            {
                try
                {
                    FillPattern pat = fp.GetFillPattern();
                    if (fp.Name == name) return fp.Id;
                    if (name == SOLID_FILL && pat.IsSolidFill) return fp.Id;
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return null;
        }

        public static string FillPatternName(Document doc, ElementId patternId)
        {
            if (patternId == null || IdValue(patternId) < 0) return null;
            Element el = doc.GetElement(patternId);
            if (el == null) return null;
            try
            {
                // el.GetFillPattern() on a non-pattern element raised (AttributeError) - same catch
                if (((FillPatternElement)el).GetFillPattern().IsSolidFill) return SOLID_FILL;
            }
            catch (Exception) { }
            try
            {
                return el.Name;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// LinePatternElement id by name; the built-in Solid pattern comes from
        /// its static id, not an element. Null when missing.
        /// </summary>
        public static ElementId LinePatternByName(Document doc, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (name == SOLID_LINE)
            {
                try
                {
                    return LinePatternElement.GetSolidPatternId();
                }
                catch (Exception) { }
            }
            foreach (LinePatternElement lp in new FilteredElementCollector(doc).OfClass(typeof(LinePatternElement)))
            {
                try
                {
                    if (lp.Name == name) return lp.Id;
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return null;
        }

        public static string LinePatternName(Document doc, ElementId patternId)
        {
            ElementId solid;
            if (patternId == null || IdValue(patternId) < 0)
            {
                try
                {
                    solid = LinePatternElement.GetSolidPatternId();
                    if (patternId != null && IdValue(patternId) == IdValue(solid)) return SOLID_LINE;
                }
                catch (Exception) { }
                return null;
            }
            try
            {
                solid = LinePatternElement.GetSolidPatternId();
                if (IdValue(patternId) == IdValue(solid)) return SOLID_LINE;
            }
            catch (Exception) { }
            Element el = doc.GetElement(patternId);
            if (el == null) return null;
            try
            {
                return el.Name;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
