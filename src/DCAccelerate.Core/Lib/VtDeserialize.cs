using System;
using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// View template / filter transfer - the IMPORT side (port of
    /// lib/pymep_vt_deserialize.py). This half holds the pure pieces: the
    /// name mapping and the tables; the Revit half is
    /// src/DCAccelerate/Lib/VtDeserialize.Revit.cs.
    /// </summary>
    public static partial class VtDeserialize
    {
        /// <summary>
        /// The import-time name redirect: mapping = {kind: {file_name:
        /// model_name}}. Unmapped names pass through unchanged.
        /// </summary>
        public static string MapName(IDictionary<string, object> mapping, string kind, string name)
        {
            try
            {
                if (mapping == null || mapping.Count == 0) return name;     // (mapping or {})
                object inner;
                if (!mapping.TryGetValue(kind, out inner)) return name;      // .get(kind, {})
                object v = null;
                var d = inner as IDictionary<string, object>;
                var ds = inner as IDictionary<string, string>;
                if (d != null)
                {
                    if (name != null) d.TryGetValue(name, out v);
                }
                else if (ds != null)
                {
                    string sv;
                    if (name != null && ds.TryGetValue(name, out sv)) v = sv;
                }
                else
                {
                    return name;                                             // .get on a non-dict raised
                }
                return Py.Truthy(v) ? (v as string ?? Py.Str(v)) : name;
            }
            catch (Exception)
            {
                return name;
            }
        }

        /// <summary>
        /// Whether an element - its category enum name (null without a built-in
        /// category), its name and, for an element type, its family name (null
        /// for anything else) - is the one an element reference names. A
        /// reference with a family names a type of that family. One without
        /// names an instance, or, when <paramref name="typeFallback"/> is set,
        /// a type of that category and name in any family (a reference that
        /// was written without the family).
        /// </summary>
        public static bool ElementRefMatches(JObj reference, string category, string name, string family,
                                             bool typeFallback = false)
        {
            object refCat = reference.Get("category");
            if (!Equals(Py.Truthy(refCat) ? refCat : null, category)) return false;
            if (!Equals(reference.Get("name"), name)) return false;
            if (reference.ContainsKey("family"))
                return family != null && Equals(reference.Get("family"), family);
            return typeFallback ? family != null : family == null;
        }

        /// <summary>JSON view-range key -> PlanViewPlane member.</summary>
        public static readonly IReadOnlyDictionary<string, string> VIEW_RANGE_PLANES = new Dictionary<string, string>
        {
            { "top", "TopClipPlane" },
            { "cut", "CutPlane" },
            { "bottom", "BottomClipPlane" },
            { "view_depth", "ViewDepthPlane" },
        };

        /// <summary>view_family (str(ViewType)) -> the ViewFamily whose type creates it.</summary>
        public static readonly IReadOnlyDictionary<string, string> PLAN_FAMILIES = new Dictionary<string, string>
        {
            { "FloorPlan", "FloorPlan" },
            { "CeilingPlan", "CeilingPlan" },
            { "EngineeringPlan", "StructuralPlan" },
        };

        /// <summary>The shopping list's row order, keyed by the KIND of missing thing.</summary>
        public static readonly IReadOnlyList<string> NEED_ORDER = new[]
        {
            "filter", "fill pattern", "line pattern", "level",
            "phase filter", "shared parameter",
            "project parameter", "rule target", "subcategory",
            "donor view",
        };

        /// <summary>The shopping list's how-to-get-it column, keyed by the KIND of missing thing.</summary>
        public static readonly IReadOnlyDictionary<string, string> NEED_GET = new Dictionary<string, string>
        {
            { "filter", "re-export from the source with the filters auto tick "
                        + "ON (or Tick EVERYTHING) - or map it onto a filter "
                        + "this model already has" },
            { "fill pattern", "re-export with the Fill patterns section ticked "
                              + "- or map it at import" },
            { "line pattern", "re-export with the Line patterns section ticked "
                              + "- or map it at import" },
            { "level", "re-export with the Levels section ticked - or map it "
                       + "at import" },
            { "phase filter", "the file cannot carry phase filters - create it "
                              + "in this model or map it at import" },
            { "shared parameter", "bind the shared parameter in this model "
                                  + "first - the file cannot create parameter "
                                  + "bindings" },
            { "project parameter", "create the project parameter in this model "
                                   + "first" },
            { "rule target", "a filter rule matches this element BY NAME - "
                             + "create/load it in this model first" },
            { "subcategory", "load a family (or enable the discipline) that "
                             + "brings this subcategory into this model" },
            { "donor view", "create ONE view of this family in this model - "
                            + "the import clones it into the template" },
        };

        /// <summary>
        /// The tail of preflight: needs (in first-seen order) sorted by kind
        /// (NEED_ORDER, unknown kinds last) then name; issues de-duplicated,
        /// order kept.
        /// </summary>
        public static (List<JObj> needs, List<(string kind, string item, string reason)> issues) FinishPreflight(
            IEnumerable<JObj> needs, IEnumerable<(string kind, string item, string reason)> issues)
        {
            var seen = new HashSet<(string, string, string)>();
            var deduped = new List<(string kind, string item, string reason)>();
            foreach (var row in issues)
            {
                if (seen.Add(row)) deduped.Add(row);
            }
            var rows = new List<JObj>(needs);
            Py.Sort(rows, r =>
            {
                string kind = r["kind"] as string;
                int idx = -1;
                for (int i = 0; i < NEED_ORDER.Count; i++) if (NEED_ORDER[i] == kind) { idx = i; break; }
                return ((object)(idx >= 0 ? idx : NEED_ORDER.Count), r["name"]);
            });
            return (rows, deduped);
        }
    }
}
