using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using ML = DCAccelerate.Lib.MatchSectionsLogic;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Chamber Drawing Setup > Match Sections (port of
    /// 04_Chambers.panel/05_MatchSections.pushbutton/script.py): pair
    /// MANUALLY-DRAWN section views with their chambers, then rename them,
    /// store their placement (associate), or both.
    ///
    /// Sections made by Create Sections are already named and associated
    /// automatically - this tool serves sections that were drawn by hand
    /// around chambers.
    ///
    /// One shared dialog sequence: the chamber family TYPE, the WORKSET
    /// (skipped when the model is not workshared), the section TYPE(s) (the
    /// SIDE A/B is read from the type name) and a max match distance in mm.
    /// Each section is then matched to its nearest chamber by XY centre
    /// (greedy, closest pairing first); each chamber takes at most one SIDE A
    /// and one SIDE B section. Then: Rename + Associate, Rename only or
    /// Associate only, after a preview table that must be confirmed.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class MatchSectionsCommand : DcaCommand
    {
        // Revit internal units are feet; convert mm -> feet where needed.
        private const double MM_PER_FOOT = 304.8;

        private sealed class TypeOption
        {
            public string Label;
            public long TypeId;
            public Element Symbol;
        }

        private sealed class WsOption
        {
            public string Label;
            public long Wid;
        }

        private sealed class FamData
        {
            public FamilyInstance Inst;
            public (double x, double y) Centre;
            public string Mark;
        }

        private sealed class MatchPair
        {
            public View Sec;
            public FamilyInstance Inst;
            public string Mark;
            public string Side;
            public double DistFt;
        }

        // ---------------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------------
        private static string GetMark(Element inst)
        {
            Parameter p = inst.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
            if (p != null)
            {
                string v = p.AsString();
                if (!string.IsNullOrEmpty(v)) return Py.Strip(v);
            }
            return null;
        }

        private static string ElemName(Element elem)
        {
            // e.Name, then Element.Name.GetValue(e) - one and the same getter in C#
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    string n = elem.Name;
                    if (!string.IsNullOrEmpty(n)) return n;
                }
                catch (Exception)
                {
                }
            }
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
                catch (Exception)
                {
                }
            }
            return "?";
        }

        private static string TypeLabel(Element sym)
        {
            string fam;
            try
            {
                fam = ((FamilySymbol)sym).Family.Name;
            }
            catch (Exception)
            {
                fam = "?";
            }
            return Py.Fmt("{0} : {1}", fam, ElemName(sym));
        }

        private long? InstWorksetId(Element inst)
        {
            try
            {
                WorksetId wid = inst.WorksetId;
                if (wid != null) return RevitUtil.IdValue(wid);
            }
            catch (Exception)
            {
            }
            try
            {
                WorksetId wid = Doc.GetWorksetId(inst.Id);
                if (wid != null) return RevitUtil.IdValue(wid);
            }
            catch (Exception)
            {
            }
            return null;
        }

        private string WorksetName(long wsInt)
        {
            try
            {
                WorksetTable wtable = Doc.GetWorksetTable();
                Workset ws = wtable.GetWorkset(new WorksetId(checked((int)wsInt)));
                return ws.Name;
            }
            catch (Exception)
            {
                return Py.Fmt("<workset {0}>", wsInt);
            }
        }

        private static (double x, double y)? InstXy(Element inst)
        {
            var loc = inst.Location as LocationPoint;
            if (loc == null) return null;
            XYZ pt = loc.Point;
            return (pt.X, pt.Y);
        }

        protected override void Run()
        {
            Output output = Script.GetOutput();

            // ---------------------------------------------------------------------------
            // 1) Pick chamber family TYPE
            // ---------------------------------------------------------------------------
            IList<Element> instCollector = new FilteredElementCollector(Doc)
                .OfClass(typeof(FamilyInstance))
                .WhereElementIsNotElementType()
                .ToElements();

            var instByTypeid = new Dictionary<long, List<FamilyInstance>>();
            var symByTypeid = new Dictionary<long, Element>();
            foreach (Element el in instCollector)
            {
                var fi = (FamilyInstance)el;
                if (!(fi.Location is LocationPoint)) continue;
                ElementId tid = fi.GetTypeId();
                if (tid == null || tid == ElementId.InvalidElementId) continue;
                long key = RevitUtil.IdValue(tid);
                Py.SetDefault(instByTypeid, key, new List<FamilyInstance>());
                instByTypeid[key].Add(fi);
                if (!symByTypeid.ContainsKey(key))
                    symByTypeid[key] = Doc.GetElement(tid);
            }

            if (instByTypeid.Count == 0)
            {
                Forms.Alert("No placed point-based family instances found.", exitscript: true);
                throw Script.Exit();
            }

            var typeOptions = new List<TypeOption>();
            foreach (var kv in instByTypeid)
            {
                Element sym = Py.Get(symByTypeid, kv.Key, null);
                if (sym == null) continue;
                typeOptions.Add(new TypeOption
                {
                    Label = Py.Fmt("{0}   ({1} placed)", TypeLabel(sym), kv.Value.Count),
                    TypeId = kv.Key,
                    Symbol = sym,
                });
            }
            Py.Sort(typeOptions, d => d.Label.ToLowerInvariant());

            string pickedFam = Forms.SelectFromList(
                typeOptions.Select(d => d.Label).ToList(),
                title: "Select chamber family TYPE (type to search)",
                buttonName: "Use this family type");
            if (!Py.Truthy(pickedFam)) throw Script.Exit();

            TypeOption famChoice = null;
            foreach (TypeOption d in typeOptions)
            {
                if (d.Label == pickedFam)
                {
                    famChoice = d;
                    break;
                }
            }

            List<FamilyInstance> targetInstances = instByTypeid[famChoice.TypeId];
            string wsDisplay = "<not workshared>";

            // ---------------------------------------------------------------------------
            // 2) Pick workset
            // ---------------------------------------------------------------------------
            if (Doc.IsWorkshared)
            {
                var wsCounts = new Dictionary<long, int>();
                foreach (FamilyInstance fi in targetInstances)
                {
                    long? wid = InstWorksetId(fi);
                    if (wid == null) continue;
                    Py.SetDefault(wsCounts, wid.Value, 0);
                    wsCounts[wid.Value] += 1;
                }

                if (wsCounts.Count == 0)
                {
                    Forms.Alert("Could not read worksets; proceeding unfiltered.");
                    wsDisplay = "<unfiltered>";
                }
                else
                {
                    var wsOptions = new List<WsOption>();
                    foreach (var kv in wsCounts)
                    {
                        wsOptions.Add(new WsOption
                        {
                            Label = Py.Fmt("{0}   ({1} placed)", WorksetName(kv.Key), kv.Value),
                            Wid = kv.Key,
                        });
                    }
                    Py.Sort(wsOptions, d => d.Label.ToLowerInvariant());

                    string pickedWs = Forms.SelectFromList(
                        wsOptions.Select(d => d.Label).ToList(),
                        title: "Select WORKSET (type to search)",
                        buttonName: "Use this workset");
                    if (!Py.Truthy(pickedWs)) throw Script.Exit();

                    WsOption wsChoice = null;
                    foreach (WsOption d in wsOptions)
                    {
                        if (d.Label == pickedWs)
                        {
                            wsChoice = d;
                            break;
                        }
                    }

                    targetInstances = targetInstances
                        .Where(fi => InstWorksetId(fi) == wsChoice.Wid)
                        .ToList();
                    wsDisplay = WorksetName(wsChoice.Wid);

                    if (targetInstances.Count == 0)
                    {
                        Forms.Alert(Py.Fmt("No instances of '{0}' on workset '{1}'.",
                                           TypeLabel(famChoice.Symbol), WorksetName(wsChoice.Wid)),
                                    exitscript: true);
                        throw Script.Exit();
                    }
                }
            }

            // ---------------------------------------------------------------------------
            // 3) Pick section TYPE(s) - SIDE read from type name
            // ---------------------------------------------------------------------------
            IList<Element> allViews = new FilteredElementCollector(Doc).OfClass(typeof(View)).ToElements();

            var sectionsAll = new List<View>();
            foreach (Element el in allViews)
            {
                var v = (View)el;
                try
                {
                    if (v.IsTemplate) continue;
                    if (v.ViewType != ViewType.Section) continue;
                    if (v.Origin == null) continue;
                }
                catch (Exception)
                {
                    continue;
                }
                sectionsAll.Add(v);
            }

            if (sectionsAll.Count == 0)
            {
                Forms.Alert("No section views found in this model.", exitscript: true);
                throw Script.Exit();
            }

            var secSideOf = new Dictionary<long, string>();
            var groups = new Dictionary<string, List<View>>(StringComparer.Ordinal);
            foreach (View v in sectionsAll)
            {
                string tname;
                try
                {
                    Element vft = Doc.GetElement(v.GetTypeId());
                    tname = ElemName(vft);
                }
                catch (Exception)
                {
                    tname = "?";
                }
                string side = ML.SideFromTypeName(tname);
                if (side == null) continue;
                long sid = RevitUtil.IdValue(v.Id);
                secSideOf[sid] = side;
                Py.SetDefault(groups, tname, new List<View>());
                groups[tname].Add(v);
            }

            if (groups.Count == 0)
            {
                Forms.Alert("No section TYPES have 'SIDE A' or 'SIDE B' in their name.", exitscript: true);
                throw Script.Exit();
            }

            List<string> grpLabels = Py.Sorted(
                groups.Select(kv => Py.Fmt("{0}   ({1} sections)", kv.Key, kv.Value.Count)),
                s => s.ToLowerInvariant());
            var labelToType = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in groups)
                labelToType[Py.Fmt("{0}   ({1} sections)", kv.Key, kv.Value.Count)] = kv.Key;

            List<string> pickedGrp = Forms.SelectManyFromList(
                grpLabels,
                title: "Select section TYPE(s) to match - pick SIDE A and SIDE B types",
                buttonName: "Use these sections");
            if (pickedGrp == null || pickedGrp.Count == 0) throw Script.Exit();

            List<string> chosenTypes = pickedGrp.Select(p => labelToType[p]).ToList();
            var targetSections = new List<View>();
            foreach (string tname in chosenTypes)
                foreach (View sec in groups[tname])
                    targetSections.Add(sec);

            string chosenVft = string.Join(", ", chosenTypes);   // for the preview header

            // ---------------------------------------------------------------------------
            // 4) Match each section to nearest chamber (cap one per side per chamber)
            // ---------------------------------------------------------------------------
            string maxdStr = Forms.AskForString(
                @default: "3000",
                prompt: "Max distance (mm) a section can be from a chamber centre to match.\n" +
                        "Leave blank for no limit.",
                title: "Max match distance");
            if (maxdStr == null) throw Script.Exit();
            maxdStr = Py.Strip(maxdStr);
            double? maxD2;
            if (maxdStr == "")
            {
                maxD2 = null;
            }
            else
            {
                double mm;
                // (x / MM_PER_FOOT) ** 2 of a finite x too large to square raised
                // OverflowError ("math range error") inside the same try
                if (!Py.TryFloat(maxdStr, out mm) ||
                    (!double.IsInfinity(mm) && double.IsInfinity(Math.Pow(mm / MM_PER_FOOT, 2))))
                {
                    Forms.Alert("Enter a number in mm, or blank for no limit.", exitscript: true);
                    throw Script.Exit();
                }
                maxD2 = Math.Pow(mm / MM_PER_FOOT, 2);
            }

            var famData = new List<FamData>();
            foreach (FamilyInstance fi in targetInstances)
            {
                var centre = InstXy(fi);
                if (centre == null) continue;
                famData.Add(new FamData { Inst = fi, Centre = centre.Value, Mark = GetMark(fi) });
            }

            if (famData.Count == 0)
            {
                Forms.Alert("Selected chamber type has no usable placed instances.", exitscript: true);
                throw Script.Exit();
            }

            // Build every candidate (chamber, section, distance) pair within the limit,
            // then assign greedily by ascending distance so the closest pairings win.
            List<(double x, double y)> centres = famData.Select(f => f.Centre).ToList();
            var secPoints = new List<ML.SectionPoint>();
            foreach (View sec in targetSections)
            {
                XYZ o = sec.Origin;
                secPoints.Add(new ML.SectionPoint(RevitUtil.IdValue(sec.Id), o.X, o.Y));
            }
            var pairs = new List<MatchPair>();
            foreach (ML.Pair p in ML.MatchNearest(centres, secPoints, secSideOf, maxD2))
            {
                FamData fd = famData[p.Chamber];
                pairs.Add(new MatchPair
                {
                    Sec = targetSections[p.Section],
                    Inst = fd.Inst,
                    Mark = fd.Mark,
                    Side = p.Side,
                    DistFt = p.Dist,
                });
            }

            if (pairs.Count == 0)
            {
                Forms.Alert(ML.NoMatchMessage(TypeLabel(famChoice.Symbol), ML.NearestDistance(centres, secPoints),
                                              maxD2),
                            exitscript: true);
                throw Script.Exit();
            }

            // ---------------------------------------------------------------------------
            // 5) Mode: rename, associate, or both
            // ---------------------------------------------------------------------------
            string mode = Forms.Alert(
                Py.Fmt("{0} section(s) matched to '{1}' chamber(s).\n\n" +
                       "What should be done with the matched sections?",
                       pairs.Count, TypeLabel(famChoice.Symbol)),
                new[] { "Rename + Associate", "Rename only", "Associate only" });
            if (!Py.Truthy(mode)) throw Script.Exit();

            bool doRename = mode == "Rename + Associate" || mode == "Rename only";
            bool doAssoc = mode == "Rename + Associate" || mode == "Associate only";

            // ---------------------------------------------------------------------------
            // 6) Build association records (also feeds the preview table)
            // ---------------------------------------------------------------------------
            var newRecords = new JObj();
            foreach (MatchPair pr in pairs)
            {
                JObj rec = ChamberLinks.MakeRecord(pr.Sec, pr.Inst, pr.Mark);
                if (rec == null) continue;
                rec["side"] = pr.Side;
                newRecords[Py.Str(RevitUtil.IdValue(pr.Sec.Id))] = rec;
            }

            if (doAssoc && newRecords.Count == 0)
            {
                Forms.Alert("Could not build any association records.", exitscript: true);
                throw Script.Exit();
            }

            // ---------------------------------------------------------------------------
            // 7) Build the rename plan (skips chambers without a Mark)
            // ---------------------------------------------------------------------------
            var viewBySid = new Dictionary<long, View>();
            foreach (MatchPair pr in pairs) viewBySid[RevitUtil.IdValue(pr.Sec.Id)] = pr.Sec;
            var planned = ML.PlanRenames(pairs.Select(pr => (RevitUtil.IdValue(pr.Sec.Id), pr.Sec.Name, pr.Mark,
                                                             pr.Side, pr.DistFt)));
            List<ML.RenameItem> plan = planned.plan;
            List<string> noMark = planned.noMark;   // sections whose chamber has no Mark (cannot be renamed)

            // Existing view names for uniqueness. Exclude ONLY the sections actually
            // planned for a rename - a matched-but-unrenamed (or markless) section keeps
            // its current name, so that name must stay "taken"; excluding it would let a
            // new name collide with it and blow up the rename pass.
            var batchIds = new HashSet<long>(plan.Select(r => r.Sid));

            var usedNames = new List<string>();
            foreach (Element v in allViews)
            {
                try
                {
                    if (batchIds.Contains(RevitUtil.IdValue(v.Id))) continue;
                    usedNames.Add(v.Name);
                }
                catch (Exception)
                {
                }
            }

            ML.AssignNames(plan, usedNames);

            List<ML.RenameItem> changedPlan = plan.Where(r => r.Changed).ToList();
            int unchangedCount = plan.Count - changedPlan.Count;

            var planBySid = new Dictionary<long, ML.RenameItem>();
            foreach (ML.RenameItem r in plan) planBySid[r.Sid] = r;

            // ---------------------------------------------------------------------------
            // 8) Preview
            // ---------------------------------------------------------------------------
            output.PrintMd(Py.Fmt("### Match sections - preview ({0})", mode));
            output.PrintMd(Py.Fmt("**Chamber type:** {0}  |  **Workset:** {1}  |  **Section group(s):** {2}",
                                  TypeLabel(famChoice.Symbol), wsDisplay, chosenVft));
            var rows = new List<object[]>();
            foreach (MatchPair pr in pairs)
            {
                long sid = RevitUtil.IdValue(pr.Sec.Id);
                ML.RenameItem r = Py.Get(planBySid, sid, null);
                string newName = ML.PreviewNewName(doRename, r);
                object recObj = newRecords.Get(Py.Str(sid));
                var rec = recObj as JObj;
                string locTxt, rotTxt;
                if (rec != null)
                {
                    var offset = (JArr)rec["local_offset_mm"];
                    locTxt = Py.Fmt("{0:.0f}, {1:.0f}", offset[0], offset[1]);
                    rotTxt = Py.Fmt("{0:.1f}", rec["rel_angle_deg"]);
                }
                else
                {
                    locTxt = "-";
                    rotTxt = "-";
                }
                rows.Add(new object[]
                {
                    pr.Sec.Name,
                    newName,
                    Py.Truthy(pr.Mark) ? pr.Mark : "<no mark>",
                    pr.Side,
                    locTxt,
                    rotTxt,
                    Py.Fmt("{0:.0f} mm", pr.DistFt * MM_PER_FOOT),
                });
            }
            output.PrintTable(rows, new[] { "Section", "New name", "Mark", "Side", "Local dX,dY (mm)",
                                            "Rel rot (deg)", "Dist" });
            if (doRename && unchangedCount != 0)
                output.PrintMd(Py.Fmt("**{0} section(s) already correctly named** (left unchanged).", unchangedCount));
            if (doRename && noMark.Count > 0)
                output.PrintMd(Py.Fmt("**{0} section(s) cannot be renamed** (nearest chamber has no Mark).",
                                      noMark.Count));

            // Rename-only mode with nothing to rename: stop here.
            if (doRename && !doAssoc)
            {
                if (plan.Count == 0)
                {
                    Forms.Alert("None of the matched chambers has a Mark - nothing to rename.", exitscript: true);
                    throw Script.Exit();
                }
                if (changedPlan.Count == 0)
                {
                    Forms.Alert("All matched sections are already correctly named. Nothing to rename.",
                                exitscript: true);
                    throw Script.Exit();
                }
            }

            // ---------------------------------------------------------------------------
            // 9) Confirm
            // ---------------------------------------------------------------------------
            var actions = new List<string>();
            if (doRename)
                actions.Add(Py.Fmt("rename {0} section(s) ({1} already correct)", changedPlan.Count, unchangedCount));
            if (doAssoc)
                actions.Add(Py.Fmt("store {0} association(s)", newRecords.Count));
            if (!Forms.Alert(Py.Fmt("Proceed - {0}?", string.Join(" and ", actions)), yes: true, no: true))
                throw Script.Exit();

            // ---------------------------------------------------------------------------
            // 10) Apply renames (two-pass temp-name to avoid transient collisions).
            //     Only sections whose name actually changes are touched.
            // ---------------------------------------------------------------------------
            int renamed = 0;
            var renameErrors = new List<string>();
            if (doRename && changedPlan.Count > 0)
            {
                using (var t = new Transaction(Doc, Brand.Text("pyMEP: Match sections - rename")))
                {
                    t.Start();
                    try
                    {
                        // filled in insertion order; iterated below in IronPython's order
                        var tempMap = new List<(long eid, ML.RenameItem r)>();
                        foreach (ML.RenameItem r in changedPlan)
                        {
                            // Temp name is unique per element (keyed on the section's
                            // ElementId), so it can never collide with a leftover temp name
                            // from a previous failed run.
                            long eid = r.Sid;
                            try
                            {
                                viewBySid[eid].Name = Py.Fmt("__pymep_tmp_{0}", eid);
                                tempMap.Add((eid, r));
                            }
                            catch (Exception ex)
                            {
                                renameErrors.Add(Py.Fmt("{0}: {1}", r.Old, ex.Message));
                            }
                        }

                        // temp_map.items(): IronPython iterates an int-keyed dict in its
                        // hash-table order, not in insertion order
                        var tempByEid = new Dictionary<long, ML.RenameItem>();
                        foreach (var entry in tempMap) tempByEid[entry.eid] = entry.r;
                        foreach (long eid in MergePipes.IpyKeyOrder(tempMap.Select(e => e.eid).ToList()))
                        {
                            ML.RenameItem r = tempByEid[eid];
                            View view = viewBySid[eid];
                            Exception firstEx;
                            try
                            {
                                view.Name = r.New;
                                renamed += 1;
                                continue;
                            }
                            catch (Exception ex)
                            {
                                firstEx = ex;
                            }
                            // Retry ONCE with a fresh unique name computed against the LIVE
                            // current view names (some other view may hold the planned name).
                            var liveNames = new HashSet<string>(StringComparer.Ordinal);
                            foreach (Element v in new FilteredElementCollector(Doc).OfClass(typeof(View)))
                            {
                                try
                                {
                                    liveNames.Add(v.Name);
                                }
                                catch (Exception)
                                {
                                }
                            }
                            string retryName = ML.UniqueName(r.Base, liveNames);
                            try
                            {
                                view.Name = retryName;
                                r.New = retryName;
                                renamed += 1;
                                continue;
                            }
                            catch (Exception)
                            {
                            }
                            // Both attempts failed: NEVER leave the temp name behind -
                            // restore the section's original name and mark the row failed.
                            try
                            {
                                view.Name = r.Old;
                            }
                            catch (Exception restoreEx)
                            {
                                renameErrors.Add(Py.Fmt(
                                    "{0}: could not restore original name - view left " +
                                    "with temp name '__pymep_tmp_{1}' ({2})", r.Old, eid, restoreEx.Message));
                            }
                            renameErrors.Add(Py.Fmt("{0} -> {1}: {2}", r.Old, r.New, firstEx.Message));
                        }
                        t.Commit();
                    }
                    catch (Exception ex)
                    {
                        t.RollBack();
                        Forms.Alert(Py.Fmt("Rename transaction failed, no changes made:\n{0}", ex.Message),
                                    exitscript: true);
                        throw Script.Exit();
                    }
                }
            }

            // ---------------------------------------------------------------------------
            // 11) Save associations (merge into any existing links; one save)
            // ---------------------------------------------------------------------------
            bool assocSaved = false;
            Exception assocReadError = null;
            Exception assocWriteError = null;
            string path = null;
            JObj data = null;
            if (doAssoc)
            {
                // Keep the stored section names in sync with any renames just applied
                // (reads the LIVE view name, so retries/restores are reflected too).
                foreach (ML.RenameItem r in plan)
                {
                    string key = Py.Str(r.Sid);
                    if (newRecords.ContainsKey(key))
                    {
                        try
                        {
                            ((JObj)newRecords[key])["section_name"] = viewBySid[r.Sid].Name;
                        }
                        catch (Exception)
                        {
                        }
                    }
                }
                bool readOk;
                try
                {
                    data = ChamberLinks.LoadLinks(Doc);
                    readOk = true;
                }
                catch (ChamberLinks.LinksReadError ex)
                {
                    // Existing links file is unreadable/corrupt: do NOT overwrite it.
                    assocReadError = ex;
                    readOk = false;
                    Forms.Alert(Py.Fmt(
                        "The chamber-section links file exists but could not be read:\n\n" +
                        "{0}\n\nAssociations were NOT saved (the file was left " +
                        "untouched; any renames above were still applied).\n\n" +
                        "Fix or delete the file, then run 'Associate only' " +
                        "again.", ex.Message));
                }
                if (readOk)
                {
                    foreach (var kv in newRecords) data[kv.Key] = kv.Value;
                    // Never let an IO failure here kill the script: the rename
                    // transaction has already committed, so the final report (renames
                    // included) must still print.
                    try
                    {
                        path = ChamberLinks.SaveLinks(Doc, data);
                        assocSaved = true;
                    }
                    catch (Exception ex)
                    {
                        assocWriteError = ex;
                    }
                }
            }

            // ---------------------------------------------------------------------------
            // 12) Report
            // ---------------------------------------------------------------------------
            output.PrintMd("### Match sections - done");
            if (doRename)
                output.PrintMd(Py.Fmt("**Renamed {0} of {1} section(s) ({2} already correct).**",
                                      renamed, changedPlan.Count, unchangedCount));
            if (doAssoc)
            {
                if (assocSaved)
                {
                    output.PrintMd(Py.Fmt("**Saved {0} association(s).**", newRecords.Count));
                    output.PrintMd(Py.Fmt("Stored at: `{0}`", path));
                    output.PrintMd(Py.Fmt("Total associations on file: {0}", data.Count));
                }
                else if (assocWriteError != null)
                {
                    output.PrintMd(Py.Fmt("**associations NOT saved: {0}**", assocWriteError.Message));
                }
                else
                {
                    output.PrintMd(Py.Fmt("**Associations NOT saved - links file unreadable:** {0}",
                                          assocReadError.Message));
                }
            }
            if (renameErrors.Count > 0)
            {
                output.PrintMd(Py.Fmt("**{0} rename error(s):**", renameErrors.Count));
                foreach (string e in renameErrors)
                    output.PrintMd("- " + e);
            }
        }
    }
}
