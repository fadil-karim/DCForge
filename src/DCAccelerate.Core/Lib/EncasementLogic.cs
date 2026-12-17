using System;
using System.IO;
using System.Text.RegularExpressions;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure pieces of Electrical > Encasement
    /// (08_Electrical.panel/00_Encasement.pushbutton/script.py): the CSV
    /// timestamp and build-Mark patterns, newest_csv, the cover check and
    /// the in-process run of the analysis that replaced the external
    /// run_analysis.py process.
    /// </summary>
    public static class EncasementLogic
    {
        // Analysis/export filenames end in _YYYYMMDD_HHMMSS.csv; capture the stamp.
        public static readonly Regex TS_CSV_RE = new Regex(@"_(\d{8}_\d{6})\.csv$");

        // Marks written by the build stage: ducts "C{col}-O{order}", elbows
        // "C{col}-O{n}@{n+1}".
        public static readonly Regex BUILD_MARK_RE = new Regex(@"^C\d+-O\d+(@\d+)?$");

        /// <summary>The _YYYYMMDD_HHMMSS stamp at the end of a CSV file name, or null.</summary>
        public static string CsvTimestamp(string path)
        {
            Match m = TS_CSV_RE.Match(Path.GetFileName(path));
            return m.Success ? m.Groups[1].Value : null;
        }

        /// <summary>
        /// newest_csv(pattern): the newest CSV matching the glob pattern in
        /// the folder, or null. Only files whose name ends in
        /// _YYYYMMDD_HHMMSS.csv are considered, and 'newest' is decided by
        /// that embedded timestamp - so OneDrive conflict copies or manual
        /// copies with mangled names never win.
        /// </summary>
        public static string NewestCsv(string folder, string pattern)
        {
            string best = null, bestTs = null;
            foreach (string path in ConduitAnalysis.Loader.Glob(Path.Combine(folder, pattern)))
            {
                string ts = CsvTimestamp(path);
                if (ts == null) continue;
                if (bestTs == null || string.CompareOrdinal(ts, bestTs) > 0)
                {
                    best = path;
                    bestTs = ts;
                }
            }
            return best;
        }

        /// <summary>A Mark the build stage wrote (C#-O# or C#-O#@#), after strip; false for an empty one.</summary>
        public static bool IsBuildMark(string mark)
        {
            return !string.IsNullOrEmpty(mark) && BUILD_MARK_RE.IsMatch(Py.Strip(mark));
        }

        /// <summary>
        /// The cover typed into the prompt: float(cover_str), then the
        /// bounded range check (which also rejects NaN and +/-inf - NaN fails
        /// every comparison, inf fails the upper bound). Raises what the
        /// script caught and showed.
        /// </summary>
        public static double ParseCover(string coverStr)
        {
            double coverMm = Py.Float(coverStr);
            if (!(0 <= coverMm && coverMm < 1e6))
                throw new ValueError("cover must be >= 0 mm and < 1e6 mm");
            return coverMm;
        }

        /// <summary>
        /// The arguments the script put on run_analysis.py's command line:
        /// --folder "&lt;folder&gt;" --cover {cover_mm} --timestamp {ts} --open.
        /// The cover went through "{}".format() (str of a float, 12
        /// significant digits) and back through argparse's float(), so it is
        /// passed the same way. The folder is passed as it is: the script
        /// only stripped trailing backslashes for the command-line quoting,
        /// and the analysis normalises the path anyway (the child's working
        /// directory was the folder itself, which made a drive root come out
        /// as the root).
        /// </summary>
        public static ConduitAnalysis.Options AnalysisOptions(string folder, double coverMm, string timestamp)
        {
            return new ConduitAnalysis.Options
            {
                Folder = folder,
                Cover = Py.Float(Py.Fmt("{}", coverMm)),
                Timestamp = timestamp,
                OpenBrowser = true,
            };
        }

        /// <summary>What the analysis "process" gave back: its output, its error text and its exit code.</summary>
        public sealed class AnalysisResult
        {
            public string Stdout = "";
            public string Stderr = "";
            public int ExitCode;
        }

        /// <summary>
        /// Run the analysis in-process the way the script ran the external
        /// process: everything it prints is the stdout text, its return value
        /// is the exit code, and an exception plays the uncaught Python
        /// exception - its traceback becomes the stderr text (lines joined
        /// with "\n", as the script collected them) and the exit code is 1.
        /// </summary>
        public static AnalysisResult RunAnalysis(ConduitAnalysis.Options options)
        {
            var res = new AnalysisResult();
            var sw = new StringWriter();
            try
            {
                res.ExitCode = ConduitAnalysis.Run(options, sw);
            }
            catch (Exception ex)
            {
                res.ExitCode = 1;
                res.Stderr = StderrText(Py.FormatExc(ex));
            }
            res.Stdout = sw.ToString();
            return res;
        }

        /// <summary>"\n".join(stderr_lines): the text's lines without their line ends.</summary>
        public static string StderrText(string text)
        {
            string t = (text ?? "").Replace("\r\n", "\n").Replace("\r", "\n");
            if (t.EndsWith("\n", StringComparison.Ordinal)) t = t.Substring(0, t.Length - 1);
            if (t.Length == 0) return "";
            return t;
        }
    }
}
