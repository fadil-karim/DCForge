using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Tri = System.ValueTuple<System.ValueTuple<double, double, double>, System.ValueTuple<double, double, double>, System.ValueTuple<double, double, double>>;

namespace DCAccelerate.Commands
{
    // Drape Floor: finding the terrain - the 3D view's ray-cast (raybounce)
    // and the view-independent geometry fallback
    // (find_view3d ... terrain_triangles of 02_DrapeFloor.pushbutton/script.py).
    public sealed partial class DrapeFloorCommand
    {
        /// <summary>
        /// One terrain candidate: ('host', ElementId) in the Python, or
        /// (link_instance_ElementId, linked_ElementId).
        /// </summary>
        private sealed class TerrainKey
        {
            /// <summary>True for an element of the host model (the Python's key[0] == "host").</summary>
            public readonly bool Host;
            /// <summary>The link instance in the host model; null for a host element.</summary>
            public readonly ElementId Link;
            /// <summary>The terrain element - in the host model, or in the link's document.</summary>
            public readonly ElementId Id;

            private TerrainKey(bool host, ElementId link, ElementId id)
            {
                Host = host;
                Link = link;
                Id = id;
            }

            public static TerrainKey OfHost(ElementId id)
            {
                return new TerrainKey(true, null, id);
            }

            public static TerrainKey OfLink(ElementId link, ElementId id)
            {
                return new TerrainKey(false, link, id);
            }
        }

        // ------------------------------------------------------------------ raybounce
        private View3D FindView3d()
        {
            View av = Doc.ActiveView;
            if (av is View3D && !av.IsTemplate)
                return (View3D)av;
            foreach (Element e in new FilteredElementCollector(Doc).OfClass(typeof(View3D)))
            {
                var v = (View3D)e;
                if (!v.IsTemplate)
                    return v;
            }
            return null;
        }

        // The Python asked hasattr(BuiltInCategory, name) for "OST_Toposolid" and
        // "OST_Topography"; the toposolid category is in the API from Revit 2023 on.
        private static readonly BuiltInCategory[] TERRAIN_CATS =
        {
#if REVIT2023_OR_GREATER
            BuiltInCategory.OST_Toposolid,
#endif
            BuiltInCategory.OST_Topography,
        };

        private static HashSet<long> TerrainCategoryIds()
        {
            var ids = new HashSet<long>();
            foreach (BuiltInCategory cat in TERRAIN_CATS)
                ids.Add(RevitUtil.CatValue(cat));
            return ids;
        }

        private static BuiltInCategory[] TerrainCats()
        {
            return TERRAIN_CATS;
        }

        private static string ElLabel(Element el, string prefix = "")
        {
            string nm;
            try
            {
                nm = el.Name;
                if (string.IsNullOrEmpty(nm))
                    nm = "";
            }
            catch (Exception)
            {
                nm = "";
            }
            return Py.Fmt("{}{} (id {})", prefix, nm.Length > 0 ? nm : "Terrain",
                          RevitUtil.IdValue(el.Id));
        }

        /// <summary>
        /// [(label, key)] for every toposolid / topography in the host
        /// model and every loaded link. key = ('host', ElementId) or
        /// (link_instance_ElementId, linked_ElementId).
        /// </summary>
        private List<(string label, TerrainKey key)> TerrainElements()
        {
            var items = new List<(string label, TerrainKey key)>();
            foreach (BuiltInCategory cat in TerrainCats())
            {
                try
                {
                    foreach (Element el in new FilteredElementCollector(Doc).OfCategory(
                                 cat).WhereElementIsNotElementType())
                        items.Add((ElLabel(el), TerrainKey.OfHost(el.Id)));
                }
                catch (Exception)
                {
                }
            }
            foreach (Element found in new FilteredElementCollector(Doc).OfClass(typeof(RevitLinkInstance)))
            {
                var li = (RevitLinkInstance)found;
                Document ldoc = li.GetLinkDocument();
                if (ldoc == null)
                    continue;
                string title;
                try
                {
                    title = ldoc.Title;
                }
                catch (Exception)
                {
                    title = "link";
                }
                foreach (BuiltInCategory cat in TerrainCats())
                {
                    try
                    {
                        foreach (Element el in new FilteredElementCollector(ldoc).OfCategory(
                                     cat).WhereElementIsNotElementType())
                            items.Add((ElLabel(
                                el, Py.Fmt("{}: ", title)), TerrainKey.OfLink(li.Id, el.Id)));
                    }
                    catch (Exception)
                    {
                    }
                }
            }
            return items;
        }

        private static ReferenceIntersector MakeIntersector(View3D view3d)
        {
            var ri = new ReferenceIntersector(view3d);
            ri.TargetType = FindReferenceTarget.Face;
            ri.FindReferencesInRevitLinks = true;
            return ri;
        }

