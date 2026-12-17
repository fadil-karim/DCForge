using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace DCAccelerate.PyParity
{
    /// <summary>
    /// The case helpers the generated half of this class (PyIronCases.g.cs, from
    /// tools/PyParity/gen.py) calls: C - the helper must return the text IronPython
    /// printed; E - it must raise the exception IronPython raised; B - a double
    /// from its 64 bits, exactly the double Python used.
    /// </summary>
    internal static partial class Cases
    {
        public static int Run;

        private static double B(long bits) { return BitConverter.Int64BitsToDouble(bits); }

        private static void C(List<string> f, string x, string expected, Func<string> actual)
        {
            Run++;
            string got;
            try { got = actual(); }
            catch (Exception ex)
            {
                f.Add(x + "\n    IronPython:   " + Show(expected) + "\n    DCAccelerate: threw " + ex.GetType().Name + ": " + ex.Message);
                return;
            }
            if (got != expected) f.Add(x + "\n    IronPython:   " + Show(expected) + "\n    DCAccelerate: " + Show(got));
        }

        private static void E<T>(List<string> f, string x, Func<string> actual) where T : Exception
        {
            Run++;
            try
            {
                var got = actual();
                f.Add(x + "\n    IronPython:   raises " + typeof(T).Name + "\n    DCAccelerate: " + Show(got));
            }
            catch (T) { }
            catch (Exception ex)
            {
                f.Add(x + "\n    IronPython:   raises " + typeof(T).Name + "\n    DCAccelerate: threw " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static string Show(string s)
        {
            return s == null ? "null" : "[" + s.Replace("\r", "\\r").Replace("\n", "\\n") + "]";
        }
    }

    /// <summary>
    /// PyParityCheck [--cases &lt;PyIronCases.g.cs&gt; --baseline &lt;PyIronGeneratedTests.cs&gt;]
    /// runs every case and ends with one summary line; exit code 1 when DCAccelerate
    /// differs from IronPython anywhere. With --cases and --baseline it also says how
    /// many expected texts differ from the checked-in ones (IronPython on .NET 8) -
    /// IronPython's own difference between the runtimes, for information only.
    /// </summary>
    public static class Program
    {
        private const int Shown = 60;

#if NETFRAMEWORK
        private const string Framework = "net48";
#else
        private const string Framework = "net8.0";
#endif

        public static int Main(string[] args)
        {
            string cases = null, baseline = null;
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == "--cases") cases = args[++i];
                else if (args[i] == "--baseline") baseline = args[++i];
            }

            Console.WriteLine("Runtime: " + System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription
                + "; expected texts from IronPython 2.7.12 on " + Cases.Runtime);
            if (cases != null && baseline != null) CompareWithBaseline(cases, baseline);

            var f = new List<string>();
            foreach (var run in Cases.All) run(f);
            if (Cases.Run != Cases.Count)
            {
                Console.WriteLine("The generated file announces " + Cases.Count + " cases but " + Cases.Run + " ran");
                return 2;
            }
            if (f.Count > 0)
            {
                Console.WriteLine();
                Console.WriteLine("Differences (case, expected by IronPython, got from DCAccelerate)"
                    + (f.Count > Shown ? ", the first " + Shown + ":" : ":"));
                for (int i = 0; i < f.Count && i < Shown; i++) Console.WriteLine(f[i]);
                Console.WriteLine();
            }
            Console.WriteLine("IronPython parity on " + Framework + ": " + Cases.Run + " cases, " + f.Count + " differences");
            return f.Count == 0 ? 0 : 1;
        }

        // C(f, "<label>", "<expected>", ...) or E<T>(f, "<label>", ...): compared as C# literal text
        private static readonly Regex CaseLine = new Regex(
            "^\\s*(?:C\\(f, (\"(?:[^\"\\\\]|\\\\.)*\"), (\"(?:[^\"\\\\]|\\\\.)*\"), \\(\\) =>|E<(\\w+)>\\(f, (\"(?:[^\"\\\\]|\\\\.)*\"), \\(\\) =>)",
            RegexOptions.CultureInvariant);

        private static List<KeyValuePair<string, string>> ReadCases(string path)
        {
            var list = new List<KeyValuePair<string, string>>();
            foreach (string line in File.ReadLines(path))
            {
                var m = CaseLine.Match(line);
                if (!m.Success) continue;
                if (m.Groups[1].Success) list.Add(new KeyValuePair<string, string>(m.Groups[1].Value, m.Groups[2].Value));
                else list.Add(new KeyValuePair<string, string>(m.Groups[4].Value, "raises " + m.Groups[3].Value));
            }
            return list;
        }

        private static void CompareWithBaseline(string casesPath, string baselinePath)
        {
            var now = ReadCases(casesPath);
            var then = ReadCases(baselinePath);
            string name = Path.GetFileName(baselinePath);
            if (now.Count != then.Count)
            {
                Console.WriteLine("Checked-in " + name + ": " + then.Count + " cases, generated now: " + now.Count
                    + " - the expected texts cannot be compared case for case");
                return;
            }
            int labels = 0, texts = 0;
            var shown = new List<string>();
            for (int i = 0; i < now.Count; i++)
            {
                if (now[i].Key != then[i].Key) { labels++; continue; }
                if (now[i].Value == then[i].Value) continue;
                texts++;
                if (shown.Count < 20) shown.Add(now[i].Key + "\n    here:      " + now[i].Value + "\n    checked in: " + then[i].Value);
            }
            Console.WriteLine("Expected texts that differ from the checked-in " + name + " (IronPython on .NET 8): "
                + texts + " of " + now.Count + (labels > 0 ? " (and " + labels + " cases with another input)" : ""));
            foreach (string s in shown) Console.WriteLine(s);
        }
    }
}
