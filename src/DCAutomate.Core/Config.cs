using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace DCAutomate.Core
{
    /// <summary>
    /// Shared settings and path helpers (port of pymep_config.py).
    ///
    /// User settings live in %APPDATA%\pyRevit\pyMEP_settings.json and each
    /// model's exports / tracking registries / project files under
    /// %APPDATA%\pyRevit\pyMEP_exports\&lt;model&gt;\ - the same places pyMEP
    /// uses, so a machine and its models carry over unchanged, and none of
    /// it sits inside the install folder that an update replaces.
    /// </summary>
    public static class Config
    {
        // -----------------------------------------------------------------
        // paths
        // -----------------------------------------------------------------

        private static string _extRoot;
        private static string _appDataOverride;

        /// <summary>
        /// The installed version's root folder (holds version.txt and
        /// content\). Set by the add-in at startup; tests point it at a
        /// sandbox.
        /// </summary>
        public static string ExtRoot
        {
            get { return _extRoot ?? AppDomain.CurrentDomain.BaseDirectory; }
            set { _extRoot = value; }
        }

        /// <summary>Bundled content folder: &lt;ExtRoot&gt;\content.</summary>
        public static string ContentRoot { get { return Path.Combine(ExtRoot, "content"); } }

        /// <summary>Test hook: stand-in for the APPDATA environment variable (null = use the real one).</summary>
        public static string AppDataOverride
        {
            get { return _appDataOverride; }
            set { _appDataOverride = value; }
        }

        /// <summary>%APPDATA% ("" when not set).</summary>
        public static string AppData
        {
            get { return _appDataOverride ?? Environment.GetEnvironmentVariable("APPDATA") ?? ""; }
        }

        /// <summary>%APPDATA%\pyRevit - settings, exports and logs live here.</summary>
        public static string DataDir { get { return Path.Combine(AppData, Brand.DataFolderName); } }

        /// <summary>
        /// The OLD exports home: inside a pyMEP extension folder, which
        /// pyMEP's own update replaced. Still read (and rescued from) so
        /// nothing stored there by an old pyMEP install is lost.
        /// </summary>
        public static string LegacyExportsRoot
        {
            get { return Path.Combine(LegacyExtensionRoot, "exports"); }
        }

        /// <summary>Folder a pyMEP pyRevit extension was installed into (may not exist).</summary>
        public static string LegacyExtensionRoot
        {
            get
            {
                return _legacyExtensionRoot ??
                       Path.Combine(AppData, Brand.DataFolderName, "Extensions", "pyMEP.extension");
            }
            set { _legacyExtensionRoot = value; }
        }

        private static string _legacyExtensionRoot;

        /// <summary>Durable per-model exports home: %APPDATA%\pyRevit\pyMEP_exports.</summary>
        public static string ExportsRoot
        {
            get
            {
                return AppData.Length > 0
                    ? Path.Combine(AppData, Brand.DataFolderName, Brand.ExportsFolderName)
                    : LegacyExportsRoot;
            }
        }

        /// <summary>The user-level settings file.</summary>
        public static string ConfigFile { get { return Path.Combine(DataDir, Brand.SettingsFileName); } }

        /// <summary>Older settings file (pre-rename), read as a fallback.</summary>
        public static string OldConfigFile { get { return Path.Combine(DataDir, Brand.OldSettingsFileName); } }

        /// <summary>
        /// Copy everything under <paramref name="src"/> into <paramref name="dst"/>
        /// WITHOUT overwriting anything already there (existing files win -
        /// they are the newer, live data). Returns the number of files copied.
        /// </summary>
        public static int MergeCopy(string src, string dst)
        {
            int copied = 0;
            if (!Directory.Exists(src)) return 0;
            var stack = new Stack<string>();
            stack.Push(src);
            while (stack.Count > 0)
            {
                string root = stack.Pop();
                string rel = root.Length > src.Length ? root.Substring(src.Length).TrimStart('\\', '/') : "";
                string target = rel.Length == 0 ? dst : Path.Combine(dst, rel);
                if (!Directory.Exists(target))
                {
                    try { Directory.CreateDirectory(target); }
                    catch (Exception) { continue; }
                }
                string[] files, dirs;
                try
                {
                    files = Directory.GetFiles(root);
                    dirs = Directory.GetDirectories(root);
                }
                catch (Exception) { continue; }
                foreach (var d in dirs) stack.Push(d);
                foreach (var f in files)
                {
                    string t = Path.Combine(target, Path.GetFileName(f));
                    if (File.Exists(t) || Directory.Exists(t)) continue;
                    try
                    {
                        File.Copy(f, t, false);
                        try { File.SetLastWriteTimeUtc(t, File.GetLastWriteTimeUtc(f)); } catch (Exception) { }
                        copied++;
                    }
                    catch (Exception) { }
                }
            }
            return copied;
        }

        // -----------------------------------------------------------------
        // settings file
        // -----------------------------------------------------------------

        /// <summary>The settings dictionary ({} when the file is missing or unreadable).</summary>
        public static JObj LoadSettings()
        {
            string path = File.Exists(ConfigFile) ? ConfigFile : OldConfigFile;
            if (File.Exists(path))
            {
                try
                {
                    var o = Json.Load(path) as JObj;
                    return o ?? new JObj();
                }
                catch (Exception) { return new JObj(); }
            }
            return new JObj();
        }

        public static void SaveSettings(JObj settings)
        {
            string d = Path.GetDirectoryName(ConfigFile);
            if (!Directory.Exists(d))
            {
                try { Directory.CreateDirectory(d); } catch (Exception) { }
            }
            Json.Dump(settings, ConfigFile, 2);
        }

        /// <summary>(s.get(key) or "").strip()</summary>
        private static string Text(JObj s, string key)
        {
            object v = s.Get(key);
            if (!Py.Truthy(v)) return "";
            return Py.Strip(Py.Str(v));
        }

        /// <summary>(s.get(key) or default).strip()</summary>
        private static string TextOr(JObj s, string key, string dflt)
        {
            object v = s.Get(key);
            return Py.Strip(Py.Truthy(v) ? Py.Str(v) : dflt);
        }

        // -----------------------------------------------------------------
        // export folder
        // -----------------------------------------------------------------

        /// <summary>A model title as a folder name: ".rvt" dropped, characters Windows forbids replaced by "_".</summary>
        public static string SafeFolderName(string title)
        {
            if (string.IsNullOrEmpty(title)) return "Untitled";
            string name = title;
            if (name.ToLowerInvariant().EndsWith(".rvt", StringComparison.Ordinal))
                name = name.Substring(0, name.Length - 4);
            const string invalid = "<>:\"/\\|?*";
            var chars = name.Select(ch => invalid.IndexOf(ch) >= 0 ? '_' : ch).ToArray();
            string safe = Py.Strip(new string(chars));
            return safe.Length > 0 ? safe : "Untitled";
        }

        /// <summary>
        /// %APPDATA%\pyRevit\pyMEP_exports\&lt;model title&gt;\, auto-created.
        /// Anything still sitting in the legacy in-extension home is
        /// merge-copied in on access - never overwriting live files.
        /// </summary>
        public static string GetDefaultExportFolder(string docTitle)
        {
            string name = SafeFolderName(docTitle);
            string folder = Path.Combine(ExportsRoot, name);
            if (!Directory.Exists(folder))
            {
                try { Directory.CreateDirectory(folder); } catch (Exception) { }
            }
            if (ExportsRoot != LegacyExportsRoot)
            {
                string legacy = Path.Combine(LegacyExportsRoot, name);
                if (Directory.Exists(legacy))
                {
                    try { MergeCopy(legacy, folder); } catch (Exception) { }
                }
            }
            return folder;
        }

        /// <summary>The settings override when set and existing, otherwise the auto folder.</summary>
        public static string GetExportFolder(string docTitle)
        {
            var s = LoadSettings();
            string over = Text(s, "export_folder_override");
            if (over.Length > 0 && Directory.Exists(over)) return over;
            return GetDefaultExportFolder(docTitle);
        }

        // -----------------------------------------------------------------
        // build ducts / pipes
        // -----------------------------------------------------------------

        public const string DEFAULT_DUCT_TYPE_NAME = "RHD_Du_Rectangular";
        public const string DEFAULT_DUCT_SYSTEM_NAME = "Supply Air";
        public const string DEFAULT_PIPE_TYPE_NAME = "PE SDR11 - Drainage";
        public const string DEFAULT_PIPE_SYSTEM_NAME = "SEWER BATTERY DRAINAGE";
        public const string DEFAULT_PIPE_HOST_LEVEL = "LVL 0.00";
        public const double DEFAULT_ANNOTATE_PIPE_OFFSET_MM = 500.0;

        // LandXML / structures survey-to-internal transform (site survey
        // origin and rotation). Overridden by Settings > Pipes.
        public const double DEFAULT_LANDXML_OFF_E_M = 3498151.6589;
        public const double DEFAULT_LANDXML_OFF_N_M = 5554088.8918;
        public const double DEFAULT_LANDXML_OFF_Z_M = 0.0;
        public const double DEFAULT_LANDXML_ROT_DEG = 40.36;
        public const string DEFAULT_LANDXML_SEGMENT_NAME = "";

        /// <summary>Name of the rectangular DuctType used when building ducts.</summary>
        public static string GetDuctTypeName()
        {
            return TextOr(LoadSettings(), "duct_type_name", DEFAULT_DUCT_TYPE_NAME);
        }

        /// <summary>Name of the MechanicalSystemType assigned to built ducts.</summary>
        public static string GetDuctSystemTypeName()
        {
            return TextOr(LoadSettings(), "duct_system_type_name", DEFAULT_DUCT_SYSTEM_NAME);
        }

        /// <summary>(off_e_m, off_n_m, off_z_m, rot_deg) survey-to-internal transform for the LandXML placement buttons.</summary>
        public static double[] GetLandXmlSurveyTransform()
        {
            var s = LoadSettings();
            return new[]
            {
                SettingFloat(s, "landxml_off_e_m", DEFAULT_LANDXML_OFF_E_M),
                SettingFloat(s, "landxml_off_n_m", DEFAULT_LANDXML_OFF_N_M),
                SettingFloat(s, "landxml_off_z_m", DEFAULT_LANDXML_OFF_Z_M),
                SettingFloat(s, "landxml_rot_deg", DEFAULT_LANDXML_ROT_DEG),
            };
        }

        private static double SettingFloat(JObj s, string key, double dflt)
        {
            object v = s.Get(key);
            if (v == null) return dflt;
            var str = v as string;
            if (str != null && str.Length == 0) return dflt;
            double d;
            return Py.TryFloat(v, out d) ? d : dflt;
        }

        public static string GetPipeTypeName()
        {
            return TextOr(LoadSettings(), "pipe_type_name", DEFAULT_PIPE_TYPE_NAME);
        }

        public static string GetPipeSystemTypeName()
        {
            return TextOr(LoadSettings(), "pipe_system_type_name", DEFAULT_PIPE_SYSTEM_NAME);
        }

        public static string GetPipeHostLevelName()
        {
            return TextOr(LoadSettings(), "pipe_host_level", DEFAULT_PIPE_HOST_LEVEL);
        }

        /// <summary>Perpendicular offset (mm) for auto-placed pipe labels; negative or non-numeric falls back to the default.</summary>
        public static double GetAnnotatePipeOffsetMm()
        {
            object v = LoadSettings().Get("annotate_pipe_offset_mm");
            if (v == null) return DEFAULT_ANNOTATE_PIPE_OFFSET_MM;
            double f;
            if (!Py.TryFloat(v, out f)) return DEFAULT_ANNOTATE_PIPE_OFFSET_MM;
            return f >= 0 ? f : DEFAULT_ANNOTATE_PIPE_OFFSET_MM;
        }

        /// <summary>Name of the PipeSegment 'Create Pipe Sizes' adds diameters to; "" = prompt at run time.</summary>
        public static string GetLandXmlSegmentName()
        {
            return TextOr(LoadSettings(), "landxml_segment_name", DEFAULT_LANDXML_SEGMENT_NAME);
        }

        // -----------------------------------------------------------------
        // dashboards
        // -----------------------------------------------------------------

        /// <summary>Folder holding the bundled dashboard HTML files.</summary>
        public static string DashboardDir { get { return Path.Combine(ContentRoot, "dashboard"); } }

        /// <summary>
        /// The NEWEST *.html inside the dashboard folder - names carrying
        /// 'drainage' belong to the Drainage Networks viewer, everything
        /// else to the LandXML one. "" when nothing matches.
        /// </summary>
        public static string NewestDashboardHtml(bool wantDrainage)
        {
            List<string> cands;
            try
            {
                cands = Directory.GetFileSystemEntries(DashboardDir)
                    .Where(p =>
                    {
                        string n = Path.GetFileName(p).ToLowerInvariant();
                        return (n.EndsWith(".html", StringComparison.Ordinal) || n.EndsWith(".htm", StringComparison.Ordinal))
                               && (n.Contains("drainage") == wantDrainage);
                    })
                    .Where(File.Exists)
                    .ToList();
            }
            catch (Exception) { cands = new List<string>(); }
            if (cands.Count == 0) return "";
            // sorted by os.path.getmtime - whole seconds in IronPython, so two pages saved
            // within one second keep their listing order (the sort is stable)
            return cands.OrderBy(p => PyFile.GetMtime(p)).Last();
        }

        /// <summary>The utilities 3D dashboard HTML: the 'dashboard_html_path' override when it exists, else the newest bundled one.</summary>
        public static string GetDashboardHtml()
        {
            string over = Text(LoadSettings(), "dashboard_html_path");
            if (over.Length > 0 && File.Exists(over)) return over;
            return NewestDashboardHtml(false);
        }

        /// <summary>The Drainage Networks 3D viewer HTML: the 'drainage_dashboard_html_path' override when it exists, else the newest bundled one.</summary>
        public static string GetDrainageDashboardHtml()
        {
            string over = Text(LoadSettings(), "drainage_dashboard_html_path");
            if (over.Length > 0 && File.Exists(over)) return over;
            return NewestDashboardHtml(true);
        }

        /// <summary>Saved {layer: workset} map used by Dashboard > Place Pipes ('dashboard_layer_workset_map').</summary>
        public static JObj GetDashboardLayerWorksetMap()
        {
            var m = LoadSettings().Get("dashboard_layer_workset_map") as JObj;
            return m != null ? new JObj(m) : new JObj();
        }

        public static void SaveDashboardLayerWorksetMap(IEnumerable<KeyValuePair<string, object>> mapping)
        {
            var s = LoadSettings();
            s["dashboard_layer_workset_map"] = new JObj(mapping);
            SaveSettings(s);
        }

        // -----------------------------------------------------------------
        // output window
        // -----------------------------------------------------------------

        /// <summary>A settings flag that may have been stored as a string.</summary>
        public static bool Flag(object value)
        {
            var s = value as string;
            if (s != null)
            {
                string t = Py.Strip(s).ToLowerInvariant();
                return t == "true" || t == "yes" || t == "1" || t == "on" || t == "y";
            }
            return Py.Truthy(value);
        }

        /// <summary>
        /// True -> every button closes its output window when it finishes
        /// (never when an error was logged). 'auto_close_output'; DEFAULT True.
        /// </summary>
        public static bool GetAutoCloseOutput()
        {
            var s = LoadSettings();
            if (!s.ContainsKey("auto_close_output")) return true;
            return Flag(s.Get("auto_close_output"));
        }

        /// <summary>True -> the output window never shows unless an error is logged. 'hide_output'; default False.</summary>
        public static bool GetHideOutput()
        {
            return Flag(LoadSettings().Get("hide_output"));
        }

        // -----------------------------------------------------------------
        // updates
        // -----------------------------------------------------------------

        /// <summary>The GitHub repository releases are published from.</summary>
        public const string DEFAULT_GITHUB_REPO = Brand.DefaultGitHubRepo;

        /// <summary>
        /// Settings key holding the update repository. Deliberately NOT
        /// pyMEP's 'github_repo' key: the settings file is shared with a
        /// pyMEP install, and the two products update from different
        /// repositories.
        /// </summary>
        public const string GITHUB_REPO_KEY = "dcautomate_github_repo";

        /// <summary>
        /// The keys the address was saved under while the product had
        /// another name, newest first: dcaccelerate_github_repo (v1.3) and
        /// dcforge_github_repo (up to v1.2). Read when the key above is not
        /// set, never written.
        /// </summary>
        public static readonly string[] FORMER_GITHUB_REPO_KEYS = Brand.FormerNames.Select(f => f.GitHubRepoKey).ToArray();

        /// <summary>
        /// Addresses that can never update this add-in (pyMEP's own
        /// repositories publish a pyRevit extension, not this add-in); a
        /// saved value naming one of these reads as the default.
        /// </summary>
        public static readonly string[] LEGACY_GITHUB_REPOS = { "OttomanLabsAI/pyMEP", "fadil-karim/pyMEP" };

        private static string _localVersion;

        /// <summary>
        /// The running version tag (e.g. "v1.2.0"). The add-in sets it from
        /// its own assembly; otherwise it is read from &lt;ExtRoot&gt;\version.txt
        /// ("" when missing).
        /// </summary>
        public static string GetLocalVersion()
        {
            if (_localVersion != null) return _localVersion;
            try { return Py.Strip(File.ReadAllText(Path.Combine(ExtRoot, "version.txt"))); }
            catch (Exception) { return ""; }
        }

        public static void SetLocalVersion(string tag) { _localVersion = tag; }

        /// <summary>
        /// 'owner/repo' out of whatever was typed or saved: a full GitHub URL
        /// loses its scheme, host and .git; blank, an address that cannot
        /// serve this add-in, or one this add-in's own repository went by
        /// before (Brand.FormerGitHubRepos) reads as the default.
        /// </summary>
        public static string NormalizeGitHubRepo(object value)
        {
            string s = Py.Strip(Py.Truthy(value) ? Py.Str(value) : "");
            s = Regex.Replace(s, @"^https?://(www\.)?github\.com/", "", RegexOptions.IgnoreCase).Trim('/');
            if (s.ToLowerInvariant().EndsWith(".git", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 4);
            if (s.Length == 0 || LEGACY_GITHUB_REPOS.Any(r => r.ToLowerInvariant() == s.ToLowerInvariant())
                || Brand.FormerGitHubRepos.Any(r => r.ToLowerInvariant() == s.ToLowerInvariant()))
                return DEFAULT_GITHUB_REPO;
            return s;
        }

        /// <summary>The saved update repository as it stands in the settings (under today's key, else the newest former one that is set), or null.</summary>
        public static object SavedGitHubRepo(JObj settings)
        {
            if (settings == null) return null;
            object value = settings.Get(GITHUB_REPO_KEY);
            foreach (string key in FORMER_GITHUB_REPO_KEYS)
            {
                if (Py.Truthy(value)) break;
                value = settings.Get(key);
            }
            return Py.Truthy(value) ? value : null;
        }

        /// <summary>'owner/repo' the update buttons talk to.</summary>
        public static string GetGitHubRepo()
        {
            return NormalizeGitHubRepo(SavedGitHubRepo(LoadSettings()));
        }

        /// <summary>Optional GitHub personal-access token ('github_token') for private repos / API rate limits.</summary>
        public static string GetGitHubToken()
        {
            return Text(LoadSettings(), "github_token");
        }

        /// <summary>Set by the add-in: the shell's real Downloads folder (handles relocated / OneDrive Downloads).</summary>
        public static Func<string> KnownDownloadsFolder;

        /// <summary>
        /// The user's Downloads folder, where Install Update stages the
        /// release zip. Priority: 'update_downloads_folder' settings
        /// override, the shell known-folder, then %USERPROFILE%\Downloads.
        /// </summary>
        public static string GetDownloadsFolder()
        {
            string over = Text(LoadSettings(), "update_downloads_folder");
            if (over.Length > 0) return over;
            try
            {
                if (KnownDownloadsFolder != null)
                {
                    string val = KnownDownloadsFolder();
                    if (!string.IsNullOrEmpty(val)) return Environment.ExpandEnvironmentVariables(val);
                }
            }
            catch (Exception) { }
            string home = Environment.GetEnvironmentVariable("USERPROFILE");
            if (string.IsNullOrEmpty(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, "Downloads");
        }
    }
}
