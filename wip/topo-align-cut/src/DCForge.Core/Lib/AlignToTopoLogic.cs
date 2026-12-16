using System;
using System.Collections.Generic;
using System.IO;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// The pure bits of the Align to Topo button
    /// (03_Topography.panel/00_AlignToTopo.pushbutton/script.py).
    /// </summary>
    public static class AlignToTopoLogic
    {
        /// <summary>The picker text of one family type: "Family : Type   (N placed)".</summary>
        public static string OptionName(string label, int count)
        {
            return Py.Fmt("{}   ({} placed)", label, count);
        }

        /// <summary>
        /// type(ex).__name__ as the script's error dialog showed it.
        /// IronPython names an error by the nearest .NET class it has a
        /// Python name for: every Revit API exception (they derive straight
        /// from System.Exception) is plainly "Exception", most .NET runtime
        /// errors are "SystemError", an ArgumentException is "ValueError",
        /// and so on. The port's own ValueError / KeyError / RuntimeError
        /// keep their names.
        /// </summary>
        public static string ExcTypeName(Exception ex)
        {
            for (Type t = ex.GetType(); t != null; t = t.BaseType)
            {
                string name;
                if (PyNames.TryGetValue(t, out name)) return name;
            }
            return "Exception";
        }

        private static readonly Dictionary<Type, string> PyNames = new Dictionary<Type, string>
        {
            // raised by the ported code itself
            { typeof(ValueError), "ValueError" },
            { typeof(KeyError), "KeyError" },
            { typeof(RuntimeError), "RuntimeError" },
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
}
