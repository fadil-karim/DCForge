using System;
using System.Collections.Generic;
using System.Linq;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Copy CAD Lines - the script's flat_curves, written against a small
    /// geometry interface so it runs on Revit curves in the command and on
    /// stand-ins in the tests (port of the helper in
    /// 15_CADCoordination.panel/01_CopyCADLines.pushbutton/script.py).
    /// </summary>
    public static class CopyCADLinesLogic
    {
        /// <summary>
        /// What flat_curves asks of the geometry API. TGeo is one piece of
        /// CAD geometry: a curve or a polyline.
        /// </summary>
        public interface IGeometry<TGeo>
        {
            /// <summary>isinstance(geo, PolyLine)</summary>
            bool IsPolyLine(TGeo geo);

            /// <summary>polyline.GetCoordinates()</summary>
            IList<(double X, double Y, double Z)> GetCoordinates(TGeo polyLine);

            /// <summary>curve.IsBound</summary>
            bool IsBound(TGeo curve);

            /// <summary>isinstance(curve, Arc)</summary>
            bool IsArc(TGeo curve);

            /// <summary>arc.Center</summary>
            (double X, double Y, double Z) Center(TGeo arc);

            /// <summary>arc.Radius</summary>
            double Radius(TGeo arc);

            /// <summary>curve.Tessellate()</summary>
            IList<(double X, double Y, double Z)> Tessellate(TGeo curve);

            /// <summary>curve.Length</summary>
            double Length(TGeo curve);

            /// <summary>curve.CreateTransformed(Transform.CreateTranslation(XYZ(0, 0, dz)))</summary>
            TGeo CreateTranslated(TGeo curve, double dz);

            /// <summary>Line.CreateBound(XYZ(a), XYZ(b))</summary>
            TGeo LineCreateBound((double X, double Y, double Z) a, (double X, double Y, double Z) b);

            /// <summary>Arc.Create(Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ(x, y, z)), radius, startAngle, endAngle)</summary>
            TGeo ArcCreate(double x, double y, double z, double radius, double startAngle, double endAngle);
        }

        /// <summary>
        /// The geometry laid flat at height z: the curves to make (empty when
        /// nothing is long enough). minLen is the script's min_len - Revit's
        /// short curve tolerance.
        /// </summary>
        public static List<TGeo> FlatCurves<TGeo>(IGeometry<TGeo> api, TGeo geo, double z, double minLen)
        {
            if (api.IsPolyLine(geo))
            {
                IList<(double X, double Y, double Z)> coords = api.GetCoordinates(geo);
                return CadLines.Segments(coords, z, minLen).Select(s => api.LineCreateBound(s.A, s.B)).ToList();
            }
            if (!api.IsBound(geo))
            {
                if (api.IsArc(geo))                  // a full circle
                {
                    (double X, double Y, double Z) c = api.Center(geo);
                    return new List<TGeo> { api.ArcCreate(c.X, c.Y, z, api.Radius(geo), 0.0, 2.0 * Math.PI) };
                }
                IList<(double X, double Y, double Z)> open = api.Tessellate(geo);
                return CadLines.Segments(open, z, minLen).Select(s => api.LineCreateBound(s.A, s.B)).ToList();
            }
            List<(double X, double Y, double Z)> pts = api.Tessellate(geo).ToList();
            if (CadLines.IsFlat(pts.Select(p => p.Z)))
            {
                if (api.Length(geo) < minLen) return new List<TGeo>();
                // pts[0] of an empty list: the Python raises IndexError here (IronPython's wording)
                if (pts.Count == 0) throw new IndexOutOfRangeException("index out of range: 0");
                double dz = z - pts[0].Z;
                return new List<TGeo> { Math.Abs(dz) < 1e-9 ? geo : api.CreateTranslated(geo, dz) };
            }
            return CadLines.Segments(pts, z, minLen).Select(s => api.LineCreateBound(s.A, s.B)).ToList();
        }
    }
}
