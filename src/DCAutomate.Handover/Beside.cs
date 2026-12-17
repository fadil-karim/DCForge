using System;
using System.IO;

namespace DCAutomate.Handover
{
    /// <summary>
    /// The names a hand-over lives by. Plain C# with no Revit types, so the
    /// unit tests compile this very file.
    ///
    /// A hand-over is built once per former name (DCForge, DCAccelerate -
    /// the folders beside this file). "former" below is that name.
    /// </summary>
    internal static class Beside
    {
        /// <summary>How the add-in's file name starts (DCAutomate.&lt;version&gt;.dll).</summary>
        public const string BuildPrefix = "DCAutomate.";

        /// <summary>The add-in's application class.</summary>
        public const string BuildAppClass = "DCAutomate.Framework.App";

        /// <summary>
        /// How a hand-over's file name starts - what the loader and the
        /// Install Update of a copy installed under the former name look for
        /// in a version folder (bin\R&lt;year&gt;\DCForge.&lt;version&gt;.dll).
        /// </summary>
        public static string FormerPrefix(string former)
        {
            return former + ".";
        }

        /// <summary>The class those loaders create: the hand-over's App.</summary>
        public static string FormerAppClass(string former)
        {
            return former + ".Framework.App";
        }

        /// <summary>
        /// What the Install Update of a copy still running under the former
        /// name is told when it asks this version to take over the running
        /// session. It shows the text in brackets: "Installed v1.4, but this
        /// Revit session could not switch to it (...). Restart Revit to
        /// start using it."
        /// </summary>
        public static string NotWhileRevitRuns(string former)
        {
            return former + " is called DCAutomate from this version on, and the ribbon only takes the new name when Revit starts";
        }

        /// <summary>
        /// The add-in that lies beside a hand-over: the same file name under
        /// the product's name of today (DCForge.1.4.dll -> DCAutomate.1.4.dll).
        /// </summary>
        public static string BuildPath(string ownPath, string former)
        {
            string name = Path.GetFileName(ownPath) ?? "";
            string prefix = FormerPrefix(former);
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) name = name.Substring(prefix.Length);
            return Path.Combine(Path.GetDirectoryName(ownPath) ?? "", BuildPrefix + name);
        }
    }
}
