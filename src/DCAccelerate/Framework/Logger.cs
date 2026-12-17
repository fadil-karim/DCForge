using System;
using System.IO;
using System.Text;
using DCAccelerate.Core;

namespace DCAccelerate.Framework
{
    /// <summary>
    /// Shared logging - writes to the output window *and* a timestamped
    /// file (port of lib/pymep_log.py).
    ///
    ///   var log = new Logger(output, "BuildPlanBends");
    ///   log.Log("### Starting");
    ///   ...
    ///   log.Close();
    ///
    /// The log files sit where they always have: %APPDATA%\pyRevit\Logs.
    /// </summary>
    public sealed class Logger
    {
        private readonly Output _output;
        private bool _hidden;
        private StreamWriter _lf;

        /// <summary>Full path of this run's log file.</summary>
        public string LogPath { get; private set; }

        /// <summary>
        /// Set once a traceback was logged: the window then stays open
        /// whatever the auto-close setting says.
        /// </summary>
        public bool KeepOpen { get; set; }

        public Logger(Output output, string name)
        {
            _output = output;
            // Settings > General > "never show the output window": hide it
            // while the command runs (it is closed in Close()). An error or
            // traceback shows it again - see Log().
            _hidden = false;
            try
            {
                if (output != null && Config.GetHideOutput())
                {
                    _hidden = true;
                    try { output.Hide(); } catch (Exception) { }
                }
            }
            catch (Exception) { }

            string logDir = Path.Combine(Config.AppData, Brand.DataFolderName, "Logs");
            if (!Directory.Exists(logDir))
            {
                try { Directory.CreateDirectory(logDir); } catch (Exception) { }
            }
            string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss", Py.Inv);
            LogPath = Path.Combine(logDir, Py.Fmt("{}_{}.log", name, ts));
            try
            {
                _lf = new StreamWriter(LogPath, false, new UTF8Encoding(false));
                _lf.NewLine = Environment.NewLine;
                _lf.Write(Py.Fmt("{}  {}\n{}\n\n", name, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Py.Inv),
                                 Py.Mul("=", 60)).Replace("\n", Environment.NewLine));
                _lf.Flush();
            }
            catch (Exception) { _lf = null; }
        }

        /// <summary>log(msg): one Markdown line to the window, the same line (plain) to the file.</summary>
        public void Log(string msg)
        {
            msg = Brand.Text(msg ?? "");
            if (_output != null)
            {
                try { _output.PrintMd(msg); } catch (Exception) { }
            }
            // A logged traceback pins the window open regardless of the
            // auto-close setting - error reports must stay readable.
            try
            {
                if (msg.IndexOf("Traceback (most recent call last)", StringComparison.Ordinal) >= 0)
                {
                    KeepOpen = true;
                    if (_hidden && _output != null)
                    {
                        // an error beats the "never show it" setting
                        _hidden = false;
                        try { _output.Show(); } catch (Exception) { }
                    }
                }
            }
            catch (Exception) { }
            if (_lf != null)
            {
                string plain = msg.Replace("**", "").Replace("###", "").Replace("####", "")
                                  .Replace("→", "->").Replace("✓", "[OK]");
                var safe = new StringBuilder(plain.Length);
                foreach (char ch in plain) safe.Append(ch < 128 ? ch : '?');
                try
                {
                    _lf.Write((safe + "\n").Replace("\r\n", "\n").Replace("\n", Environment.NewLine));
                    _lf.Flush();
                }
                catch (Exception) { }
            }
        }

        /// <summary>log.close()</summary>
        public void Close()
        {
            if (_lf != null)
            {
                try { _lf.Dispose(); } catch (Exception) { }
                _lf = null;
            }
            // Optionally close the command's output window too (Settings >
            // General: auto-close, or never show it at all - a hidden window
            // is always closed here so it does not linger). Never when an
            // error/traceback was logged this run.
            try
            {
                if (!KeepOpen && _output != null)
                {
                    if (_hidden || Config.GetAutoCloseOutput()) _output.Close();
                }
            }
            catch (Exception) { }
        }
    }
}
