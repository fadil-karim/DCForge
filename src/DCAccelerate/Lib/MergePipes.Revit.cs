using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DCAccelerate.Core;

using P3 = (double x, double y, double z);

namespace DCAccelerate.Lib
{
    /// <summary>Revit API access of pymep_merge_pipes.py.</summary>
    public static partial class MergePipes
    {
        /// <summary>What merge_chain returns (its summary dict).</summary>
        public sealed class MergeResult
        {
            public int Pipes { get; set; }
            public int Internal { get; set; }
            public int Reconnected { get; set; }
            public double DiaFt { get; set; }
            public ElementId NewId { get; set; }
            public P3 E0 { get; set; }
            public P3 E1 { get; set; }
            public bool WsMixed { get; set; }
        }

        /// <summary>A Revit Parameter seen through IParam.</summary>
        private sealed class RevitParam : IParam
        {
            private readonly Parameter _p;
            public RevitParam(Parameter p) { _p = p; }
            public bool HasValue { get { return _p.HasValue; } }
            public bool IsReadOnly { get { return _p.IsReadOnly; } }
            public string StorageType { get { return _p.StorageType.ToString(); } }
            public double AsDouble() { return _p.AsDouble(); }
            public int AsInteger() { return _p.AsInteger(); }
            public string AsString() { return _p.AsString(); }
            public object AsElementId() { return _p.AsElementId(); }

            public void Set(object value)
            {
                // IronPython picked the Set overload from the value's type
                if (value is double d) _p.Set(d);
                else if (value is int i) _p.Set(i);
                else if (value is string s) _p.Set(s);
                else if (value is ElementId id) _p.Set(id);
                else throw new ArgumentException("no Set overload for " + (value == null ? "None" : value.GetType().Name));
            }
        }

        /// <summary>A Revit Element seen through IParamHost (bip is a BuiltInParameter).</summary>
        private sealed class RevitParamHost : IParamHost
        {
            private readonly Element _el;
            public RevitParamHost(Element el) { _el = el; }

            public IParam GetParameter(object bip)
            {
                Parameter p = _el.get_Parameter((BuiltInParameter)bip);
                return p == null ? null : new RevitParam(p);
            }
        }

        /// <summary>
        /// [{'id', 'p0', 'p1', 'dia_ft', 'len_ft'}, ...] from Pipe elements
        /// (straight LocationCurve pipes only; others are skipped with a
        /// note). Returns (rows, notes).
        /// </summary>
        public static (List<Row> rows, List<string> notes) ReadPipeRows(IEnumerable<Element> pipes)
        {
            var rows = new List<Row>();
            var notes = new List<string>();
            foreach (Element p in pipes)
            {
                XYZ a, b;
                try
                {
                    Curve crv = ((LocationCurve)p.Location).Curve;
                    a = crv.GetEndPoint(0);
                    b = crv.GetEndPoint(1);
                }
                catch (Exception)
                {
                    notes.Add(Py.Fmt("'{}' (id {}): no straight location curve - " +
                                     "skipped", RevitUtil.SafeName(p), RevitUtil.IdValue(p.Id)));
                    continue;
                }
                double dia = 0.0;
                try
                {
                    Parameter dp = p.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
                    if (dp != null)
                        dia = dp.AsDouble();
                }
                catch (Exception) { }
                P3 p0 = (a.X, a.Y, a.Z);
                P3 p1 = (b.X, b.Y, b.Z);
                rows.Add(new Row(RevitUtil.IdValue(p.Id), p0, p1, dia, Len(Sub(p1, p0))));
            }
            return (rows, notes);
        }

