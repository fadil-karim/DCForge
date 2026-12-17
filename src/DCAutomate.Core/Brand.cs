namespace DCAutomate.Core
{
    /// <summary>
    /// The one place the product is named. Everything the user sees (ribbon
    /// tab, setup panel title, dialog captions, tooltips) reads these.
    ///
    /// The DATA names below are deliberately still the pyMEP ones: settings,
    /// per-model exports, tracking registries and the shared parameters
    /// written into models are the same files and names pyMEP uses, so a
    /// model and a machine set up with pyMEP carry straight over.
    /// </summary>
    public static class Brand
    {
        /// <summary>Product name shown in the UI (ribbon tab title, captions).</summary>
        public const string Name = "DCAutomate";

        /// <summary>Publisher shown by the installer.</summary>
        public const string Publisher = "Glent Group";

        /// <summary>GitHub repository releases are published from ('owner/repo').</summary>
        public const string DefaultGitHubRepo = "fadil-karim/digital-construction-automation";

        /// <summary>Folder under %APPDATA% holding settings, exports and logs (shared with pyMEP).</summary>
        public const string DataFolderName = "pyRevit";

        /// <summary>Settings file name inside the data folder (shared with pyMEP).</summary>
        public const string SettingsFileName = "pyMEP_settings.json";

        /// <summary>Pre-rename settings file, read as a fallback.</summary>
        public const string OldSettingsFileName = "pyMEPv2_settings.json";

        /// <summary>Per-model exports root inside the data folder (shared with pyMEP).</summary>
        public const string ExportsFolderName = "pyMEP_exports";

        /// <summary>Folder under %APPDATA% the add-in itself is installed into.</summary>
        public const string InstallFolderName = "DCAutomate";

        /// <summary>The product name the ported tools were written under.</summary>
        public const string LegacyName = "pyMEP";

        // ---- the names before this one ---------------------------------
        // The product was called DCForge up to v1.2 and DCAccelerate in
        // v1.3. Nothing the user reads says so any more; these are only for
        // the copies installed under those names, which still have to find
        // their way to a newer version (Lib/Updater.cs, "a copy installed
        // under a former name", and src/DCAutomate.Handover).

        /// <summary>
        /// A name the product had before, and everything a copy installed
        /// under it goes by. All of it follows from the name - that is how
        /// those versions were built.
        /// </summary>
        public sealed class Former
        {
            /// <summary>The name: the ribbon tab, the files and the code of its time.</summary>
            public readonly string Name;
            /// <summary>The last version released under it.</summary>
            public readonly string LastVersion;

            public Former(string name, string lastVersion)
            {
                Name = name;
                LastVersion = lastVersion;
            }

            /// <summary>Folder under %APPDATA% such a copy lives in.</summary>
            public string InstallFolderName { get { return Name; } }
            /// <summary>The release file its Install Update looks for.</summary>
            public string PackageName { get { return Name + ".zip"; } }
            /// <summary>The installer its releases carried.</summary>
            public string SetupName { get { return Name + "-Setup.exe"; } }
            /// <summary>Its manifest next to Revit.</summary>
            public string AddinFileName { get { return Name + ".addin"; } }
            /// <summary>The folder next to that manifest, and the loader in it.</summary>
            public string LoaderFolderName { get { return Name; } }
            public string LoaderFileName { get { return Name + ".Loader.dll"; } }
            /// <summary>What its loader starts: bin\R&lt;year&gt;\&lt;Name&gt;.&lt;version&gt;.dll ...</summary>
            public string AssemblyPrefix { get { return Name + "."; } }
            /// <summary>... with this class in it.</summary>
            public string AppClass { get { return Name + ".Framework.App"; } }
            /// <summary>The settings key its update address was saved under.</summary>
            public string GitHubRepoKey { get { return Name.ToLowerInvariant() + "_github_repo"; } }
        }

        /// <summary>The names the product had before, newest first.</summary>
        public static readonly Former[] FormerNames =
        {
            new Former("DCAccelerate", "v1.3"),
            new Former("DCForge", "v1.2"),
        };

        /// <summary>The former name called <paramref name="name"/>, or null.</summary>
        public static Former FormerNamed(string name)
        {
            foreach (Former former in FormerNames)
                if (string.Equals(former.Name, name, System.StringComparison.OrdinalIgnoreCase)) return former;
            return null;
        }

        /// <summary>
        /// The repository's first address. GitHub keeps answering under it,
        /// wherever the repository lives now, so it is the one address every
        /// copy ever installed can still reach.
        /// </summary>
        public const string FormerGitHubRepo = "fadil-karim/DCForge";

        /// <summary>
        /// Addresses a copy may have saved as its own that mean the built-in
        /// one today: the first address, and the one v1.3 was built with
        /// before the repository was given a different name.
        /// </summary>
        public static readonly string[] FormerGitHubRepos =
        {
            FormerGitHubRepo,
            "fadil-karim/Accelerated-Digital-Construction",
        };

        // "pyMEP" as a product name - but never as part of a data name or a
        // path: pyMEP_settings.json, pyMEP_Network, pyMEP.extension,
        // fadil-karim/pyMEP and C:\x\pyMEP\y all stay exactly as they are.
        // It also stays where the text speaks of the product that really
        // wrote something: "an older pyMEP" (records and layouts from before
        // this add-in existed) and pyMEP followed by one of its own version
        // numbers ("pyMEP v1.321.0" - three parts; this add-in's have two).
        private static readonly System.Text.RegularExpressions.Regex LegacyNameRe =
            new System.Text.RegularExpressions.Regex(
                @"(?<![\\/\w.\-])(?<!\bolder )pyMEP(?![\\/\w]|\.\w)(?! v\d+\.\d+\.\d+)",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        /// <summary>
        /// Display text with the product name brought up to date: the tools
        /// keep their original wording ("Open pyMEP > Settings"), and every
        /// text that reaches the screen passes through here on its way
        /// (dialogs, the output window, the log, window captions). Names of
        /// files, parameters, folders and repositories are left alone - they
        /// are data shared with existing projects - and so is the name where
        /// a text means the older product itself ("from an older pyMEP",
        /// "pyMEP v1.321.0").
        /// </summary>
        public static string Text(string text)
        {
            if (string.IsNullOrEmpty(text) || Name == LegacyName) return text;
            if (text.IndexOf(LegacyName, System.StringComparison.Ordinal) < 0) return text;
            return LegacyNameRe.Replace(text, Name);
        }
    }
}
