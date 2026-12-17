using System;
using System.Collections.Generic;
using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DCAccelerate.Core;

using P3 = (double x, double y, double z);
using LineKeyT = ((double x, double y, double z) a, (double x, double y, double z) b);

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_drainage_networks.py (the pure helpers live in
    // src/DCAccelerate.Core/Lib/DrainageNetworks.cs).
    public static partial class DrainageNetworks
    {
        // "{}".format(ex)
        private static string ExcText(Exception ex)
        {
            return ex.Message;
        }

        // a stored value in arithmetic: an int, a float or a bool counts - anything else is a type error
        private static double Num(object v)
        {
            if (v is double) return (double)v;
            if (v is long) return (long)v;
            if (v is int) return (int)v;
            if (v is bool) return (bool)v ? 1.0 : 0.0;
            throw new InvalidCastException(Py.Fmt("unsupported operand type: {}", Py.Repr(v)));
        }

        // a record's collector / network name as text: null when it is not set (falsy); a value that
        // is not text is read through str() (the Python would fail on it - it never writes one)
        private static string TextOrNull(object v)
        {
            if (!Py.Truthy(v)) return null;
            return v as string ?? Py.Str(v);
        }

        // list.index(x) / list.remove(x) of a record (by identity - the registry's records are distinct objects)
        private static int IndexOfRec(JArr recs, JObj r)
        {
            for (int i = 0; i < recs.Count; i++)
                if (ReferenceEquals(recs[i], r)) return i;
            throw new ValueError("list.index(x): x not in list");
        }

        private static void RemoveRec(JArr recs, JObj r)
        {
            for (int i = 0; i < recs.Count; i++)
            {
                if (ReferenceEquals(recs[i], r))
                {
                    recs.RemoveAt(i);
                    return;
                }
            }
            throw new ValueError("list.remove(x): x not in list");
        }

        // iter(v) of a stored value: a list's items, a text's characters, an object's keys
        private static IEnumerable<object> Iterate(object v)
        {
            var list = v as JArr;
            if (list != null) return list;
            var text = v as string;
            if (text != null)
            {
                var chars = new List<object>();
                foreach (char c in text) chars.Add(c.ToString());
                return chars;
            }
            var obj = v as JObj;
            if (obj != null) return new List<object>(obj.Keys);
            throw new InvalidCastException(Py.Fmt("{} is not iterable", Py.Repr(v)));
        }

        private static List<JObj> Records(JObj registry)
        {
            var res = new List<JObj>();
            foreach (object item in (JArr)registry["branches"])
                res.Add((JObj)item);
            return res;
        }

        // ---------------------------------------------------------------------------
        // Revit API access - the scan
        // ---------------------------------------------------------------------------

        /// <summary>
        /// {type_name: [instances]} over every placed, point-placed family
        /// instance whose FAMILY name contains <paramref name="nameFilter"/>
        /// (case-insensitive; empty matches everything).
        /// </summary>
        public static Dictionary<string, List<FamilyInstance>> CollectNodeGroups(Document doc, string nameFilter)
        {
            string filt = Py.Strip(nameFilter ?? "").ToLowerInvariant();
            var groups = new Dictionary<string, List<FamilyInstance>>();
            foreach (Element e in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)))
            {
                try
                {
                    var inst = (FamilyInstance)e;
                    FamilySymbol sym = inst.Symbol;
                    string fam;
                    try
                    {
                        fam = RevitUtil.SafeName(sym.Family);
                    }
                    catch (Exception) { fam = ""; }
                    if (filt.Length > 0 && !Py.In(filt, fam.ToLowerInvariant()))
                        continue;
                    if (!ConnectFixtures.HasPoint(inst))
                        continue;
                    Py.SetDefault(groups, RevitUtil.SafeName(sym), new List<FamilyInstance>()).Add(inst);
                }
                catch (Exception) { continue; }
            }
            return groups;
        }

        private static double PipeDiaFt(Element pipe)
        {
            try
            {
                Parameter p = pipe.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
                if (p != null)
                    return p.AsDouble();
            }
            catch (Exception) { }
            return 0.0;
        }

        private static (P3 a, P3 b) PipeEnds(Element pipe)
        {
            Curve crv = ((LocationCurve)pipe.Location).Curve;
            XYZ a = crv.GetEndPoint(0);
            XYZ b = crv.GetEndPoint(1);
            return ((a.X, a.Y, a.Z), (b.X, b.Y, b.Z));
        }

        private static string PipeWorkset(Document doc, Element pipe)
        {
            try
            {
                if (doc.IsWorkshared)
                    return doc.GetWorksetTable().GetWorkset(pipe.WorksetId).Name;
            }
            catch (Exception) { }
            return "";
        }

        private static string PipeSysName(Document doc, Element pipe)
        {
            try
            {
                Parameter p = pipe.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM);
                if (p != null)
                {
                    Element el = doc.GetElement(p.AsElementId());
                    if (el != null)
                        return RevitUtil.SafeName(el);
                }
            }
            catch (Exception) { }
            return "";
        }

        /// <summary>User workset names, sorted - the dashboard's workset dropdown.</summary>
        public static List<string> ListWorksets(Document doc)
        {
            var res = new List<string>();
            try
            {
                if (doc.IsWorkshared)
                {
                    foreach (Workset ws in new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset))
                        res.Add(ws.Name);
                }
            }
            catch (Exception) { }
            Py.Sort(res, s => s.ToLowerInvariant());
            return res;
        }

        // the integer id of the user workset called name; null when there is none
        private static int? WorksetIdInt(Document doc, object name)
        {
            if (!Py.Truthy(name))
                return null;
            try
            {
                if (!doc.IsWorkshared)
                    return null;
                foreach (Workset ws in new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset))
                {
                    if (ws.Name == name as string)
                        return ws.Id.IntegerValue;
                }
            }
            catch (Exception) { }
            return null;
        }

        private static void SetWorkset(Element el, int? wsInt)
        {
            if (el == null || wsInt == null)
                return;
            try
            {
                Parameter p = el.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
                if (p != null && !p.IsReadOnly)
                    p.Set(wsInt.Value);
            }
            catch (Exception) { }
        }

        /// <summary>
        /// Give every registry record its COLLECTOR name - the network identity
        /// now that type names carry no number ('STORMWATER - IN'). One
        /// collector per distinct main line. Reused in order: the name the
        /// record already carries, then the stamp already on the main's pieces
        /// (old '- N1' values keep working as collector names), then a fresh
        /// '&lt;type&gt; - C&lt;n&gt;' allocated in stable line order. The
        /// registry is saved when anything was assigned. Returns
        /// {line_key: name}, in line order.
        /// </summary>
        public static Dictionary<LineKeyT, string> AssignCollectors(Document doc, string @base)
        {
            JObj registry = NodesTrack.LoadBranches(@base);
            var byLine = new Dictionary<LineKeyT, (List<string> types, string coll, List<JObj> recs)>();
            var order = new List<LineKeyT>();
            foreach (JObj r in Records(registry))
            {
                if (!Py.Truthy(r.Get("main_line")))
                    continue;
                LineKeyT k = LineKey(r["main_line"]);
                if (!byLine.ContainsKey(k))
                {
                    byLine[k] = (new List<string>(), null, new List<JObj>());
                    order.Add(k);
                }
                var e = byLine[k];
                e.recs.Add(r);
                string rc = TextOrNull(r.Get("collector"));
                if (rc != null && !Py.Truthy(e.coll))
                    e.coll = rc;
                Element node = NodesTrack.ByUid(doc, r.Get("node_uid") as string);
                if (node != null)
                {
                    string tn = NetParam.NodeNetworkName(node);
                    if (Py.Truthy(tn) && !e.types.Contains(tn))
                        e.types.Add(tn);
                }
                byLine[k] = e;
            }
            var existing = new HashSet<string>();
            foreach (LineKeyT k in order)
            {
                if (Py.Truthy(byLine[k].coll))
                    existing.Add(byLine[k].coll);
            }
            bool changed = false;
            var res = new Dictionary<LineKeyT, string>();
            var sortedKeys = new List<LineKeyT>(order);
            Py.Sort(sortedKeys, k => k, reverse: false);
            foreach (LineKeyT k in sortedKeys)
            {
                var e = byLine[k];
                string coll = e.coll;
                if (!Py.Truthy(coll))
                {
                    foreach (Pipe p in NodesTrack.MainPieces(doc, k.a, k.b))
                    {
                        coll = NetParam.NetworkValue(p);
                        if (Py.Truthy(coll))
                            break;
                    }
                }
                if (!Py.Truthy(coll))
                {
                    string tname = e.types.Count > 0 ? e.types[0] : "NETWORK";
                    coll = NextCollectorName(existing, tname);
                }
                existing.Add(coll);
                res[k] = coll;
                foreach (JObj r in e.recs)
                {
                    if (!(r.Get("collector") is string cur && cur == coll))
                    {
                        r["collector"] = coll;
                        changed = true;
                    }
                }
            }
            if (changed)
                NodesTrack.SaveBranches(@base, registry);
            return res;
        }

        /// <summary>
        /// Stamp every element the registry knows (nodes, branch pipes,
        /// fittings, main pieces) with its COLLECTOR name - how models built
        /// before the pyMEP_Network parameter (or before collector naming)
        /// catch up. Returns how many elements took the stamp; 0 when there is
        /// nothing to do.
        /// </summary>
        public static int BackfillNetworkStamps(Document doc, string @base)
        {
            JObj registry = NodesTrack.LoadBranches(@base);
            if (((JArr)registry["branches"]).Count == 0)
                return 0;
            // best effort: even when binding isn't possible, stamping is a
            // harmless no-op on elements without the parameter
            NetParam.EnsureNetworkParam(doc);
            AssignCollectors(doc, @base);
            registry = NodesTrack.LoadBranches(@base);
            int total = 0;
            foreach (JObj rec in Records(registry))
            {
                Element node = NodesTrack.ByUid(doc, rec.Get("node_uid") as string);
                if (node == null)
                    continue;
                string network = TextOrNull(rec.Get("collector")) ?? NetParam.NodeNetworkName(node);
                var els = new List<Element> { node };
                foreach (string k in new[] { "down_uid", "sloped_uid", "stub_uid", "elbow_uid",
                                             "elbow2_uid", "tee_uid" })
                    els.Add(NodesTrack.ByUid(doc, rec.Get(k) as string));
                var pipes = new List<Element>();
                foreach (Element e in els)
                    if (e is Pipe) pipes.Add(e);
                els.AddRange(NetParam.WithConnectedFittings(pipes));
                if (Py.Truthy(rec.Get("main_line")))
                {
                    (P3 la, P3 lb) = NodesTrack.MainLine(rec);
                    els.AddRange(NodesTrack.MainPieces(doc, la, lb));
                }
                total += NetParam.StampNetwork(doc, els, network);
            }
            return total;
        }

        // one network of the dashboard payload while it is being built (the Python's entry dict + its "_lines")
        private sealed class NetEntry
        {
            public JObj Obj;
            public List<LineKeyT> Lines = new List<LineKeyT>();
        }

        /// <summary>
        /// The drainage dashboard's whole JSON payload: node groups joined with
        /// the tracker registry, the mains' LIVE geometry, and every element
        /// stamped with a pyMEP_Network value - stamped pipes that aren't part
        /// of a tracked branch or main come out as the network's "extras" (so
        /// manually drawn pipework joins a network by just typing the value).
        /// Networks are grouped BY COLLECTOR: each tracked node lands under its
        /// record's collector name (STORMWATER - IN - C1); unconnected nodes
        /// group under their plain type name. Coordinates go out in metres,
        /// X/Y shifted onto a local origin; Z stays absolute.
        /// <paramref name="base"/> is the project_files folder holding
        /// node_branches.json.
        /// </summary>
        public static JObj BuildDashboardData(Document doc, string @base, string nameFilter)
        {
            Dictionary<string, List<FamilyInstance>> groups = CollectNodeGroups(doc, nameFilter);
            try
            {
                AssignCollectors(doc, @base);
            }
            catch (Exception) { }
            JObj registry = NodesTrack.LoadBranches(@base);
            var recsByUid = new Dictionary<string, JObj>();
            foreach (JObj r in Records(registry))
            {
                // a node_uid that is not text can never be an instance's UniqueId
                var nu = r.Get("node_uid") as string;
                if (Py.Truthy(nu))
                    recsByUid[nu] = r;
            }

            var xs = new List<double>();
            var ys = new List<double>();
            var usedUids = new HashSet<string>();

            JArr M3(P3 p)
            {
                return new JArr { Py.Round(p.x * FT_TO_M, 3), Py.Round(p.y * FT_TO_M, 3),
                                  Py.Round(p.z * FT_TO_M, 3) };
            }

            var entries = new Dictionary<string, NetEntry>();

            NetEntry Entry(string name)
            {
                if (!entries.ContainsKey(name))
                {
                    JObj net = ParseNetwork(name);
                    entries[name] = new NetEntry
                    {
                        Obj = new JObj
                        {
                            { "name", net["name"] }, { "system", net["system"] },
                            { "flow", net["flow"] }, { "label", net["label"] },
                            { "node_uids", new JArr() }, { "nodes", new JArr() }, { "branches", new JArr() },
                            { "mains", new JArr() }, { "settings", null }, { "extras", new JArr() },
                        },
                    };
                }
                return entries[name];
            }

            void AddUsed(object uid)
            {
                var s = uid as string;
                if (s != null) usedUids.Add(s);
            }

            foreach (string tname in Py.Sorted(groups.Keys, s => s.ToLowerInvariant()))
            {
                foreach (FamilyInstance inst in groups[tname])
                {
                    (P3? oo, _) = ConnectFixtures.FixtureOutletInfo(inst);
                    P3 o;
                    if (oo == null)
                    {
                        try
                        {
                            XYZ lp = ((LocationPoint)inst.Location).Point;
                            o = (lp.X, lp.Y, lp.Z);
                        }
                        catch (Exception) { continue; }
                    }
                    else
                    {
                        o = oo.Value;
                    }
                    string uid = inst.UniqueId;
                    JObj rec = Py.Get(recsByUid, uid);
                    string coll = rec != null ? TextOrNull(rec.Get("collector")) : null;
                    NetEntry nw = Entry(coll ?? tname);
                    ((JArr)nw.Obj["node_uids"]).Add(uid);
                    usedUids.Add(uid);
                    double? dia = null;
                    try
                    {
                        dia = ConnectFixtures.NodeDiaMm(inst);
                    }
                    catch (Exception) { }
                    ((JArr)nw.Obj["nodes"]).Add(new JObj
                    {
                        { "uid", uid }, { "xyz", M3(o) },
                        { "dia_mm", dia.HasValue && dia.Value != 0.0 ? (object)Py.Round(dia.Value, 1) : null },
                        { "tracked", rec != null },
                    });
                    xs.Add(o.x);
                    ys.Add(o.y);
                    if (rec == null)
                        continue;
                    if (nw.Obj["settings"] == null)
                    {
                        object pt = rec.Get("pipe_type");
                        object st = rec.Get("sys_type");
                        nw.Obj["settings"] = new JObj
                        {
                            { "slope", rec.Get("slope") },
                            { "dia_mm", rec.Get("dia_mm") },
                            { "invert_m", rec.Get("invert_m") },
                            { "pipe_type", Py.Truthy(pt) ? pt : "" },
                            { "sys_type", Py.Truthy(st) ? st : "" },
                        };
                    }
                    var segs = new JArr();
                    foreach (string k in new[] { "down_uid", "sloped_uid", "stub_uid",
                                                 "elbow_uid", "elbow2_uid", "tee_uid" })
                    {
                        if (Py.Truthy(rec.Get(k)))
                            AddUsed(rec[k]);
                    }
                    foreach (string k in new[] { "down_uid", "sloped_uid", "stub_uid" })
                    {
                        Element p = NodesTrack.ByUid(doc, rec.Get(k) as string);
                        if (p is Pipe)
                        {
                            P3 pa, pb;
                            try
                            {
                                (pa, pb) = PipeEnds(p);
                            }
                            catch (Exception) { continue; }
                            segs.Add(new JArr { M3(pa), M3(pb), Py.Round(RevitUtil.Ft2Mm(PipeDiaFt(p)), 1) });
                            xs.Add(pa.x);
                            xs.Add(pb.x);
                            ys.Add(pa.y);
                            ys.Add(pb.y);
                        }
                    }
                    if (segs.Count > 0)
                        ((JArr)nw.Obj["branches"]).Add(new JObj { { "node_uid", uid }, { "segs", segs } });
                    if (Py.Truthy(rec.Get("main_line")))
                    {
                        LineKeyT k = LineKey(rec["main_line"]);
                        if (!nw.Lines.Contains(k))
                            nw.Lines.Add(k);
                    }
                }
            }

            foreach (NetEntry nw in entries.Values)
            {
                foreach (LineKeyT k in nw.Lines)
                {
                    P3 la = k.a, lb = k.b;
                    List<Pipe> pieces = NodesTrack.MainPieces(doc, la, lb);
                    if (pieces.Count == 0)
                        continue;
                    var ends = new List<P3>();
                    foreach (Pipe p in pieces)
                    {
                        try
                        {
                            usedUids.Add(p.UniqueId);
                            (P3 pa, P3 pb) = PipeEnds(p);
                            ends.Add(pa);
                            ends.Add(pb);
                        }
                        catch (Exception) { continue; }
                    }
                    if (ends.Count == 0)
                        continue;
                    (P3? rao, P3? rbo) = RunExtremes(ends);
                    P3 ra = rao.Value, rb = rbo.Value;
                    double diaFt = PipeDiaFt(pieces[0]);
                    double? grad = ConnectFixtures.MainGradient(ra, rb);
                    (P3 hi, P3 lo) = ra.z >= rb.z ? (ra, rb) : (rb, ra);
                    ((JArr)nw.Obj["mains"]).Add(new JObj
                    {
                        { "line_ft", new JArr { new JArr { la.x, la.y, la.z }, new JArr { lb.x, lb.y, lb.z } } },
                        { "a", M3(ra) }, { "b", M3(rb) },
                        { "dia_mm", Py.Round(RevitUtil.Ft2Mm(diaFt), 1) },
                        { "slope_n", grad.HasValue && grad.Value != 0.0 ? (object)Py.Round(grad.Value, 1) : null },
                        { "upper_invert_m", Py.Round((hi.z - diaFt / 2.0) * FT_TO_M, 3) },
                        { "lower_invert_m", Py.Round((lo.z - diaFt / 2.0) * FT_TO_M, 3) },
                        { "workset", PipeWorkset(doc, pieces[0]) },
                        { "pipe_type", RevitUtil.SafeName(doc.GetElement(pieces[0].GetTypeId())) },
                        { "sys_type", PipeSysName(doc, pieces[0]) },
                        { "pieces", pieces.Count },
                    });
                    foreach (P3 e in ends)
                    {
                        xs.Add(e.x);
                        ys.Add(e.y);
                    }
                }
            }

            // everything stamped with a pyMEP_Network value that isn't already
            // part of a tracked branch / main becomes the network's EXTRAS -
            // and a stamped value with no nodes becomes its own network
            Dictionary<string, List<Element>> stamped;
            try
            {
                stamped = NetParam.CollectByNetwork(doc);
            }
            catch (Exception) { stamped = new Dictionary<string, List<Element>>(); }
            foreach (string netName in Py.Sorted(stamped.Keys, s => s.ToLowerInvariant()))
            {
                var segs = new JArr();
                foreach (Element e in stamped[netName])
                {
                    P3 pa, pb;
                    try
                    {
                        if (usedUids.Contains(e.UniqueId) || !(e is Pipe))
                            continue;
                        (pa, pb) = PipeEnds(e);
                    }
                    catch (Exception) { continue; }
                    segs.Add(new JArr { M3(pa), M3(pb), Py.Round(RevitUtil.Ft2Mm(PipeDiaFt(e)), 1) });
                    xs.Add(pa.x);
                    xs.Add(pb.x);
                    ys.Add(pa.y);
                    ys.Add(pb.y);
                }
                if (segs.Count > 0)
                    Entry(netName).Obj["extras"] = segs;
            }

            var networks = new List<JObj>();
            foreach (NetEntry nw in entries.Values)
            {
                if (((JArr)nw.Obj["nodes"]).Count > 0 || ((JArr)nw.Obj["extras"]).Count > 0
                        || ((JArr)nw.Obj["mains"]).Count > 0)
                    networks.Add(nw.Obj);
            }
            Py.Sort(networks, n => ((string)n["name"]).ToLowerInvariant());

            double ox = xs.Count > 0 ? MinOf(xs) * FT_TO_M : 0.0;
            double oy = ys.Count > 0 ? MinOf(ys) * FT_TO_M : 0.0;
            ox = Py.Round(ox, 3);
            oy = Py.Round(oy, 3);

            void Shift(object point)
            {
                var p = (JArr)point;
                p[0] = Py.Round((double)p[0] - ox, 3);
                p[1] = Py.Round((double)p[1] - oy, 3);
            }

            foreach (JObj nw in networks)
            {
                foreach (object nd in (JArr)nw["nodes"])
                    Shift(((JObj)nd)["xyz"]);
                foreach (object br in (JArr)nw["branches"])
                {
                    foreach (object seg in (JArr)((JObj)br)["segs"])
                    {
                        Shift(((JArr)seg)[0]);
                        Shift(((JArr)seg)[1]);
                    }
                }
                foreach (object mr in (JArr)nw["mains"])
                {
                    Shift(((JObj)mr)["a"]);
                    Shift(((JObj)mr)["b"]);
                }
                foreach (object seg in (JArr)nw.Get("extras", new JArr()))
                {
                    Shift(((JArr)seg)[0]);
                    Shift(((JArr)seg)[1]);
                }
            }

            string model;
            try
            {
                model = doc.Title;
            }
            catch (Exception) { model = "model"; }
            var pipeTypes = new JArr();
            foreach (var t in ConnectFixtures.ListPipeTypeOptions(doc))
                pipeTypes.Add(t.name);
            var sysTypes = new JArr();
            foreach (var t in ConnectFixtures.ListSystemTypeOptions(doc))
                sysTypes.Add(t.name);
            return new JObj
            {
                { "kind", DATA_KIND }, { "version", 1 }, { "model", model },
                { "filter", nameFilter }, { "origin", new JArr { ox, oy } },
                { "worksets", new JArr(ListWorksets(doc)) },
                { "pipe_types", pipeTypes },
                { "sys_types", sysTypes },
                { "networks", new JArr(networks) },
            };
        }

        // min(values): the first smallest
        private static double MinOf(List<double> values)
        {
            double m = values[0];
            for (int i = 1; i < values.Count; i++)
                if (values[i] < m) m = values[i];
            return m;
        }

        /// <summary>Store the dashboard payload in the project's file store; returns the path.</summary>
        public static string WriteNetworksJson(string @base, JObj data)
        {
            if (!Directory.Exists(@base))
                Directory.CreateDirectory(@base);
            string path = Path.Combine(@base, NETWORKS_JSON);
            Json.Dump(data, path, 1, true);
            return path;
        }

        // ---------------------------------------------------------------------------
        // Revit API access - applying the dashboard's edits
        // ---------------------------------------------------------------------------

        // Drop every piece of the run onto the a2-b2 gradient (plan positions stay; Z projects), one transaction.
        private static void SetMainRun(Document doc, List<Pipe> pieces, P3 a2, P3 b2)
        {
            var t = new Transaction(doc, Brand.Text("Re-grade main run"));
            t.Start();
            try
            {
                foreach (Pipe p in pieces)
                {
                    (P3 pa, P3 pb) = PipeEnds(p);
                    var na = new XYZ(pa.x, pa.y, ProjectZ(pa, a2, b2));
                    var nb = new XYZ(pb.x, pb.y, ProjectZ(pb, a2, b2));
                    ((LocationCurve)p.Location).Curve = Line.CreateBound(na, nb);
                }
                t.Commit();
            }
            catch (Exception)
            {
                t.RollBack();
                throw;
            }
        }

        private static void SetWorksets(Document doc, IEnumerable<Element> elements, int? wsInt)
        {
            if (wsInt == null)
                return;
            var els = new List<Element>();
            foreach (Element e in elements)
                if (e != null) els.Add(e);
            if (els.Count == 0)
                return;
            var t = new Transaction(doc, Brand.Text("Set workset"));
            t.Start();
            try
            {
                foreach (Element e in els)
                    SetWorkset(e, wsInt);
                t.Commit();
            }
            catch (Exception)
            {
                t.RollBack();
                throw;
            }
        }

        private static List<Element> BranchElements(Document doc, JObj rec)
        {
            var res = new List<Element>();
            foreach (string k in new[] { "down_uid", "sloped_uid", "elbow_uid", "tee_uid" })
            {
                Element el = NodesTrack.ByUid(doc, rec.Get(k) as string);
                if (el != null)
                    res.Add(el);
            }
            return res;
        }

        /// <summary>
        /// Adapt the model to a dashboard edits file, all in ONE undo step.
        ///
        /// Per network edit: branch settings (dia / gradient / pipe / system
        /// type) rebuild the network's tracked branches; main settings (dia /
        /// gradient / an end invert) delete-heal ALL branches teeing into that
        /// main line first (whatever network they belong to - the main is
        /// shared geometry), reshape the main, then rebuild everything against
        /// it; a workset name moves main + branches over. Returns a summary;
        /// the registry is refreshed.
        /// </summary>
        public static ApplySummary ApplyEdits(Document doc, string @base, JObj editsData, Action<string> log = null)
        {
            void Say(string m)
            {
                if (log != null)
                    log(m);
            }

            JObj registry = NodesTrack.LoadBranches(@base);
            var recs = (JArr)registry["branches"];
            var summary = new ApplySummary();

            var tg = new TransactionGroup(doc, Brand.Text("Drainage dashboard edits"));
            tg.Start();
            try
            {
                NetParam.EnsureNetworkParam(doc);
                object editsObj = editsData.Get("edits", new JArr());
                foreach (object editItem in (JArr)editsObj)
                {
                    var edit = (JObj)editItem;
                    object netNameObj = edit.Get("network");
                    if (!Py.Truthy(netNameObj)) netNameObj = "?";
                    Say(Py.Fmt("**{}**:", netNameObj));
                    // set(edit.get("node_uids") or [])
                    object uidsObj = edit.Get("node_uids");
                    var uids = new HashSet<string>();
                    bool anyUids = false;
                    if (Py.Truthy(uidsObj))
                    {
                        foreach (object u in Iterate(uidsObj))
                        {
                            anyUids = true;
                            var su = u as string;
                            if (su != null) uids.Add(su);
                        }
                    }
                    var netRecs = new List<JObj>();
                    foreach (object item in recs)
                    {
                        var r = (JObj)item;
                        if (anyUids)
                        {
                            var nu = r.Get("node_uid") as string;
                            if (nu != null && uids.Contains(nu))
                                netRecs.Add(r);
                        }
                        else
                        {
                            object nl = r.Get("node_label");
                            string label = Py.Truthy(nl) ? (nl as string ?? Py.Str(nl)) : "";
                            if (Py.EndsWith(label, netNameObj as string ?? Py.Str(netNameObj)))
                                netRecs.Add(r);
                        }
                    }
                    object beObj = edit.Get("branch");
                    JObj branchEdit = Py.Truthy(beObj) ? (JObj)beObj : new JObj();
                    object wsName = edit.Get("workset");
                    int? wsInt = WorksetIdInt(doc, wsName);
                    if (Py.Truthy(wsName) && wsInt == null)
                        Say(Py.Fmt("  ! workset '{}' not found in this model - workset " +
                                   "left alone", wsName));
                    object meObj = edit.Get("mains");
                    JArr mainEdits = Py.Truthy(meObj) ? (JArr)meObj : new JArr();
                    bool geomBranch = false;
                    foreach (string k in new[] { "dia_mm", "slope", "pipe_type", "sys_type" })
                        if (branchEdit.ContainsKey(k)) geomBranch = true;
                    bool touched = false;

                    // ---- mains first: reshape shared geometry --------------------
                    var rebuiltLines = new Dictionary<LineKeyT, ((P3 a, P3 b) oldLine, (P3 a, P3 b) newLine,
                                                                 List<JObj> lineRecs)>();
                    var rebuiltOrder = new List<LineKeyT>();
                    foreach (object meItem in mainEdits)
                    {
                        var me = (JObj)meItem;
                        object line = me.Get("line_ft");
                        if (!Py.Truthy(line))
                            continue;
                        LineKeyT key = LineKey(line);
                        P3 la = NodesTrack.Point(Item(line, 0));
                        P3 lb = NodesTrack.Point(Item(line, 1));
                        bool geomMain = me.Get("dia_mm") != null || me.Get("slope") != null
                                        || me.Get("invert_m") != null;
                        if (!geomMain)
                        {
                            if (wsInt != null)
                            {
                                List<Pipe> pcs = NodesTrack.MainPieces(doc, la, lb);
                                SetWorksets(doc, pcs, wsInt);
                                summary.Worksets += pcs.Count;
                                touched = true;
                            }
                            continue;
                        }
                        touched = true;
                        var lineRecs = new List<JObj>();
                        foreach (object item in recs)
                        {
                            var r = (JObj)item;
                            if (Py.Truthy(r.Get("main_line")) && LineKey(r["main_line"]).Equals(key))
                                lineRecs.Add(r);
                        }
                        foreach (JObj r in lineRecs)
                        {
                            try
                            {
                                P3? teePt = NodesTrack.DeleteBranch(doc, r, log: log);
                                NodesTrack.HealMain(doc, teePt, la, lb, log: log);
                            }
                            catch (Exception ex)
                            {
                                Say(Py.Fmt("  ! couldn't clear a branch off the main " +
                                           "({})", ExcText(ex)));
                            }
                        }
                        List<Pipe> pieces = NodesTrack.MainPieces(doc, la, lb);
                        if (pieces.Count == 0)
                        {
                            Say("  ! no pipe found on the stored main line - " +
                                "main edit skipped");
                            summary.Failed += 1;
                            continue;
                        }
                        if (Py.Truthy(me.Get("dia_mm")))
                        {
                            foreach (Pipe p in pieces)
                            {
                                try
                                {
                                    ConnectFixtures.SetPipeDia(doc, p, Py.Float(me["dia_mm"]));
                                }
                                catch (Exception ex)
                                {
                                    Say(Py.Fmt("  ! couldn't resize a main piece " +
                                               "({})", ExcText(ex)));
                                }
                            }
                        }
                        var ends = new List<P3>();
                        foreach (Pipe p in pieces)
                        {
                            (P3 pa, P3 pb) = PipeEnds(p);
                            ends.Add(pa);
                            ends.Add(pb);
                        }
                        (P3? rao, P3? rbo) = RunExtremes(ends);
                        P3 ra = rao.Value, rb = rbo.Value;
                        double diaFt = PipeDiaFt(pieces[0]);
                        // the edit's raw values as new_main_ends uses them: a slope that is set
                        // and not a number fails the edit (the Python divides by it on every path)
                        object slopeRaw = me.Get("slope");
                        double? slopeN = Py.Truthy(slopeRaw) ? Num(slopeRaw) : (double?)null;
                        object keepRaw = me.Get("keep");
                        string keep = Py.Truthy(keepRaw) ? (keepRaw as string ?? "") : "lower";
                        string invertEnd = me.Get("invert_end") as string;
                        object invertRaw = me.Get("invert_m");
                        double? invertM = null;
                        if (invertRaw != null && (invertEnd == "upper" || invertEnd == "lower"))
                            invertM = Num(invertRaw);
                        (P3 a2, P3 b2) = NewMainEnds(ra, rb, diaFt, slopeN: slopeN, keep: keep,
                                                     invertEnd: invertEnd, invertM: invertM);
                        if (!(a2.Equals(ra) && b2.Equals(rb)))
                        {
                            SetMainRun(doc, pieces, a2, b2);
                            Say(Py.Fmt("  main re-shaped: {:.0f} mm, ends Z {:.3f} / " +
                                       "{:.3f} m",
                                       RevitUtil.Ft2Mm(PipeDiaFt(pieces[0])),
                                       a2.z * FT_TO_M, b2.z * FT_TO_M));
                        }
                        else
                        {
                            a2 = ra;
                            b2 = rb;
                        }
                        if (wsInt != null)
                        {
                            SetWorksets(doc, pieces, wsInt);
                            summary.Worksets += pieces.Count;
                        }
                        if (!rebuiltLines.ContainsKey(key))
                            rebuiltOrder.Add(key);
                        rebuiltLines[key] = ((la, lb), (a2, b2), lineRecs);
                        summary.Mains += 1;
                    }

                    // ---- rebuild branches ---------------------------------------
                    ElementId ptId = null, stId = null;
                    if (Py.Truthy(branchEdit.Get("pipe_type")))
                        ptId = NodesTrack.ResolveNamed(doc, typeof(PipeType), branchEdit["pipe_type"] as string);
                    if (Py.Truthy(branchEdit.Get("sys_type")))
                        stId = NodesTrack.ResolveNamed(doc, typeof(PipingSystemType), branchEdit["sys_type"] as string);

                    // NOTE: the Python walks rebuilt_lines.items() in its dict's hash order; this
                    // walks the main edits in file order (see the port report)
                    var toRebuild = new List<(JObj r, (P3 a, P3 b) line, bool mainMoved)>();
                    foreach (LineKeyT key in rebuiltOrder)
                    {
                        var entry = rebuiltLines[key];
                        foreach (JObj r in entry.lineRecs)
                            toRebuild.Add((r, entry.newLine, true));
                    }
                    if (geomBranch)
                    {
                        var covered = new List<JObj>();
                        foreach (var tr in toRebuild)
                            covered.Add(tr.r);
                        foreach (JObj r in netRecs)
                        {
                            if (covered.Exists(c => ReferenceEquals(c, r)) || !Py.Truthy(r.Get("main_line")))
                                continue;
                            (P3 la, P3 lb) = NodesTrack.MainLine(r);
                            try
                            {
                                P3? teePt = NodesTrack.DeleteBranch(doc, r, log: log);
                                NodesTrack.HealMain(doc, teePt, la, lb, log: log);
                                toRebuild.Add((r, (la, lb), false));
                            }
                            catch (Exception ex)
                            {
                                object nl = r.Get("node_label");
                                Say(Py.Fmt("  ! couldn't clear the branch of {} " +
                                           "({})", Py.Truthy(nl) ? nl : "?", ExcText(ex)));
                                summary.Failed += 1;
                            }
                        }
                    }

                    foreach (var tr in toRebuild)
                    {
                        JObj r = tr.r;
                        P3 la = tr.line.a, lb = tr.line.b;
                        bool mainMoved = tr.mainMoved;
                        var ruid = r.Get("node_uid") as string;
                        bool mine = !anyUids || (ruid != null && uids.Contains(ruid));
                        object label = r.Get("node_label");
                        if (!Py.Truthy(label)) label = r.Get("node_uid");
                        if (!Py.Truthy(label)) label = "?";
                        Element node = NodesTrack.ByUid(doc, ruid);
                        if (node == null)
                        {
                            Say(Py.Fmt("  {}: node gone - branch dropped", label));
                            RemoveRec(recs, r);
                            continue;
                        }
                        object slope = r.Get("slope");
                        object diaMm = r.Get("dia_mm");
                        object invert = r.Get("invert_m");
                        object ptn = r.Get("pipe_type"), stn = r.Get("sys_type");
                        ElementId rptId = null, rstId = null;
                        if (mine && geomBranch)
                        {
                            if (Py.Truthy(branchEdit.Get("slope")))
                                slope = Py.Float(branchEdit["slope"]);
                            if (Py.Truthy(branchEdit.Get("dia_mm")))
                                diaMm = Py.Float(branchEdit["dia_mm"]);
                            if (Py.Truthy(branchEdit.Get("pipe_type")))
                            {
                                ptn = branchEdit["pipe_type"];
                                rptId = ptId;
                            }
                            if (Py.Truthy(branchEdit.Get("sys_type")))
                            {
                                stn = branchEdit["sys_type"];
                                rstId = stId;
                            }
                        }
                        if (rptId == null)
                            rptId = NodesTrack.ResolveNamed(doc, typeof(PipeType), ptn as string);
                        if (rstId == null)
                            rstId = NodesTrack.ResolveNamed(doc, typeof(PipingSystemType), stn as string);
                        if (mainMoved)
                            invert = null;      // the main moved - meet it as it lies
                        try
                        {
                            List<Pipe> pieces = NodesTrack.MainPieces(doc, la, lb);
                            if (pieces.Count == 0)
                            {
                                Say(Py.Fmt("  ! {}: no main pipe on its line - branch " +
                                           "not rebuilt", label));
                                summary.Failed += 1;
                                RemoveRec(recs, r);
                                continue;
                            }
                            (P3? o, _) = ConnectFixtures.FixtureOutletInfo(node);
                            Pipe best = pieces[0];
                            double? bestd = null;
                            foreach (Pipe p in pieces)
                            {
                                var info = ConnectFixtures.MainPipeInfo(p);
                                double d = ConnectFixtures.PlanDistToSegment(o.Value, info.a, info.b);
                                if (bestd == null || d < bestd)
                                {
                                    best = p;
                                    bestd = d;
                                }
                            }
                            ConnectFixtures.BranchSummary res = ConnectFixtures.ConnectFixtureToMain(
                                doc, node, best, slope == null ? (double?)null : Num(slope), Num(diaMm),
                                invertM: invert == null ? (double?)null : Num(invert),
                                log: null, pipeTypeId: rptId,
                                systemTypeId: rstId, useRotation: true);
                            JObj newRec = NodesTrack.MakeRecord(node, res, slope, diaMm,
                                                                invert, Py.Truthy(ptn) ? ptn : "",
                                                                Py.Truthy(stn) ? stn : "",
                                                                (la, lb), label);
                            if (Py.Truthy(r.Get("collector")))
                                newRec["collector"] = r["collector"];
                            recs[IndexOfRec(recs, r)] = newRec;
                            try
                            {
                                var els = new List<Element> { node, res.Down,
                                                              res.Sloped, res.Stub,
                                                              res.Elbow, res.Elbow2,
                                                              res.Tee,
                                                              res.NewMainSegment };
                                els.AddRange(NetParam.WithConnectedFittings(
                                    new Element[] { res.Down, res.Sloped,
                                                    res.Stub }));
                                object collector = r.Get("collector");
                                // a collector that is not text fails the stamp (the Python calls .strip() on it) - silently
                                NetParam.StampNetwork(doc, els, Py.Truthy(collector)
                                                      ? (string)collector : NetParam.NodeNetworkName(node));
                            }
                            catch (Exception) { }
                            if (wsInt != null && mine)
                            {
                                SetWorksets(doc, BranchElements(doc, newRec), wsInt);
                                summary.Worksets += 1;
                            }
                            summary.Branches += 1;
                            touched = true;
                        }
                        catch (Exception ex)
                        {
                            Say(Py.Fmt("  ! {}: rebuild failed ({})", label, ExcText(ex)));
                            summary.Failed += 1;
                            RemoveRec(recs, r);
                        }
                    }

                    // ---- workset-only edits (no geometry touched) ---------------
                    if (wsInt != null && mainEdits.Count == 0 && !geomBranch)
                    {
                        foreach (JObj r in netRecs)
                        {
                            List<Element> els = BranchElements(doc, r);
                            SetWorksets(doc, els, wsInt);
                            summary.Worksets += els.Count;
                            touched = true;
                        }
                    }

                    if (touched)
                        summary.Networks += 1;
                    else
                        Say("  nothing to change");
                }
                tg.Assimilate();
            }
            catch (Exception)
            {
                try
                {
                    tg.RollBack();
                }
                catch (Exception) { }
                throw;
            }

            registry["branches"] = recs;
            NodesTrack.SaveBranches(@base, registry);
            return summary;
        }
    }
}
