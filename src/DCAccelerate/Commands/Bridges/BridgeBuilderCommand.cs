using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Bridges > Bridge Builder - pick the four posts, then open the builder
    /// page (port of 14_Bridges.panel/01_BridgeBuilder.pushbutton/script.py).
    ///
    /// The two posts at the start and the two at the end are vertical
    /// structural framing (or columns) already in the model. Their midpoints
    /// give the deck centreline and the direction, their spacing the width,
    /// their bases the deck level at each end and their length the default
    /// truss height. The page gets all of that plus the model's framing, floor,
    /// stiffener and railing types and levels, and saves a design file for
    /// Build Bridge.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class BridgeBuilderCommand : DcaCommand
    {
        private Output output;
        private string registryFile;
        private JObj registry;

        protected override void Run()
        {
            output = Script.GetOutput();
            Document doc = Doc;

            string htmlPath = Script.ContentFile("bridge", "bridge_builder.html");

            registryFile = BridgeRevit.RegistryPath(doc);
            registry = Bridge.LoadRegistry(registryFile);
            var cands = BridgeSync.DesignCandidates(BridgeSync.DesignFolders(registry));

            // edit a bridge already built here, delete one, or build a new one on four posts
            string editing = null;
            while (true)
            {
                List<BridgeRevit.BridgeRow> rows = BridgeSync.BridgeRows(doc, registry, cands);
                if (rows.Count == 0)
                    break;
                BridgeDialog.Choice choice = BridgeDialog.Choose(
                    rows, "edit",
                    intro: "Bridges built in this model. Edit one - the page opens on its posts with its saved " +
                           "design - delete one, or build a new bridge on four other posts.",
                    hint: "A post carries one bridge. 'posts moved': the posts are not where the bridge was built - " +
                          "editing lays its design out on them as they are now, or run Update Bridges to move the " +
                          "bridge. 'post ... gone': edit it to pick its posts again (it keeps its element ids), or " +
                          "delete it.");
                if (choice == null)
                    throw Script.Exit();
                if (choice.Action == "delete")
                {
                    DeleteBridges(choice.Names);
                    continue;
                }
                if (choice.Action == "edit")
                    editing = choice.Name;
                break;
            }

            IList<Element> startEls, endEls;
            (string name, long id)? taken;
            if (!string.IsNullOrEmpty(editing))
            {
                JObj rec = (JObj)((JObj)registry["bridges"])[editing];
                string problem = BridgeRevit.PostsProblem(doc, rec);
                if (problem.Length > 0)
                {
                    string again = "Pick its posts again";
                    string drop = Py.Fmt("Delete '{0}'", editing);
                    string ans = Forms.Alert(
                        Py.Fmt("{0}: {1}.\n\nPick its four posts again - the bridge keeps its design and, when you build " +
                               "it, its element ids, so dimensions and tags on it stay. Or delete it.", editing, problem),
                        new[] { again, drop, "Cancel" }, title: "Bridge Builder");
                    if (ans == drop)
                    {
                        DeleteBridges(new List<string> { editing });
                        throw Script.Exit();
                    }
                    if (ans != again)
                        throw Script.Exit();
                    var four = PickFour(editing);
                    taken = four.taken;
                    var oriented = BridgeRevit.OrientLike(rec, four.start, four.end);   // its start stays its start
                    startEls = oriented.start;
                    endEls = oriented.end;
                }
                else
                {
                    JObj src = rec.Get("source", new JObj()) as JObj;
                    startEls = IdsOf(src, "start_ids").Select(i => doc.GetElement(RevitUtil.MakeId(i))).ToList();
                    endEls = IdsOf(src, "end_ids").Select(i => doc.GetElement(RevitUtil.MakeId(i))).ToList();
                    taken = null;
                }
            }
            else
            {
                var four = PickFour(null);
                startEls = four.start;
                endEls = four.end;
                taken = four.taken;
            }

            // a post carries one bridge: edit that bridge on these posts, or delete it and build here
            if (taken != null)
            {
                string other = taken.Value.name;
                string otherProblem = BridgeRevit.PostsProblem(doc, (JObj)((JObj)registry["bridges"])[other]);
                string use = Py.Fmt("Edit '{0}' on these posts", other);
                string drop = Py.Fmt("Delete '{0}', then build here", other);
                string ans = Forms.Alert(
                    Py.Fmt("Post {1} already carries '{0}'{2}. A post carries one bridge.\n\n" +
                           "Edit '{0}' on these four posts - it keeps its design and, when you build it, its element " +
                           "ids - or delete '{0}' and build {3} here.",
                           other, taken.Value.id, otherProblem.Length > 0 ? Py.Fmt(" ({0})", otherProblem) : "",
                           !string.IsNullOrEmpty(editing) ? Py.Fmt("'{0}'", editing) : "a new bridge"),
                    new[] { use, drop, "Cancel" }, title: "Bridge Builder");
                if (ans == use)
                {
                    editing = other;
                    var oriented = BridgeRevit.OrientLike((JObj)((JObj)registry["bridges"])[other], startEls, endEls);
                    startEls = oriented.start;
                    endEls = oriented.end;
                }
                else if (ans == drop)
                {
                    if (!DeleteBridges(new List<string> { other }))
                        throw Script.Exit();
                }
                else
                {
                    throw Script.Exit();
                }
            }

            List<JObj> startPosts = null, endPosts = null;
            Bridge.Frame frame = null;
            try
            {
                startPosts = startEls.Select(BridgeRevit.PostInfo).ToList();
                endPosts = endEls.Select(BridgeRevit.PostInfo).ToList();
                frame = Bridge.FrameFromPosts(startPosts, endPosts);
            }
            catch (ValueError ex)
            {
                Forms.Alert(Py.Fmt("{0}", ex.Message), exitscript: true);
                throw Script.Exit();
            }

            var source = new JObj
            {
                { "start_ids", new JArr(startPosts.Select(p => p["id"])) },
                { "end_ids", new JArr(endPosts.Select(p => p["id"])) },
                { "labels", new JArr(startPosts.Concat(endPosts).Select(p => p["label"])) },
            };
            string existingName = editing;
            JObj existing = !string.IsNullOrEmpty(existingName)
                ? ((JObj)registry["bridges"]).Get(existingName) as JObj : null;
            // a design saved for this bridge since it was built opens instead of the built one
            var newer = Py.Truthy(existing) ? BridgeSync.NewerDesign(existing, cands) : null;
            var frameOut = new JObj();
            foreach (string k in Bridge.FRAME_KEYS)
                frameOut[k] = frame[k];
            frameOut["origin"] = new JArr { frame.Origin.x, frame.Origin.y };
            frameOut["gradient"] = frame.Gradient;
            JObj position = BridgeRevit.ProjectPosition(doc);
            object design;
            if (Py.Truthy(existing))
                design = newer != null ? newer.Value.parsed["design"] : existing["design"];
            else
                design = Bridge.LatestDesign(registry);
            var data = new JObj
            {
                { "name", !string.IsNullOrEmpty(existingName) ? existingName : Bridge.NextName(registry) },
                { "model", doc.Title },
                { "frame", frameOut },
                { "posts", new JObj { { "start", new JArr(startPosts) }, { "end", new JArr(endPosts) } } },
                { "shared_elev_m", position["elev_m"] },
                { "source", source },
                { "framing_types", new JArr(BridgeRevit.FramingTypes(doc)) },
                { "floor_types", new JArr(BridgeRevit.FloorTypes(doc)) },
                { "stiffener_types", new JArr(BridgeRevit.StiffenerTypes(doc)) },
                { "railing_types", new JArr(BridgeRevit.RailingTypes(doc)) },
                { "levels", new JArr(BridgeRevit.Levels(doc)) },
                { "design", design },
            };

            string template = BridgeSync.ReadText(htmlPath);
            string folder = Config.GetExportFolder(doc.Title);
            if (!Directory.Exists(folder))
                Directory.CreateDirectory(folder);
            string page = Path.Combine(folder, Py.Fmt("bridge_builder_{0}.html",
                                                      DateTime.Now.ToString("yyyyMMdd_HHmmss", Py.Inv)));
            // io.open(page, "w", encoding="utf-8", newline="\n")
            File.WriteAllBytes(page, new UTF8Encoding(false).GetBytes(Bridge.FillPage(template, data)));
            DashboardLaunch.LaunchHtml(page);

            output.PrintMd("### Bridge Builder");
            output.PrintMd(Py.Fmt("**{0}**: start posts {1}, end posts {2}; span **{3:.3f} m** between the pair " +
                                  "midpoints, posts {4:.3f} m apart, {5:.0f} mm along x {6:.0f} mm across ({10}), " +
                                  "{7:.3f} m tall; bases {8:.3f} -> {9:.3f} m (rise {11:+.0f} mm).",
                                  data["name"], string.Join(", ", ((JArr)source["start_ids"]).Select(i => Py.Str(i))),
                                  string.Join(", ", ((JArr)source["end_ids"]).Select(i => Py.Str(i))), frame.Span,
                                  frame.TL - frame.TR, frame.PostSize * 1000.0,
                                  Bridge.PostHalfT(frame) * 2000.0, frame.PostHeight,
                                  frame.Z0, frame.Z1,
                                  startPosts.Concat(endPosts).All(p => Py.Truthy(p.Get("section")))
                                      ? "measured from the posts' geometry"
                                      : "from the post type's size parameters - the posts' geometry could not be read",
                                  (frame.Z1 - frame.Z0) * 1000.0));
            if (!string.IsNullOrEmpty(existingName))
            {
                List<long> now = Py.Sorted(Bridge.PostIds(source));
                List<long> was = Py.Sorted(Bridge.PostIds(existing));
                bool movedTo = !now.SequenceEqual(was);
                output.PrintMd(Py.Fmt("**{0}** - its design is loaded{1}; saving and building updates it in place " +
                                      "(element ids kept).",
                                      existingName, movedTo
                                          ? Py.Fmt(" onto these posts (it was on {0})",
                                                   string.Join(", ", Bridge.PostIds(existing).Select(i => Py.Str(i))))
                                          : ""));
            }
            output.PrintMd(Py.Fmt("Builder page: `{0}`. Save the design there, then run **Build Bridge**.", page));
        }

        /// <summary>[int(i) for i in src.get(key, [])]</summary>
        private static List<long> IdsOf(JObj src, string key)
        {
            var ids = new List<long>();
            object v = src.Get(key, new JArr());
            foreach (object i in (System.Collections.IEnumerable)v)
                ids.Add(BridgeSync.PyInt(i));
            return ids;
        }

        /// <summary>Confirm, then delete the bridges' elements and records. True when deleted.</summary>
        private bool DeleteBridges(List<string> names)
        {
            string text = BridgeSync.RemovalText(Doc, registry, names);
            if (Forms.Alert(text, new[] { "Delete", "Cancel" }, title: "Delete bridge") != "Delete")
                return false;
            var notes = BridgeSync.Remove(Doc, registry, names, true,
                                          DateTime.Now.ToString("yyyy-MM-dd HH:mm", Py.Inv), BridgeSync.TimeNow());
            Bridge.SaveRegistry(registryFile, registry);
            output.PrintMd("### Deleted");
            output.PrintTable(notes.Select(n => new object[] { n.name, n.note }), new[] { "Bridge", "Result" });
            return true;
        }

        /// <summary>
        /// (start posts, end posts, (bridge, post) when one of them already
        /// carries a bridge other than skip) - the four posts selected before
        /// the click, else picked pair by pair.
        /// </summary>
        private (IList<Element> start, IList<Element> end, (string name, long id)? taken) PickFour(string skip)
        {
            (List<Element> start, List<Element> end)? pair = null;
            try
            {
                pair = BridgeRevit.PickPosts(Doc, UiDoc, msg => Forms.Alert(msg));
            }
            catch (ValueError ex)
            {
                Forms.Alert(Py.Fmt("{0}", ex.Message), exitscript: true);
            }
            if (pair == null)
                throw Script.Exit();
            var ids = pair.Value.start.Concat(pair.Value.end).Select(e => RevitUtil.IdValue(e.Id)).ToList();
            return (pair.Value.start, pair.Value.end, Bridge.BridgeOnPosts(registry, ids, skip: skip));
        }
    }
}
