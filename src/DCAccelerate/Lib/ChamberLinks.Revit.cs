using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_chamber_links.py (the links file and the frame
    // maths live in src/DCAccelerate.Core/Lib/ChamberLinks.cs)
    public static partial class ChamberLinks
    {
        // ---------------------------------------------------------------------------
        // The links file of a Revit document
        // ---------------------------------------------------------------------------

        private sealed class RevitLinksDoc : ILinksDoc
        {
            private readonly Document _doc;

            public RevitLinksDoc(Document doc)
            {
                _doc = doc;
            }

            public string Title
            {
                get { return _doc.Title; }
            }
        }

        /// <summary>links_path(doc): the project's links file in the durable per-model home.</summary>
        public static string LinksPath(Document doc)
        {
            return LinksPath(new RevitLinksDoc(doc));
        }

        /// <summary>load_links(doc): {} when the file is absent, LinksReadError when it exists but cannot be read.</summary>
        public static JObj LoadLinks(Document doc)
        {
            return LoadLinks(new RevitLinksDoc(doc));
        }

        /// <summary>save_links(doc, data): returns the path written; LinksWriteError when the swap fails.</summary>
        public static string SaveLinks(Document doc, JObj data)
        {
            return SaveLinks(new RevitLinksDoc(doc), data);
        }

        // ---------------------------------------------------------------------------
        // Geometry: chamber frame + section pose
        // ---------------------------------------------------------------------------

        /// <summary>
        /// (origin, angle_rad) for a point-based family instance, else null.
        /// angle is rotation about Z (project Z), 0 for an unrotated instance.
        /// </summary>
        public static (XYZ pt, double ang)? ChamberPose(Element inst)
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

        /// <summary>In-plan rotation of a section, from its RightDirection projected to XY.</summary>
        public static double SectionAngle(View view)
        {
            try
            {
                XYZ rd = view.RightDirection;
                return Math.Atan2(rd.Y, rd.X);
            }
            catch (Exception)
            {
                return 0.0;
            }
        }

        /// <summary>
        /// The section's world origin. Prefers the CropBox transform origin
        /// (this is what actually places the section); falls back to
        /// view.Origin.
        /// </summary>
        public static XYZ SectionOrigin(View view)
        {
            try
            {
                BoundingBoxXYZ bb = view.CropBox;
                if (bb != null && bb.Transform != null) return bb.Transform.Origin;
            }
            catch (Exception)
            {
            }
            return view.Origin;
        }

        /// <summary>In-plan rotation from the CropBox transform BasisX (matches RightDirection).</summary>
        public static double SectionAngleFromCrop(View view)
        {
            try
            {
                BoundingBoxXYZ bb = view.CropBox;
                if (bb != null && bb.Transform != null)
                {
                    XYZ bx = bb.Transform.BasisX;
                    return Math.Atan2(bx.Y, bx.X);
                }
            }
            catch (Exception)
            {
            }
            return SectionAngle(view);
        }

        /// <summary>
        /// What SetSectionPose measured - the Python "achieved" dict, one
        /// member per key: before_origin, after_origin, moved_mm, miss_mm,
        /// before_angle_deg, after_angle_deg, rotated_deg, method.
        /// </summary>
        public sealed class Achieved
        {
            public XYZ BeforeOrigin { get; set; }
            public XYZ AfterOrigin { get; set; }
            public double MovedMm { get; set; }
            public double MissMm { get; set; }
            public double BeforeAngleDeg { get; set; }
            public double AfterAngleDeg { get; set; }
            public double RotatedDeg { get; set; }
            public string Method { get; set; }
        }

        /// <summary>
        /// Reposition + reorient a section, MEASURING what actually happened.
        /// Returns (ok, message, achieved); message is null when the section
        /// was moved onto its target.
        ///
        /// Section views are awkward: depending on Revit version, translation
        /// works via ElementTransformUtils.MoveElement(view.Id, ...) and
        /// rotation via RotateElement(view.Id, axis, angle). Those are tried,
        /// then the section origin/angle are re-read to confirm.
        /// </summary>
        public static (bool ok, string message, Achieved achieved) SetSectionPose(View view, XYZ targetOrigin,
                                                                                 double targetAngle)
        {
            Document doc = view.Document;

            Func<XYZ> origin = () =>
            {
                try
                {
                    BoundingBoxXYZ bb = view.CropBox;
                    if (bb != null && bb.Transform != null) return bb.Transform.Origin;
                }
                catch (Exception)
                {
                }
                return view.Origin;
            };

            Func<double> angle = () =>
            {
                try
                {
                    XYZ rd = view.RightDirection;
                    return Math.Atan2(rd.Y, rd.X);
                }
                catch (Exception)
                {
                    return 0.0;
                }
            };

            XYZ beforeO = origin();
            double beforeA = angle();
            var methodUsed = new List<string>();

            // --- ROTATION via RotateElement about vertical axis through current origin
            double dangle = targetAngle - beforeA;
            while (dangle > Math.PI) dangle -= 2.0 * Math.PI;
            while (dangle < -Math.PI) dangle += 2.0 * Math.PI;
            if (Math.Abs(dangle) > 1.0e-6)
            {
                try
                {
                    XYZ o = origin();
                    Line axis = Line.CreateBound(o, new XYZ(o.X, o.Y, o.Z + 1.0));
                    ElementTransformUtils.RotateElement(doc, view.Id, axis, dangle);
                    methodUsed.Add("RotateElement");
                }
                catch (Exception ex)
                {
                    methodUsed.Add(Py.Pct("RotateElement-failed:%s", ex.Message));
                }
            }

            // --- TRANSLATION via MoveElement from (post-rotation) origin to target
            XYZ midO = origin();
            double tx = targetOrigin.X - midO.X;
            double ty = targetOrigin.Y - midO.Y;
            double tz = targetOrigin.Z - midO.Z;
            if (Math.Pow(tx * tx + ty * ty + tz * tz, 0.5) > 1.0e-4)
            {
                try
                {
                    ElementTransformUtils.MoveElement(doc, view.Id, new XYZ(tx, ty, tz));
                    methodUsed.Add("MoveElement");
                }
                catch (Exception ex)
                {
                    methodUsed.Add(Py.Pct("MoveElement-failed:%s", ex.Message));
                }
            }

            // --- Measure what we actually achieved
            XYZ afterO = origin();
            double afterA = angle();
            double moved = Math.Pow(Math.Pow(afterO.X - beforeO.X, 2) +
                                    Math.Pow(afterO.Y - beforeO.Y, 2) +
                                    Math.Pow(afterO.Z - beforeO.Z, 2), 0.5);
            double rotated = Py.Degrees(afterA - beforeA);
            while (rotated > 180.0) rotated -= 360.0;
            while (rotated < -180.0) rotated += 360.0;

            // Did we land near the target?
            double miss = Math.Pow(Math.Pow(afterO.X - targetOrigin.X, 2) +
                                   Math.Pow(afterO.Y - targetOrigin.Y, 2) +
                                   Math.Pow(afterO.Z - targetOrigin.Z, 2), 0.5);

            var achieved = new Achieved
            {
                BeforeOrigin = beforeO,
                AfterOrigin = afterO,
                MovedMm = moved * MM_PER_FOOT,
                MissMm = miss * MM_PER_FOOT,
                BeforeAngleDeg = Py.Degrees(beforeA),
                AfterAngleDeg = Py.Degrees(afterA),
                RotatedDeg = rotated,
                Method = methodUsed.Count > 0 ? string.Join(", ", methodUsed) : "none-needed",
            };

            // Success = we ended up within 1 mm of target (or nothing needed doing).
            bool neededMove = Math.Pow(tx * tx + ty * ty + tz * tz, 0.5) > 1.0e-4;
            bool neededRot = Math.Abs(dangle) > 1.0e-6;
            if (!neededMove && !neededRot) return (true, "already in place", achieved);
            if (miss * MM_PER_FOOT <= 1.0) return (true, null, achieved);
            return (false, Py.Pct("did not reach target (off by %.0f mm)", miss * MM_PER_FOOT), achieved);
        }

        private static (double x, double y, double z) Tuple(XYZ p)
        {
            return (p.X, p.Y, p.Z);
        }

        /// <summary>Express worldPt in the chamber's local frame: R(-theta) * (P - C). Returns (lx, ly, dz).</summary>
        public static (double lx, double ly, double dz) WorldToLocal(XYZ chamberOrigin, double chamberAngle, XYZ worldPt)
        {
            return WorldToLocal(Tuple(chamberOrigin), chamberAngle, Tuple(worldPt));
        }

        /// <summary>Inverse of WorldToLocal: C + R(theta) * local.</summary>
        public static XYZ LocalToWorld(XYZ chamberOrigin, double chamberAngle, (double lx, double ly, double lz) localXyz)
        {
            var w = LocalToWorld(Tuple(chamberOrigin), chamberAngle, localXyz);
            return new XYZ(w.x, w.y, w.z);
        }

        /// <summary>
        /// A JSON-serialisable record of the section's pose relative to its
        /// chamber; null when the chamber is not point-based. The CropBox
        /// transform is the source of the section's origin/angle so that what
        /// is stored matches what SetSectionPose writes back.
        /// </summary>
        public static JObj MakeRecord(View view, Element chamberInst, object chamberMark)
        {
            var pose = ChamberPose(chamberInst);
            if (pose == null) return null;
            XYZ cOrigin = pose.Value.pt;
            double cAngle = pose.Value.ang;
            XYZ sOrigin = SectionOrigin(view);
            double sAngle = SectionAngleFromCrop(view);
            return MakeRecord(view.Name, chamberMark, RevitUtil.IdValue(chamberInst.Id),
                              Tuple(cOrigin), cAngle, Tuple(sOrigin), sAngle);
        }

        /// <summary>
        /// Given a stored record and the (current) chamber, the section's
        /// desired world origin and world angle; null when the chamber is not
        /// point-based or the record has no usable local_offset_ft.
        /// </summary>
        public static (XYZ targetOrigin, double targetAngle)? TargetPoseFromRecord(JObj rec, Element chamberInst)
        {
            var pose = ChamberPose(chamberInst);
            if (pose == null) return null;
            var target = TargetPoseFromRecord(rec, Tuple(pose.Value.pt), pose.Value.ang);
            if (target == null) return null;
            var o = target.Value.targetOrigin;
            return (new XYZ(o.x, o.y, o.z), target.Value.targetAngle);
        }
    }
}
