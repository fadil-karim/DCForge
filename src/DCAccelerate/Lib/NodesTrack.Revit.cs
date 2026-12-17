using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DCAccelerate.Core;

using P2 = (double x, double y);
using P3 = (double x, double y, double z);

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_nodes_track.py (the registry and the pure
    // geometry decisions live in src/DCAccelerate.Core/Lib/NodesTrack.cs).
    public static partial class NodesTrack
    {
        // "{}".format(ex): under IronPython 2.7 a KeyError prints its bare key (no quotes, unlike CPython) - the message
        private static string ExcText(Exception ex)
        {
            return ex.Message;
        }

        // ---------------------------------------------------------------------------
        // Revit API access
        // ---------------------------------------------------------------------------

        /// <summary>The registry record for one built branch.</summary>
        public static JObj MakeRecord(Element node, ConnectFixtures.BranchSummary result, double? slope, double? diaMm,
                                      double? invertM, string ptName, string stName, (P3 a, P3 b) mainLine,
                                      string label)
        {
            return MakeRecord(node, result, (object)slope, (object)diaMm, (object)invertM, (object)ptName,
                              (object)stName, mainLine, (object)label);
        }

        /// <summary>
        /// The registry record for one built branch, with the settings exactly
        /// as another record holds them (rec["slope"], rec["dia_mm"],
        /// rec.Get("invert_m"), ...): they are stored untouched, so a whole
        /// number stays a whole number in the file.
        /// </summary>
        public static JObj MakeRecord(Element node, ConnectFixtures.BranchSummary result, object slope, object diaMm,
                                      object invertM, object ptName, object stName, (P3 a, P3 b) mainLine,
                                      object label)
        {
            return MakeRecord(node, result, slope, diaMm, invertM, ptName, stName,
                              new JArr { PointList(mainLine.a), PointList(mainLine.b) }, label);
        }

        // main_line already as the two stored lists
        private static JObj MakeRecord(Element node, ConnectFixtures.BranchSummary result, object slope, object diaMm,
                                       object invertM, object ptName, object stName, JArr mainLine, object label)
        {
            string Uid(Element el)
            {
                try
                {
                    return el != null ? el.UniqueId : null;
                }
                catch (Exception) { return null; }
            }

            (P3? o, _) = ConnectFixtures.FixtureOutletInfo(node);
            JArr pose;
            try
            {
                pose = ConnectFixtures.NodePose(node);
            }
            catch (Exception) { pose = null; }
            return new JObj
            {
                { "node_uid", Uid(node) }, { "node_label", label },
                { "outlet", o != null ? PointList(o.Value) : null },
                { "down_uid", Uid(result.Down) },
                { "sloped_uid", Uid(result.Sloped) },
                { "stub_uid", Uid(result.Stub) },
                { "elbow_uid", Uid(result.Elbow) },
                { "elbow2_uid", Uid(result.Elbow2) },
                { "tee_uid", Uid(result.Tee) },
                { "end", PointList(result.End) },
                { "mode", result.Mode }, { "pose", pose },
                { "slope", slope }, { "dia_mm", diaMm }, { "invert_m", invertM },
                { "pipe_type", Py.Truthy(ptName) ? ptName : "" }, { "sys_type", Py.Truthy(stName) ? stName : "" },
                { "main_line", mainLine },
            };
        }

        public static Element ByUid(Document doc, string uid)
        {
            if (string.IsNullOrEmpty(uid))
                return null;
            try
            {
                return doc.GetElement(uid);
            }
            catch (Exception) { return null; }
        }

        // _by_uid(doc, rec.get(key)): a stored id that is not text finds nothing
        private static Element ByUid(Document doc, JObj rec, string key)
        {
            return ByUid(doc, rec.Get(key) as string);
        }

        /// <summary>
        /// UniqueIds of nodes whose tracked branch is still alive - the
        /// 'already connected' signal for branches that don't physically hook
        /// to the outlet connector (Drop Pipe OFF runs).
        /// </summary>
        public static HashSet<string> TrackedNodeUids(Document doc, string @base)
        {
            var res = new HashSet<string>();
            foreach (object item in (JArr)LoadBranches(@base)["branches"])
            {
                var rec = (JObj)item;
                object uid = rec.Get("node_uid");
                if (!Py.Truthy(uid))
                    continue;
                foreach (string k in new[] { "down_uid", "sloped_uid", "stub_uid" })
                {
                    if (Py.Truthy(rec.Get(k)) && ByUid(doc, rec, k) != null)
                    {
                        // a uid that is not text can never be a node's UniqueId: it is left out of the set
                        var text = uid as string;
                        if (text != null) res.Add(text);
                        break;
                    }
                }
            }
            return res;
        }

        /// <summary>
        /// drop_first / drop_last of an OLD record (no mode key), inferred
        /// from which tracked pipe starts at the outlet. null = ambiguous.
        /// </summary>
        public static string StoredMode(Document doc, JObj rec)
        {
            object mode = rec.Get("mode");
            if (Py.Truthy(mode))
                return mode as string ?? Py.Str(mode);    // a mode that is not text only ever differs from the wanted one
            object o = rec.Get("outlet");
            Element down = ByUid(doc, rec, "down_uid");
            Element sloped = ByUid(doc, rec, "sloped_uid");
            if (!Py.Truthy(o) || down == null || sloped == null)
                return null;
            P3 op = Point(o);
            var ox = new XYZ(op.x, op.y, op.z);
            foreach ((Element el, string inferred) in new[] { (down, "drop_first"), (sloped, "drop_last") })
            {
                try
                {
                    Curve crv = ((LocationCurve)el.Location).Curve;
                    for (int i = 0; i < 2; i++)
                    {
                        if (crv.GetEndPoint(i).DistanceTo(ox) <= MOVE_TOL_FT * 4)
                            return inferred;
                    }
                }
                catch (Exception) { continue; }
            }
            return null;
        }

        /// <summary>
        /// (changed, why): would the branch be built differently TODAY -
        /// node turned, or its Drop Pipe toggled? Records carry the pose
        /// signature; older ones fall back to inference.
        /// </summary>
        public static (bool changed, string why) ShapeChanged(Document doc, JObj rec, Element node, P3 lineA, P3 lineB)
        {
            return ShapeChanged(doc, rec, node, () => lineA, () => lineB);
        }

        // the main line handed over unread: the Python looks inside the stored line only on the legacy path
        private static (bool changed, string why) ShapeChanged(Document doc, JObj rec, Element node, Func<P3> lineA,
                                                               Func<P3> lineB)
        {
            JArr poseNow;
            try
            {
                poseNow = ConnectFixtures.NodePose(node);
            }
            catch (Exception) { return (false, ""); }
            object stored = rec.Get("pose");
            if (stored != null)
            {
                if (PoseChanged(stored, poseNow))
                    return (true, "node turned / Drop Pipe changed");
                return (false, "");
            }
            // legacy record: infer what was built vs what would be built
            string want = ConnectFixtures.NodeDropPipe(node) ? "drop_first" : "drop_last";
            string was = StoredMode(doc, rec);
            if (was != null && was != want)
                return (true, "Drop Pipe changed");
            (P3? o, _) = ConnectFixtures.FixtureOutletInfo(node);
            if (o != null && Py.Truthy(rec.Get("end")))
            {
                P2? direction = null;
                foreach (P2 cand in ConnectFixtures.NodeDirections(node))
                {
                    if (ConnectFixtures.RayHitsMain(o.Value, cand, lineA(), lineB()) != null)
                    {
                        direction = cand;
                        break;
                    }
                }
                object slope = rec.Get("slope");
                object dia = rec.Get("dia_mm");
                ConnectFixtures.BranchGeometry pts = ConnectFixtures.BranchPoints(
                    o.Value, lineA(), lineB(),
                    Py.Truthy(slope) ? Num(slope) : 100.0,
                    RevitUtil.Mm2Ft(Py.Truthy(dia) ? Num(dia) : 100.0), null,
                    direction: direction,
                    dropPipe: want == "drop_first");
                double dx = pts.End.x - Num(Item(rec["end"], 0));
                double dy = pts.End.y - Num(Item(rec["end"], 1));
                if (Math.Sqrt(dx * dx + dy * dy) > LINE_TOL_FT)
                    return (true, "node turned");
            }
            return (false, "");
        }

        /// <summary>
        /// The id of the element of class <paramref name="cls"/> (PipeType,
        /// PipingSystemType, ...) called <paramref name="name"/>; null when
        /// there is none.
        /// </summary>
        public static ElementId ResolveNamed(Document doc, Type cls, string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;
            foreach (Element t in new FilteredElementCollector(doc).OfClass(cls))
            {
                try
                {
                    if (RevitUtil.SafeName(t) == name)
                        return t.Id;
                }
                catch (Exception) { continue; }
            }
            return null;
        }

        /// <summary>Every pipe currently lying ON the stored main line.</summary>
        public static List<Pipe> MainPieces(Document doc, P3 lineA, P3 lineB)
        {
            var res = new List<Pipe>();
            foreach (Element p in new FilteredElementCollector(doc).OfClass(typeof(Pipe)))
            {
                XYZ a, b;
                try
                {
                    Curve crv = ((LocationCurve)p.Location).Curve;
                    a = crv.GetEndPoint(0);
                    b = crv.GetEndPoint(1);
                }
                catch (Exception) { continue; }
                if (OnMainLine((a.X, a.Y, a.Z), (b.X, b.Y, b.Z),
                               lineA, lineB, LINE_TOL_FT))
                    res.Add((Pipe)p);
            }
            return res;
        }

        /// <summary>
        /// Delete the branch's elements (tee, elbow, pipes) in one
        /// transaction. Returns the tee's location for the heal (or the stored
        /// branch end).
        /// </summary>
        public static P3? DeleteBranch(Document doc, JObj rec, Action<string> log = null)
        {
            Element tee = ByUid(doc, rec, "tee_uid");
            P3? teePt = null;
            try
            {
                if (tee != null && tee.Location != null)
                {
                    XYZ lp = ((LocationPoint)tee.Location).Point;
                    teePt = (lp.X, lp.Y, lp.Z);
                }
            }
            catch (Exception) { }
            JArr storedEnd = null;
            if (teePt == null && Py.Truthy(rec.Get("end")))
                storedEnd = Listed(rec["end"]);
            var t = new Transaction(doc, Brand.Text("Remove node branch"));
            t.Start();
            try
            {
                foreach (string key in new[] { "tee_uid", "elbow_uid", "elbow2_uid", "stub_uid",
                                               "sloped_uid", "down_uid" })
                {
                    Element el = ByUid(doc, rec, key);
                    if (el != null)
                    {
                        try
                        {
                            doc.Delete(el.Id);
                        }
                        catch (Exception) { }
                    }
                }
                t.Commit();
            }
            catch (Exception)
            {
                t.RollBack();
                throw;
            }
            // the Python hands the stored end on as it is and the heal trips over a malformed one: raise at that moment
            if (storedEnd != null)
                teePt = Point(storedEnd);
            return teePt;
        }

        /// <summary>
        /// After the tee is gone, two main pieces end open at its point:
        /// stretch one over the other and delete the second, restoring one
        /// pipe. Skipped (with a note) when the open ends can't be found.
        /// </summary>
        public static bool HealMain(Document doc, P3? teePt, P3 lineA, P3 lineB, Action<string> log = null)
        {
            return HealMain(doc, teePt, () => lineA, () => lineB, log);
        }

        // the main line handed over unread: without a tee point the Python never looks at it
        private static bool HealMain(Document doc, P3? teePt, Func<P3> lineA, Func<P3> lineB, Action<string> log)
        {
            if (teePt == null)
                return false;
            var tp = new XYZ(teePt.Value.x, teePt.Value.y, teePt.Value.z);
            var cands = new List<(Pipe pipe, Connector conn)>();
            foreach (Pipe p in MainPieces(doc, lineA(), lineB()))
            {
                try
                {
                    foreach (Connector c in p.ConnectorManager.Connectors)
                    {
                        if (!c.IsConnected
                                && c.Origin.DistanceTo(tp) <= HEAL_TOL_FT)
                        {
                            cands.Add((p, c));
                            break;
                        }
                    }
                }
                catch (Exception) { continue; }
            }
            if (cands.Count != 2 || cands[0].pipe.Id == cands[1].pipe.Id)
            {
                if (log != null)
                    log(Py.Fmt("  ! couldn't heal the main at the old tee ({} open " +
                               "end(s) found) - join it by hand if needed",
                               cands.Count));
                return false;
            }
            Pipe pa = cands[0].pipe;
            Pipe pb = cands[1].pipe;
            Curve caCrv = ((LocationCurve)pa.Location).Curve;
            Curve cbCrv = ((LocationCurve)pb.Location).Curve;
            // keep pa: run it from ITS far end to pb's far end
            XYZ a0 = caCrv.GetEndPoint(0), a1 = caCrv.GetEndPoint(1);
            XYZ b0 = cbCrv.GetEndPoint(0), b1 = cbCrv.GetEndPoint(1);
            XYZ farA = a0.DistanceTo(tp) > a1.DistanceTo(tp) ? a0 : a1;
            XYZ farB = b0.DistanceTo(tp) > b1.DistanceTo(tp) ? b0 : b1;
            var t = new Transaction(doc, Brand.Text("Heal main pipe"));
            t.Start();
            try
            {
                doc.Delete(pb.Id);
                ((LocationCurve)pa.Location).Curve = Line.CreateBound(farA, farB);
                t.Commit();
            }
            catch (Exception)
            {
                t.RollBack();
                throw;
            }
            if (log != null)
                log("  main healed across the old tee point");
            return true;
        }

        /// <summary>
        /// The UPDATE pass over every tracked branch. Returns a summary; the
        /// registry is rewritten with the surviving/refreshed records.
        /// </summary>
        public static UpdateSummary UpdateBranches(Document doc, string @base, Action<string> log = null)
        {
            void Say(string m)
            {
                if (log != null)
                    log(m);
            }

            JObj data = LoadBranches(@base);
            var branches = (JArr)data["branches"];
            if (branches.Count == 0)
                return new UpdateSummary { Unchanged = 0, Rebuilt = 0, Removed = 0, Failed = 0,
                                           None = true };

            int unchanged = 0, rebuilt = 0, removed = 0, failed = 0;
            var kept = new JArr();

            var tg = new TransactionGroup(doc, Brand.Text("Update Nodes"));
            tg.Start();
            try
            {
                NetParam.EnsureNetworkParam(doc);
                foreach (object item in branches)
                {
                    var rec = (JObj)item;
                    object label = rec.Get("node_label");
                    if (!Py.Truthy(label)) label = rec.Get("node_uid");
                    if (!Py.Truthy(label)) label = "?";
                    Element node = ByUid(doc, rec, "node_uid");
                    // line_a, line_b: the two stored ends, read as points where a step needs them (as the Python does)
                    (object endA, object endB) = MainLineEnds(rec);
                    Func<P3> lineA = () => Point(endA);
                    Func<P3> lineB = () => Point(endB);

                    if (node == null)
                    {
                        Say(Py.Fmt("**{}**: node deleted - removing its branch",
                                   label));
                        try
                        {
                            P3? teePt = DeleteBranch(doc, rec, log: log);
                            HealMain(doc, teePt, lineA, lineB, log);
                            removed += 1;
                        }
                        catch (Exception ex)
                        {
                            Say(Py.Fmt("  ! couldn't remove the branch: {}", ExcText(ex)));
                            failed += 1;
                            kept.Add(rec);
                        }
                        continue;
                    }

                    (P3? o, _) = ConnectFixtures.FixtureOutletInfo(node);
                    if (o == null)
                    {
                        Say(Py.Fmt("**{}**: node has no outlet any more - left " +
                                   "alone", label));
                        kept.Add(rec);
                        continue;
                    }

                    bool branchAlive = true;
                    foreach (string k in new[] { "down_uid", "sloped_uid", "stub_uid" })
                    {
                        if (Py.Truthy(rec.Get(k)) && ByUid(doc, rec, k) == null)
                        {
                            branchAlive = false;
                            break;
                        }
                    }
                    if (Py.Truthy(rec.Get("outlet")) && branchAlive
                            && !OutletMoved(Point(rec["outlet"]), o.Value, MOVE_TOL_FT))
                    {
                        (bool changed, string why) = ShapeChanged(doc, rec, node, lineA,
                                                                  lineB);
                        if (!changed)
                        {
                            unchanged += 1;
                            kept.Add(rec);
                            continue;
                        }
                        Say(Py.Fmt("**{}**: {} - rebuilding its branch", label,
                                   why));
                    }
                    else
                    {
                        Say(Py.Fmt("**{}**: node moved - rebuilding its " +
                                   "branch", label));
                    }
                    try
                    {
                        P3? teePt = DeleteBranch(doc, rec, log: log);
                        HealMain(doc, teePt, lineA, lineB, log);
                        List<Pipe> pieces = MainPieces(doc, lineA(), lineB());
                        if (pieces.Count == 0)
                        {
                            Say("  ! no pipe found on the stored main line - " +
                                "record dropped");
                            failed += 1;
                            continue;
                        }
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
                        ElementId ptId = ResolveNamed(doc, typeof(PipeType), rec.Get("pipe_type") as string);
                        ElementId stId = ResolveNamed(doc, typeof(PipingSystemType),
                                                      rec.Get("sys_type") as string);
                        object slope = rec["slope"];
                        object diaMm = rec["dia_mm"];
                        object invertM = rec.Get("invert_m");
                        ConnectFixtures.BranchSummary r = ConnectFixtures.ConnectFixtureToMain(
                            doc, node, best, slope == null ? (double?)null : Num(slope), Num(diaMm),
                            invertM: invertM == null ? (double?)null : Num(invertM), log: log,
                            pipeTypeId: ptId, systemTypeId: stId,
                            useRotation: true);
                        JObj fresh = MakeRecord(
                            node, r, slope, diaMm,
                            invertM, rec.Get("pipe_type"),
                            rec.Get("sys_type"), new JArr { new JArr(Listed(endA)), new JArr(Listed(endB)) }, label);
                        kept.Add(fresh);
                        if (Py.Truthy(rec.Get("collector")))
                            fresh["collector"] = rec["collector"];
                        rebuilt += 1;
                        try
                        {
                            var els = new List<Element> { node, r.Down, r.Sloped,
                                                          r.Stub, r.Elbow,
                                                          r.Elbow2, r.Tee,
                                                          r.NewMainSegment };
                            els.AddRange(NetParam.WithConnectedFittings(
                                new Element[] { r.Down, r.Sloped, r.Stub }));
                            object collector = rec.Get("collector");
                            // a collector that is not text fails the stamp (the Python calls .strip() on it) - silently, here
                            NetParam.StampNetwork(doc, els, Py.Truthy(collector)
                                                  ? (string)collector : NetParam.NodeNetworkName(node));
                        }
                        catch (Exception) { }
                    }
                    catch (Exception ex)
                    {
                        Say(Py.Fmt("  ! rebuild failed: {}", ExcText(ex)));
                        failed += 1;
                    }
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

            data["branches"] = kept;
            SaveBranches(@base, data);
            return new UpdateSummary { Unchanged = unchanged, Rebuilt = rebuilt,
                                       Removed = removed, Failed = failed, None = false };
        }
    }
}
