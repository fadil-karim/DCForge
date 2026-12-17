using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Logic = DCAccelerate.Lib.CreateSectionsLogic;

namespace DCAccelerate.Commands
{
    // Helpers of Create Chamber Sections (mirrors the other Chamber Sections
    // buttons): marks, names, chamber pose / centre / footprint and the
    // chamber's own size parameters.
    public sealed partial class CreateSectionsCommand
    {
        /// <summary>_get_mark(inst): the Mark, stripped; null when blank.</summary>
        internal static string GetMark(Element inst)
        {
            Parameter p = inst.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
            if (p != null)
            {
                string v = p.AsString();
                if (!string.IsNullOrEmpty(v)) return Py.Strip(v);
            }
            return null;
        }

        /// <summary>_elem_name(elem)</summary>
        internal static string ElemName(Element elem)
        {
            // The Python tried e.Name, then Element.Name.GetValue(e) (an
            // IronPython way to reach a hidden Name) - in C# both are elem.Name.
            try
            {
                string n = elem.Name;
                if (!string.IsNullOrEmpty(n)) return n;
            }
            catch (Exception) { }
            foreach (BuiltInParameter bip in new[] { BuiltInParameter.ALL_MODEL_TYPE_NAME,
                                                     BuiltInParameter.SYMBOL_NAME_PARAM })
            {
                try
                {
                    Parameter p = elem.get_Parameter(bip);
                    if (p != null)
                    {
                        string v = p.AsString();
                        if (!string.IsNullOrEmpty(v)) return v;
                    }
                }
                catch (Exception) { }
            }
            return "?";
        }

        /// <summary>_type_label(sym): "Family : Type".</summary>
        internal static string TypeLabel(Element sym)
        {
            string fam;
            try
            {
                fam = ((FamilySymbol)sym).Family.Name;   // sym.Family raised for anything but a FamilySymbol
            }
            catch (Exception)
            {
                fam = "?";
            }
            return Py.Fmt("{0} : {1}", fam, ElemName(sym));
        }

        /// <summary>_chamber_pose(inst): (origin, angle) for a point-based instance, else null.</summary>
        private static (XYZ pt, double ang)? ChamberPose(Element inst)
        {
            var loc = inst.Location as LocationPoint;
            if (loc == null) return null;
            XYZ pt = loc.Point;
            double ang = 0.0;
            try
            {
                ang = loc.Rotation;
            }
            catch (Exception)
            {
                ang = 0.0;
            }
            return (pt, ang);
        }

        private static BoundingBoxXYZ ModelBox(Element inst)
        {
            try
            {
                return inst.get_BoundingBox(null);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static (double x, double y, double z) T(XYZ p)
        {
            return (p.X, p.Y, p.Z);
        }

        /// <summary>
        /// _world_centre(inst): world centre of the chamber from its model
        /// bounding box; falls back to the location point.
        /// </summary>
        private static XYZ WorldCentre(Element inst)
        {
            BoundingBoxXYZ bb = ModelBox(inst);
            if (bb == null)
            {
                var loc = inst.Location as LocationPoint;
                if (loc != null && loc.Point != null)
                {
                    XYZ p = loc.Point;
                    return new XYZ(p.X, p.Y, p.Z);
                }
                return null;
            }
            var c = Logic.BoxCentre(T(bb.Min), T(bb.Max));
            return new XYZ(c.x, c.y, c.z);
        }

        /// <summary>_chamber_plan_halfspan(inst, angle): (half_local_x_ft, half_local_y_ft).</summary>
        private static (double halfX, double halfY) ChamberPlanHalfspan(Element inst, double angle)
        {
            BoundingBoxXYZ bb = ModelBox(inst);
            if (bb == null) return Logic.PlanHalfspan(null, null, (0.0, 0.0, 0.0), angle);
            XYZ centre = WorldCentre(inst);
            return Logic.PlanHalfspan(T(bb.Min), T(bb.Max), T(centre), angle);
        }

        /// <summary>
        /// _param_len_ft(inst, name): a LENGTH parameter by name - instance
        /// first, then its type. Null when absent, not a length, or not positive.
        /// </summary>
        private double? ParamLenFt(Element inst, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var holders = new List<Element> { inst };
            try
            {
                holders.Add(Doc.GetElement(inst.GetTypeId()));
            }
            catch (Exception) { }
            foreach (Element holder in holders)
            {
                if (holder == null) continue;
                Parameter p;
                try
                {
                    p = holder.LookupParameter(name);
                }
                catch (Exception)
                {
                    p = null;
                }
                if (p == null) continue;
                double v;
                try
                {
                    if (p.StorageType != StorageType.Double || !p.HasValue) continue;
                    v = p.AsDouble();
                }
                catch (Exception)
                {
                    continue;
                }
                if (v > 0) return v;
            }
            return null;
        }

        /// <summary>
        /// _chamber_dims_ft(inst, half_lx, half_ly): (dx, dy, dh, note) - the
        /// chamber's size along its local X and Y and its height from the named
        /// parameters, the bounding box for any that is missing.
        /// </summary>
        private (double dx, double dy, double dh, string note) ChamberDimsFt(Element inst, double halfLx, double halfLy)
        {
            double? px = ParamLenFt(inst, _paramX);
            double? py = ParamLenFt(inst, _paramY);
            double? ph = ParamLenFt(inst, _paramH);
            double? bbHeight = null;
            if (ph == null)
            {
                try
                {
                    BoundingBoxXYZ bb = inst.get_BoundingBox(null);
                    bbHeight = bb != null ? bb.Max.Z - bb.Min.Z : (double?)null;
                }
                catch (Exception)
                {
                    bbHeight = null;
                }
            }
            return Logic.ChamberDims(px, py, ph, bbHeight, halfLx, halfLy, _paramX, _paramY, _paramH);
        }
    }
}
