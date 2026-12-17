using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Framework;

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_bridge_sync.py: the model's types for a design,
    // the sync itself (inside the caller's transaction), deleting / forgetting
    // bridges and the Bridges dialog rows against the model. The report lines
    // and the design files live in src/DCAccelerate.Core/Lib/BridgeSync.cs.
    public static partial class BridgeSync
    {
        /// <summary>What Resolve returns (the Python's types dict).</summary>
        public sealed class Types
        {
            /// <summary>"symbols": role -> framing type (null when the model has none for it).</summary>
            public Dictionary<string, Element> Symbols;
            /// <summary>"floor_type"</summary>
            public Element FloorType;
            /// <summary>"level"</summary>
            public Level Level;
            /// <summary>"stiffener": the stiffener type, or null for none.</summary>
            public Element Stiffener;
            /// <summary>"railing": the railing type, or null for none.</summary>
            public Element Railing;
        }

        /// <summary>u"{0}".format(design["types"].get(role) or dflt)</summary>
        private static string TypeId(JObj design, string role, string dflt)
        {
            var types = (JObj)design["types"];
            object v = types.Get(role);
            return Py.Fmt("{0}", Py.Truthy(v) ? v : dflt);
        }

        /// <summary>
        /// The model's types and level for a design, with the values read from
        /// the types (floor thickness, chord and cross beam depths) written into
        /// design. ValueError when the model lacks what a bridge needs.
        /// </summary>
        public static Types Resolve(Document doc, JObj design, Bridge.Frame frame)
        {
            List<JObj> framing = BridgeRevit.FramingTypes(doc);
            List<JObj> floors = BridgeRevit.FloorTypes(doc);
            List<JObj> levels = BridgeRevit.Levels(doc);
            if (framing.Count == 0)
                throw new ValueError("No structural framing family is loaded.");
            if (floors.Count == 0 || levels.Count == 0)
                throw new ValueError("The model needs a floor type and a level for the deck.");
            var symbols = new Dictionary<string, Element>();
            foreach (string role in Bridge.FRAMING_ROLES)
                symbols[role] = BridgeRevit.FirstOf(framing, TypeId(design, role, ""), doc);
            foreach (var kv in Bridge.TYPE_ROLES)
            {
                // unset: the type of the role it stands in for (the end cross beams: the cross beams')
                string wanted = TypeId(design, kv.Key, "");
                Element baseSym;
                symbols.TryGetValue(kv.Value, out baseSym);
                symbols[kv.Key] = wanted.Length > 0 && wanted != "none" ? BridgeRevit.FirstOf(framing, wanted, doc) : baseSym;
            }
            Element floorType = BridgeRevit.FirstOf(floors, TypeId(design, "floor", ""), doc);
            double thick = BridgeRevit.FloorThicknessM(floorType);
            design["floor_thickness_m"] = thick != 0.0 ? (object)thick : design["floor_thickness_m"];
            design["bottom_chord_depth_m"] = BridgeRevit.SectionDepthM(Sym(symbols, "bottom_chord"));
            design["crossbeam_depth_m"] = BridgeRevit.SectionDepthM(Sym(symbols, "crossbeam"));
            string stiffId = TypeId(design, "stiffener", "none");
            string railId = TypeId(design, "railing", "none");
            object lv = design.Get("level");
            Element level = BridgeRevit.FirstOf(levels, Py.Fmt("{0}", Py.Truthy(lv) ? lv : ""), doc);
            if (level == null)
            {
                var below = levels.Where(l => Py.Float(l["elevation_m"]) <= frame.Z0).ToList();
                level = BridgeRevit.ById(doc, (below.Count > 0 ? below[below.Count - 1] : levels[0])["id"]);
            }
            return new Types
            {
                Symbols = symbols,
                FloorType = floorType,
                Level = level as Level,
                Stiffener = stiffId != "" && stiffId != "none" ? BridgeRevit.ById(doc, stiffId) : null,
                Railing = railId != "" && railId != "none" ? BridgeRevit.ById(doc, railId) : null,
            };
        }

        /// <summary>syms.get(role)</summary>
        private static Element Sym(Dictionary<string, Element> syms, string role)
        {
            Element e;
            return role != null && syms.TryGetValue(role, out e) ? e : null;
        }

        private static Bridge.Deck OldDeck(JObj oldRec, double sharedElev)
        {
            try
            {
                return Bridge.WorldDeck(Bridge.NormalizeDesign((JObj)oldRec["design"]), Bridge.FrameFromRecord(oldRec),
                                        sharedElev);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>k.split(":")[0]</summary>
        private static string Head(string key)
        {
            int at = key.IndexOf(':');
            return at < 0 ? key : key.Substring(0, at);
        }

        private static bool IsHosted(string key)
        {
            return HOSTED.Contains(Head(key));
        }

        private static readonly int[] BothEnds = { 0, 1 };

        /// <summary>
        /// Inside an open transaction, bring the bridge to design on frame,
        /// keeping the ids of oldRec's elements (null: everything is new).
        /// </summary>
        public static SyncResult Sync(Document doc, string name, JObj design, JObj source, Bridge.Frame frame,
                                      JObj oldRec, Types types, double sharedElev, IEnumerable others = null)
        {
            var res = new SyncResult();
            oldRec = Py.Truthy(oldRec) ? oldRec : new JObj();
            List<Bridge.Member> mems = Bridge.WorldMembers(design, frame, sharedElev);
            Bridge.Deck deck = Bridge.WorldDeck(design, frame, sharedElev);
            var memberIds = new Dictionary<string, long>();
            object recorded = oldRec.Get("members", new JObj());
            foreach (var kv in (JObj)recorded)
                memberIds[kv.Key] = PyInt(kv.Value);
            object fv = oldRec.Get("floor");
            long? floorId = fv != null ? PyInt(fv) : (long?)null;
            if (oldRec.Count > 0)
            {
                // a recorded id that is now another element (a post, or not marked as
                // this bridge) is left alone: the member is made new instead
                Dictionary<long, string> cls = BridgeRevit.Classify(doc, oldRec, name, others ?? new object[0]);
                foreach (string key in memberIds.Where(kv => Cls(cls, kv.Value) == "other").Select(kv => kv.Key).ToList())
                {
                    memberIds.Remove(key);
                    res.NotOurs += 1;
                }
                if (floorId != null && Cls(cls, floorId.Value) == "other")
                {
                    floorId = null;
                    res.NotOurs += 1;
                }
            }
            Level level = types.Level;
            Dictionary<string, Element> syms = types.Symbols;
            var activated = new HashSet<Element>();
            foreach (Element sym in syms.Values)
            {
                if (sym != null && activated.Add(sym))
                    BridgeRevit.Activate(sym, doc);
            }
            if (types.Stiffener != null)
                BridgeRevit.Activate(types.Stiffener, doc);

            // framing: re-curve / re-type the members that stay, make the new ones, drop the rest
            List<Bridge.Member> framingMems = mems.Where(m => !HOSTED.Contains(m.Role)).ToList();
            Bridge.MemberDiff diff = Bridge.DiffMembers(memberIds.Keys.Where(k => !IsHosted(k)).ToList(), framingMems);
            // Revit drags the ends joined to a member along when the member moves, so
            // moving one member can pull a neighbour that is already in place off its
            // node: every member that stays is unjoined at both ends first, and its
            // joins are given back once all of them are on their new lines
            foreach (var (key, m) in diff.Update)
            {
                Element el = doc.GetElement(RevitUtil.MakeId(memberIds[key]));
                if (el != null)
                    BridgeRevit.SetJoins(el, BothEnds, false);
            }
            foreach (var (key, m) in diff.Update)
            {
                Element el = doc.GetElement(RevitUtil.MakeId(memberIds[key]));
                Element sym = Sym(syms, Bridge.TypeRole(m));
                if (el == null || sym == null || !BridgeRevit.SetMemberCurve(el, m))
                {
                    if (el != null)
                        BridgeRevit.DeleteQuiet(doc, new[] { memberIds[key] });
                    memberIds.Remove(key);
                    if (sym != null)
                        diff.Create.Add(m);
                    continue;
                }
                if (BridgeRevit.Retype(el, sym))
                    res.Retyped += 1;
                if (m.Zjust == "top")
                    BridgeRevit.SetTopJustified(el);
                BridgeRevit.SetMarkComments(el, name);     // the current name, so Delete Bridges knows it after a rename
                res.Recurved += 1;
            }
            foreach (Bridge.Member m in diff.Create)
            {
                Element sym = Sym(syms, Bridge.TypeRole(m));
                if (sym == null)
                {
                    res.Failed.Add((m, "no framing type"));
                    continue;
                }
                try
                {
                    FamilyInstance el = BridgeRevit.CreateMember(doc, m, sym, level);
                    BridgeRevit.SetMarkComments(el, name);
                    memberIds[m.Key] = RevitUtil.IdValue(el.Id);
                    res.Created += 1;
                }
                catch (Exception ex)
                {
                    res.Failed.Add((m, Py.Fmt("{0}", ex.Message)));
                }
            }
            foreach (string key in diff.Delete)
            {
                long id = memberIds[key];
                memberIds.Remove(key);
                res.Deleted += BridgeRevit.DeleteQuiet(doc, new[] { id });
            }
            // every member must end on its own points: put back any that are off (a few
            // passes, still unjoined), give the joins back - except at the ends that
            // meet the posts - and check once more; one that a join moves again is put
            // back and left unjoined, and any still off is reported
            var keptKeys = new HashSet<string>(diff.Update.Select(u => u.key));
            List<Bridge.Member> placed = framingMems.Where(m => memberIds.ContainsKey(m.Key)).ToList();

            Func<Bridge.Member, Element> elOf = m => doc.GetElement(RevitUtil.MakeId(memberIds[m.Key]));

            Action regen = () =>
            {
                try
                {
                    doc.Regenerate();
                }
                catch (Exception)
                {
                }
            };

            Func<List<(Bridge.Member m, Element el)>> off = () =>
            {
                regen();
                var output = new List<(Bridge.Member m, Element el)>();
                foreach (Bridge.Member m in placed)
                {
                    Element el = elOf(m);
                    if (el != null && !BridgeRevit.LineMatches(el, m))
                        output.Add((m, el));
                }
                return output;
            };
            for (int pass = 0; pass < 3; pass++)
            {
                var o = off();
                if (o.Count == 0)
                    break;
                foreach (var (m, el) in o)
                {
                    BridgeRevit.SetJoins(el, BothEnds, false);
                    BridgeRevit.SetMemberCurve(el, m);
                    res.Reseated += 1;
                }
            }
            foreach (Bridge.Member m in placed)
            {
                if (keptKeys.Contains(m.Key))
                {
                    Element el = elOf(m);
                    if (el != null)
                    {
                        List<int> free = m.FreeEnds ?? new List<int>();
                        BridgeRevit.SetJoins(el, BothEnds.Where(e => !free.Contains(e)).ToList(), true);
                    }
                }
            }
            foreach (var (m, el) in off())
            {
                BridgeRevit.SetJoins(el, BothEnds, false);
                BridgeRevit.SetMemberCurve(el, m);
                res.JoinsLeftOff.Add(m.Key);
            }
            res.EndsMoved = off().Select(o => o.m.Key).ToList();

            // the deck: keep, move or (only when its outline, fall or level changed) rebuild
            Element floor = floorId != null && floorId.Value != 0 ? doc.GetElement(RevitUtil.MakeId(floorId.Value)) : null;
            bool rebuild = floor == null;
            if (floor != null)
            {
                object oldLevel = Bridge.NormalizeDesign((JObj)oldRec["design"]).Get("level");
                object newLevel = design.Get("level");
                bool sameLevel = Py.Fmt("{0}", Py.Truthy(oldLevel) ? oldLevel : "") ==
                                 Py.Fmt("{0}", Py.Truthy(newLevel) ? newLevel : "");
                Bridge.DeckMove motion = sameLevel ? Bridge.DeckMotion(OldDeck(oldRec, sharedElev), deck) : null;
                if (motion != null && motion.Same)
                {
                    res.Deck = "deck kept";
                }
                else if (motion != null)
                {
                    BridgeRevit.MoveElements(doc, new[] { floorId.Value }, motion.Dx, motion.Dy, motion.Dz, motion.Da,
                                             motion.About);
                    res.Deck = "deck moved with its stiffeners and railings";
                }
                else
                {
                    rebuild = true;
                }
                if (!rebuild && BridgeRevit.Retype(floor, types.FloorType))
                    res.Deck += ", re-typed";
                if (!rebuild)
                    BridgeRevit.SetMarkComments(floor, name);
            }
            if (rebuild)
            {
                List<string> gone = memberIds.Keys.Where(IsHosted).ToList();
                var goneIds = new List<long>();
                foreach (string k in gone)
                {
                    goneIds.Add(memberIds[k]);
                    memberIds.Remove(k);
                }
                BridgeRevit.DeleteQuiet(doc, goneIds);
                bool hadFloor = floor != null;
                if (hadFloor)
                    BridgeRevit.DeleteQuiet(doc, new[] { floorId.Value });
                try
                {
                    floor = BridgeRevit.CreateDeck(doc, deck, types.FloorType, level);
                    BridgeRevit.SetMarkComments(floor, name);
                    floorId = RevitUtil.IdValue(floor.Id);
                    doc.Regenerate();
                    res.Deck = hadFloor ? "deck rebuilt (its outline, fall or level changed)" : "deck made";
                }
                catch (Exception ex)
                {
                    floor = null;
                    floorId = null;
                    res.Deck = Py.Fmt("deck FAILED: {0}", ex.Message);
                    res.Failed.Add((new Bridge.Member { Key = "deck", Role = "deck" }, Py.Fmt("{0}", ex.Message)));
                }
            }

            // stiffeners and railings: kept and moved / re-typed where the deck stayed, else made
            List<Bridge.Member> hostedMems = mems.Where(m => HOSTED.Contains(m.Role)).ToList();
            Bridge.MemberDiff hd = Bridge.DiffMembers(memberIds.Keys.Where(IsHosted).ToList(), hostedMems);
            foreach (var (key, m) in hd.Update)
            {
                Element el = doc.GetElement(RevitUtil.MakeId(memberIds[key]));
                if (el != null && BridgeRevit.UpdateHosted(doc, el, m, types.Stiffener, types.Railing, level))
                {
                    BridgeRevit.SetMarkComments(el, name);
                    res.HostedKept += 1;
                    continue;
                }
                if (el != null)
                    BridgeRevit.DeleteQuiet(doc, new[] { memberIds[key] });
                memberIds.Remove(key);
                hd.Create.Add(m);
            }
            foreach (Bridge.Member m in hd.Create)
            {
                try
                {
                    Element el;
                    if (m.Role == "stiffener")
                    {
                        if (types.Stiffener == null)
                            continue;
                        el = BridgeRevit.CreateStiffener(doc, m, types.Stiffener, floor, level);
                    }
                    else
                    {
                        if (types.Railing == null)
                            continue;
                        el = BridgeRevit.CreateRailing(doc, m, types.Railing, floor, level);
                        res.RailsMade += 1;
                        if (BridgeRevit.IsHostedOn(el, floor))
                            res.RailsHosted += 1;
                    }
                    BridgeRevit.SetMarkComments(el, name);
                    memberIds[m.Key] = RevitUtil.IdValue(el.Id);
                    res.HostedMade += 1;
                }
                catch (Exception ex)
                {
                    res.Failed.Add((m, Py.Fmt("{0}", ex.Message)));
                }
            }
            foreach (string key in hd.Delete)
            {
                long id = memberIds[key];
                memberIds.Remove(key);
                res.Deleted += BridgeRevit.DeleteQuiet(doc, new[] { id });
            }

            // the posts reach the top of steel of the top chords
            try
            {
                Bridge.Frame eff = Bridge.EffectiveFrame(design, frame, sharedElev);
                double zt = Bridge.Height(design, frame);
                double rise = 0.0;
                foreach (Bridge.Member m in mems)
                {
                    if (m.Role == "top_chord" && memberIds.ContainsKey(m.Key))
                    {
                        rise = BridgeRevit.RiseAboveLine(doc, doc.GetElement(RevitUtil.MakeId(memberIds[m.Key])), m);
                        break;
                    }
                }
                double zStart = Bridge.ToWorld(eff, 0.0, 0.0, zt).z + rise;
                double zEnd = Bridge.ToWorld(eff, frame.Span, 0.0, zt).z + rise;
                int n = BridgeRevit.SetPostTops(doc, (IEnumerable)source["start_ids"], zStart) +
                        BridgeRevit.SetPostTops(doc, (IEnumerable)source["end_ids"], zEnd);
                res.Posts = Py.Fmt("{0} post(s) set to the top of steel of the top chord ({1:.3f} / {2:.3f} m)",
                                   n, zStart + sharedElev, zEnd + sharedElev);
            }
            catch (Exception ex)
            {
                res.Posts = Py.Fmt("posts not adjusted: {0}", ex.Message);
            }
            // moving the posts' tops can drag a chord end joined to a post along with
            // it: every member is checked against its line once more and put back
            try
            {
                foreach (var (m, el) in off())
                {
                    BridgeRevit.SetJoins(el, BothEnds, false);
                    BridgeRevit.SetMemberCurve(el, m);
                    res.Reseated += 1;
                }
                res.EndsMoved = off().Select(o => o.m.Key).ToList();
            }
            catch (Exception)
            {
            }
            // the steel itself, not just its line: any member that meets a post and
            // still reaches past the post's inner face (a Revit join or extension, a
            // typed chord extension) is named
            foreach (Bridge.Member m in placed)
            {
                if (m.FreeEnds == null || m.FreeEnds.Count == 0)
                    continue;
                if ((m.Role == "top_chord" || m.Role == "bottom_chord"))
                {
                    object end = design.Get(m.Role + "_end");
                    if (!Equals(Py.Truthy(end) ? end : "face", "face"))
                        continue;                         // set to run into the posts on purpose
                }
                double? depth;
                try
                {
                    Element el = elOf(m);
                    depth = el != null ? BridgeRevit.IntoPosts(el, frame) : null;
                }
                catch (Exception)
                {
                    depth = null;                     // measuring must never stop a build
                }
                if (depth == null)
                    res.SteelUnchecked += 1;
                else if (depth.Value > 0.0)
                    res.IntoPosts.Add((m.Key, depth.Value));
            }
            res.ChordExtensionTyped = design.Get("chord_extension_m") != null;
            try
            {
                res.ChordExtInto = Bridge.ChordIntoPosts(design, frame);
            }
            catch (Exception)
            {
                res.ChordExtInto = 0.0;
            }
            res.PostSize = (frame.PostSize, Bridge.PostHalfT(frame) * 2.0, frame.PostFrom ?? "parameters");

            res.MemberIds = memberIds;
            res.FloorId = floorId;
            res.Members = mems;
            return res;
        }

        /// <summary>cls.get(id)</summary>
        private static string Cls(Dictionary<long, string> cls, long id)
        {
            string v;
            return cls.TryGetValue(id, out v) ? v : null;
        }

        /// <summary>
        /// What deleting (or forgetting) the named bridges will do, for the
        /// confirmation.
        /// </summary>
        public static string RemovalText(Document doc, JObj registry, IEnumerable<string> names, bool deleteElements = true)
        {
            return RemovalText(registry, names, deleteElements,
                               (rec, name, others) => BridgeRevit.BridgeElements(doc, rec, name, others));
        }

        /// <summary>
        /// Delete the named bridges - their elements, one undo step each, and
        /// their records - or, with deleteElements false, only forget them (the
        /// elements stay, no longer tracked). Only elements still carrying the
        /// bridge's name are deleted, never its posts. The records are kept
        /// under registry["deleted"]; the caller saves the registry. Returns
        /// [(name, note)].
        /// </summary>
        public static List<(string name, string note)> Remove(Document doc, JObj registry, IEnumerable<string> names,
                                                              bool deleteElements, string stamp, double ts)
        {
            var output = new List<(string name, string note)>();
            foreach (string name in names)
            {
                JObj bridges = Bridges(registry);
                JObj rec = bridges.Get(name) as JObj;
                if (rec == null)
                {
                    output.Add((name, "not tracked - nothing to do"));
                    continue;
                }
                if (!deleteElements)
                {
                    Bridge.ForgetBridge(registry, name, stamp, ts, false);
                    output.Add((name, "forgotten - its elements stay in the model, no longer tracked"));
                    continue;
                }
                BridgeRevit.DeleteResult r;
                using (var t = new Transaction(doc, Brand.Text(Py.Fmt("pyMEP: Delete bridge '{0}'", name))))
                {
                    RevitUtil.Quiet(t);
                    t.Start();
                    try
                    {
                        var others = bridges.Keys.Where(n => n != name).Cast<object>().ToList();
                        r = BridgeRevit.DeleteBridge(doc, rec, name, others);
                        t.Commit();
                    }
                    catch (Exception ex)
                    {
                        t.RollBack();
                        output.Add((name, Py.Fmt("FAILED, nothing deleted - {0}", ex.Message)));
                        continue;
                    }
                }
                Bridge.ForgetBridge(registry, name, stamp, ts, true);
                output.Add((name, DeletedNote(name, r.Deleted, r.Gone, r.Kept)));
            }
            return output;
        }

        /// <summary>
        /// The Bridges dialog rows, the status also saying when a newer design
        /// has been saved for a bridge than the one built.
        /// </summary>
        public static List<BridgeRevit.BridgeRow> BridgeRows(Document doc, JObj registry,
                                                             IList<(string path, double mtime, JObj parsed)> candidates)
        {
            return BridgeRows(BridgeRevit.BridgeRows(doc, registry), registry, candidates);
        }
    }
}
