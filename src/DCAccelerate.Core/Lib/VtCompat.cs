using System;
using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// View template / filter transfer - the Revit API compatibility shim
    /// (port of lib/pymep_vt_compat.py). This half is pure: the pattern
    /// names, the rule-factory vocabulary and the enum name/id maps. The
    /// Revit half (src/DCAccelerate/Lib/VtCompat.Revit.cs) bridges what drifted
    /// across Revit 2022-2027 - at compile time where the Python probed
    /// with try/except.
    /// </summary>
    public static partial class VtCompat
    {
        public const string SOLID_LINE = "Solid";          // built-in line pattern (no element)
        public const string SOLID_FILL = "<Solid fill>";   // the solid fill pattern's display name

        /// <summary>Schema evaluator word -> ParameterFilterRuleFactory method for string rules.</summary>
        public static readonly IReadOnlyDictionary<string, string> STRING_FACTORY = new Dictionary<string, string>
        {
            { "equals", "CreateEqualsRule" },
            { "contains", "CreateContainsRule" },
            { "begins", "CreateBeginsWithRule" },
            { "ends", "CreateEndsWithRule" },
            { "greater", "CreateGreaterRule" },
            { "greater_or_equal", "CreateGreaterOrEqualRule" },
            { "less", "CreateLessRule" },
            { "less_or_equal", "CreateLessOrEqualRule" },
        };

        /// <summary>Schema evaluator word -> ParameterFilterRuleFactory method for double / integer / id rules.</summary>
        public static readonly IReadOnlyDictionary<string, string> NUMERIC_FACTORY = new Dictionary<string, string>
        {
            { "equals", "CreateEqualsRule" },
            { "greater", "CreateGreaterRule" },
            { "greater_or_equal", "CreateGreaterOrEqualRule" },
            { "less", "CreateLessRule" },
            { "less_or_equal", "CreateLessOrEqualRule" },
        };

        /// <summary>
        /// (by_name, by_id) for an enum type, built from the running API:
        /// every name -> its number; number -> the FIRST name in
        /// Enum.GetNames order when values alias (keeps the maps stable).
        /// </summary>
        public static (Dictionary<string, long> byName, Dictionary<long, string> byId) EnumMaps(Type enumType)
        {
            var byName = new Dictionary<string, long>(StringComparer.Ordinal);
            var byId = new Dictionary<long, string>();
            foreach (string name in Enum.GetNames(enumType))
            {
                long val;
                try
                {
                    val = Convert.ToInt64(Enum.Parse(enumType, name), Py.Inv);
                }
                catch (Exception)
                {
                    continue;
                }
                byName[name] = val;
                if (!byId.ContainsKey(val)) byId[val] = name;
            }
            return (byName, byId);
        }

        /// <summary>The factory method name for an evaluator word, or null (dict.get - a non-text word finds nothing).</summary>
        internal static string FactoryName(IReadOnlyDictionary<string, string> table, object evaluator)
        {
            var w = evaluator as string;
            string f;
            return w != null && table.TryGetValue(w, out f) ? f : null;
        }
    }
}