        /// <summary>The candidates' keys: every listed terrain, or just the picked one.</summary>
        private static List<TerrainKey> KeysOf(List<(string label, TerrainKey key)> topoItems, TerrainKey target)
        {
            if (target != null)
                return new List<TerrainKey> { target };
            var keys = new List<TerrainKey>();
            foreach ((string label, TerrainKey key) item in topoItems)
                keys.Add(item.key);
            return keys;
        }

        /// <summary>
        /// The rays' start level: ~3 m above the HIGHEST candidate terrain
        /// (and the floors), read from bounding boxes. ReferenceIntersector
        /// silently returns nothing when the origin sits kilometres above the
        /// geometry, so the start must hug the model.
        /// </summary>
        private double RayStartZ(List<Floor> floors, List<(string label, TerrainKey key)> topoItems,
                                 TerrainKey target)
        {
            var tops = new List<double>();
            foreach (TerrainKey key in KeysOf(topoItems, target))
            {
                try
                {
                    Element el = Doc.GetElement(key.Host ? key.Id : key.Link);
                    BoundingBoxXYZ bb = el.get_BoundingBox(null);
                    if (bb != null)
                        tops.Add(bb.Max.Z);
                }
                catch (Exception)
                {
                }
            }
            foreach (Floor f in floors)
            {
                try
                {
                    BoundingBoxXYZ bb = f.get_BoundingBox(null);
                    if (bb != null)
                        tops.Add(bb.Max.Z);
                }
                catch (Exception)
                {
                }
            }
            if (tops.Count == 0)
                return RAY_START_Z;
            double top = tops[0];           // max(tops)
            for (int i = 1; i < tops.Count; i++)
            {
                if (tops[i] > top)
                    top = tops[i];
            }
            return top + 10.0;
        }

        private bool IsTerrainHit(ReferenceWithContext refCtx, HashSet<long> targetIds)
        {
            Reference r = refCtx.GetReference();
            Element el = Doc.GetElement(r.ElementId);
            if (el is RevitLinkInstance)
            {
                Document ldoc = ((RevitLinkInstance)el).GetLinkDocument();
                if (ldoc == null)
                    return false;
                el = ldoc.GetElement(r.LinkedElementId);
            }
            if (el == null || el.Category == null)
                return false;
            return targetIds.Contains(RevitUtil.IdValue(el.Category.Id));
        }

        /// <summary>
        /// The per-hit filter: <paramref name="target"/> null accepts ANY
        /// toposolid / topography (host + links); ('host', eid) only that host
        /// element; (link_instance_eid, linked_eid) only that element of that
        /// link.
        /// </summary>
        private Func<ReferenceWithContext, bool> HitMatcher(HashSet<long> targetIds, TerrainKey target)
        {
            if (target == null)
                return rc => IsTerrainHit(rc, targetIds);

            return rc =>
            {
                Reference r = rc.GetReference();
                if (target.Host)
                {
                    Element el = Doc.GetElement(r.ElementId);
                    if (el is RevitLinkInstance)
                        return false;
                    return RevitUtil.IdValue(r.ElementId) == RevitUtil.IdValue(target.Id);
                }
                return (RevitUtil.IdValue(r.ElementId) == RevitUtil.IdValue(target.Link) &&
                        RevitUtil.IdValue(r.LinkedElementId) == RevitUtil.IdValue(target.Id));
            };
        }

        /// <summary>
        /// The ray's terrain hit: the ray starts ~9 km up, so the SMALLEST
        /// proximity is the TOPMOST surface and the LARGEST the LOWEST.
        /// </summary>
        private static XYZ NearestTerrainHit(ReferenceIntersector ri, XYZ origin, XYZ direction,
                                             Func<ReferenceWithContext, bool> match, bool lowest = false)
        {
            IList<ReferenceWithContext> refs = ri.Find(origin, direction);
            if (refs == null || refs.Count == 0)
                return null;
            ReferenceWithContext best = null;
            foreach (ReferenceWithContext rc in refs)
            {
                if (rc.Proximity <= MIN_HIT_PROXIMITY)
                    continue;
                if (!match(rc))
                    continue;
                if (best == null || (lowest
                                     ? rc.Proximity > best.Proximity
                                     : rc.Proximity < best.Proximity))
                    best = rc;
            }
            if (best == null)
                return null;
            return best.GetReference().GlobalPoint;
        }

