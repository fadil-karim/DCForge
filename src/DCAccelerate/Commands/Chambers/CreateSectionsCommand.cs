using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;
using CS = DCAccelerate.Lib.ChamberSections;
using Logic = DCAccelerate.Lib.CreateSectionsLogic;
using SC = DCAccelerate.Lib.SectionCut;
using Vec3 = (double x, double y, double z);

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Chamber Drawing Setup > Create Sections (port of
    /// 04_Chambers.panel/02_CreateSections.pushbutton/script.py).
    ///
    /// Create Chamber Sections - pick chamber family instances in ONE dialog
    /// and build a section view on each side that cuts pipework, each looking
    /// inward toward the chamber centre and aligned to the chamber's rotation.
    ///
    /// For each chosen chamber the candidate sections sit on its four LOCAL
    /// sides (+X, +Y, -X, -Y). With the pipework check on, a side whose plane
    /// no pipe, conduit, duct, cable tray or fitting (model or loaded link)
    /// crosses within the crop is dropped - unless no side cuts anything, when
    /// all four are kept. Survivors are named "{Mark} SIDE A", "SIDE B" ... in
    /// side order (the ElementId when there is no Mark), and each section's
    /// placement relative to its chamber is stored so Update Positions can
    /// re-place it.
    ///
    /// Sheets Full Pipeline runs this headless through
    /// <see cref="PipelineHandoff.Pipe"/>: options under "sections"
    /// ({"chambers": elements, "size_mode": optional}), the summary back
    /// under "out_sections" ({"created", "failed", "planned", "view_ids",
    /// "names"}).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed partial class CreateSectionsCommand : DcaCommand
    {
        // the run's sizing parameter names, read by ChamberDimsFt (module globals in the Python)
        private string _paramX;
        private string _paramY;
        private string _paramH;

        /// <summary>One resolved chamber (the Python chamber_jobs dict).</summary>
        private sealed class Job
        {
            public Element Inst;
            public XYZ Centre;
            public double Angle;
            public double HalfLx;
            public double HalfLy;
            public string Mark;
            public string Stem;
            public List<SideFrame> Frames;
            public List<int> Counts;
            public List<(int sideIndex, string localLetter, string finalLetter)> Sides;
            public bool AllKept;
            public (double dx, double dy, double dh)? Dims;
            public string DimsNote;
        }

        protected override void Run()
        {
            Document doc = Doc;
            Autodesk.Revit.UI.UIDocument uidoc = UiDoc;
            Output output = Script.GetOutput();

            // -----------------------------------------------------------------
            // 1. Section ViewFamilyTypes (CreateSection needs one)
            // -----------------------------------------------------------------
            var sectionVfts = new List<ViewFamilyType>();
            foreach (ViewFamilyType vft in new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)))
            {
                try
                {
                    if (vft.ViewFamily == ViewFamily.Section) sectionVfts.Add(vft);
                }
                catch (Exception)
                {
                    continue;
                }
            }

            if (sectionVfts.Count == 0)
            {
                Forms.Alert("No Section view type found in this project.\n\n" +
                            "Add a Section view family type, then run again.", exitscript: true);
                throw Script.Exit();
            }

            var vftOptions = new List<(string label, ViewFamilyType vft)>();
            foreach (ViewFamilyType vft in sectionVfts) vftOptions.Add((ElemName(vft), vft));
            Py.Sort(vftOptions, d => d.label.ToLowerInvariant());
            List<string> vftLabels = vftOptions.Select(d => d.label).ToList();
            var vftByLabel = new Dictionary<string, ViewFamilyType>();
            foreach (var d in vftOptions) vftByLabel[d.label] = d.vft;

            // -----------------------------------------------------------------
            // 2. Chamber candidates: the selection, and every placed point-based
            //    family type (for the dialog's type list)
            // -----------------------------------------------------------------
            // (a Python dict keyed by type id: here in first-found order)
            var instByTypeid = new Dictionary<long, List<Element>>();
            var symByTypeid = new Dictionary<long, Element>();
            foreach (Element fi in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance))
                         .WhereElementIsNotElementType().ToElements())
            {
                if (!(fi.Location is LocationPoint)) continue;
                ElementId tid = fi.GetTypeId();
                if (tid == null || tid == ElementId.InvalidElementId) continue;
                long key = RevitUtil.IdValue(tid);
                Py.SetDefault(instByTypeid, key, new List<Element>());
                instByTypeid[key].Add(fi);
                if (!symByTypeid.ContainsKey(key)) symByTypeid[key] = doc.GetElement(tid);
            }

            if (instByTypeid.Count == 0)
            {
                Forms.Alert("No placed point-based family instances found.", exitscript: true);
                throw Script.Exit();
            }

            List<Element> selInsts = SelectedPointInstances(doc, uidoc);

            var typeOptions = new List<ChamberSectionsWindow.TypeOption>();
            foreach (var kv in instByTypeid)
            {
                Element sym = Py.Get(symByTypeid, kv.Key);
                if (sym == null) continue;
                typeOptions.Add(new ChamberSectionsWindow.TypeOption
                {
                    Label = Logic.TypeOptionLabel(TypeLabel(sym), kv.Value.Count),
                    TypeId = kv.Key,
                    Insts = kv.Value,
                });
            }
            Py.Sort(typeOptions, d => d.Label.ToLowerInvariant());

            // -----------------------------------------------------------------
            // 3. The dialog - or the Sheets Full Pipeline's options
            // -----------------------------------------------------------------
            // Sheets Full Pipeline drives this script headless: options arrive on
            // the hand-off dictionary, the outcome goes back the same way.
            Dictionary<string, object> pipe = PipelineHandoff.Pipe != null && PipelineHandoff.Pipe.Count > 0
                ? PipelineHandoff.Pipe
                : new Dictionary<string, object>();
            object headlessRaw = Py.Get(pipe, "sections");
            bool headless = Py.Truthy(headlessRaw);

            JObj settings = Config.LoadSettings();
            JObj sizing = CS.SizeSettings(settings);
            ChamberSectionsWindow.SectionsResult result;
            if (headless)
            {
                var hl = (IDictionary<string, object>)headlessRaw;
                JObj rem = CS.SectionSettings(settings);
                Dictionary<string, string> types = Logic.HeadlessTypes(rem, vftLabels);
                object hlMode = hl.ContainsKey("size_mode") ? hl["size_mode"] : null;
                result = new ChamberSectionsWindow.SectionsResult
                {
                    Chambers = ((System.Collections.IEnumerable)hl["chambers"]).Cast<Element>().ToList(),
                    Source = "(pipeline)",
                    Offset = rem.GetDouble("offset"),
                    Height = rem.GetDouble("height"),
                    Depth = rem.GetDouble("depth"),
                    Same = Py.Truthy(rem.Get("same")),
                    Types = types,
                    CutOnly = Py.Truthy(rem.Get("cut_only")),
                    SizeMode = Py.Truthy(hlMode) ? hlMode : sizing.Get("mode"),
                    Px = sizing.Get("px") as string,
                    Py = sizing.Get("py") as string,
                    Ph = sizing.Get("ph") as string,
                    Clear = sizing.GetDouble("clear"),
                };
            }
            else
            {
                var win = new ChamberSectionsWindow(doc, typeOptions, selInsts, vftLabels,
                                                    CS.SectionSettings(settings), sizing);
                win.ShowDialog();
                if (win.Result == null) throw Script.Exit();
                result = win.Result;
            }

            List<Element> targetChambers = result.Chambers;
            string pickedTypeLabel = result.Source;
            double? offsetMm = result.Offset;
            double? heightMm = result.Height;
            double? depthMm = result.Depth;
            bool cutOnly = result.CutOnly;
            bool sameType = result.Same;
            // sideVfts maps each FINAL side letter to the chosen ViewFamilyType.
            var sideVfts = new Dictionary<string, ViewFamilyType>();
            foreach (string letter in Logic.SIDE_LETTERS) sideVfts[letter] = vftByLabel[result.Types[letter]];

            object sizeMode = result.SizeMode;
            bool byParams = CS.SIZE_PARAMS.Equals(sizeMode);
            _paramX = result.Px;
            _paramY = result.Py;
            _paramH = result.Ph;
            double? clearMm = result.Clear;

            try
            {
                Logic.StoreSettings(settings, offsetMm, heightMm, depthMm, sizeMode, _paramX, _paramY, _paramH,
                                    clearMm, sameType, cutOnly, result.Types);
                Config.SaveSettings(settings);
            }
            catch (Exception) { }

            double? offsetFt = Py.Truthy(offsetMm) ? offsetMm / Logic.MM_PER_FOOT : null;
            double? heightFt = Py.Truthy(heightMm) ? heightMm / Logic.MM_PER_FOOT : null;
            double? depthFt = Py.Truthy(depthMm) ? depthMm / Logic.MM_PER_FOOT : null;
            double clearFt = Py.Truthy(clearMm) ? clearMm.Value / Logic.MM_PER_FOOT : 0.0;

            // -----------------------------------------------------------------
            // 3b. Resolve each chamber's geometry and work out which sides
            //     actually CUT pipework. A side whose section plane no pipe /
            //     conduit / duct crosses is not created; the surviving sides
            //     are lettered A, B, C... in order.
            // -----------------------------------------------------------------
            // The chambers being sectioned - and every other placed instance of
            // their family types - are never pipework, whatever category the
            // family uses.
            var skipIds = new HashSet<long>();
            var targetTypeids = new HashSet<long>();
            foreach (Element inst in targetChambers)
            {
                skipIds.Add(RevitUtil.IdValue(inst.Id));
                try
                {
                    targetTypeids.Add(RevitUtil.IdValue(inst.GetTypeId()));
                }
                catch (Exception) { }
            }
            foreach (var kv in instByTypeid)
            {
                if (targetTypeids.Contains(kv.Key))
                    foreach (Element fi in kv.Value) skipIds.Add(RevitUtil.IdValue(fi.Id));
            }

            var mep = MepGeometry(skipIds);
            List<(List<Vec3> pts, double radius)> mepRuns = mep.runs;
            MepTally mepTally = mep.tally;
            int mepLinks = mep.linked;
            bool haveMep = mepRuns.Count > 0;

            // Resolve each chamber's geometry and side plan; skip any without a location.
            var chamberJobs = new List<Job>();
            var skipped = new List<(string ident, string msg)>();
            foreach (Element inst in targetChambers)
            {
                var pose = ChamberPose(inst);
                if (pose == null)
                {
                    skipped.Add((Py.Fmt("Id {0}", RevitUtil.IdValue(inst.Id)), "no location point"));
                    continue;
                }
                double angle = pose.Value.ang;
                XYZ centre = WorldCentre(inst);
                if (centre == null)
                {
                    skipped.Add((Py.Fmt("Id {0}", RevitUtil.IdValue(inst.Id)), "no centre"));
                    continue;
                }
                string mark = GetMark(inst);
                // Names use the whole Mark (chamber_key trims it).
                string stem = Logic.Stem(mark, RevitUtil.IdValue(inst.Id));
                var half = ChamberPlanHalfspan(inst, angle);
                double halfLx = half.halfX, halfLy = half.halfY;
                (double dx, double dy, double dh)? dims = null;
                string dimsNote = "";
                var frames = new List<SideFrame>();
                if (byParams)
                {
                    var cd = ChamberDimsFt(inst, halfLx, halfLy);
                    dimsNote = cd.note;
                    dims = (cd.dx, cd.dy, cd.dh);
                    for (int i = 0; i < Logic.SIDE_LETTERS.Length; i++)
                    {
                        var box = CS.SectionBoxFromDims(i, cd.dx, cd.dy, cd.dh, clearFt);
                        frames.Add(MakeSideFrame(i, centre, angle, box.planeOffset, box.halfW, box.halfH,
                                                 box.depth));
                    }
                }
                else
                {
                    for (int i = 0; i < Logic.SIDE_LETTERS.Length; i++)
                    {
                        // Width = the chamber half-span across the look direction plus
                        // the margin: local Y for the +X / -X sides, local X for +Y / -Y.
                        double hw = Logic.FixedHalfWidth(i, halfLx, halfLy);
                        frames.Add(MakeSideFrame(i, centre, angle, offsetFt.Value, hw, heightFt.Value * 0.5,
                                                 depthFt.Value));
                    }
                }
                List<int> counts;
                if (haveMep)
                    counts = frames.Select(f => CountCuts(f, mepRuns)).ToList();
                else
                    counts = frames.Select(f => 0).ToList();     // nothing to test: keep every side
                List<(int sideIndex, string localLetter, string finalLetter)> sides;
                bool allKept;
                if (cutOnly)
                {
                    var plan = SC.PlanSides(counts);
                    sides = plan.sides;
                    allKept = plan.allKept;
                }
                else
                {
                    // Check off: every side under its own letter.
                    sides = new List<(int sideIndex, string localLetter, string finalLetter)>();
                    for (int i = 0; i < frames.Count; i++)
                        sides.Add((i, Logic.SIDE_LETTERS[i], Logic.SIDE_LETTERS[i]));
                    allKept = false;
                }
                chamberJobs.Add(new Job
                {
                    Inst = inst, Centre = centre, Angle = angle,
                    HalfLx = halfLx, HalfLy = halfLy,
                    Mark = mark, Stem = stem,
                    Frames = frames, Counts = counts,
                    Sides = sides, AllKept = allKept,
                    Dims = dims, DimsNote = dimsNote,
                });
            }

            if (chamberJobs.Count == 0)
            {
                Forms.Alert("None of the selected chambers had a usable location.", exitscript: true);
                throw Script.Exit();
            }

            int plannedTotal = chamberJobs.Sum(j => j.Sides.Count);
            List<string> neededLetters = SC.LettersNeeded(chamberJobs.Select(j => j.Sides));
            if (neededLetters.Count == 0) neededLetters = Logic.SIDE_LETTERS.ToList();

            // -----------------------------------------------------------------
            // 4. Create the planned sections
            // -----------------------------------------------------------------
            // Existing view names for uniqueness.
            var usedViewNames = new HashSet<string>();
            foreach (Element v in new FilteredElementCollector(doc).OfClass(typeof(View)))
            {
                try
                {
                    usedViewNames.Add(v.Name);
                }
                catch (Exception) { }
            }
            var viewNames = new HashSet<string>(usedViewNames);

            var created = new List<(string stem, int idx, string letter, int cuts, string name)>();
            var assocJobs = new List<(ViewSection sec, Element inst, string mark, string letter, string localLetter)>();
            var errors = new List<(string stem, string letter, string msg)>();
            var t = new Transaction(doc, Brand.Text(Py.Fmt("pyMEP: Create chamber sections ({0} chamber(s))",
                                                           chamberJobs.Count)));
            RevitUtil.Quiet(t);
            t.Start();
            try
            {
                foreach (Job job in chamberJobs)
                {
                    foreach (var side in job.Sides)
                    {
                        int idx = side.sideIndex;
                        string localLetter = side.localLetter;
                        string letter = side.finalLetter;
                        ViewSection sec;
                        try
                        {
                            BoundingBoxXYZ box = SectionBox(job.Frames[idx]);
                            sec = ViewSection.CreateSection(doc, sideVfts[letter].Id, box);
                        }
                        catch (Exception ex)
                        {
                            errors.Add((job.Stem, letter, Py.Fmt("create failed: {0}", ex.Message)));
                            continue;
                        }
                        if (sec == null)
                        {
                            errors.Add((job.Stem, letter, "create returned nothing"));
                            continue;
                        }
                        string baseName = Py.Fmt("{0} SIDE {1}", job.Stem, letter);
                        string name = Logic.UniqueName(baseName, viewNames);
                        // Rename, falling back through _2, _3... if Revit still says
                        // the name is taken (a clash our view list did not see).
                        bool renamed = false;
                        Exception lastEx = null;
                        var cands = new List<string> { name };
                        for (int i = 2; i < 7; i++) cands.Add(Py.Fmt("{0}_{1}", name, i));
                        foreach (string cand in cands)
                        {
                            try
                            {
                                sec.Name = cand;
                            }
                            catch (Exception ex)
                            {
                                lastEx = ex;
                                continue;
                            }
                            name = cand;
                            viewNames.Add(cand);
                            renamed = true;
                            break;
                        }
                        if (!renamed)
                        {
                            // Keep the auto-generated name; report the failure as an
                            // error instead of stuffing the exception into the name.
                            errors.Add((job.Stem, letter, Py.Fmt("rename to '{0}' failed: {1}", name,
                                                                 lastEx != null ? lastEx.Message : null)));
                            try
                            {
                                name = sec.Name;
                            }
                            catch (Exception)
                            {
                                name = "(auto name)";
                            }
                        }
                        created.Add((job.Stem, idx, letter, job.Counts[idx], name));
                        assocJobs.Add((sec, job.Inst, job.Mark, letter, localLetter));
                    }
                }
                t.Commit();
            }
            catch (Exception ex)
            {
                t.RollBack();
                Forms.Alert(Py.Fmt("Failed, no changes made:\n\n{0}", ex.Message), exitscript: true);
                throw Script.Exit();
            }

            // -----------------------------------------------------------------
            // 4b. Store the chamber-section association records (the same
            //     records Match Sections saves), so Update Positions can
            //     re-place these sections after the chamber moves. Done AFTER
            //     the commit, wrapped so an association failure can never roll
            //     back or hide the created sections.
            // -----------------------------------------------------------------
            int assocStored = 0;
            Exception assocError = null;
            Exception assocReadError = null;
            try
            {
                var newRecords = new JObj();
                foreach (var aj in assocJobs)
                {
                    JObj rec;
                    try
                    {
                        rec = ChamberLinks.MakeRecord(aj.sec, aj.inst, aj.mark);
                    }
                    catch (Exception)
                    {
                        rec = null;
                    }
                    if (rec == null) continue;
                    rec["side"] = aj.letter;               // the letter in the view name
                    rec["local_side"] = aj.localLetter;    // which chamber side it sits on
                    newRecords[Py.Str(RevitUtil.IdValue(aj.sec.Id))] = rec;
                }
                if (newRecords.Count > 0)
                {
                    JObj data = null;
                    try
                    {
                        data = ChamberLinks.LoadLinks(doc);   // merge into any existing links
                    }
                    catch (ChamberLinks.LinksReadError ex)
                    {
                        // Existing links file is unreadable/corrupt: do NOT overwrite it,
                        // that would wipe every stored association.
                        assocReadError = ex;
                    }
                    if (assocReadError == null)
                    {
                        // New records overwrite old ones for the same section; one save.
                        foreach (var kv in newRecords) data[kv.Key] = kv.Value;
                        ChamberLinks.SaveLinks(doc, data);
                        assocStored = newRecords.Count;
                    }
                }
            }
            catch (Exception ex)
            {
                assocError = ex;
            }

            // -----------------------------------------------------------------
            // 5. Report
            // -----------------------------------------------------------------
            Logic.Report(new Logic.ReportData
            {
                Source = pickedTypeLabel,
                SideTypeNames = neededLetters.Select(l => (l, ElemName(sideVfts[l]))).ToList(),
                ByParams = byParams,
                ParamX = _paramX, ParamY = _paramY, ParamH = _paramH,
                ClearMm = clearMm, OffsetMm = offsetMm, HeightMm = heightMm, DepthMm = depthMm,
                Planned = plannedTotal,
                AssocStored = assocStored,
                Jobs = chamberJobs.Select(j => new Logic.ReportJob
                {
                    Stem = j.Stem, Dims = j.Dims, DimsNote = j.DimsNote, Counts = j.Counts,
                    Sides = j.Sides, AllKept = j.AllKept,
                }).ToList(),
                Runs = mepTally.Runs, Fittings = mepTally.Fittings, NoConn = mepTally.NoConn,
                Excluded = mepTally.Excluded, Links = mepLinks,
                CutOnly = cutOnly,
                HaveMep = haveMep,
                AssocReadError = assocReadError != null ? assocReadError.Message : null,
                AssocError = assocError != null ? assocError.Message : null,
                Created = created.Select(c => (c.stem, c.idx, c.letter, c.cuts, ElemName(sideVfts[c.letter]), c.name))
                    .ToList(),
                Skipped = skipped,
                Errors = errors,
            }, output.PrintMd, (rows, columns) => output.PrintTable(rows, columns));

            if (headless)
            {
                pipe["out_sections"] = new Dictionary<string, object>
                {
                    { "created", created.Count },
                    { "failed", errors.Count },
                    { "planned", plannedTotal },
                    { "view_ids", assocJobs.Select(a => RevitUtil.IdValue(a.sec.Id)).ToList() },
                    { "names", created.Select(c => c.name).ToList() },
                };
            }

            // Keep the output window open.
        }

        /// <summary>_selected_point_instances(): the selected point-based family instances.</summary>
        private static List<Element> SelectedPointInstances(Document doc, Autodesk.Revit.UI.UIDocument uidoc)
        {
            var outList = new List<Element>();
            ICollection<ElementId> ids;
            try
            {
                ids = uidoc.Selection.GetElementIds();
            }
            catch (Exception)
            {
                ids = new List<ElementId>();
            }
            foreach (ElementId eid in ids)
            {
                Element el = doc.GetElement(eid);
                if (el is FamilyInstance && el.Location is LocationPoint) outList.Add(el);
            }
            return outList;
        }
    }
}
