using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // 4. The design file the HTML saves, and the tracking registry
    // 5. The HTML page
    public static partial class Bridge
    {
        /// <summary>
        /// What normalize_design makes of a "design" that is not a dict (a file
        /// written by hand): it only ever asks "key in d", so a list or a text
        /// that holds no design key reads as an empty design, while one that
        /// does - or a number - is Python's TypeError.
        /// </summary>
        private static JObj DesignArgument(object value)
        {
            if (!Py.Truthy(value)) return new JObj();          // data.get("design") or {}
            var d = value as JObj;
            if (d != null) return d;
            var text = value as string;
            if (text != null)
            {
                foreach (var kv in DEFAULTS)
                    if (text.IndexOf(kv.Key, StringComparison.Ordinal) >= 0)
                        throw new InvalidCastException("string indices must be integers, not str");
                return new JObj();
            }
            var seq = value as IEnumerable;
            if (seq == null)
                throw new InvalidCastException("argument of type '" + TypeName(value) + "' is not iterable");
            foreach (object item in seq)
            {
                var s = item as string;
                if (s != null && DEFAULTS.ContainsKey(s))
                    throw new InvalidCastException("list indices must be integers, not str");
            }
            return new JObj();
        }

        /// <summary>
        /// The design the HTML saved: {"name", "design", "source"} with the
        /// design normalised. ValueError when it is not a bridge design.
        /// </summary>
        public static JObj ParseDesignFile(string text)
        {
            if (text == null)
                throw new InvalidCastException("expected string for parameter 'text' but got 'NoneType'");
            object data;
            try
            {
                // json.loads does not take a byte-order mark (Json.Parse would skip it)
                if (text.Length > 0 && text[0] == (char)0xFEFF)
                    throw new ValueError("No JSON object could be decoded");
                data = Json.Parse(text);
            }
            catch (ValueError ex)
            {
                throw new ValueError(Py.Fmt("not a JSON file ({0})", ex.Message));
            }
            var obj = data as JObj;
            if (obj == null || !Eq(obj.Get("kind"), "pymep-bridge"))
                throw new ValueError("not a pyMEP bridge design (kind missing)");
            object rawName = obj.Get("name");
            string name = Py.Strip(Py.Fmt("{0}", Py.Truthy(rawName) ? rawName : ""));
            if (name.Length == 0)
                throw new ValueError("the design has no name");
            JObj design = NormalizeDesign(DesignArgument(obj.Get("design")));
            object rawSource = obj.Get("source");
            JObj source = Py.Truthy(rawSource) ? AsDict(rawSource) : new JObj();
            foreach (string k in new[] { "start_ids", "end_ids" })
            {
                var ids = source.Get(k) as JArr;
                if (ids == null || ids.Count != 2)
                    throw new ValueError(Py.Fmt("the design does not say which posts it is for ({0} missing)", k));
            }
            return new JObj { { "name", name }, { "design", design }, { "source", source } };
        }

        /// <summary>What the HTML writes - also used by tests.</summary>
        public static string DesignFileText(string name, JObj design, JObj source,
                                            IEnumerable<KeyValuePair<string, object>> extra = null)
        {
            var data = new JObj
            {
                { "kind", "pymep-bridge" }, { "name", name }, { "design", design }, { "source", source },
            };
            if (extra != null)
                data.Update(extra);
            return StdJson(data, 2);
        }

        // json.dumps(x, sort_keys=True[, indent]) of the stdlib: like Json.Dumps, but its
        // ensure_ascii path also escapes DEL (U+007F), which pymep_json leaves as it is
        private static string StdJson(object data, int? indent)
        {
            return Json.Dumps(data, indent, true).Replace(((char)0x7f).ToString(), "\\u007f");
        }

        /// <summary>
        /// {"bridges": {name: record}} from the tracking file, empty when
        /// there is none or it cannot be read.
        /// </summary>
        public static JObj LoadRegistry(string path)
        {
            try
            {
                // io.open(path, "r", encoding="utf-8") under IronPython: bytes that are not UTF-8 are
                // refused (so the file reads as "no registry"), a byte-order mark at the very start is
                // dropped and the registry loads - which matters, because an empty answer here is what
                // the next save writes over the file
                byte[] raw = File.ReadAllBytes(path);
                int skip = (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
                string text = new UTF8Encoding(false, true).GetString(raw, skip, raw.Length - skip);
                if (text.Length > 0 && text[0] == (char)0xFEFF)
                    throw new ValueError("No JSON object could be decoded");   // a second mark is not JSON
                var data = Json.Parse(text) as JObj;
                if (data != null && data.Get("bridges") is JObj)
                    return data;
            }
            catch (Exception)
            {
                // except Exception: pass
            }
            return new JObj { { "bridges", new JObj() } };
        }

        public static void SaveRegistry(string path, JObj registry)
        {
            string folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
                Directory.CreateDirectory(folder);
            PyFile.Write(path, StdJson(registry, 2));
        }

        /// <summary>a or b or c or d: the first truthy value, else the last.</summary>
        private static object FirstTruthy(params object[] values)
        {
            foreach (object v in values)
                if (Py.Truthy(v)) return v;
            return values[values.Length - 1];
        }

        /// <summary>
        /// The design of the most recently recorded bridge, as the starting
        /// point for a new one in the same model (its family types and settings
        /// carry over); the per-bridge survey levels do not. None when nothing
        /// has been built yet.
        /// </summary>
        public static JObj LatestDesign(JObj registry)
        {
            var recs = new List<JObj>();
            object bv;
            JObj bridges = registry.TryGetValue("bridges", out bv) ? AsDict(bv, "values") : new JObj();
            foreach (var kv in bridges)
            {
                JObj r = AsDict(kv.Value);
                if (Py.Truthy(r.Get("design"))) recs.Add(r);
            }
            // a bridge deleted to build another in its place still lends its design
            object dv = registry.Get("deleted");
            JObj deleted = Py.Truthy(dv) ? AsDict(dv, "values") : new JObj();
            foreach (var kv in deleted)
            {
                var e = kv.Value as JObj;
                if (e == null) continue;
                var rec = e.Get("record") as JObj;
                if (rec != null && Py.Truthy(rec.Get("design"))) recs.Add(rec);
            }
            if (recs.Count == 0)
                return null;
            Py.Sort(recs, r => Py.Fmt("{0}", FirstTruthy(r.Get("updated"), r.Get("stamp"), r.Get("built"), "")));
            JObj d = DictOf(recs[recs.Count - 1]["design"]);
            foreach (string k in new[] { "level_start_m", "level_end_m", "truss_plane" })
                d.Pop(k);
            return d;
        }

        /// <summary>list(src.get("start_ids", [])) + list(src.get("end_ids", []))</summary>
        private static List<object> BothPairs(JObj src)
        {
            var ids = new List<object>();
            foreach (string k in new[] { "start_ids", "end_ids" })
            {
                object v;
                if (src.TryGetValue(k, out v)) ids.AddRange(ItemsOf(v));
            }
            return ids;
        }

        /// <summary>
        /// (bridge name, post id) for the first of post_ids that already
        /// belongs to a recorded bridge (other than skip) - a bridge's posts
        /// cannot take another bridge - else None.
        /// </summary>
        public static (string name, long id)? BridgeOnPosts(JObj registry, IEnumerable postIds, string skip = null)
        {
            var want = new HashSet<long>();
            foreach (object i in postIds) want.Add(PyInt(i));
            object bv;
            if (!registry.TryGetValue("bridges", out bv)) bv = new JObj();
            var bridges = bv as JObj;
            if (bridges == null)
            {
                // sorted() walks a list or a text as well; looking a name up in one is Python's TypeError
                foreach (object item in ItemsOf(bv))
                {
                    if (Equals(item, skip)) continue;
                    throw new InvalidCastException("'" + TypeName(bv) + "' indices must be integers, not str");
                }
                return null;
            }
            foreach (string name in Py.Sorted(bridges.Keys))
            {
                if (name == skip)
                    continue;
                JObj rec = AsDict(bridges[name]);
                object sv;
                JObj src = rec.TryGetValue("source", out sv) ? AsDict(sv) : new JObj();
                foreach (object i in BothPairs(src))
                {
                    long id = PyInt(i);
                    if (want.Contains(id))
                        return (name, id);
                }
            }
            return null;
        }

        /// <summary>
        /// Drop a bridge's record, keeping it under registry["deleted"] (with
        /// when, and whether its elements went too) so an old design file for it
        /// is not built again unasked. Returns the record or None.
        /// </summary>
        public static object ForgetBridge(JObj registry, string name, string stamp, double ts, bool elementsDeleted)
        {
            object bv;
            JObj bridges = registry.TryGetValue("bridges", out bv) ? AsDict(bv, "pop") : new JObj();
            object rec = bridges.Pop(name);
            if (rec == null)
                return null;
            var entry = new JObj
            {
                { "record", rec }, { "when", stamp }, { "ts", ts }, { "elements_deleted", elementsDeleted },
            };
            object dv = registry.SetDefault("deleted", new JObj());
            var deleted = dv as JObj;
            if (deleted == null)
                throw new InvalidCastException("'" + TypeName(dv) + "' object does not support item assignment");
            deleted[name] = entry;
            return rec;
        }

        /// <summary>
        /// The registry["deleted"] entry for name when that bridge was deleted
        /// or forgotten after a design file saved at mtime, else None (a design
        /// saved since is a fresh start).
        /// </summary>
        public static JObj DeletedBridge(JObj registry, string name, double mtime)
        {
            object dv = registry.Get("deleted");
            JObj deleted = Py.Truthy(dv) ? AsDict(dv) : new JObj();
            object ev = deleted.Get(name);
            if (!Py.Truthy(ev))
                return null;
            JObj entry = AsDict(ev);
            object ts = entry.Get("ts");
            if (mtime <= (Py.Truthy(ts) ? PyFloat(ts) : 0.0))
                return entry;
            return null;
        }

        /// <summary>The four post ids of a record or a source, start pair first.</summary>
        public static List<long> PostIds(JObj recOrSource)
        {
            object sv;
            if (!recOrSource.TryGetValue("source", out sv)) sv = recOrSource;
            JObj src = Py.Truthy(sv) ? AsDict(sv) : new JObj();
            var ids = new List<long>();
            foreach (object i in BothPairs(src)) ids.Add(PyInt(i));
            return ids;
        }

        /// <summary>sorted(int(i) for i in src.get(key, []))</summary>
        private static List<long> SortedIds(JObj src, string key)
        {
            if (src == null) throw new InvalidCastException("'NoneType' object has no attribute 'get'");
            var ids = new List<long>();
            object v;
            if (src.TryGetValue(key, out v))
            {
                foreach (object i in ItemsOf(v)) ids.Add(PyInt(i));
            }
            Py.Sort(ids);
            return ids;
        }

        private static bool SameIds(List<long> a, List<long> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>
        /// The name of the recorded bridge on exactly these posts (either
        /// pair order), else None.
        /// </summary>
        public static string BridgeWithSource(JObj registry, JObj source)
        {
            List<long> a = SortedIds(source, "start_ids"), b = SortedIds(source, "end_ids");
            object bv;
            JObj bridges = registry.TryGetValue("bridges", out bv) ? AsDict(bv, "items") : new JObj();
            foreach (var kv in bridges)
            {
                JObj rec = AsDict(kv.Value);
                object sv;
                JObj src = rec.TryGetValue("source", out sv) ? AsDict(sv) : new JObj();
                List<long> c = SortedIds(src, "start_ids"), d = SortedIds(src, "end_ids");
                if ((SameIds(c, a) && SameIds(d, b)) || (SameIds(c, b) && SameIds(d, a)))
                    return kv.Key;
            }
            return null;
        }

        public static string NextName(JObj registry, string stem = "Bridge")
        {
            object bv;
            if (!registry.TryGetValue("bridges", out bv)) bv = new JObj();
            // set(x): the keys of a dict (the items of a list, the letters of a text)
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (object item in ItemsOf(bv))
            {
                if (item is JObj || item is JArr)
                    throw new InvalidCastException("unhashable type: '" + TypeName(item) + "'");
                var s = item as string;
                if (s != null) names.Add(s);
            }
            long i = 1;
            while (names.Contains(Py.Fmt("{0} {1}", stem, i)))
                i += 1;
            return Py.Fmt("{0} {1}", stem, i);
        }

        /// <summary>A whole number the way a JObj keeps it (long); anything else as it is.</summary>
        private static object Stored(object v)
        {
            if (v is int) return (long)(int)v;
            if (v is short) return (long)(short)v;
            if (v is byte) return (long)(byte)v;
            if (v is uint) return (long)(uint)v;
            return v;
        }

        /// <summary>
        /// A registry record for a built bridge. member_ids: {key: element
        /// id}. extra: more keys to keep (the design file it came from).
        /// </summary>
        public static JObj Record<TId>(string name, JObj design, JObj source, Frame frame,
                                       IEnumerable<KeyValuePair<string, TId>> memberIds, object floorId, string stamp,
                                       IEnumerable<KeyValuePair<string, object>> extra = null)
        {
            var fr = new JObj { { "origin", new JArr { frame.Origin.x, frame.Origin.y } } };
            foreach (string k in FRAME_KEYS)
                fr[k] = frame[k];
            if (memberIds == null)
                throw new InvalidCastException("'NoneType' object has no attribute 'items'");
            var members = new JObj();
            foreach (var kv in memberIds) members[kv.Key] = Stored(kv.Value);
            var rec = new JObj
            {
                { "name", name }, { "design", design }, { "source", source }, { "frame", fr },
                { "members", members },
                { "floor", Stored(floorId) }, { "updated", stamp }, { "layout", (long)LAYOUT_VERSION },
            };
            if (extra != null)
                rec.Update(extra);
            return rec;
        }

        /// <summary>True when the bridge was built by an older layout than this one.</summary>
        public static bool LayoutOutdated(JObj rec)
        {
            object v = rec.Get("layout");
            if (!Py.Truthy(v)) v = 1L;
            try
            {
                if (v is double)
                {
                    // int() of a float beyond 64 bits is still a (big) whole number in Python: no older layout
                    double d = (double)v;
                    if (double.IsNaN(d)) return true;
                    if (double.IsInfinity(d)) throw new OverflowException("cannot convert float infinity to integer");
                    return Math.Truncate(d) < LAYOUT_VERSION;
                }
                return PyInt(v) < LAYOUT_VERSION;
            }
            catch (InvalidCastException)
            {
                return true;
            }
            catch (ValueError)
            {
                return true;
            }
        }

        /// <summary>
        /// True when two designs differ in anything the user sets on the page
        /// (the values read from the model's types are left out).
        /// </summary>
        public static bool DesignDiffers(JObj a, JObj b)
        {
            JObj na, nb;
            try
            {
                na = NormalizeDesign(a);
                nb = NormalizeDesign(b);
            }
            catch (ValueError)
            {
                return true;
            }
            foreach (string k in INJECTED_KEYS)
            {
                na.Pop(k);
                nb.Pop(k);
            }
            return Json.Dumps(na, null, true) != Json.Dumps(nb, null, true);
        }

        /// <summary>
        /// The newest of candidates [(path, mtime, parsed design file)] that is
        /// for the bridge on these posts (either pair order) and was saved after
        /// after_mtime, else None.
        /// </summary>
        public static (string path, double mtime, JObj parsed)? PickDesignFile(
            IEnumerable<(string path, double mtime, JObj parsed)> candidates, JObj source, double afterMtime = 0.0)
        {
            (string path, double mtime, JObj parsed)? best = null;
            foreach (var c in candidates)
            {
                if (c.mtime <= afterMtime + 1e-6)
                    continue;
                var one = new JObj
                {
                    { "bridges", new JObj { { "x", new JObj { { "source", c.parsed.Get("source", new JObj()) } } } } },
                };
                if (BridgeWithSource(one, source) == null)
                    continue;
                if (best == null || c.mtime > best.Value.mtime)
                    best = c;
            }
            return best;
        }

        /// <summary>
        /// How the deck floor gets from old to new (WorldDeck results): Same;
        /// a rigid move (dx, dy, dz, dangle, about) when the outline and slope are
        /// unchanged and it has only slid / turned / risen; None when it has to be
        /// rebuilt. The thickness is left to the floor type.
        /// </summary>
        public static DeckMove DeckMotion(Deck oldDeck, Deck newDeck, double tol = 0.001)
        {
            if (oldDeck == null || newDeck == null || oldDeck.Corners.Count != newDeck.Corners.Count)
                return null;
            if (Math.Abs(oldDeck.Slope - newDeck.Slope) > 1e-6)
                return null;
            List<(double x, double y)> oc = oldDeck.Corners, nc = newDeck.Corners;
            double dz = newDeck.TailTopZ - oldDeck.TailTopZ;
            bool still = true;
            for (int i = 0; i < oc.Count; i++)
            {
                if (!(Py.Hypot(oc[i].x - nc[i].x, oc[i].y - nc[i].y) <= tol))
                {
                    still = false;
                    break;
                }
            }
            if (still && Math.Abs(dz) <= tol)
                return new DeckMove { Same = true };
            double da = Math.Atan2(nc[1].y - nc[0].y, nc[1].x - nc[0].x) -
                        Math.Atan2(oc[1].y - oc[0].y, oc[1].x - oc[0].x);
            double ca = Math.Cos(da), sa = Math.Sin(da);
            double ax = oc[0].x, ay = oc[0].y;
            double dx = nc[0].x - ax, dy = nc[0].y - ay;
            for (int i = 0; i < oc.Count; i++)
            {
                var a = oc[i];
                var b = nc[i];
                double rx = ax + (a.x - ax) * ca - (a.y - ay) * sa + dx;
                double ry = ay + (a.x - ax) * sa + (a.y - ay) * ca + dy;
                if (Py.Hypot(rx - b.x, ry - b.y) > tol)
                    return null;
            }
            return new DeckMove { Dx = dx, Dy = dy, Dz = dz, Da = da, About = (ax, ay) };
        }

        /// <summary>tuple(f.get("origin", (0.0, 0.0))), read as the (x, y) every user of a frame unpacks it to.</summary>
        private static (double x, double y) RecordedOrigin(JObj f)
        {
            object v;
            if (!f.TryGetValue("origin", out v)) return (0.0, 0.0);
            List<object> items = ItemsOf(v);
            if (items.Count > 2) throw new ValueError("too many values to unpack");
            if (items.Count < 2)
                throw new ValueError(Py.Fmt("need more than {0} value{1} to unpack", items.Count,
                                            items.Count == 1 ? "" : "s"));
            return (Num(items[0]), Num(items[1]));
        }

        public static Frame FrameFromRecord(JObj rec)
        {
            object fv = rec.Get("frame");
            JObj f = Py.Truthy(fv) ? AsDict(fv) : new JObj();
            double ang = PyFloat(f.Get("angle", 0.0));
            var res = new Frame();
            res.Origin = RecordedOrigin(f);
            res.U = (Math.Cos(ang), Math.Sin(ang));
            res.V = (-Math.Sin(ang), Math.Cos(ang));
            foreach (string k in FRAME_KEYS)
                res[k] = PyFloat(f.Get(k, 0.0));
            if (!Py.Truthy(f.Get("post_size_t")))
                res.PostSizeT = res.PostSize;     // recorded before the sizes were measured apart
            res.Gradient = res.Span != 0.0 ? (res.Z1 - res.Z0) / res.Span : 0.0;
            return res;
        }

        /// <summary>
        /// The builder page with its data written in: the template's
        /// placeholder becomes the JSON of data.
        /// </summary>
        public static string FillPage(string template, object data)
        {
            int at = template.IndexOf(PLACEHOLDER, StringComparison.Ordinal);
            if (at < 0)
                throw new ValueError("the page template has no data placeholder");
            string text = StdJson(data, null).Replace("</", "<\\/");
            // replace(PLACEHOLDER, text, 1): the first placeholder only
            return template.Substring(0, at) + text + template.Substring(at + PLACEHOLDER.Length);
        }
    }
}