        /// <summary>
        /// One diagnostic ray, logged: did the intersector return ANYTHING,
        /// and on which categories? Explains a silent all-miss instead of
        /// leaving the user with a bare 'no terrain hits'.
        /// </summary>
        private void ProbeRay(ReferenceIntersector ri, XYZ origin, XYZ direction)
        {
            IList<ReferenceWithContext> refs;
            try
            {
                refs = ri.Find(origin, direction);
            }
            catch (Exception ex)
            {
                log.Log(Py.Fmt("- probe: the intersector THREW: {}", ex.Message));
                return;
            }
            if (refs == null || refs.Count == 0)
            {
                log.Log(Py.Fmt("- probe: the intersector returned NO hits at all from " +
                               "{:.1f} m up - the terrain isn't reachable in that view " +
                               "(hidden category / filter / workset, or an API miss).",
                               origin.Z * 0.3048));
                return;
            }
            // cats = {}: category name -> hits, in the order the names first turned up
            var names = new List<string>();
            var counts = new List<int>();
            foreach (ReferenceWithContext rc in refs)
            {
                string nm;
                try
                {
                    Reference r = rc.GetReference();
                    Element el = Doc.GetElement(r.ElementId);
                    if (el is RevitLinkInstance)
                    {
                        Document ldoc = ((RevitLinkInstance)el).GetLinkDocument();
                        el = (ldoc != null ? ldoc.GetElement(r.LinkedElementId)
                              : null);
                    }
                    nm = (el != null
                          && el.Category != null ? el.Category.Name : "?");
                }
                catch (Exception)
                {
                    nm = "?";
                }
                int at = names.IndexOf(nm);
                if (at < 0)
                {
                    names.Add(nm);
                    counts.Add(1);
                }
                else
                {
                    counts[at] += 1;
                }
            }
            // most hits first. The Python sorted a dict here, so categories with EQUAL
            // counts came out in IronPython's hash order; here they keep the order found.
            var landed = new List<string>();
            foreach (int i in Py.Sorted(Enumerable.Range(0, names.Count), k => -counts[k]))
                landed.Add(Py.Fmt("{} x{}", names[i], counts[i]));
            log.Log(Py.Fmt("- probe: {} hit(s), but NONE on terrain - they landed on: " +
                           "{}.", counts.Sum(),
                           string.Join(", ", landed)));
        }

        // ----------------------------------------------------- geometry fallback
        private static void MeshTris(Mesh m, Transform tf, List<Tri> tris)
        {
            if (m == null)
                return;
            int n;
            try
            {
                n = m.NumTriangles;
            }
            catch (Exception)
            {
                return;
            }
            for (int i = 0; i < n; i++)
            {
                try
                {
                    MeshTriangle t = m.get_Triangle(i);
                    var vs = new (double, double, double)[3];
                    for (int k = 0; k < 3; k++)
                    {
                        XYZ p = t.get_Vertex(k);
                        if (tf != null)
                            p = tf.OfPoint(p);
                        vs[k] = (p.X, p.Y, p.Z);
                    }
                    tris.Add((vs[0], vs[1], vs[2]));
                }
                catch (Exception)
                {
                }
            }
        }

        private static void TrisFromGeom(GeometryElement geo, Transform tf, List<Tri> tris)
        {
            if (geo == null)
                return;
            foreach (GeometryObject g in geo)
            {
                if (g is Solid)
                {
                    foreach (Face f in ((Solid)g).Faces)
                    {
                        try
                        {
                            MeshTris(f.Triangulate(), tf, tris);
                        }
                        catch (Exception)
                        {
                        }
                    }
                }
                else if (g is Mesh)
                {
                    MeshTris((Mesh)g, tf, tris);
                }
                else if (g is GeometryInstance)
                {
                    try
                    {
                        // instance geometry comes back in MODEL coordinates
                        TrisFromGeom(((GeometryInstance)g).GetInstanceGeometry(), tf, tris);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }

        /// <summary>
        /// Every candidate terrain's OWN triangles in model coordinates -
        /// the view-independent ground the fallback reads. Links are carried
        /// through their instance transform.
        /// </summary>
        private List<Tri> TerrainTriangles(List<(string label, TerrainKey key)> topoItems, TerrainKey target)
        {
            var tris = new List<Tri>();
            foreach (TerrainKey key in KeysOf(topoItems, target))
            {
                try
                {
                    Element el;
                    Transform tf;
                    if (key.Host)
                    {
                        el = Doc.GetElement(key.Id);
                        tf = null;
                    }
                    else
                    {
                        Element found = Doc.GetElement(key.Link);
                        if (found == null)
                            // the Python's li.GetLinkDocument() on a link that has gone
                            throw new MissingMemberException("'NoneType' object has no attribute 'GetLinkDocument'");
                        var li = (RevitLinkInstance)found;
                        Document ldoc = li.GetLinkDocument();
                        if (ldoc == null)
                            continue;
                        el = ldoc.GetElement(key.Id);
                        tf = li.GetTotalTransform();
                    }
                    if (el == null)
                        continue;
                    TrisFromGeom(el.get_Geometry(new Options()), tf, tris);
                }
                catch (Exception ex)
                {
                    log.Log(Py.Fmt("- couldn't read geometry of a terrain candidate: {}",
                                   ex.Message));
                }
            }
            return tris;
        }
    }
}