        /// <summary>
        /// [(owner_element, owner_connector_origin)] for everything hooked to
        /// this pipe's connectors.
        /// </summary>
        public static List<(Element owner, XYZ origin)> PipeConnections(Element pipe)
        {
            var out_ = new List<(Element owner, XYZ origin)>();
            ConnectorSet conns;
            try
            {
                conns = ((MEPCurve)pipe).ConnectorManager.Connectors;
            }
            catch (Exception)
            {
                return out_;
            }
            foreach (Connector c in conns)
            {
                try
                {
                    if (!c.IsConnected)
                        continue;
                    foreach (Connector rf in c.AllRefs)
                    {
                        Element own = rf.Owner;
                        if (own == null || own.Id == pipe.Id)
                            continue;
                        XYZ org;
                        try
                        {
                            org = rf.Origin;
                        }
                        catch (Exception)
                        {
                            org = c.Origin;
                        }
                        out_.Add((own, org));
                    }
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return out_;
        }

        /// <summary>
        /// el.MEPModel.ConnectorManager when the element has an MEPModel, else
        /// el.ConnectorManager - which only MEP curves and fabrication parts
        /// have (anything else raised AttributeError in the Python).
        /// </summary>
        private static ConnectorManager FittingConnectorManager(Element el)
        {
            var fi = el as FamilyInstance;
            if (fi != null && fi.MEPModel != null)
                return fi.MEPModel.ConnectorManager;
            var curve = el as MEPCurve;
            if (curve != null)
                return curve.ConnectorManager;
            var fab = el as FabricationPart;
            if (fab != null)
                return fab.ConnectorManager;
            throw new MissingMemberException(el.GetType().Name, "ConnectorManager");
        }

        /// <summary>
        /// Replace one chain with a single pipe, inside ONE transaction.
        /// <paramref name="slopeN"/> re-grades the merged pipe at 1:slope_n with
        /// the <paramref name="keepEnd"/> ("top"/"bottom") level pinned exactly
        /// where it is; null keeps both extreme endpoints exactly.
        /// <paramref name="workset"/>: "keep" (the merged pipes' shared
        /// workset; the active one when they are mixed), "active" (always the
        /// user's CURRENT workset), or a workset id number to force one.
        /// Returns a summary; raises only when the new pipe cannot be created
        /// (in which case the transaction rolled back and nothing was deleted).
        /// </summary>
        public static MergeResult MergeChain(Document doc, IDictionary<long, Element> pipesById, IList<Row> chain,
                                             Action<string> log = null, double? slopeN = null,
                                             string keepEnd = "bottom", object workset = null)
        {
            void Say(string m)
            {
                if (log != null)
                    log(m);
            }

            if (workset == null) workset = "keep";   // the Python default
            var chainIds = chain.Select(r => r.Id).ToList();
            Row donorRow = Py.MaxBy(chain, r => r.LenFt);
            Element donor = pipesById[donorRow.Id];

            (P3 e0, P3 e1) = ChainExtremes(chain);
            if (slopeN.HasValue && slopeN.Value != 0.0)
            {
                (e0, e1) = RegradeExtremes(e0, e1, slopeN, keepEnd);
                Say(Py.Fmt("  re-graded at **1:{:g}**, the {} end's level kept as is",
                           slopeN.Value, keepEnd.ToUpperInvariant()));
            }
            var dias = Py.Sorted(new HashSet<double>(chain.Select(r => Py.Round(r.DiaFt, 6))));
            double dia = dias[dias.Count - 1];
            if (dias.Count > 1)
                Say(Py.Fmt("  ! mixed diameters {} mm - using the largest",
                           string.Join(", ", dias.Select(d => Py.Fmt("{:.0f}", RevitUtil.Ft2Mm(d))))));

            // fittings touching the chain, and where the run meets the world
            var links = new Dictionary<long, List<long>>();
            var linkInserts = new List<long>();
            var fitElems = new Dictionary<long, Element>();
            foreach (long rid in chainIds)
            {
                foreach ((Element own, XYZ org) in PipeConnections(pipesById[rid]))
                {
                    long oid = RevitUtil.IdValue(own.Id);
                    if (chainIds.Contains(oid))
                        continue;
                    if (!links.TryGetValue(oid, out List<long> l))
                    {
                        l = new List<long>();
                        links[oid] = l;
                    }
                    l.Add(rid);
                    linkInserts.Add(oid);
                    fitElems[oid] = own;
                }
            }
            // links.items() in IronPython 2.7's dict order
            var linksOrdered = IpyKeyOrder(linkInserts)
                .Select(k => new KeyValuePair<long, List<long>>(k, links[k])).ToList();
            (List<long> internalIds, List<long> boundary) = ClassifyFittings(linksOrdered, chainIds);

            ElementId typeId = donor.GetTypeId();
            ElementId lvlId = null;
            ElementId sysId = null;
            try
            {
                Parameter lp = donor.get_Parameter(BuiltInParameter.RBS_START_LEVEL_PARAM);
                if (lp != null)
                    lvlId = lp.AsElementId();
            }
            catch (Exception) { }
            try
            {
                Parameter sp = donor.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM);
                if (sp != null)
                    sysId = sp.AsElementId();
            }
            catch (Exception) { }
            if (lvlId == null || lvlId == ElementId.InvalidElementId
                || sysId == null || sysId == ElementId.InvalidElementId)
                throw new RuntimeError(Py.Fmt(
                    "Chain donor pipe '{}' has no level/system type - cannot " +
                    "rebuild the run.", RevitUtil.SafeName(donor)));

            // snapshot the donor's carried values NOW - the donor is deleted
            // before the new pipe exists, so reading it later returns nothing
            var donorHost = new RevitParamHost(donor);
            var donorVals = new List<(BuiltInParameter bip, object val)>();
            foreach (string bipName in DONOR_BIPS)
            {
                BuiltInParameter bip;
                if (Enum.TryParse(bipName, out bip))     // getattr(BuiltInParameter, name, None)
                    donorVals.Add((bip, ReadParam(donorHost, bip)));
            }

            // workset: keep it when every merged pipe shares one; mixed -> the
            // new pipe lands on the ACTIVE workset (and the user is told)
            var wsIds = new List<long?>();
            try
            {
                if (doc.IsWorkshared)
                    foreach (long rid in chainIds)
                        wsIds.Add(RevitUtil.IdValue(pipesById[rid].WorksetId));
            }
            catch (Exception)
            {
                wsIds = new List<long?>();
            }
            (long? wsChoice, bool wsMixed) = WorksetDecision(wsIds);
            if (workset as string == "active")
            {
                // the user's CURRENT workset, whatever the merged pipes carry
                wsChoice = null;
                wsMixed = false;
                try
                {
                    if (doc.IsWorkshared)
                        wsChoice = RevitUtil.IdValue(doc.GetWorksetTable().GetActiveWorksetId());
                }
                catch (Exception)
                {
                    wsChoice = null;
                }
            }
            else if (workset as string != "keep")
            {
                // int(workset)
                wsChoice = workset is string ws ? Py.Int(ws) : Convert.ToInt64(workset);
                wsMixed = false;
            }

            Pipe newPipe;
            int reconnected = 0;
            var t = new Transaction(doc, Brand.Text("Merge pipe run"));
            t.Start();
            try
            {
                foreach (long fid in internalIds)
                {
                    try
                    {
                        doc.Delete(fitElems[fid].Id);
                    }
                    catch (Exception) { }
                }
                foreach (long rid in chainIds)
                {
                    try
                    {
                        doc.Delete(pipesById[rid].Id);
                    }
                    catch (Exception) { }
                }

                newPipe = Pipe.Create(doc, sysId, typeId, lvlId,
                                      new XYZ(e0.x, e0.y, e0.z),
                                      new XYZ(e1.x, e1.y, e1.z));
                var newHost = new RevitParamHost(newPipe);
                foreach ((BuiltInParameter bip, object val) in donorVals)   // segment first, then diameter
                    WriteParam(newHost, bip, val);
                Parameter dp = newPipe.get_Parameter(
                    BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
                if (dp != null && !dp.IsReadOnly)
                    dp.Set(dia);
                if (wsChoice.HasValue)
                {
                    try
                    {
                        Parameter wp = newPipe.get_Parameter(
                            BuiltInParameter.ELEM_PARTITION_PARAM);
                        if (wp != null && !wp.IsReadOnly)
                            wp.Set((int)wsChoice.Value);
                    }
                    catch (Exception) { }
                }

                // reconnect the run's boundary fittings: their orphaned
                // connector sits exactly on the new pipe's endpoint
                List<Connector> newConns;
                try
                {
                    newConns = new List<Connector>();
                    foreach (Connector nc in newPipe.ConnectorManager.Connectors)
                        newConns.Add(nc);
                }
                catch (Exception)
                {
                    newConns = new List<Connector>();
                }
                foreach (long fid in boundary)
                {
                    Element el = fitElems[fid];
                    try
                    {
                        ConnectorManager cm = FittingConnectorManager(el);
                        foreach (Connector c in cm.Connectors)
                        {
                            if (c.IsConnected)
                                continue;
                            foreach (Connector nc in newConns)
                            {
                                if (c.Origin.DistanceTo(nc.Origin) <= CONN_TOL_FT)
                                {
                                    c.ConnectTo(nc);
                                    reconnected += 1;
                                    break;
                                }
                            }
                        }
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
                t.Commit();
            }
            catch (Exception)
            {
                t.RollBack();
                throw;
            }
            finally
            {
                t.Dispose();
            }

            Say(Py.Fmt("  merged {} pipes -> 1 ({:.0f} mm), deleted {} coupling(s), " +
                       "reconnected {} end(s)",
                       chainIds.Count, RevitUtil.Ft2Mm(dia), internalIds.Count, reconnected));
            if (wsMixed)
            {
                string act = "";
                try
                {
                    WorksetTable wt = doc.GetWorksetTable();
                    act = wt.GetWorkset(wt.GetActiveWorksetId()).Name;
                }
                catch (Exception) { }
                Say(Py.Fmt("  ! the merged pipes were on DIFFERENT worksets - the new " +
                           "pipe is on the ACTIVE workset{}",
                           !string.IsNullOrEmpty(act) ? Py.Fmt(" '{}'", act) : ""));
            }
            return new MergeResult
            {
                Pipes = chainIds.Count,
                Internal = internalIds.Count,
                Reconnected = reconnected,
                DiaFt = dia,
                NewId = newPipe.Id,
                E0 = e0,
                E1 = e1,
                WsMixed = wsMixed,
            };
        }
    }
}
