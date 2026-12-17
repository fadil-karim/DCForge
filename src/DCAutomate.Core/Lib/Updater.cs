using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using DCAutomate.Core;

#pragma warning disable SYSLIB0014 // WebClient / ServicePointManager: fine for a handful of small requests

namespace DCAutomate.Lib
{
    /// <summary>
    /// GitHub download + deploy engine for the self-updater (port of
    /// lib/pymep_update.py, adapted to a compiled add-in).
    ///
    /// Used by Install Update (latest version) and Settings > Updates >
    /// Downgrade / reinstall a version (any released version).
    ///
    /// What is installed is the BUILD the release workflow attaches to every
    /// release - one zip (DCAutomate.zip) holding version.txt, content\ and
    /// bin\R&lt;year&gt;\DCAutomate.&lt;version&gt;.dll for every supported Revit.
    /// Deploys never touch the running copy:
    ///
    ///   1. the zip is extracted into a NEW folder next to the live one
    ///      (%APPDATA%\DCAutomate\versions\&lt;tag&gt;) and sanity-checked;
    ///   2. the pointer (%APPDATA%\DCAutomate\current.txt) is set to the new
    ///      folder - Revit's loader starts it from then on, and Install
    ///      Update switches the running ribbon over straight away when it
    ///      can. Revit's own manifests are never touched;
    ///   3. on success the downloaded zip is DELETED; the previous version's
    ///      folder is removed the next time Revit starts (its DLL is locked
    ///      until then). On ANY failure nothing is changed.
    /// </summary>
    public static class Updater
    {
        /// <summary>Name of the release asset, and of the copy staged in Downloads.</summary>
        public const string PackageName = "DCAutomate.zip";
        /// <summary>Name of the installer every release carries next to the package.</summary>
        public const string SetupName = "DCAutomate-Setup.exe";
        /// <summary>Revit's manifest - written once by the setup, never changed by an update.</summary>
        public const string AddinFileName = "DCAutomate.addin";
        /// <summary>The folder next to a Revit manifest that holds the loader.</summary>
        public const string LoaderFolderName = "DCAutomate";
        public const string LoaderFileName = "DCAutomate.Loader.dll";
        /// <summary>The file that names the version folder Revit starts (see <see cref="PointerPath"/>).</summary>
        public const string PointerName = "current.txt";
        public const string UserAgent = "DCAutomate-updater";

        // ---- a copy installed under a former name -----------------------
        // The product was called DCForge up to v1.2 and DCAccelerate in v1.3
        // (Brand.FormerNames). A copy installed under one of those names
        // still has that name's manifest, loader and folder - for DCForge:
        //
        //   %APPDATA%\Autodesk\Revit\Addins\<year>\DCForge.addin
        //   %APPDATA%\Autodesk\Revit\Addins\<year>\DCForge\DCForge.Loader.dll
        //   %APPDATA%\DCForge\current.txt and %APPDATA%\DCForge\versions\<folder>
        //
        // Its Install Update only sees releases that carry DCForge.zip, and
        // its loader only starts bin\R<year>\DCForge.<version>.dll with the
        // class DCForge.Framework.App. So every package holds that small
        // assembly too, once per former name (src/DCAutomate.Handover: it
        // starts the DCAutomate build beside it), and every release carries
        // the package again under each former name. Such a copy then runs
        // DCAutomate from the former name's folder and keeps updating itself
        // there (RunningFrom, below); running the setup once moves it to
        // DCAutomate's own folders.

        static Updater()
        {
            // GitHub requires TLS 1.2+; older .NET runtimes don't enable it by default.
            try { ServicePointManager.SecurityProtocol = ServicePointManager.SecurityProtocol | SecurityProtocolType.Tls12; }
            catch (Exception) { }
        }

        private static void Say(Action<string> log, string m)
        {
            if (log != null) log(m);
        }

        // -----------------------------------------------------------------
        // where things live
        // -----------------------------------------------------------------

        private static string _versionsDir;
        private static string _addinsRoot;
        private static Brand.Former _former;

        /// <summary>
        /// The former name the running copy was installed under, or null: it
        /// came here through that copy's own Install Update, so that name's
        /// loader starts it, out of that name's folder. Updates then go to
        /// that folder as well - it is the only place that loader looks.
        /// </summary>
        public static Brand.Former InstalledAs { get { return _former; } }

