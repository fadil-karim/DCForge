using System;
using System.Diagnostics;
using System.Text;

namespace DCForge.Core
{
    public static partial class Py
    {
        /// <summary>
        /// traceback.format_exc() for a caught exception: the text opens with
        /// "Traceback (most recent call last):" exactly as Python's does, so
        /// the Logger pins the output window open on it the same way.
        /// </summary>
        public static string FormatExc(Exception ex)
        {
            var sb = new StringBuilder();
            sb.Append("Traceback (most recent call last):\n");
            if (ex == null) return sb.ToString();
            string stack = ex.StackTrace;
            if (!string.IsNullOrEmpty(stack))
            {
                foreach (string line in stack.Replace("\r\n", "\n").Split('\n'))
                    sb.Append("  ").Append(line.Trim()).Append('\n');
            }
            for (Exception inner = ex.InnerException; inner != null; inner = inner.InnerException)
                sb.Append("  caused by ").Append(inner.GetType().Name).Append(": ").Append(inner.Message).Append('\n');
            sb.Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append('\n');
            return sb.ToString();
        }
    }

    /// <summary>Open files, folders and web pages with the user's default program.</summary>
    public static class Shell
    {
        /// <summary>
        /// os.startfile(path) / Process.Start(path): open a file, folder or
        /// URL with whatever Windows associates with it. Returns false when
        /// nothing could be started.
        /// </summary>
        public static bool Open(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                // UseShellExecute is off by default on .NET 8+; a document or
                // URL needs it on every runtime
                var psi = new ProcessStartInfo(path) { UseShellExecute = true };
                Process.Start(psi);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Open Windows Explorer with a file selected (or a folder shown).</summary>
        public static bool Reveal(string path)
        {
            try
            {
                var psi = new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true };
                Process.Start(psi);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
