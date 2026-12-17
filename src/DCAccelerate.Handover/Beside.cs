using System;
using System.IO;

namespace DCForge.Framework
{
    /// <summary>
    /// The names this assembly lives by. Plain C# with no Revit types, so
    /// the unit tests compile this very file.
    /// </summary>
    internal static class Beside
    {
        /// <summary>
        /// How this assembly's file name starts - what the loader and the
        /// Install Update of DCForge v1.0 to v1.2 look for in a version
        /// folder (bin\R&lt;year&gt;\DCForge.&lt;version&gt;.dll).
        /// </summary>
        public const string FormerPrefix = "DCForge.";

        /// <summary>The class those loaders create: this assembly's App.</summary>
        public const string FormerAppClass = "DCForge.Framework.App";

        /// <summary>How the add-in's file name starts (DCAccelerate.&lt;version&gt;.dll).</summary>
        public const string BuildPrefix = "DCAccelerate.";

        /// <summary>The add-in's application class.</summary>
        public const string BuildAppClass = "DCAccelerate.Framework.App";

        /// <summary>
        /// What DCForge's Install Update is told when it asks this version
        /// to take over the running session. It shows the text in brackets:
        /// "Installed v1.3, but this Revit session could not switch to it
        /// (...). Restart Revit to start using it."
        /// </summary>
        public const string NotWhileRevitRuns =
            "DCForge is called DCAccelerate from this version on, and the ribbon only takes the new name when Revit starts";

        /// <summary>
        /// The add-in that lies beside this assembly: the same file name
        /// under the product's new name (DCForge.1.3.dll -> DCAccelerate.1.3.dll).
        /// </summary>
        public static string BuildPath(string ownPath)
        {
            string name = Path.GetFileName(ownPath) ?? "";
            if (name.StartsWith(FormerPrefix, StringComparison.OrdinalIgnoreCase)) name = name.Substring(FormerPrefix.Length);
            return Path.Combine(Path.GetDirectoryName(ownPath) ?? "", BuildPrefix + name);
        }
    }
}