        /// <summary>True when the running copy was installed under a former name (<see cref="InstalledAs"/>).</summary>
        public static bool UnderFormerName { get { return _former != null; } }

        /// <summary>
        /// Tell the updater where the running copy lives (the add-in does,
        /// once, when it starts): that decides which home updates go to.
        /// </summary>
        public static void RunningFrom(string installRoot)
        {
            _former = FormerHomeOf(installRoot);
        }

        /// <summary>
        /// The former name <paramref name="installRoot"/> is a version folder
        /// of - %APPDATA%\DCForge\versions\&lt;folder&gt; for a copy installed
        /// as DCForge - or null when it is anywhere else.
        /// </summary>
        public static Brand.Former FormerHomeOf(string installRoot)
        {
            try
            {
                if (string.IsNullOrEmpty(installRoot) || Config.AppData.Length == 0) return null;
                string parent = Path.GetDirectoryName(Path.GetFullPath(installRoot).TrimEnd('\\', '/'));
                if (parent == null) return null;
                parent = Path.GetFullPath(parent).TrimEnd('\\', '/');
                foreach (Brand.Former former in Brand.FormerNames)
                {
                    string home = Path.Combine(Config.AppData, former.InstallFolderName, "versions");
                    if (string.Equals(parent, Path.GetFullPath(home).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                        return former;
                }
                return null;
            }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// %APPDATA%\DCAutomate\versions - one folder per installed version
        /// (%APPDATA%\DCForge\versions for a copy installed as DCForge, and
        /// so on for each former name).
        /// </summary>
        public static string VersionsDir
        {
            get
            {
                return _versionsDir ?? Path.Combine(Config.AppData,
                    _former != null ? _former.InstallFolderName : Brand.InstallFolderName, "versions");
            }
            set { _versionsDir = value; }
        }

        /// <summary>%APPDATA%\Autodesk\Revit\Addins - one sub-folder per Revit year.</summary>
        public static string AddinsRoot
        {
            get { return _addinsRoot ?? Path.Combine(Config.AppData, "Autodesk", "Revit", "Addins"); }
            set { _addinsRoot = value; }
        }

        // -----------------------------------------------------------------
        // GitHub API
        // -----------------------------------------------------------------

        /// <summary>A WebClient with the headers GitHub wants (fresh per request).</summary>
        private static WebClient Client(string token, string accept = null)
        {
            var wc = new WebClient();
            wc.Encoding = Encoding.UTF8;
            wc.Headers.Add("User-Agent", UserAgent);
            if (!string.IsNullOrEmpty(accept)) wc.Headers.Add("Accept", accept);
            if (!string.IsNullOrEmpty(token)) wc.Headers.Add("Authorization", "token " + token);
            return wc;
        }

        private static object ApiJson(string repo, string path, string token)
        {
            string url = Py.Fmt("https://api.github.com/repos/{}/{}", repo, path).TrimEnd('/');
            using (WebClient wc = Client(token, "application/vnd.github+json"))
                return Json.Parse(wc.DownloadString(url));
        }

        /// <summary>
        /// The new 'owner/repo' when GitHub reports the repository under a
        /// different full_name than the one asked for (a rename or transfer -
        /// GitHub redirects the old address and answers with the new one),
        /// else null. Pure - unit-tested.
        /// </summary>
        public static string MovedTo(string repo, string fullName)
        {
            if (string.IsNullOrEmpty(fullName) || string.IsNullOrEmpty(repo)) return null;
            fullName = Py.Strip(fullName);
            return fullName.ToLowerInvariant() != Py.Strip(repo).ToLowerInvariant() ? fullName : null;
        }

        /// <summary>
        /// The address to ask when <paramref name="repo"/> does not answer,
        /// or null: the repository's first name, for the built-in address
        /// only. The repository has been renamed more than once, not always
        /// when the product was, and GitHub answers under the first name
        /// wherever the repository lives now - so a build finds its releases
        /// whether or not the built-in address is (still) the right one.
        /// Pure - unit-tested.
        /// </summary>
        public static string FallbackRepo(string repo)
        {
            if (string.IsNullOrEmpty(repo)) return null;
            if (!string.Equals(Py.Strip(repo), Brand.DefaultGitHubRepo, StringComparison.OrdinalIgnoreCase)) return null;
            return string.Equals(Brand.DefaultGitHubRepo, Brand.FormerGitHubRepo, StringComparison.OrdinalIgnoreCase)
                ? null
                : Brand.FormerGitHubRepo;
        }

        /// <summary>
        /// The repository's current address on GitHub: a renamed or
        /// transferred repo is followed to its new 'owner/repo' so every later
        /// call goes straight there, and the built-in address that does not
        /// answer is looked up under the repository's former name. The given
        /// address when GitHub cannot be asked (offline, proxy) - the
        /// downloads still follow the redirects themselves.
        /// </summary>
        public static string ResolveRepo(string repo = null, string token = null, Action<string> log = null)
        {
            repo = string.IsNullOrEmpty(repo) ? Config.GetGitHubRepo() : repo;
            token = token ?? Config.GetGitHubToken();
            try
            {
                JObj info = ApiJson(repo, "", token) as JObj ?? new JObj();
                string moved = MovedTo(repo, info.GetStr("full_name"));
                if (moved != null)
                {
                    Say(log, Py.Fmt("GitHub has moved **{}** to **{}** - using the new address.", repo, moved));
                    return moved;
                }
                return repo;
            }
            catch (Exception) { }
            string former = FallbackRepo(repo);
            if (former != null)
            {
                try
                {
                    JObj info = ApiJson(former, "", token) as JObj ?? new JObj();
                    string found = Py.Strip(info.GetStr("full_name") ?? "");
                    if (found.Length > 0)
                    {
                        Say(log, Py.Fmt("**{}** does not answer on GitHub - using **{}**.", repo, found));
                        return found;
                    }
                }
                catch (Exception) { }
            }
            return repo;
        }

        private static readonly Regex VersionRe = new Regex(@"^[vV]?(\d+(?:\.\d+)*)$", RegexOptions.CultureInvariant);

        /// <summary>'v1.10.2' -> [1, 10, 2], or null when the tag isn't version-like.</summary>
        public static int[] VersionKey(string name)
        {
            Match m = VersionRe.Match(Py.Strip(name ?? ""));
            if (!m.Success) return null;
            try { return m.Groups[1].Value.Split('.').Select(p => int.Parse(p, Py.Inv)).ToArray(); }
            catch (Exception) { return null; }
        }

        /// <summary>Tuple order of two version keys: [1, 2] &lt; [1, 2, 0] &lt; [1, 10].</summary>
        public static int CompareKeys(int[] a, int[] b)
        {
            int n = Math.Min(a.Length, b.Length);
            for (int i = 0; i < n; i++)
                if (a[i] != b[i]) return a[i] < b[i] ? -1 : 1;
            return a.Length.CompareTo(b.Length);
        }

        /// <summary>Download URL of a released version's build (no API access needed for a public repo).</summary>
        public static string ZipUrlFor(string repo, string tag)
        {
            return Py.Fmt("https://github.com/{}/releases/download/{}/{}", repo, tag, PackageName);
        }

        /// <summary>Download URL of the newest release's build.</summary>
        public static string LatestZipUrl(string repo)
        {
            return Py.Fmt("https://github.com/{}/releases/latest/download/{}", repo, PackageName);
        }

        private static readonly Regex RefTagRe = new Regex(@"refs/tags/([^\s\x00]+)", RegexOptions.CultureInvariant);

        /// <summary>
        /// Tag names out of a git smart-HTTP refs advertisement (the
        /// info/refs?service=git-upload-pack payload): every refs/tags/&lt;name&gt;
        /// with the peeled ^{} suffix dropped. Pure text-in, names-out -
        /// unit-tested.
        /// </summary>
        public static List<string> ParseRefTags(string text)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in RefTagRe.Matches(text ?? ""))
            {
                string n = m.Groups[1].Value;
                if (n.EndsWith("^{}", StringComparison.Ordinal)) n = n.Substring(0, n.Length - 3);
                names.Add(n);
            }
            return names.OrderBy(n => n, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// The repo's tags WITHOUT the GitHub API: git's own refs
        /// advertisement on github.com. Works for public repos through
        /// proxies that block api.github.com, and has no API rate limit.
        /// </summary>
        private static List<string> TagsViaGitHttp(string repo)
        {
            try
            {
                string url = Py.Fmt("https://github.com/{}.git/info/refs?service=git-upload-pack", repo);
                using (WebClient wc = Client(null))
                    return ParseRefTags(wc.DownloadString(url));
            }
            catch (Exception)
            {
                string former = FallbackRepo(repo);
                if (former == null) throw;
                string url = Py.Fmt("https://github.com/{}.git/info/refs?service=git-upload-pack", former);
                using (WebClient wc = Client(null))
                    return ParseRefTags(wc.DownloadString(url));
            }
        }

        /// <summary>
        /// Download URLs to try IN ORDER: the given one first, then the
        /// release-download address that needs no API access at all (public
        /// repos) - a version-like label maps to its own release, anything
        /// else to the newest release. The built-in address is followed by
        /// the same download under the repository's former name
        /// (<see cref="FallbackRepo"/>).
        /// </summary>
        public static List<string> ZipCandidates(string repo, string label, string zipUrl)
        {
            var urls = new List<string>();
            if (!string.IsNullOrEmpty(zipUrl)) urls.Add(zipUrl);
            string direct = VersionKey(label) != null ? ZipUrlFor(repo, label) : LatestZipUrl(repo);
            if (!urls.Contains(direct)) urls.Add(direct);
            string former = FallbackRepo(repo);
            if (former != null)
            {
                direct = VersionKey(label) != null ? ZipUrlFor(former, label) : LatestZipUrl(former);
                if (!urls.Contains(direct)) urls.Add(direct);
            }
            return urls;
        }

        /// <summary>
        /// Every released version on the repo, newest first. The GitHub API
        /// is asked first (releases that carry a build, then plain tags);
        /// when it fails (proxy, rate limit) the tags come from git's own
        /// refs endpoint instead.
        /// </summary>
        public static List<string> ListVersions(string repo = null, string token = null)
        {
            repo = string.IsNullOrEmpty(repo) ? Config.GetGitHubRepo() : repo;
            token = token ?? Config.GetGitHubToken();
            var named = new List<string>();
            try
            {
                foreach (object r in ApiJson(repo, "releases?per_page=100", token) as JArr ?? new JArr())
                {
                    var rel = r as JObj;
                    if (rel == null) continue;
                    string tag = rel.GetStr("tag_name");
                    if (!string.IsNullOrEmpty(tag) && HasBuild(rel)) named.Add(tag);
                }
            }
            catch (Exception) { named = new List<string>(); }
            if (named.Count == 0)
            {
                try
                {
                    foreach (object t in ApiJson(repo, "tags?per_page=100", token) as JArr ?? new JArr())
                    {
                        var tag = t as JObj;
                        string name = tag != null ? tag.GetStr("name") : null;
                        if (!string.IsNullOrEmpty(name)) named.Add(name);
                    }
                }
                catch (Exception) { named = new List<string>(); }
            }
            if (named.Count == 0)
            {
                try { named = TagsViaGitHttp(repo); }
                catch (Exception) { named = new List<string>(); }
            }
            return SortVersions(named);
        }

        /// <summary>True when a release (GitHub API object) carries the build the updater installs.</summary>
        public static bool HasBuild(JObj release)
        {
            return release != null
                && (release.GetArr("assets") ?? new JArr()).OfType<JObj>().Any(a => a.GetStr("name") == PackageName);
        }

        /// <summary>The version-like names of a list, newest first. Pure - unit-tested.</summary>
        public static List<string> SortVersions(IEnumerable<string> names)
        {
            return names.Where(n => VersionKey(n) != null)
                        .Distinct()
                        .OrderByDescending(n => VersionKey(n), Comparer<int[]>.Create(CompareKeys))
                        .ToList();
        }

        /// <summary>
        /// -> (label, zip_url): the latest release, else the newest
        /// version-like tag, else "whatever GitHub calls the latest release".
        /// </summary>
        public static (string label, string zipUrl) ResolveLatest(string repo = null, string token = null)
        {
            repo = string.IsNullOrEmpty(repo) ? Config.GetGitHubRepo() : repo;
            token = token ?? Config.GetGitHubToken();
            try
            {
                var rel = ApiJson(repo, "releases/latest", token) as JObj;
                string tag = rel != null ? rel.GetStr("tag_name") : null;
                // a release published a moment ago has no build yet (it is
                // attached a few minutes later): then the newest one that has
                if (!string.IsNullOrEmpty(tag) && HasBuild(rel)) return (tag, ZipUrlFor(repo, tag));
            }
            catch (Exception) { }
            try
            {
                List<string> versions = ListVersions(repo, token);
                if (versions.Count > 0) return (versions[0], ZipUrlFor(repo, versions[0]));
            }
            catch (Exception) { }
            return ("latest release (no releases/tags found)", LatestZipUrl(repo));
        }

        /// <summary>
        /// The API address of a release's build - the only route into a
        /// PRIVATE repository (needs the token). null when it cannot be found.
        /// </summary>
        private static string ApiAssetUrl(string repo, string label, string token)
        {
            try
            {
                string path = VersionKey(label) != null ? "releases/tags/" + label : "releases/latest";
                var rel = ApiJson(repo, path, token) as JObj;
                if (rel == null) return null;
                foreach (JObj asset in (rel.GetArr("assets") ?? new JArr()).OfType<JObj>())
                    if (asset.GetStr("name") == PackageName) return asset.GetStr("url");
            }
            catch (Exception) { }
            return null;
        }

        // -----------------------------------------------------------------
        // the package
        // -----------------------------------------------------------------

        /// <summary>
        /// What a package zip holds: its version tag ("" without a
        /// version.txt), the prefix its files sit under ("" or "DCAutomate/")
        /// and how many files there are. null when the zip is not a DCAutomate
        /// package (no content\ribbon.json or no bin\ folder).
        /// </summary>
        public static PackageInfo InspectPackage(string zipPath)
        {
            using (ZipArchive zip = ZipFile.OpenRead(zipPath))
            {
                List<string> names = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
                string prefix = "";
                string manifest = names.FirstOrDefault(n => n == "content/ribbon.json")
                               ?? names.FirstOrDefault(n => n.EndsWith("/content/ribbon.json", StringComparison.Ordinal)
                                                         && n.Count(ch => ch == '/') == 2);
                if (manifest == null) return null;
                prefix = manifest.Substring(0, manifest.Length - "content/ribbon.json".Length);
                if (!names.Any(n => n.StartsWith(prefix + "bin/", StringComparison.Ordinal))) return null;
                string version = "";
                ZipArchiveEntry ver = zip.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/') == prefix + "version.txt");
                if (ver != null)
                    using (var reader = new StreamReader(ver.Open(), Encoding.UTF8))
                        version = Py.Strip(reader.ReadToEnd());
                return new PackageInfo
                {
                    Version = version,
                    Prefix = prefix,
                    FileCount = zip.Entries.Count(e => !e.FullName.EndsWith("/", StringComparison.Ordinal)),
                };
            }
        }

        public sealed class PackageInfo
        {
            public string Version = "";
            public string Prefix = "";
            public int FileCount;
        }

        // -----------------------------------------------------------------
        // download + deploy
        // -----------------------------------------------------------------

        /// <summary>
        /// Download the build for <paramref name="zipUrl"/> into
        /// Downloads\DCAutomate.zip (staged write - a failed download never
        /// leaves a truncated zip). Returns the zip path, or null when the
        /// download failed (reason logged).
        /// </summary>
        public static string DownloadPackageZip(string label, string zipUrl, string repo = null, string token = null,
                                                string downloads = null, Action<string> log = null)
        {
            repo = string.IsNullOrEmpty(repo) ? Config.GetGitHubRepo() : repo;
            token = token ?? Config.GetGitHubToken();
            downloads = string.IsNullOrEmpty(downloads) ? Config.GetDownloadsFolder() : downloads;
            string destZip = Path.Combine(downloads, PackageName);
            string work = Path.Combine(Path.GetTempPath(), "dcautomate_update_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                string staged = Path.Combine(work, PackageName);
                bool got = false;

                // (url, Accept header): with a token the API route goes first - it
                // is the only one that reaches a private repository
                var attempts = new List<KeyValuePair<string, string>>();
                if (!string.IsNullOrEmpty(token))
                {
                    string api = ApiAssetUrl(repo, label, token);
                    if (api != null) attempts.Add(new KeyValuePair<string, string>(api, "application/octet-stream"));
                }
                foreach (string url in ZipCandidates(repo, label, zipUrl))
                    attempts.Add(new KeyValuePair<string, string>(url, null));

                foreach (KeyValuePair<string, string> attempt in attempts)
                {
                    Say(log, Py.Fmt("Downloading {} ...", attempt.Key));
                    try
                    {
                        using (WebClient wc = Client(token, attempt.Value))
                            wc.DownloadFile(attempt.Key, staged);
                        got = true;
                        break;
                    }
                    catch (Exception ex)
                    {
                        Say(log, Py.Fmt("- failed: {}", ex.Message));
                    }
                }
                if (!got)
                {
                    Say(log, "Every download URL failed - see the errors above.");
                    return null;
                }

                PackageInfo info = null;
                try { info = InspectPackage(staged); }
                catch (Exception) { info = null; }
                if (info == null)
                {
                    Say(log, Py.Fmt("The downloaded zip is not a {} build - check the '{}' setting (currently '{}').",
                                    Brand.Name, Config.GITHUB_REPO_KEY, repo));
                    return null;
                }

                if (File.Exists(destZip)) File.Delete(destZip);
                File.Move(staged, destZip);
                Say(log, Py.Fmt("Downloaded {} - **{}** files.", label, info.FileCount));
                return destZip;
            }
            finally
            {
                try { Directory.Delete(work, true); } catch (Exception) { }
            }
        }

        public sealed class DeployResult
        {
            /// <summary>The newly installed version tag ("" when the zip has no version.txt).</summary>
            public string Version = "";
            /// <summary>The folder the new version was extracted into.</summary>
            public string Root = "";
        }

        /// <summary>
        /// The add-in DLL of an installed version for one Revit year, or null:
        /// DCAutomate.&lt;version&gt;.dll, the same file the loader starts
        /// (Locator.BuildIn) - a DLL shipped beside it is never taken for it.
        /// </summary>
        public static string FindAssembly(string root, string year)
        {
            return FindNamed(root, year, Brand.Name + ".");
        }

        /// <summary>
        /// The DLL the loader of THIS install starts for one Revit year, or
        /// null: the add-in itself, or - for a copy installed under a former
        /// name, whose loader only knows that name - the small assembly
        /// beside it that hands over (src/DCAutomate.Handover).
        /// </summary>
        public static string FindStartable(string root, string year)
        {
            return FindNamed(root, year, _former != null ? _former.AssemblyPrefix : Brand.Name + ".");
        }

        private static string FindNamed(string root, string year, string prefix)
        {
            string dir = Path.Combine(root, "bin", "R" + year);
            if (!Directory.Exists(dir)) return null;
            string best = null;
            int[] bestKey = null;
            foreach (string file in Directory.GetFiles(dir, prefix + "*.dll").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileName(file);
                if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                    !name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
                string version = name.Substring(prefix.Length, name.Length - prefix.Length - 4);
                if (version.Length == 0 || version[0] < '0' || version[0] > '9') continue;
                int[] key = VersionKey(version) ?? new int[0];
                if (best == null || CompareKeys(key, bestKey) >= 0)
                {
                    best = file;
                    bestKey = key;
                }
            }
            return best;
        }

        // -----------------------------------------------------------------
        // which version Revit starts
        // -----------------------------------------------------------------

        /// <summary>
        /// %APPDATA%\DCAutomate\current.txt - the NAME of the version folder
        /// Revit starts. Revit's own manifests never change: each points at
        /// the small loader the setup put next to it (src/DCAutomate.Loader),
        /// and the loader reads this file. An update is therefore one new
        /// folder and one changed line - and Revit, which asks again about
        /// every add-in DLL it has not seen before, keeps seeing the same one.
        /// </summary>
        public static string PointerPath
        {
            get { return Path.Combine(Path.GetDirectoryName(VersionsDir.TrimEnd('\\', '/')), PointerName); }
        }

        /// <summary>
        /// A plain folder name - nothing that could step outside the versions
        /// folder. The loader applies the same rule (Locator.IsFolderName).
        /// </summary>
        public static bool IsFolderName(string name)
        {
            if (string.IsNullOrEmpty(name) || name[0] == '.' || name.Length > 200) return false;
            foreach (char ch in name)
                if (ch < ' ' || "\\/:*?\"<>|".IndexOf(ch) >= 0) return false;
            return true;
        }

        /// <summary>The version folder the pointer names, or null (no pointer, or one that names nothing usable).</summary>
        public static string CurrentFolder()
        {
            try
            {
                string path = PointerPath;
                if (!File.Exists(path)) return null;
                string name = Py.Strip(Py.Strip(File.ReadAllText(path).Split('\n').FirstOrDefault() ?? "").TrimStart((char)0xFEFF));
                return IsFolderName(name) ? name : null;
            }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// Make <paramref name="folderName"/> the version Revit starts. The
        /// file is written beside the old one and swapped in, so a reader
        /// never finds half a name.
        /// </summary>
        public static void SetCurrent(string folderName)
        {
            if (!IsFolderName(folderName))
                throw new ValueError(Py.Fmt("'{}' is not a version folder name", folderName));
            string path = PointerPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string staged = path + ".new";
            try
            {
                File.WriteAllText(staged, folderName + "\r\n", new UTF8Encoding(false));
                try
                {
                    if (File.Exists(path)) File.Replace(staged, path, null);
                    else File.Move(staged, path);
                }
                catch (Exception)
                {
                    // some redirected profile folders refuse the swap: plain replace
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(staged, path);
                }
            }
            finally
            {
                // never leave the staged copy behind when the swap failed
                try { if (File.Exists(staged)) File.Delete(staged); } catch (Exception) { }
            }
        }

        /// <summary>
        /// True when Revit <paramref name="year"/> starts the installed
        /// add-in: the setup has put its loader next to that Revit's manifest.
        /// </summary>
        public static bool IsRegistered(string year)
        {
            try
            {
                return File.Exists(Path.Combine(AddinsRoot, year,
                                                _former != null ? _former.LoaderFolderName : LoaderFolderName,
                                                _former != null ? _former.LoaderFileName : LoaderFileName));
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// Deploy <paramref name="zipPath"/> next to the live install and make
        /// it the version Revit starts. Raises RuntimeError on any failure -
        /// with NOTHING changed (the new folder is removed again and the
        /// pointer still names the old version). Given the running Revit's
        /// <paramref name="year"/>, a package the loader of this install
        /// could not start in that Revit is such a failure: it would be
        /// installed and never run.
        /// </summary>
        public static DeployResult DeployZip(string zipPath, Action<string> log = null, string year = null)
        {
            string versions = VersionsDir;
            string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss", Py.Inv);
            string tempDir = Path.Combine(versions, ".__extract_" + ts);
            string target = null;
            try
            {
                Directory.CreateDirectory(versions);
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
                Directory.CreateDirectory(tempDir);
                ZipFile.ExtractToDirectory(zipPath, tempDir);

                // single-top-folder and loose-file zip layouts both handled
                string root = tempDir;
                string[] entries = Directory.GetFileSystemEntries(tempDir);
                if (entries.Length == 1 && Directory.Exists(entries[0])) root = entries[0];

                if (!File.Exists(Path.Combine(root, "content", "ribbon.json")) || !Directory.Exists(Path.Combine(root, "bin")))
                    throw new RuntimeError(Py.Fmt("the extracted zip has no content\\ribbon.json or no bin folder - not a {} build?", Brand.Name));
                if (!string.IsNullOrEmpty(year) && FindStartable(root, year) == null)
                    throw new RuntimeError(NothingToStart(root, year));

                string version = "";
                try { version = Py.Strip(File.ReadAllText(Path.Combine(root, "version.txt"))); }
                catch (Exception) { version = ""; }

                // a folder of its own: the running copy is never touched (its
                // DLL is locked by Revit), so reinstalling the SAME version
                // lands beside it
                string name = Config.SafeFolderName(version.Length > 0 ? version : "unversioned");
                if (!IsFolderName(name)) name = "unversioned";
                target = Path.Combine(versions, name);
                if (Directory.Exists(target)) target = Path.Combine(versions, name + "_" + ts);
                Directory.Move(root, target);
                if (Directory.Exists(tempDir))
                    try { Directory.Delete(tempDir, true); } catch (Exception) { }
                Say(log, Py.Fmt("Extracted -> {}", target));

                // the last step, and the only one Revit notices: the pointer
                SetCurrent(Path.GetFileName(target));
                Say(log, Py.Fmt("Revit starts {} from now on.", version.Length > 0 ? version : "this build"));

                // Success: the zip is no longer needed - any version can be
                // reinstalled from GitHub via Downgrade / reinstall.
                try { File.Delete(zipPath); } catch (Exception) { }
                return new DeployResult { Version = version, Root = target };
            }
            catch (Exception ex)
            {
                string outcome = "Nothing was changed.";
                try
                {
                    if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
                    if (target != null && Directory.Exists(target)) Directory.Delete(target, true);
                }
                catch (Exception ex2)
                {
                    outcome = Py.Fmt("Cleaning up ALSO failed ({}) - remove this folder manually:\n{}", ex2.Message, target ?? tempDir);
                }
                throw new RuntimeError(Py.Fmt("Install failed:\n\n{}\n\n{}", ex.Message, outcome), ex);
            }
        }

        /// <summary>Why the loader of this install could not start the package in <paramref name="root"/>.</summary>
        private static string NothingToStart(string root, string year)
        {
            if (_former != null && FindAssembly(root, year) != null)
                return Py.Fmt("this version no longer comes with the part that lets a copy installed as {} start it. " +
                              "Run {} from the release once instead - it moves this install to {}'s own folders.",
                              _former.Name, SetupName, Brand.Name);
            return Py.Fmt("this version has no build for Revit {}", year);
        }

        /// <summary>
        /// True when something still has a DLL of the version folder
        /// <paramref name="dir"/> loaded - another Revit session running that
        /// version. A loaded DLL cannot be opened for writing; when that
        /// cannot even be tried the answer is "in use" (leave it alone).
        /// </summary>
        public static bool InUse(string dir)
        {
            try
            {
                string bin = Path.Combine(dir, "bin");
                if (!Directory.Exists(bin)) return false;
                foreach (string dll in Directory.GetFiles(bin, "*.dll", SearchOption.AllDirectories))
                {
                    try
                    {
                        using (new FileStream(dll, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                    }
                    catch (Exception) { return true; }
                }
                return false;
            }
            catch (Exception) { return true; }
        }

        /// <summary>
        /// Remove the version folders nothing uses any more: everything in
        /// the versions folder except the running one, the one the pointer
        /// names and any that another Revit session still runs. Never
        /// raises; returns the number of folders removed.
        /// </summary>
        public static int CleanOldVersions(string runningRoot)
        {
            int removed = 0;
            try
            {
                string versions = VersionsDir;
                if (!Directory.Exists(versions) || string.IsNullOrEmpty(runningRoot)) return 0;
                Func<string, string> norm = p => Path.GetFullPath(p).TrimEnd('\\', '/').ToLowerInvariant();
                // only clean when the running copy really lives in the versions folder
                if (norm(Path.GetDirectoryName(norm(runningRoot))) != norm(versions)) return 0;

                var keep = new HashSet<string> { norm(runningRoot) };
                string current = CurrentFolder();
                if (current != null) keep.Add(norm(Path.Combine(versions, current)));

                foreach (string dir in Directory.GetDirectories(versions))
                {
                    if (keep.Contains(norm(dir))) continue;
                    if (InUse(dir)) continue;
                    try
                    {
                        // out of the way in one step first, so a version is
                        // never left half-deleted under its own name
                        string name = Path.GetFileName(dir);
                        string doomed = name.StartsWith(".__", StringComparison.Ordinal)
                            ? dir
                            : Path.Combine(versions, ".__old_" + name + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", Py.Inv));
                        if (doomed != dir) Directory.Move(dir, doomed);
                        Directory.Delete(doomed, true);
                        removed++;
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            return removed;
        }
    }
}
