using System;
using System.Text.RegularExpressions;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Reading and writing Revit parameters as text - shared by
    /// CSV to Parameter and Bulk Change (Parameters panel). (pymep_param_rw.py)
    ///
    /// A value is read the way Properties shows it (AsValueString for numbers,
    /// the referenced element's name for an element id) and written back from
    /// text by storage type: text as it is, whole numbers and Yes/No checked
    /// first, measured values through SetValueString in the project's units
    /// with a unit-converted fallback.
    ///
    /// This file holds the part that needs no Revit; ParamRw.Revit.cs holds
    /// the rest.
    /// </summary>
    public static partial class ParamRw
    {
        public const int PARAM_CAP = 400;          // elements sampled for a parameter list

        /// <summary>
        /// What WriteParam and Validator read off a parameter record:
        /// info["storage"] and info["yesno"]. A richer record (Bulk Change's
        /// parameter rows) implements this and is passed as it is.
        /// </summary>
        public interface IParamInfo
        {
            /// <summary>"String" / "Integer" / "Double" / "ElementId"</summary>
            string Storage { get; }
            bool Yesno { get; }
        }

        /// <summary>One entry of a parameter catalog: {"storage": ..., "readonly": ..., "yesno": ...}.</summary>
        public sealed class ParamInfo : IParamInfo
        {
            /// <summary>"String" / "Integer" / "Double" / "ElementId"</summary>
            public string Storage { get; set; }
            public bool Readonly { get; set; }
            public bool Yesno { get; set; }

            public ParamInfo() { }

            public ParamInfo(string storage, bool @readonly, bool yesno)
            {
                Storage = storage; Readonly = @readonly; Yesno = yesno;
            }
        }

        /// <summary>u"{0}".format(x)</summary>
        private static string U(object o)
        {
            var s = o as string;
            return s != null ? s : Py.Fmt("{0}", new object[] { o });
        }

        /// <summary>A storage type's bare name: "Double" from StorageType.Double (or from "StorageType.Double").</summary>
        public static string StorageName(object st)
        {
            string s = U(st);
            return Py.At(Py.Split(s, "."), -1);
        }

        private static readonly Regex DIGIT = new Regex(@"\d", RegexOptions.CultureInvariant);

        /// <summary>
        /// What can already be told is wrong for this parameter: a function
        /// from the text to an error ("" when fine), or null when anything goes.
        /// </summary>
        public static Func<string, string> Validator(IParamInfo info)
        {
            if (info == null) return null;
            if (info.Storage == "Integer")
            {
                if (info.Yesno) return t => CsvParams.ToYesno(t).why;
                return t => CsvParams.ToInteger(t).why;
            }
            if (info.Storage == "Double")
                return t => DIGIT.IsMatch(U(t)) ? "" : "no number in it";
            return null;
        }
    }
}
