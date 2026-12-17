using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// Delete Revit's WARNING dialogs as they arrive ('elements have
    /// duplicate Mark values', 'dimension is not visible', 'pipe is slightly
    /// off axis' and friends) so a batch runs start to finish without a
    /// click. Errors still stop the transaction.
    /// </summary>
    public sealed class SwallowWarnings : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
        {
            try
            {
                foreach (FailureMessageAccessor f in accessor.GetFailureMessages())
                    if (f.GetSeverity() == FailureSeverity.Warning) accessor.DeleteWarning(f);
            }
            catch (Exception) { }
            return FailureProcessingResult.Continue;
        }
    }

    // Revit half of lib/pymep_revit.py (units live in src/DCForge.Core/Lib/RevitUtil.cs)
    public static partial class RevitUtil
    {
        // ------------- ids across Revit versions --------------

        /// <summary>
        /// The integer behind an ElementId on every Revit: .Value from 2024
        /// (64-bit ids), .IntegerValue before. Use this instead of
        /// .IntegerValue, which is deprecated and will go.
        /// </summary>
        public static long IdValue(ElementId eid)
        {
#if REVIT2024_OR_GREATER
            return eid.Value;
#else
            return eid.IntegerValue;
#endif
        }

        /// <summary>The integer behind a WorksetId.</summary>
        public static long IdValue(WorksetId wid)
        {
            return wid.IntegerValue;
        }

        /// <summary>An ElementId from a stored integer on every Revit (Int64 from 2024, int before).</summary>
        public static ElementId MakeId(long value)
        {
#if REVIT2024_OR_GREATER
            return new ElementId(value);
#else
            return new ElementId((int)value);
#endif
        }

        /// <summary>int(BuiltInCategory.X): the category's id number.</summary>
        public static long CatValue(BuiltInCategory cat)
        {
            return (long)(int)cat;
        }

        // ------------- warning-free transactions --------------

        /// <summary>
        /// Point a Transaction at the warning swallower. Call it before
        /// Start(). Never raises.
        /// </summary>
        public static void Quiet(Transaction t)
        {
            try
            {
                FailureHandlingOptions opts = t.GetFailureHandlingOptions();
                opts.SetFailuresPreprocessor(new SwallowWarnings());
                opts.SetClearAfterRollback(true);
                opts.SetDelayedMiniWarnings(true);
                t.SetFailureHandlingOptions(opts);
            }
            catch (Exception) { }
        }

        /// <summary>quiet() on something that has no failure options (a TransactionGroup) simply does nothing.</summary>
        public static void Quiet(TransactionGroup group) { }

        // ------------- units --------------

        /// <summary>Build a Revit XYZ from millimetre coordinates.</summary>
        public static XYZ XyzMm(double x, double y, double z)
        {
            return new XYZ(Mm2Ft(x), Mm2Ft(y), Mm2Ft(z));
        }

        public static string SafeName(Element e)
        {
            return e.Name;
        }

        /// <summary>
        /// True where IronPython could not read <c>el.Name</c>: ElementType (every type and
        /// symbol), SpatialElement (rooms, spaces, areas), GenericForm, BaseArray and Zone
        /// re-declare Name with a setter only, and the plain attribute read raised
        /// AttributeError ("Name") on them. Element.Name.GetValue / __get__ still worked.
        /// </summary>
        public static bool IpyNameUnreadable(Element el)
        {
            return el is ElementType || el is SpatialElement || el is GenericForm || el is BaseArray
                || el is Autodesk.Revit.DB.Mechanical.Zone;
        }

        /// <summary><c>el.Name</c> as IronPython read it: AttributeError where it could not (see IpyNameUnreadable).</summary>
        public static string IpyName(Element el)
        {
            if (IpyNameUnreadable(el)) throw new AttributeError("Name");
            return el.Name;
        }

        /// <summary>
        /// The name of a type or symbol ("" when it has none): the element's
        /// Name, then the type-name parameters.
        /// </summary>
        public static string TypeName(Element el)
        {
            if (el == null) return "";
            try
            {
                string n = el.Name;
                if (!string.IsNullOrEmpty(n)) return n;
            }
            catch (Exception) { }
            try
            {
                foreach (BuiltInParameter bip in new[] { BuiltInParameter.SYMBOL_NAME_PARAM, BuiltInParameter.ALL_MODEL_TYPE_NAME })
                {
                    Parameter p = el.get_Parameter(bip);
                    if (p != null && p.HasValue && !string.IsNullOrEmpty(p.AsString())) return p.AsString();
                }
            }
            catch (Exception) { }
            return "";
        }

        // ------------- element extractors --------------

        public static List<Connector> GetConnectors(Element elem)
        {
            var result = new List<Connector>();
            try
            {
                ConnectorManager cm = null;
                var curve = elem as MEPCurve;
                if (curve != null) cm = curve.ConnectorManager;
                if (cm == null)
                {
                    var fab = elem as FabricationPart;
                    if (fab != null) cm = fab.ConnectorManager;
                }
                // the Python asked any element that has the property: a system carries one too
                if (cm == null)
                {
                    var sys = elem as MEPSystem;
                    if (sys != null) cm = sys.ConnectorManager;
                }
#if REVIT2026_OR_GREATER
                if (cm == null)
                {
                    var an = elem as Autodesk.Revit.DB.Structure.AnalyticalElement;
                    if (an != null) cm = an.ConnectorManager;
                }
#endif
                if (cm == null)
                {
                    var fi = elem as FamilyInstance;
                    if (fi != null && fi.MEPModel != null) cm = fi.MEPModel.ConnectorManager;
                }
                if (cm != null)
                    foreach (Connector c in cm.Connectors) result.Add(c);
            }
            catch (Exception) { }
            return result;
        }

        /// <summary>The first named length parameter that has a value, in mm; null when none has.</summary>
        public static double? GetParamMm(Element elem, params string[] names)
        {
            foreach (string name in names)
            {
                Parameter p = elem.LookupParameter(name);
                if (p != null && p.HasValue) return Ft2Mm(p.AsDouble());
            }
            return null;
        }

        public static double? GetBipMm(Element elem, BuiltInParameter bip)
        {
            try
            {
                Parameter p = elem.get_Parameter(bip);
                if (p != null && p.HasValue) return Ft2Mm(p.AsDouble());
            }
            catch (Exception) { }
            return null;
        }

        private static bool Truthy(double? v)
        {
            return v.HasValue && v.Value != 0.0;
        }

        /// <summary>Outside diameter in mm, or null.</summary>
        public static double? GetOd(Element elem, IEnumerable<Connector> conns)
        {
            double? v = GetParamMm(elem, "Outside Diameter", "Outer Diameter");
            if (Truthy(v)) return v;
            v = GetBipMm(elem, BuiltInParameter.RBS_CONDUIT_OUTER_DIAM_PARAM);
            if (Truthy(v)) return v;
            v = GetBipMm(elem, BuiltInParameter.RBS_PIPE_OUTER_DIAMETER);
            if (Truthy(v)) return v;
            // last resort: the diameter of the first round connector
            try
            {
                foreach (Connector c in conns)
                {
                    if (c.Shape == ConnectorProfileType.Round)
                        return Ft2Mm(c.Radius * 2.0);
                }
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>Inside diameter in mm, or null.</summary>
        public static double? GetId(Element elem)
        {
            double? v = GetParamMm(elem, "Inside Diameter", "Inner Diameter");
            if (Truthy(v)) return v;
            v = GetBipMm(elem, BuiltInParameter.RBS_CONDUIT_INNER_DIAM_PARAM);
            if (Truthy(v)) return v;
            v = GetBipMm(elem, BuiltInParameter.RBS_PIPE_INNER_DIAM_PARAM);
            if (Truthy(v)) return v;
            return null;
        }

        /// <summary>
        /// The pipe's slope as a dimensionless rise/run ratio (e.g. 0.005 for
        /// a 1:200 gradient). RBS_PIPE_SLOPE is read-only in Revit and is
        /// computed from the pipe's endpoints. Returns 0.0 for horizontal
        /// pipes, fittings without a slope param, or anything that throws.
        /// Use Math.Abs() before converting to '1:X' form - the sign is the
        /// direction of fall along the pipe, not its size.
        /// </summary>
        public static double GetSlope(Element pipe)
        {
            try
            {
                Parameter p = pipe.get_Parameter(BuiltInParameter.RBS_PIPE_SLOPE);
                if (p == null || !p.HasValue) return 0.0;
                return p.AsDouble();
            }
            catch (Exception) { return 0.0; }
        }

        /// <summary>
        /// For a fitting with two connectors: (centre XYZ, radius in ft), or
        /// (null, null) if the two connector directions are parallel.
        /// </summary>
        public static (XYZ centre, double? radius) ArcFromConnectors(Element elem)
        {
            List<Connector> cl = GetConnectors(elem);
            if (cl.Count < 2) return (null, null);
            XYZ p0 = cl[0].Origin, p1 = cl[1].Origin;
            XYZ d0 = cl[0].CoordinateSystem.BasisZ;
            XYZ d1 = cl[1].CoordinateSystem.BasisZ;
            if (Math.Abs(d0.DotProduct(d1)) > 0.9999) return (null, null);
            XYZ pn = d0.CrossProduct(d1).Normalize();
            XYZ pp0 = pn.CrossProduct(d0).Normalize();
            XYZ pp1 = pn.CrossProduct(d1).Normalize();
            XYZ w = p0 - p1;
            double a = pp0.DotProduct(pp0), b = pp0.DotProduct(pp1), c = pp1.DotProduct(pp1);
            double dd = pp0.DotProduct(w), ee = pp1.DotProduct(w);
            double dn = a * c - b * b;
            if (Math.Abs(dn) < 1e-12) return (null, null);
            double t = (b * ee - c * dd) / dn;
            XYZ ctr = p0 + pp0 * t;
            double r = ctr.DistanceTo(p0);
            if (Math.Abs(r - ctr.DistanceTo(p1)) > 0.01)
            {
                pp0 = pp0.Negate();
                pp1 = pp1.Negate();
                w = p0 - p1;
                dd = pp0.DotProduct(w);
                ee = pp1.DotProduct(w);
                dn = pp0.DotProduct(pp0) * pp1.DotProduct(pp1) - Math.Pow(pp0.DotProduct(pp1), 2);
                if (Math.Abs(dn) < 1e-12) return (null, null);
                t = (pp0.DotProduct(pp1) * ee - pp1.DotProduct(pp1) * dd) / dn;
                ctr = p0 + pp0 * t;
                r = ctr.DistanceTo(p0);
            }
            return (ctr, r);
        }

        /// <summary>The bend angle of a two-connector fitting in degrees, or null.</summary>
        public static double? GetBendAngle(Element elem)
        {
            List<Connector> cl = GetConnectors(elem);
            if (cl.Count < 2) return null;
            XYZ d0 = cl[0].CoordinateSystem.BasisZ;
            XYZ d1 = cl[1].CoordinateSystem.BasisZ;
            double dot = Math.Max(-1.0, Math.Min(1.0, d0.DotProduct(d1)));
            return 180.0 - Py.Degrees(Math.Acos(dot));
        }

        // ------------- category sets --------------

        public static readonly HashSet<long> PIPE_CATS = new HashSet<long>
        {
            (long)(int)BuiltInCategory.OST_Conduit,
            (long)(int)BuiltInCategory.OST_PipeCurves,
        };

        public static readonly HashSet<long> FIT_CATS = new HashSet<long>
        {
            (long)(int)BuiltInCategory.OST_ConduitFitting,
            (long)(int)BuiltInCategory.OST_PipeFitting,
        };
    }
}
