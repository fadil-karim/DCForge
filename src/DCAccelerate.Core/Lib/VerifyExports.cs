using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using DCAccelerate.Core;
using Num = DCAccelerate.Lib.ConduitAnalysis.Num;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Port of scripts/verify_exports.py: the developers' command-line check of
    /// the 3D utilities viewer's dashboard exports (STRUCTS-*.json,
    /// PIPES-*.json) against the LandXML they came from. Not part of the
    /// ribbon; tools/VerifyExports runs <see cref="Run"/>.
    ///
    /// The original ran on CPython 3 (not IronPython): true division, round()
    /// half to even, shortest float repr, Python 3 str / repr of the JSON
    /// values it prints. The number text comes from
    /// <see cref="ConduitAnalysis.Num"/>; the few CPython-3 pieces it lacks
    /// (repr of containers, math.hypot, round(x, n), str.split()) are private
    /// helpers at the bottom of this class.
    ///
    /// An exception the script did not catch printed a Python traceback and
    /// exited with 1; here the same exit code, the traceback's first line and
    /// its last line ("KeyError: 'name'") are printed - the frames between
    /// them are not reproduced.
    /// </summary>
    public static class VerifyExports
    {
        public const double TOL = 0.005;

        /// <summary>The program name argparse shows (os.path.basename(sys.argv[0]) of the original).</summary>
        public const string Prog = "verify_exports.py";

        // =================================================================
        // records parsed from the LandXML
        // =================================================================

        public sealed class Invert
        {
            public double? Elev;
            public string Dir;
            public string Ref;
        }

        public sealed class Struct
        {
            public double? Rim;
            public double? Sump;
            public double? X;
            public double? Y;
            public List<Invert> Inverts = new List<Invert>();
            public bool Dummy;
        }

        public sealed class Pipe
        {
            public string RefStart;
            public string RefEnd;
            public double? Dia;
            public bool Dead;
        }

        /// <summary>A dict keyed by name in insertion order; a re-assigned key keeps its first position (Python dict).</summary>
        public sealed class Table<T>
        {
            private readonly List<string> _keys = new List<string>();
            private readonly Dictionary<string, T> _map = new Dictionary<string, T>(StringComparer.Ordinal);

            public T this[string key]
            {
                get { return _map[key]; }
                set
                {
                    if (!_map.ContainsKey(key)) _keys.Add(key);
                    _map[key] = value;
                }
            }

            public int Count { get { return _keys.Count; } }
            public IList<string> Keys { get { return _keys.AsReadOnly(); } }
            public bool ContainsKey(string key) { return key != null && _map.ContainsKey(key); }

            /// <summary>d.get(key): default(T) when absent (or when key is None).</summary>
            public T Get(string key)
            {
                T v;
                if (key != null && _map.TryGetValue(key, out v)) return v;
                return default(T);
            }

            public IEnumerable<KeyValuePair<string, T>> Items()
            {
                foreach (string k in _keys) yield return new KeyValuePair<string, T>(k, _map[k]);
            }
        }

        /// <summary>An exception of the original script, by its Python type name ("KeyError", "json.decoder.JSONDecodeError").</summary>
        public sealed class PyRaise : Exception
        {
            public readonly string Kind;
            public PyRaise(string kind, string message) : base(message) { Kind = kind; }

            /// <summary>The last line of Python's traceback.</summary>
            public string Line { get { return string.IsNullOrEmpty(Message) ? Kind : Kind + ": " + Message; } }
        }

        // =================================================================
        // module functions
        // =================================================================

        /// <summary>strip_ns(tag): the local part of "{ns}Tag".</summary>
        public static string StripNs(string tag)
        {
            int i = tag.LastIndexOf('}');
            return i < 0 ? tag : tag.Substring(i + 1);
        }

        /// <summary>fnum(v): float(v), None when v is None or not a number.</summary>
        public static double? Fnum(string v)
        {
            if (v == null) return null;
            double d;
            if (Num.TryParseFloat(v, out d)) return d;
            return null;
        }

        /// <summary>is_dummy(name, desc).</summary>
        public static bool IsDummy(string name, string desc)
        {
            string n = Lower(name ?? "").Replace(" ", "");
            return n.Contains("nullstruct") || Lower(desc ?? "").Contains("dummy null");
        }

        /// <summary>metresish(v): the viewer's rule - linear dims >= 50 are mm.</summary>
        public static double? Metresish(double? v)
        {
            if (v == null) return null;
            return Math.Abs(v.Value) >= 50 ? v.Value / 1000.0 : v.Value;
        }

        /// <summary>
        /// parse_landxml(path) -> (structs, pipes), keyed by the raw LandXML
        /// names. ET.iterparse "end" events: every Struct / Pipe element at any
        /// depth, children before parents, and each handled element is cleared
        /// (attributes, text and children gone) as the original's el.clear().
        /// </summary>
        public static (Table<Struct> structs, Table<Pipe> pipes) ParseLandxml(string path)
        {
            XDocument doc = LoadXml(path);
            var structs = new Table<Struct>();
            var pipes = new Table<Pipe>();
            var cleared = new HashSet<XElement>();
            foreach (XElement el in PostOrder(doc.Root))
            {
                string tag = StripNs(TagOf(el));
                if (tag == "Struct")
                {
                    string name = Truthy(Attr(el, "name", cleared)) ? Attr(el, "name", cleared) : "(unnamed)";
                    var inverts = new List<Invert>();
                    double? x = null, y = null;
                    foreach (XElement ch in Children(el, cleared))
                    {
                        string ctag = StripNs(TagOf(ch));
                        if (ctag == "Invert")
                        {
                            inverts.Add(new Invert
                            {
                                Elev = Fnum(Attr(ch, "elev", cleared)),
                                Dir = Lower(Attr(ch, "flowDir", cleared) ?? ""),
                                Ref = Attr(ch, "refPipe", cleared),
                            });
                        }
                        else if (ctag == "Center")
                        {
                            string text = Text(ch, cleared);
                            if (!Truthy(text)) continue;
                            List<string> parts = SplitWs(text);
                            if (parts.Count >= 2)
                            {
                                double? a = Fnum(parts[0]), b = Fnum(parts[1]);
                                if (a != null && b != null)
                                {
                                    // column order: NORTHING then EASTING
                                    x = b;
                                    y = a;
                                }
                            }
                        }
                    }
                    structs[name] = new Struct
                    {
                        Rim = Fnum(Attr(el, "elevRim", cleared)),
                        Sump = Fnum(Attr(el, "elevSump", cleared)),
                        X = x,
                        Y = y,
                        Inverts = inverts,
                        Dummy = IsDummy(name, Attr(el, "desc", cleared)),
                    };
                    cleared.Add(el);
                }
                else if (tag == "Pipe")
                {
                    double? dia = null;
                    bool dead = false;
                    foreach (XElement ch in Children(el, cleared))
                    {
                        string ctag = StripNs(TagOf(ch));
                        if (ctag == "CircPipe")
                        {
                            double? dv = Fnum(Attr(ch, "diameter", cleared));
                            if (dv != null)
                            {
                                dia = dv.Value / 1000.0;      // viewer default: mm
                                if (dv.Value <= 0) dead = true;
                            }
                        }
                        else if (ctag == "RectPipe" || ctag == "EggPipe" || ctag == "ElliPipe")
                        {
                            double? w = Metresish(Fnum(Attr(ch, "width", cleared)));
                            dia = (w == null || w.Value == 0.0) ? 0.1 : w.Value;     // "or 0.1": None and 0.0 are falsy
                        }
                    }
                    string pname = Truthy(Attr(el, "name", cleared)) ? Attr(el, "name", cleared) : "(unnamed)";
                    pipes[pname] = new Pipe
                    {
                        RefStart = Attr(el, "refStart", cleared),
                        RefEnd = Attr(el, "refEnd", cleared),
                        Dia = dia,
                        Dead = dead,
                    };
                    cleared.Add(el);
                }
            }
            return (structs, pipes);
        }

        /// <summary>has_xy(st).</summary>
        public static bool HasXy(Struct st)
        {
            return st != null && st.X != null && st.Y != null
                   && !(Math.Abs(st.X.Value) < 1e-6 && Math.Abs(st.Y.Value) < 1e-6);
        }

        /// <summary>
        /// expected_rotations(structs, pipes) -> {struct name: degrees}: the
        /// largest-dia pipe through the structure, folded to [0,180), ties to the
        /// longer plan run. A pipe ending on a dummy NullStruct contributes to the
        /// nearest real structure within 1 m; directly-referenced pipes always win.
        /// </summary>
        public static Table<double> ExpectedRotations(Table<Struct> structs, Table<Pipe> pipes)
        {
            // name -> (rank, az, dia, plan); rank 0 direct, 1 near
            var orient = new Table<(int rank, double az, double dia, double plan)?>();

            void Consider(string name, int rank, double az, double dia, double plan)
            {
                var cur = orient.Get(name);
                if (cur != null && cur.Value.rank < rank) return;
                if (cur == null || cur.Value.rank > rank || dia > cur.Value.dia + 1e-9
                    || (Math.Abs(dia - cur.Value.dia) <= 1e-9 && plan > cur.Value.plan))
                    orient[name] = (rank, az, dia, plan);
            }

            var realXy = new List<KeyValuePair<string, Struct>>();
            foreach (var kv in structs.Items())
                if (!kv.Value.Dummy && HasXy(kv.Value)) realXy.Add(kv);

            string NearestReal(Struct st)
            {
                string best = null;
                double bd = 1.0;
                foreach (var kv in realXy)
                {
                    double d = Hypot(kv.Value.X.Value - st.X.Value, kv.Value.Y.Value - st.Y.Value);
                    if (d <= bd)
                    {
                        bd = d;
                        best = kv.Key;
                    }
                }
                return best;
            }

            foreach (var kv in pipes.Items())
            {
                Pipe pp = kv.Value;
                if (pp.Dead) continue;
                Struct s = structs.Get(pp.RefStart);
                Struct e = structs.Get(pp.RefEnd);
                if (!HasXy(s) || !HasXy(e)) continue;
                double dx = e.X.Value - s.X.Value, dy = e.Y.Value - s.Y.Value;
                double plan = Math.Sqrt(dx * dx + dy * dy);
                if (plan < 0.05) continue;
                double az = Num.Mod(Num.Degrees(Math.Atan2(dy, dx)), 180.0);
                double dia = pp.Dia ?? 0;
                foreach (string rf in new[] { pp.RefStart, pp.RefEnd })
                {
                    Struct st = structs.Get(rf);
                    if (st == null) continue;
                    if (!st.Dummy) Consider(rf, 0, az, dia, plan);
                    else
                    {
                        string near = NearestReal(st);
                        if (Truthy(near)) Consider(near, 1, az, dia, plan);
                    }
                }
            }
            var res = new Table<double>();
            foreach (var kv in orient.Items()) res[kv.Key] = kv.Value.Value.az;
            return res;
        }

        /// <summary>
        /// xml_name(row_name, layer, structs): export rows are named
        /// "&lt;name&gt; (&lt;layer&gt;)"; raw LandXML names may or may not
        /// already carry that suffix. null = no match.
        /// </summary>
        public static string XmlName(object rowName, object layer, Table<Struct> structs)
        {
            if (DictContains(structs.ContainsKey, rowName)) return (string)rowName;
            string sfx = " (" + Str(layer) + ")";
            string rn = EndsWithRequiresStr(rowName);
            if (rn.EndsWith(sfx, StringComparison.Ordinal) && structs.ContainsKey(rn.Substring(0, rn.Length - sfx.Length)))
                return rn.Substring(0, rn.Length - sfx.Length);
            return null;
        }

        /// <summary>expected_levels(st) -> (rim, sump).</summary>
        public static (double rim, double sump) ExpectedLevels(Struct st)
        {
            double? rim = st.Rim, sump = st.Sump;
            if (sump == null) sump = (rim ?? 0.0) - 1.2;
            if (rim == null || rim.Value <= sump.Value) rim = sump.Value + 1.2;
            return (rim.Value, sump.Value);
        }

        /// <summary>
        /// invert_for(st, pipe_name, direction): the viewer's invertFor() -
        /// refPipe match first (preferring the flowDir), then flowDir alone, then
        /// the lowest invert. null = none.
        /// </summary>
        public static double? InvertFor(Struct st, string pipeName, string direction)
        {
            var withRef = new List<Invert>();
            foreach (Invert i in st.Inverts)
                if (i.Ref == pipeName && i.Elev != null) withRef.Add(i);
            if (withRef.Count > 0)
            {
                foreach (Invert i in withRef)
                    if (i.Dir == direction) return i.Elev;
                return withRef[0].Elev;
            }
            foreach (Invert i in st.Inverts)
                if (i.Dir == direction && i.Elev != null) return i.Elev;
            double? low = null;
            foreach (Invert i in st.Inverts)
            {
                if (i.Elev == null) continue;
                if (low == null || i.Elev.Value < low.Value) low = i.Elev;      // min(): the first of equals, NaN as Python orders it
            }
            return low;
        }

        // =================================================================
        // main()
        // =================================================================

        /// <summary>
        /// main(): the command line (--xml, --structs, --pipes as argparse
        /// parsed them), the PASS / FAIL lines on stdout, and the exit code
        /// (0 all passed, 1 a failure or an uncaught exception, 2 a bad
        /// command line; -h prints the help and returns 0).
        /// </summary>
        public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
        {
            string xml, structsPath, pipesPath;
            int? exit = ParseArgs(args, stdout, stderr, out xml, out structsPath, out pipesPath);
            if (exit != null) return exit.Value;
            try
            {
                return Main(xml, structsPath, pipesPath, stdout);
            }
            catch (PyRaise e)
            {
                stdout.Flush();
                stderr.WriteLine("Traceback (most recent call last):");
                stderr.WriteLine(e.Line);
                return 1;
            }
        }

        private static int Main(string xmlPath, string structsPath, string pipesPath, TextWriter stdout)
        {
            var parsed = ParseLandxml(xmlPath);
            Table<Struct> structs = parsed.structs;
            Table<Pipe> pipes = parsed.pipes;
            var fails = new List<string>();

            void Check(bool ok, string msg)
            {
                stdout.WriteLine((ok ? "PASS  " : "FAIL  ") + msg);
                if (!ok) fails.Add(msg);
            }

            // ---------------- structures ----------------
            object sdoc = LoadJson(structsPath);
            object kind = DictGet(sdoc, "kind", null);
            Check(PyEq(kind, "ol-utilities-structures") || PyEq(kind, "ol-utilities-model"),
                  "structs kind is ol-utilities-structures (or a MODEL export)");
            object rows = DictGet(sdoc, "structures", new JArr());
            var real = new Table<Struct>();
            foreach (var kv in structs.Items())
                if (!kv.Value.Dummy) real[kv.Key] = kv.Value;
            int nrows = Len(rows);
            Check(nrows == real.Count,
                  Num.Fmt("row count {} == {} non-dummy XML structs", nrows, real.Count));

            var badRim = new List<object>();
            var badSump = new List<object>();
            var badDepth0 = new List<object>();
            var badArith = new List<object>();
            var badZ = new List<object>();
            var unmatched = new List<object>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            List<object> rowList = Iterate(rows);
            foreach (object r in rowList)
            {
                string xn = XmlName(Index(r, "name"), DictGet(r, "layer", ""), structs);
                if (xn == null)
                {
                    unmatched.Add(Index(r, "name"));
                    continue;
                }
                seen.Add(xn);
                Struct st = structs[xn];
                var lv = ExpectedLevels(st);
                double expRim = lv.rim, expSump = lv.sump;
                if (AbsNum(Sub(Index(r, "rim_m"), expRim)) > TOL)
                    badRim.Add(Tuple(Index(r, "name"), Index(r, "rim_m"), expRim));
                if (AbsNum(Sub(Index(r, "sump_m"), expSump)) > TOL)
                    badSump.Add(Tuple(Index(r, "name"), Index(r, "sump_m"), expSump));
                if (PyEq(Index(r, "depth_m"), 0L))
                    badDepth0.Add(Index(r, "name"));
                if (AbsNum(Sub(Index(r, "depth_m"), Sub(Index(r, "rim_m"), Index(r, "sump_m")))) > 0.0015)
                    badArith.Add(Index(r, "name"));
                if (!PyEq(Index(r, "z_m"), Index(r, "sump_m")))
                    badZ.Add(Index(r, "name"));
            }

            Check(unmatched.Count == 0,
                  Num.Fmt("every row matches an XML struct (unmatched: {})", ReprList(unmatched, 5)));
            Check(badRim.Count == 0,
                  Num.Fmt("rim_m == elevRim +-{} for all rows (bad: {})", TOL, ReprList(badRim, 5)));
            Check(badSump.Count == 0,
                  Num.Fmt("sump_m == elevSump +-{} (elevRim-1.2 where missing) (bad: {})", TOL, ReprList(badSump, 5)));
            Check(badDepth0.Count == 0,
                  Num.Fmt("0 rows with depth_m == 0 (got {}: {})", badDepth0.Count, ReprList(badDepth0, 5)));
            Check(badArith.Count == 0, "depth_m == rim_m - sump_m on every row");
            Check(badZ.Count == 0, "z_m == sump_m on every row");

            var missing = new List<string>();
            foreach (string n in real.Keys)
                if (!seen.Contains(n)) missing.Add(n);
            missing.Sort(CompareCodePoints);
            var missingObj = new List<object>(missing);
            Check(missing.Count == 0,
                  Num.Fmt("every non-dummy XML struct exported (missing: {})", ReprList(missingObj, 5)));

            // the named example from the bug report
            object elv = null;
            foreach (object r in rowList)
            {
                if (PyEq(Index(r, "name"), "ELV-001 (ELV-P1)")) { elv = r; break; }
            }
            Check(elv != null, "ELV-001 (ELV-P1) present");
            if (elv != null && Truthy(elv))
            {
                bool ok = AbsNum(Sub(Index(elv, "rim_m"), 10.73)) <= TOL
                          && AbsNum(Sub(Index(elv, "sump_m"), 9.83)) <= TOL
                          && AbsNum(Sub(Index(elv, "depth_m"), 0.90)) <= TOL
                          && AbsNum(Sub(Index(elv, "z_m"), 9.83)) <= TOL;
                Check(ok, "ELV-001 (ELV-P1) rim 10.73 sump 9.83 depth 0.90 z 9.83 (got rim "
                          + Str(Index(elv, "rim_m")) + " sump " + Str(Index(elv, "sump_m"))
                          + " depth " + Str(Index(elv, "depth_m")) + " z " + Str(Index(elv, "z_m")) + ")");
            }

            // rotation: recompute the pipe-run derivation from the XML
            Table<double> expRot = ExpectedRotations(structs, pipes);
            var badRot = new List<object>();
            int nonzero = 0;
            foreach (object r in rowList)
            {
                string xn = XmlName(Index(r, "name"), DictGet(r, "layer", ""), structs);
                if (xn == null) continue;
                double want = expRot.ContainsKey(xn) ? expRot[xn] : 0.0;
                object rd = DictGet(r, "rotation_deg", null);
                double got = ToFloat(Truthy(rd) ? rd : 0.0);
                double diff = Num.Mod(Math.Abs(got - want), 180.0);
                diff = Num.Min(diff, 180.0 - diff);
                if (diff > 0.06)
                    badRot.Add(Tuple(Index(r, "name"), got, Round(want, 2)));
                if (got != 0.0) nonzero += 1;      // "if got:" - NaN is truthy too
            }
            Check(badRot.Count == 0,
                  Num.Fmt("rotation_deg matches the dominant-pipe-run rule on every row ({} rows carry a non-zero rotation) (bad: {})",
                          nonzero, ReprList(badRot, 5)));

            // the invert-less structures must all have real depth now
            // (a Python set: its order follows string hashes, which change per run;
            // this port keeps the XML order)
            var noInv = new List<string>();
            foreach (var kv in real.Items())
                if (kv.Value.Inverts.Count == 0) noInv.Add(kv.Key);
            var rowByXml = new Table<object>();
            foreach (object r in rowList)
            {
                string xn = XmlName(Index(r, "name"), DictGet(r, "layer", ""), structs);
                if (Truthy(xn)) rowByXml[xn] = r;
            }
            var flat = new List<object>();
            foreach (string n in noInv)
                if (rowByXml.ContainsKey(n) && LessEqualZero(Index(rowByXml[n], "depth_m"))) flat.Add(n);
            Check(flat.Count == 0,
                  Num.Fmt("all {} invert-less structures have depth_m > 0 (flat: {})", noInv.Count, ReprList(flat, 5)));

            // ---------------- pipes (untouched by the fix) ----------------
            if (Truthy(pipesPath))
            {
                object pdoc = LoadJson(pipesPath);
                object pkind = DictGet(pdoc, "kind", null);
                Check(PyEq(pkind, "ol-utilities-pipes") || PyEq(pkind, "ol-utilities-model"),
                      "pipes kind is ol-utilities-pipes (or a MODEL export)");
                object prows = DictGet(pdoc, "pipes", new JArr());
                int checkedN = 0;
                var badEnds = new List<object>();
                foreach (object r in Iterate(prows))
                {
                    object pn = Index(r, "name");
                    if (!DictContains(pipes.ContainsKey, pn))
                    {
                        string sfx = " (" + Str(DictGet(r, "layer", "")) + ")";
                        string s = EndsWithRequiresStr(pn);
                        pn = s.EndsWith(sfx, StringComparison.Ordinal) ? s.Substring(0, s.Length - sfx.Length) : s;
                    }
                    Pipe pp = pipes.Get((string)pn);
                    if (pp == null) continue;
                    foreach (var end in new[] { ("start", pp.RefStart, "out"), ("end", pp.RefEnd, "in") })
                    {
                        Struct st = structs.Get(end.Item2);
                        if (st == null) continue;
                        double? exp = InvertFor(st, (string)pn, end.Item3);
                        if (exp == null) continue;
                        checkedN += 1;
                        object z = Index(Index(r, end.Item1), "z_m");
                        if (AbsNum(Sub(z, exp.Value)) > TOL)
                            badEnds.Add(Tuple(Index(r, "name"), end.Item1, Index(Index(r, end.Item1), "z_m"), exp.Value));
                    }
                }
                Check(checkedN > 0, Num.Fmt("pipe invert checks ran ({})", checkedN));
                Check(badEnds.Count == 0,
                      Num.Fmt("all {} pipe end z_m values equal their <Invert elev> (bad: {})", checkedN, ReprList(badEnds, 5)));
            }

            stdout.WriteLine();
            if (fails.Count > 0)
            {
                stdout.WriteLine(Num.Fmt("{} FAILURE(S)", fails.Count));
                return 1;
            }
            stdout.WriteLine("ALL CHECKS PASSED");
            return 0;
        }

        // =================================================================
        // argparse, for this one parser (Python 3.13's rules and texts)
        // =================================================================

        private const string Usage = "usage: verify_exports.py [-h] --xml XML --structs STRUCTS [--pipes PIPES]";

        private const string Help =
            Usage + "\n" +
            "\n" +
            "options:\n" +
            "  -h, --help         show this help message and exit\n" +
            "  --xml XML\n" +
            "  --structs STRUCTS\n" +
            "  --pipes PIPES";

        // the parser's option strings in the order they were added: -h --help --xml --structs --pipes
        private static readonly string[] OptionStrings = { "-h", "--help", "--xml", "--structs", "--pipes" };

        private static string ActionOf(string optionString)
        {
            switch (optionString)
            {
                case "-h":
                case "--help": return "help";
                case "--xml": return "xml";
                case "--structs": return "structs";
                case "--pipes": return "pipes";
                default: return null;
            }
        }

        private static string ActionName(string action)
        {
            return action == "help" ? "-h/--help" : "--" + action;
        }

        private sealed class OptTuple
        {
            public string Action;          // null = an unknown optional
            public string OptionString;
            public string Sep;
            public string ExplicitArg;
            public OptTuple(string action, string opt, string sep, string explicitArg)
            {
                Action = action; OptionString = opt; Sep = sep; ExplicitArg = explicitArg;
            }
        }

        private sealed class ArgError : Exception
        {
            public ArgError(string message) : base(message) { }
        }

        /// <summary>
        /// ap.parse_args(): null when the run goes on (the three values set);
        /// otherwise the exit code, after argparse's text (help on stdout, usage
        /// and error on stderr).
        /// </summary>
        private static int? ParseArgs(string[] argv, TextWriter stdout, TextWriter stderr,
                                      out string xml, out string structs, out string pipes)
        {
            xml = structs = pipes = null;
            var values = new Dictionary<string, string>();
            try
            {
                var extras = new List<string>();
                bool help = ParseKnownArgs(argv, values, extras);
                if (help)
                {
                    foreach (string line in Help.Split('\n')) stdout.WriteLine(line);
                    return 0;
                }
                if (extras.Count > 0) throw new ArgError("unrecognized arguments: " + string.Join(" ", extras));
            }
            catch (ArgError e)
            {
                stderr.WriteLine(Usage);
                stderr.WriteLine(Prog + ": error: " + e.Message);
                return 2;
            }
            values.TryGetValue("xml", out xml);
            values.TryGetValue("structs", out structs);
            values.TryGetValue("pipes", out pipes);
            return null;
        }

        /// <summary>_parse_known_args: true when the help action ran (it exits at once).</summary>
        private static bool ParseKnownArgs(string[] args, Dictionary<string, string> values, List<string> extras)
        {
            var optionIndices = new Dictionary<int, List<OptTuple>>();
            var pattern = new StringBuilder();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--")
                {
                    pattern.Append('-');
                    for (i++; i < args.Length; i++) pattern.Append('A');
                    break;
                }
                List<OptTuple> tuples = ParseOptional(args[i]);
                if (tuples == null) pattern.Append('A');
                else
                {
                    optionIndices[i] = tuples;
                    pattern.Append('O');
                }
            }
            string pat = pattern.ToString();
            var seen = new HashSet<string>();
            int maxIndex = -1;
            foreach (int k in optionIndices.Keys) if (k > maxIndex) maxIndex = k;

            int start = 0;
            while (start <= maxIndex)
            {
                int next = start;
                while (next <= maxIndex && !optionIndices.ContainsKey(next)) next++;
                // no positionals in this parser: nothing is consumed before the option
                if (!optionIndices.ContainsKey(start))
                {
                    for (int j = start; j < next; j++) extras.Add(args[j]);
                    start = next;
                }
                // consume_optional
                List<OptTuple> ts = optionIndices[start];
                if (ts.Count > 1)
                {
                    var names = new List<string>();
                    foreach (OptTuple t in ts) names.Add(t.OptionString);
                    throw new ArgError("ambiguous option: " + args[start] + " could match " + string.Join(", ", names));
                }
                string action = ts[0].Action, opt = ts[0].OptionString, sep = ts[0].Sep, explicitArg = ts[0].ExplicitArg;
                var actionTuples = new List<(string action, List<string> args)>();
                int stop;
                while (true)
                {
                    if (action == null)
                    {
                        extras.Add(args[start]);
                        stop = start + 1;
                        goto consumed;
                    }
                    int nargs = action == "help" ? 0 : 1;
                    if (explicitArg != null)
                    {
                        if (nargs == 0 && opt[1] != '-' && explicitArg != "")
                        {
                            if (!string.IsNullOrEmpty(sep) || explicitArg[0] == '-')
                                throw new ArgError("argument " + ActionName(action) + ": ignored explicit argument " + Num.ReprStr(explicitArg));
                            actionTuples.Add((action, new List<string>()));
                            string optionString = "-" + explicitArg[0];
                            string a2 = ActionOf(optionString);
                            if (a2 != null)
                            {
                                action = a2;
                                opt = optionString;
                                explicitArg = explicitArg.Substring(1);
                                if (explicitArg.Length == 0) sep = explicitArg = null;
                                else if (explicitArg[0] == '=')
                                {
                                    sep = "=";
                                    explicitArg = explicitArg.Substring(1);
                                }
                                else sep = "";
                            }
                            else
                            {
                                extras.Add("-" + explicitArg);
                                stop = start + 1;
                                break;
                            }
                        }
                        else if (nargs == 1)
                        {
                            stop = start + 1;
                            actionTuples.Add((action, new List<string> { explicitArg }));
                            break;
                        }
                        else throw new ArgError("argument " + ActionName(action) + ": ignored explicit argument " + Num.ReprStr(explicitArg));
                    }
                    else
                    {
                        int s0 = start + 1;
                        int count = 0;
                        if (nargs == 1)
                        {
                            if (s0 >= pat.Length || pat[s0] != 'A') throw new ArgError("argument " + ActionName(action) + ": expected one argument");
                            count = 1;
                        }
                        stop = s0 + count;
                        var a = new List<string>();
                        for (int j = s0; j < stop; j++) a.Add(args[j]);
                        actionTuples.Add((action, a));
                        break;
                    }
                }
                foreach (var at in actionTuples)
                {
                    seen.Add(at.action);
                    if (at.action == "help") return true;          // print_help(); exit()
                    values[at.action] = at.args[0];
                }
            consumed:
                start = stop;
            }
            for (int j = start; j < args.Length; j++) extras.Add(args[j]);

            var required = new List<string>();
            if (!seen.Contains("xml")) required.Add("--xml");
            if (!seen.Contains("structs")) required.Add("--structs");
            if (required.Count > 0) throw new ArgError("the following arguments are required: " + string.Join(", ", required));
            return false;
        }

        /// <summary>_parse_optional: null = a positional ("A").</summary>
        private static List<OptTuple> ParseOptional(string arg)
        {
            if (arg.Length == 0) return null;
            if (arg[0] != '-') return null;
            string exact = ActionOf(arg);
            if (exact != null) return new List<OptTuple> { new OptTuple(exact, arg, null, null) };
            if (arg.Length == 1) return null;
            int eq = arg.IndexOf('=');
            if (eq >= 0)
            {
                string a = ActionOf(arg.Substring(0, eq));
                if (a != null) return new List<OptTuple> { new OptTuple(a, arg.Substring(0, eq), "=", arg.Substring(eq + 1)) };
            }
            List<OptTuple> tuples = GetOptionTuples(arg);
            if (tuples.Count > 0) return tuples;
            if (IsNegativeNumber(arg)) return null;
            if (arg.IndexOf(' ') >= 0) return null;
            return new List<OptTuple> { new OptTuple(null, arg, null, null) };
        }

        private static List<OptTuple> GetOptionTuples(string optionString)
        {
            var result = new List<OptTuple>();
            int eq = optionString.IndexOf('=');
            string prefix = eq >= 0 ? optionString.Substring(0, eq) : optionString;
            string sep = eq >= 0 ? "=" : null;
            string explicitArg = eq >= 0 ? optionString.Substring(eq + 1) : null;
            if (optionString[1] == '-')
            {
                foreach (string o in OptionStrings)
                    if (o.StartsWith(prefix, StringComparison.Ordinal)) result.Add(new OptTuple(ActionOf(o), o, sep, explicitArg));
            }
            else
            {
                string shortPrefix = optionString.Substring(0, 2);
                string shortExplicit = optionString.Substring(2);
                foreach (string o in OptionStrings)
                {
                    if (o == shortPrefix) result.Add(new OptTuple(ActionOf(o), o, "", shortExplicit));
                    else if (o.StartsWith(prefix, StringComparison.Ordinal)) result.Add(new OptTuple(ActionOf(o), o, sep, explicitArg));
                }
            }
            return result;
        }

        /// <summary>argparse's _negative_number_matcher: ^-\d+$|^-\d*\.\d+$ (\d: any Unicode decimal digit).</summary>
        private static bool IsNegativeNumber(string s)
        {
            if (s.Length < 2 || s[0] != '-') return false;
            int i = 1;
            while (i < s.Length && char.IsDigit(s[i])) i++;
            if (i == s.Length) return i > 1;
            if (s[i] != '.') return false;
            int j = i + 1;
            while (j < s.Length && char.IsDigit(s[j])) j++;
            return j == s.Length && j > i + 1;
        }

        // =================================================================
        // reading the files as the original did
        // =================================================================

        private static XDocument LoadXml(string path)
        {
            CheckOpenable(path);
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Parse,      // expat reads an internal DTD subset
                XmlResolver = null,                       // ... and never fetches an external one
            };
            try
            {
                using (FileStream fs = File.OpenRead(path))
                using (XmlReader reader = XmlReader.Create(fs, settings))
                    return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
            }
            catch (XmlException e)
            {
                // expat's own wording ("mismatched tag: line 3, column 2") is not reproduced
                throw new PyRaise("xml.etree.ElementTree.ParseError", e.Message);
            }
        }

        /// <summary>json.load(open(path)): UTF-8 text with universal newlines, then json.loads.</summary>
        private static object LoadJson(string path)
        {
            CheckOpenable(path);
            byte[] bytes = File.ReadAllBytes(path);
            string text;
            try
            {
                text = new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException e)
            {
                throw new PyRaise("UnicodeDecodeError", "'utf-8' codec can't decode bytes: " + e.Message);
            }
            text = text.Replace("\r\n", "\n").Replace('\r', '\n');
            if (text.Length > 0 && text[0] == '\uFEFF')
                throw new PyRaise("json.decoder.JSONDecodeError", "Unexpected UTF-8 BOM (decode using utf-8-sig): line 1 column 1 (char 0)");
            try
            {
                return Json.Parse(text);
            }
            catch (ValueError e)
            {
                // Python's "Expecting value: line 1 column 1 (char 0)" wording is not reproduced
                throw new PyRaise("json.decoder.JSONDecodeError", e.Message);
            }
        }

        /// <summary>open(path) failing: the OSError subclass and text CPython shows on Linux.</summary>
        private static void CheckOpenable(string path)
        {
            if (Directory.Exists(path))
                throw new PyRaise("IsADirectoryError", "[Errno 21] Is a directory: " + Num.ReprStr(path));
            if (!File.Exists(path))
                throw new PyRaise("FileNotFoundError", "[Errno 2] No such file or directory: " + Num.ReprStr(path));
            try
            {
                using (File.OpenRead(path)) { }
            }
            catch (UnauthorizedAccessException)
            {
                throw new PyRaise("PermissionError", "[Errno 13] Permission denied: " + Num.ReprStr(path));
            }
        }

        // ElementTree's view of an element (cleared = el.clear() ran on it)

        private static string TagOf(XElement el)
        {
            XName n = el.Name;
            return n.NamespaceName.Length == 0 ? n.LocalName : "{" + n.NamespaceName + "}" + n.LocalName;
        }

        private static string Attr(XElement el, string name, HashSet<XElement> cleared)
        {
            if (cleared.Contains(el)) return null;
            XAttribute a = el.Attribute(name);
            return a == null ? null : a.Value;
        }

        private static IEnumerable<XElement> Children(XElement el, HashSet<XElement> cleared)
        {
            if (cleared.Contains(el)) return new XElement[0];
            return el.Elements();
        }

        /// <summary>el.text: the character data before the first child element (comments and PIs are skipped, not split on).</summary>
        private static string Text(XElement el, HashSet<XElement> cleared)
        {
            if (cleared.Contains(el)) return null;
            StringBuilder sb = null;
            foreach (XNode n in el.Nodes())
            {
                if (n is XElement) break;
                var t = n as XText;                       // XCData derives from XText
                if (t == null) continue;
                if (sb == null) sb = new StringBuilder();
                sb.Append(t.Value);
            }
            return sb == null ? null : sb.ToString();
        }

        /// <summary>The "end" events of iterparse: every element after its children.</summary>
        private static IEnumerable<XElement> PostOrder(XElement root)
        {
            var stack = new Stack<(XElement el, bool expanded)>();
            stack.Push((root, false));
            while (stack.Count > 0)
            {
                var top = stack.Pop();
                if (top.expanded)
                {
                    yield return top.el;
                    continue;
                }
                stack.Push((top.el, true));
                var kids = new List<XElement>(top.el.Elements());
                for (int i = kids.Count - 1; i >= 0; i--) stack.Push((kids[i], false));
            }
        }

        // =================================================================
        // Python 3 semantics of the JSON values (dict, list, str, int, float,
        // bool, None = JObj, JArr, string, long, double, bool, null)
        // =================================================================

        private static string TypeName(object o)
        {
            if (o == null) return "NoneType";
            if (o is JObj) return "dict";
            if (o is JArr) return "list";
            if (o is string) return "str";
            if (o is bool) return "bool";
            if (o is long || o is int) return "int";
            if (o is double) return "float";
            if (o is object[]) return "tuple";
            return o.GetType().Name;
        }

        private static bool IsNumber(object o) { return o is long || o is int || o is double || o is bool; }

        private static bool IsIntLike(object o) { return o is long || o is int || o is bool; }

        private static double AsDouble(object o)
        {
            if (o is double) return (double)o;
            if (o is long) return (long)o;
            if (o is int) return (int)o;
            if (o is bool) return (bool)o ? 1.0 : 0.0;
            throw new InvalidOperationException("not a number");
        }

        private static long AsLong(object o)
        {
            if (o is long) return (long)o;
            if (o is int) return (int)o;
            return (bool)o ? 1L : 0L;
        }

        /// <summary>bool(x).</summary>
        private static bool Truthy(object o)
        {
            if (o == null) return false;
            if (o is bool) return (bool)o;
            if (o is long) return (long)o != 0L;
            if (o is int) return (int)o != 0;
            if (o is double) return (double)o != 0.0;
            var s = o as string;
            if (s != null) return s.Length > 0;
            var d = o as JObj;
            if (d != null) return d.Count > 0;
            var c = o as System.Collections.ICollection;
            if (c != null) return c.Count > 0;
            return true;
        }

        /// <summary>a == b.</summary>
        private static bool PyEq(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (IsNumber(a) && IsNumber(b))
            {
                if (IsIntLike(a) && IsIntLike(b)) return AsLong(a) == AsLong(b);
                if (IsIntLike(a) || IsIntLike(b))
                {
                    // int == float compares the exact values
                    long l = IsIntLike(a) ? AsLong(a) : AsLong(b);
                    double d = IsIntLike(a) ? AsDouble(b) : AsDouble(a);
                    if (double.IsNaN(d) || double.IsInfinity(d) || Math.Floor(d) != d) return false;
                    if (d >= 9223372036854775808.0 || d < -9223372036854775808.0) return false;
                    return (long)d == l;
                }
                return AsDouble(a) == AsDouble(b);
            }
            var sa = a as string;
            var sb = b as string;
            if (sa != null || sb != null) return sa != null && sb != null && string.Equals(sa, sb, StringComparison.Ordinal);
            var la = a as JArr;
            var lb = b as JArr;
            if (la != null || lb != null)
            {
                if (la == null || lb == null || la.Count != lb.Count) return false;
                for (int i = 0; i < la.Count; i++)
                    if (!ReferenceEquals(la[i], lb[i]) && !PyEq(la[i], lb[i])) return false;
                return true;
            }
            var da = a as JObj;
            var db = b as JObj;
            if (da != null || db != null)
            {
                if (da == null || db == null || da.Count != db.Count) return false;
                foreach (var kv in da)
                {
                    object v;
                    if (!db.TryGetValue(kv.Key, out v)) return false;
                    if (!ReferenceEquals(kv.Value, v) && !PyEq(kv.Value, v)) return false;
                }
                return true;
            }
            return Equals(a, b);
        }

        /// <summary>key in d (d's keys are all str): a TypeError for an unhashable key.</summary>
        private static bool DictContains(Func<string, bool> containsKey, object key)
        {
            if (key is JArr || key is JObj) throw new PyRaise("TypeError", "unhashable type: '" + TypeName(key) + "'");
            var s = key as string;
            return s != null && containsKey(s);
        }

        /// <summary>x.endswith(..) needs a str: AttributeError otherwise.</summary>
        private static string EndsWithRequiresStr(object o)
        {
            var s = o as string;
            if (s == null) throw new PyRaise("AttributeError", "'" + TypeName(o) + "' object has no attribute 'endswith'");
            return s;
        }

        /// <summary>obj[key] with a str key.</summary>
        private static object Index(object o, string key)
        {
            var d = o as JObj;
            if (d != null)
            {
                object v;
                if (d.TryGetValue(key, out v)) return v;
                throw new PyRaise("KeyError", Num.ReprStr(key));
            }
            if (o is string) throw new PyRaise("TypeError", "string indices must be integers, not 'str'");
            if (o is JArr) throw new PyRaise("TypeError", "list indices must be integers or slices, not str");
            throw new PyRaise("TypeError", "'" + TypeName(o) + "' object is not subscriptable");
        }

        /// <summary>obj.get(key, dflt): an AttributeError when obj is not a dict.</summary>
        private static object DictGet(object o, string key, object dflt)
        {
            var d = o as JObj;
            if (d == null) throw new PyRaise("AttributeError", "'" + TypeName(o) + "' object has no attribute 'get'");
            object v;
            return d.TryGetValue(key, out v) ? v : dflt;
        }

        /// <summary>len(obj).</summary>
        private static int Len(object o)
        {
            var s = o as string;
            if (s != null) return CodePoints(s).Count;
            var d = o as JObj;
            if (d != null) return d.Count;
            var c = o as System.Collections.ICollection;
            if (c != null) return c.Count;
            throw new PyRaise("TypeError", "object of type '" + TypeName(o) + "' has no len()");
        }

        /// <summary>for x in obj: a list's items, a dict's keys, a str's characters.</summary>
        private static List<object> Iterate(object o)
        {
            var res = new List<object>();
            var l = o as JArr;
            if (l != null) { res.AddRange(l); return res; }
            var d = o as JObj;
            if (d != null) { foreach (string k in d.Keys) res.Add(k); return res; }
            var s = o as string;
            if (s != null) { foreach (string ch in CodePoints(s)) res.Add(ch); return res; }
            throw new PyRaise("TypeError", "'" + TypeName(o) + "' object is not iterable");
        }

        /// <summary>a - b: an int when both are ints, a float otherwise, a TypeError for anything else.</summary>
        private static object Sub(object a, object b)
        {
            if (IsNumber(a) && IsNumber(b))
            {
                if (IsIntLike(a) && IsIntLike(b))
                {
                    long x = AsLong(a), y = AsLong(b);
                    long r = unchecked(x - y);
                    if (((x ^ y) & (x ^ r)) < 0) return (double)x - (double)y;     // beyond 64 bits: only compared afterwards
                    return r;
                }
                return AsDouble(a) - AsDouble(b);
            }
            throw new PyRaise("TypeError", "unsupported operand type(s) for -: '" + TypeName(a) + "' and '" + TypeName(b) + "'");
        }

        /// <summary>abs(x) of a number, as a double for the comparison that follows.</summary>
        private static double AbsNum(object x)
        {
            return Math.Abs(AsDouble(x));
        }

        /// <summary>x &lt;= 0.</summary>
        private static bool LessEqualZero(object x)
        {
            if (IsNumber(x)) return AsDouble(x) <= 0.0;
            throw new PyRaise("TypeError", "'<=' not supported between instances of '" + TypeName(x) + "' and 'int'");
        }

        /// <summary>float(x).</summary>
        private static double ToFloat(object o)
        {
            if (IsNumber(o)) return AsDouble(o);
            var s = o as string;
            if (s != null)
            {
                double d;
                if (Num.TryParseFloat(s, out d)) return d;
                throw new PyRaise("ValueError", "could not convert string to float: " + Num.ReprStr(s));
            }
            throw new PyRaise("TypeError", "float() argument must be a string or a real number, not '" + TypeName(o) + "'");
        }

        private static object[] Tuple(params object[] items) { return items; }

        /// <summary>repr(x) of Python 3.</summary>
        private static string Repr(object o)
        {
            if (o == null) return "None";
            var s = o as string;
            if (s != null) return Num.ReprStr(s);
            if (o is bool) return (bool)o ? "True" : "False";
            if (o is double) return Num.Repr((double)o);
            if (o is long) return ((long)o).ToString(Py.Inv);
            if (o is int) return ((int)o).ToString(Py.Inv);
            var t = o as object[];
            if (t != null)
            {
                var parts = new List<string>();
                foreach (object x in t) parts.Add(Repr(x));
                return "(" + string.Join(", ", parts) + (t.Length == 1 ? ",)" : ")");
            }
            var l = o as JArr;
            if (l != null)
            {
                var parts = new List<string>();
                foreach (object x in l) parts.Add(Repr(x));
                return "[" + string.Join(", ", parts) + "]";
            }
            var d = o as JObj;
            if (d != null)
            {
                var parts = new List<string>();
                foreach (var kv in d) parts.Add(Num.ReprStr(kv.Key) + ": " + Repr(kv.Value));
                return "{" + string.Join(", ", parts) + "}";
            }
            return Num.Str(o);
        }

        /// <summary>str(x) of Python 3 ("{}".format(x)).</summary>
        private static string Str(object o)
        {
            var s = o as string;
            return s ?? Repr(o);
        }

        /// <summary>repr(lst[:n]).</summary>
        private static string ReprList(List<object> items, int n)
        {
            var parts = new List<string>();
            for (int i = 0; i < items.Count && i < n; i++) parts.Add(Repr(items[i]));
            return "[" + string.Join(", ", parts) + "]";
        }

        // =================================================================
        // CPython 3 helpers that ConduitAnalysis.Num does not have
        // (Round and Hypot public only so that the tests can pin them)
        // =================================================================

        /// <summary>str.lower() (simple case mapping; Python's full mapping differs only for a few characters such as U+0130).</summary>
        private static string Lower(string s) { return s.ToLowerInvariant(); }

        /// <summary>str.split() of Python 3: runs of Unicode whitespace, no empty parts.</summary>
        private static List<string> SplitWs(string s)
        {
            var res = new List<string>();
            int i = 0, n = s.Length;
            while (i < n)
            {
                while (i < n && Num.IsSpace(s[i])) i++;
                if (i >= n) break;
                int j = i;
                while (j < n && !Num.IsSpace(s[j])) j++;
                res.Add(s.Substring(i, j - i));
                i = j;
            }
            return res;
        }

        private static List<string> CodePoints(string s)
        {
            var res = new List<string>();
            for (int i = 0; i < s.Length; i++)
            {
                if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                {
                    res.Add(s.Substring(i, 2));
                    i++;
                }
                else res.Add(s.Substring(i, 1));
            }
            return res;
        }

        /// <summary>sorted() of str: by code point (UTF-16 order differs above U+FFFF).</summary>
        private static int CompareCodePoints(string a, string b)
        {
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                int ca = NextCodePoint(a, ref i);
                int cb = NextCodePoint(b, ref j);
                if (ca != cb) return ca < cb ? -1 : 1;
            }
            if (i < a.Length) return 1;
            if (j < b.Length) return -1;
            return 0;
        }

        private static int NextCodePoint(string s, ref int i)
        {
            char c = s[i++];
            if (char.IsHighSurrogate(c) && i < s.Length && char.IsLowSurrogate(s[i]))
                return char.ConvertToUtf32(c, s[i++]);
            return c;
        }

        /// <summary>
        /// round(x, n) of Python 3 for a float: the exact binary value rounded half
        /// to even at the n-th decimal, as a float.
        /// </summary>
        public static double Round(double x, int ndigits)
        {
            if (double.IsNaN(x) || double.IsInfinity(x) || x == 0.0) return x;
            return Num.ParseFloat(Num.Fixed(x, ndigits));
        }

        /// <summary>
        /// math.hypot(x, y) of CPython 3.12+ (vector_norm in mathmodule.c): the
        /// scaled, compensated sum of squares with one correction step of the
        /// square root.
        /// </summary>
        public static double Hypot(double x, double y)
        {
            x = Math.Abs(x);
            y = Math.Abs(y);
            bool foundNan = double.IsNaN(x) || double.IsNaN(y);
            double max = 0.0;
            if (x > max) max = x;
            if (y > max) max = y;
            return VectorNorm(new[] { x, y }, max, foundNan);
        }

        private const double DblMin = 2.2250738585072014e-308;

        /// <summary>Py_NAN: the positive quiet NaN (.NET's double.NaN has the sign bit set).</summary>
        private static readonly double PyNan = BitConverter.Int64BitsToDouble(0x7FF8000000000000L);

        private static double VectorNorm(double[] vec, double max, bool foundNan)
        {
            if (double.IsInfinity(max)) return max;
            if (foundNan) return PyNan;
            if (max == 0.0 || vec.Length <= 1) return max;
            int maxE = FrexpExponent(max);
            if (maxE < -1023)
            {
                for (int i = 0; i < vec.Length; i++) vec[i] /= DblMin;
                return DblMin * VectorNorm(vec, max / DblMin, foundNan);
            }
            double scale = Ldexp1(-maxE);
            double csum = 1.0, frac1 = 0.0, frac2 = 0.0;
            for (int i = 0; i < vec.Length; i++)
            {
                double v = vec[i] * scale;                    // lossless scaling
                double prHi = v * v;
                double prLo = Num.Fma(v, v, -prHi);           // lossless squaring
                double smHi = csum + prHi;                    // lossless addition
                double smLo = prHi - (smHi - csum);
                csum = smHi;
                frac1 += prLo;
                frac2 += smLo;
            }
            double h = Math.Sqrt(csum - 1.0 + (frac1 + frac2));
            {
                double prHi = -h * h;
                double prLo = Num.Fma(-h, h, -prHi);
                double smHi = csum + prHi;
                double smLo = prHi - (smHi - csum);
                csum = smHi;
                frac1 += prLo;
                frac2 += smLo;
            }
            double xx = csum - 1.0 + (frac1 + frac2);
            h += xx / (2.0 * h);                              // differential correction
            return h / scale;
        }

        /// <summary>The exponent e of frexp(v) (v = m * 2^e, 0.5 &lt;= m &lt; 1) for a finite v &gt; 0.</summary>
        private static int FrexpExponent(double v)
        {
            long bits = BitConverter.DoubleToInt64Bits(v);
            int be = (int)((bits >> 52) & 0x7FF);
            if (be == 0)
            {
                // subnormal: the exponent of its highest set bit
                long f = bits & 0xFFFFFFFFFFFFFL;
                int hb = 63;
                while (((f >> hb) & 1L) == 0L) hb--;
                return hb - 1074 + 1;
            }
            return be - 1022;
        }

        /// <summary>ldexp(1.0, e) for -1074 &lt;= e &lt;= 1023.</summary>
        private static double Ldexp1(int e)
        {
            if (e >= -1022) return BitConverter.Int64BitsToDouble((long)(e + 1023) << 52);
            return BitConverter.Int64BitsToDouble(1L << (e + 1074));
        }
    }
}
