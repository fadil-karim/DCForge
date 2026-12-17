using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace DCAccelerate.Core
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

        /// <summary>
        /// type(ex).__name__ as a pyMEP script showed it in an alert.
        /// IronPython names an error by the nearest .NET class it has a
        /// Python name for: every Revit API exception (they derive straight
        /// from System.Exception) is plainly "Exception", most .NET runtime
        /// errors are "SystemError", an ArgumentException is "ValueError",
        /// and so on. The port's own ValueError / KeyError / ... keep their
        /// names.
        /// </summary>
        public static string ExcName(Exception ex)
        {
            for (Type t = ex.GetType(); t != null; t = t.BaseType)
            {
                string name;
                if (ExcNames.TryGetValue(t, out name)) return name;
            }
            return "Exception";
        }

        private static readonly Dictionary<Type, string> ExcNames = new Dictionary<Type, string>
        {
            // raised by the ported code itself
            { typeof(ValueError), "ValueError" },
            { typeof(KeyError), "KeyError" },
            { typeof(RuntimeError), "RuntimeError" },
            { typeof(TypeError), "TypeError" },
            { typeof(AttributeError), "AttributeError" },
            { typeof(IndexError), "IndexError" },
            { typeof(OverflowError), "OverflowError" },
            { typeof(ZeroDivisionError), "ZeroDivisionError" },
            // IronPython 2.7's names for .NET errors
            { typeof(Exception), "Exception" },
            { typeof(ApplicationException), "StandardError" },
            { typeof(SystemException), "SystemError" },
            { typeof(ArgumentException), "ValueError" },
            { typeof(ArgumentNullException), "TypeError" },
            { typeof(InvalidCastException), "TypeError" },
            { typeof(IndexOutOfRangeException), "IndexError" },
            { typeof(KeyNotFoundException), "KeyError" },
            { typeof(NotImplementedException), "NotImplementedError" },
            { typeof(IOException), "IOError" },
            { typeof(EndOfStreamException), "EOFError" },
            { typeof(OutOfMemoryException), "MemoryError" },
            { typeof(ArithmeticException), "ArithmeticError" },
            { typeof(DivideByZeroException), "ZeroDivisionError" },
            { typeof(OverflowException), "OverflowError" },
            { typeof(MissingMemberException), "AttributeError" },
            { typeof(System.Runtime.InteropServices.ExternalException), "EnvironmentError" },
            { typeof(System.ComponentModel.Win32Exception), "WindowsError" },
            { typeof(System.Text.DecoderFallbackException), "UnicodeDecodeError" },
            { typeof(System.Text.EncoderFallbackException), "UnicodeEncodeError" },
        };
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
