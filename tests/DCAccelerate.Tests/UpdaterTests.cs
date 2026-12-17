using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The self-updater. Ports tests/test_update.py (version tags, the git
    /// refs parser, the download-URL ladder, moved repositories) and adds
    /// what the compiled add-in does differently: packages are inspected and
    /// deployed into a folder of their own, and the pointer Revit's loader
    /// follows is moved to it - or everything is left as it was.
    /// </summary>
    [Collection("config")]
    public class UpdaterTests
    {
        private const string Refs =
            "001e# service=git-upload-pack\n" +
            "0000015523abc HEAD\x00multi_ack symref=HEAD:refs/heads/main\n" +
            "003f9c1f2a refs/heads/main\n" +
            "003e11aa22 refs/tags/v1.207.0\n" +
            "004112bb33 refs/tags/v1.207.0^{}\n" +
            "003e44cc55 refs/tags/v1.208.0\n" +
            "003d66dd77 refs/tags/not-a-version\n" +
            "0000";

        // ---------------------------------------------------------------
        // pure pieces
        // ---------------------------------------------------------------

        [Fact]
        public void Version_keys()
        {
            Assert.Equal(new[] { 1, 10, 2 }, Updater.VersionKey("v1.10.2"));
            Assert.Equal(new[] { 2 }, Updater.VersionKey("2"));
            Assert.Equal(new[] { 1, 0 }, Updater.VersionKey(" V1.0 "));
            Assert.Null(Updater.VersionKey("not-a-version"));
            Assert.Null(Updater.VersionKey("v1.2-beta"));
            Assert.Null(Updater.VersionKey(""));
            Assert.Null(Updater.VersionKey(null));
        }

        [Fact]
        public void Versions_sort_newest_first_numerically()
        {
            Assert.Equal(new[] { "v1.10.0", "v1.9.0", "v1.2.0", "v1.2", "v0.9.9" },
                         Updater.SortVersions(new[] { "v1.2.0", "v1.10.0", "junk", "v0.9.9", "v1.9.0", "v1.2", "v1.10.0" }));
        }

        [Fact]
        public void Ref_tags_found_and_peeled_dropped()
        {
            List<string> tags = Updater.ParseRefTags(Refs);
            Assert.Contains("v1.207.0", tags);
            Assert.Contains("v1.208.0", tags);
            Assert.Contains("not-a-version", tags);
            Assert.DoesNotContain(tags, t => t.EndsWith("^{}", StringComparison.Ordinal));
            Assert.Equal("v1.208.0", Updater.SortVersions(tags)[0]);
            Assert.Empty(Updater.ParseRefTags(""));
            Assert.Empty(Updater.ParseRefTags(null));
        }

        [Fact]
        public void Download_urls_tried_in_order()
        {
            const string repo = "fadil-karim/Accelerated-Digital-Construction";
            const string direct = "https://github.com/fadil-karim/Accelerated-Digital-Construction/releases/download/v1.2.0/DCAccelerate.zip";
            Assert.Equal(direct, Updater.ZipUrlFor(repo, "v1.2.0"));
            // the given address first; the public release address is added when it is another one
            Assert.Equal(new[] { direct }, Updater.ZipCandidates(repo, "v1.2.0", direct));
            Assert.Equal(new[] { "https://api.example/asset/1", direct }, Updater.ZipCandidates(repo, "v1.2.0", "https://api.example/asset/1"));
            // a label that is no version maps to whatever GitHub calls the latest release
            Assert.Equal(new[] { "https://github.com/fadil-karim/Accelerated-Digital-Construction/releases/latest/download/DCAccelerate.zip" },
                         Updater.ZipCandidates(repo, "latest release (no releases/tags found)", null));
        }

        [Fact]
        public void Moved_repository_is_followed()
        {
            Assert.Null(Updater.MovedTo("fadil-karim/Accelerated-Digital-Construction", "fadil-karim/Accelerated-Digital-Construction"));
            Assert.Null(Updater.MovedTo("Fadil-Karim/Accelerated-Digital-Construction", "fadil-karim/accelerated-digital-construction"));
            Assert.Null(Updater.MovedTo("fadil-karim/Accelerated-Digital-Construction", null));
            Assert.Null(Updater.MovedTo("fadil-karim/Accelerated-Digital-Construction", ""));
            Assert.Equal("new-owner/Accelerated-Digital-Construction", Updater.MovedTo("fadil-karim/Accelerated-Digital-Construction", "new-owner/Accelerated-Digital-Construction"));
        }

        [Fact]
        public void Repo_setting_has_its_own_key_and_ignores_pymep_addresses()
        {
            using (new ConfigSandbox())
            {
                Assert.Equal("fadil-karim/Accelerated-Digital-Construction", Config.DEFAULT_GITHUB_REPO);
                Assert.Equal("fadil-karim/Accelerated-Digital-Construction", Config.GetGitHubRepo());
                // pyMEP's own key is not read: the two products update from different places
                var s = new JObj();
                s["github_repo"] = "someone/pyMEP-fork";
                Config.SaveSettings(s);
                Assert.Equal("fadil-karim/Accelerated-Digital-Construction", Config.GetGitHubRepo());
                s[Config.GITHUB_REPO_KEY] = "https://github.com/Someone/Fork.git";
                Config.SaveSettings(s);
                Assert.Equal("Someone/Fork", Config.GetGitHubRepo());
                // an address that publishes the pyRevit extension can never update the add-in
                s[Config.GITHUB_REPO_KEY] = "fadil-karim/pyMEP";
                Config.SaveSettings(s);
                Assert.Equal("fadil-karim/Accelerated-Digital-Construction", Config.GetGitHubRepo());
            }
        }

        // ---------------------------------------------------------------
        // packages on disk
        // ---------------------------------------------------------------

        private sealed class Sandbox : IDisposable
        {
            public readonly ConfigSandbox Config = new ConfigSandbox();
            public readonly string Root, Versions, Addins, Downloads;

            public Sandbox()
            {
                Root = Path.Combine(Config.AppData, "DCAccelerate");
                Versions = Path.Combine(Root, "versions");
                Addins = Path.Combine(Config.AppData, "Autodesk", "Revit", "Addins");
                Downloads = Directory.CreateDirectory(Path.Combine(Config.AppData, "Downloads")).FullName;
                Updater.VersionsDir = null;      // follow the sandboxed APPDATA
                Updater.AddinsRoot = null;
            }

            /// <summary>An installed version folder with a build for each given year.</summary>
            public string Install(string tag, params string[] years)
            {
                string root = Path.Combine(Versions, tag);
                Directory.CreateDirectory(Path.Combine(root, "content"));
                File.WriteAllText(Path.Combine(root, "version.txt"), tag + "\n");
                File.WriteAllText(Path.Combine(root, "content", "ribbon.json"), "{}");
                foreach (string y in years)
                {
                    Directory.CreateDirectory(Path.Combine(root, "bin", "R" + y));
                    File.WriteAllText(Path.Combine(root, "bin", "R" + y, "DCAccelerate." + tag.TrimStart('v') + ".dll"), "dll");
                }
                return root;
            }

            /// <summary>What the setup leaves next to a Revit manifest.</summary>
            public void Register(string year)
            {
                string dir = Directory.CreateDirectory(Path.Combine(Addins, year, Updater.LoaderFolderName)).FullName;
                File.WriteAllText(Path.Combine(dir, Updater.LoaderFileName), "loader");
                File.WriteAllText(Path.Combine(Addins, year, Updater.AddinFileName), "<RevitAddIns/>");
            }

            public string Pointer { get { return File.Exists(Updater.PointerPath) ? File.ReadAllText(Updater.PointerPath) : null; } }

            public void Dispose() { Config.Dispose(); }
        }

        /// <summary>A release package: version.txt, content\ and bin\R&lt;year&gt;\, optionally under one top folder.</summary>
        private static string MakeZip(string folder, string tag, string[] years, string top = "", bool withBin = true,
                                      bool withManifest = true)
        {
            string path = Path.Combine(folder, Updater.PackageName);
            if (File.Exists(path)) File.Delete(path);
            using (ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                Action<string, string> add = (name, text) =>
                {
                    using (var w = new StreamWriter(zip.CreateEntry(top + name).Open(), new UTF8Encoding(false))) w.Write(text);
                };
                if (tag != null) add("version.txt", tag + "\n");
                if (withManifest) add("content/ribbon.json", "{\"tab\": \"{brand}\", \"panels\": []}");
                add("content/icons/Setup/Settings.png", "png");
                if (withBin)
                    foreach (string y in years)
                        add("bin/R" + y + "/DCAccelerate." + (tag ?? "v0").TrimStart('v') + ".dll", "dll " + y);
            }
            return path;
        }

        [Fact]
        public void Package_is_recognised_by_its_layout()
        {
            using (var sb = new Sandbox())
            {
                Updater.PackageInfo info = Updater.InspectPackage(MakeZip(sb.Downloads, "v1.2", new[] { "2024", "2026" }));
                Assert.Equal("v1.2", info.Version);
                Assert.Equal("", info.Prefix);
                Assert.Equal(5, info.FileCount);

                // one top folder is fine too
                info = Updater.InspectPackage(MakeZip(sb.Downloads, "v1.3", new[] { "2024" }, top: "DCAccelerate/"));
                Assert.Equal("v1.3", info.Version);
                Assert.Equal("DCAccelerate/", info.Prefix);

                // no version.txt reads as ""
                Assert.Equal("", Updater.InspectPackage(MakeZip(sb.Downloads, null, new[] { "2024" })).Version);

                // a source archive or any other zip is not a build
                Assert.Null(Updater.InspectPackage(MakeZip(sb.Downloads, "v1.2", new[] { "2024" }, withBin: false)));
                Assert.Null(Updater.InspectPackage(MakeZip(sb.Downloads, "v1.2", new[] { "2024" }, withManifest: false)));
            }
        }

        [Fact]
        public void Pointer_names_one_plain_folder()
        {
            using (var sb = new Sandbox())
            {
                Assert.Equal(Path.Combine(sb.Root, "current.txt"), Updater.PointerPath);
                Assert.Null(Updater.CurrentFolder());                           // nothing installed yet

                Updater.SetCurrent("v1.2");
                Assert.Equal("v1.2", Updater.CurrentFolder());
                Updater.SetCurrent("v1.10_20261216_101500");                    // swapped in over the old one
                Assert.Equal("v1.10_20261216_101500", Updater.CurrentFolder());
                Assert.False(File.Exists(Updater.PointerPath + ".new"));

                // only the first line counts; a byte-order mark and stray spaces are shrugged off
                File.WriteAllText(Updater.PointerPath, "  v1.3 \r\nanything else\r\n", new UTF8Encoding(true));
                Assert.Equal("v1.3", Updater.CurrentFolder());

                // nothing that could lead out of the versions folder is ever followed or written
                foreach (string bad in new[] { "", "..", ".hidden", "..\\elsewhere", "a/b", "C:evil", "v1?", "tab\there" })
                {
                    Assert.False(Updater.IsFolderName(bad), bad);
                    File.WriteAllText(Updater.PointerPath, bad);
                    Assert.Null(Updater.CurrentFolder());
                    Assert.Throws<ValueError>(() => Updater.SetCurrent(bad));
                }
                Assert.False(Updater.IsFolderName(null));
                Assert.True(Updater.IsFolderName("v1.0"));
                Assert.True(Updater.IsFolderName("unversioned_20261216_101500"));
            }
        }

        [Fact]
        public void Deploy_lands_beside_the_live_version_and_moves_the_pointer()
        {
            using (var sb = new Sandbox())
            {
                string live = sb.Install("v1.0", "2024", "2026");
                Updater.SetCurrent("v1.0");
                sb.Register("2024");
                string manifest = Path.Combine(sb.Addins, "2024", Updater.AddinFileName);
                string zip = MakeZip(sb.Downloads, "v1.1", new[] { "2024", "2025", "2026" });

                var log = new List<string>();
                Updater.DeployResult res = Updater.DeployZip(zip, log.Add);

                Assert.Equal("v1.1", res.Version);
                Assert.Equal(Path.Combine(sb.Versions, "v1.1"), res.Root);
                Assert.True(File.Exists(Path.Combine(res.Root, "content", "ribbon.json")));
                Assert.Equal("v1.1", Updater.CurrentFolder());
                // Revit's manifest and loader are not the updater's business
                Assert.Equal("<RevitAddIns/>", File.ReadAllText(manifest));
                Assert.Equal(new[] { "2024" }, Directory.GetDirectories(sb.Addins).Select(Path.GetFileName));
                // the running copy is untouched, the zip is gone, no work folder is left behind
                Assert.True(File.Exists(Path.Combine(live, "bin", "R2024", "DCAccelerate.1.0.dll")));
                Assert.False(File.Exists(zip));
                Assert.DoesNotContain(Directory.GetDirectories(sb.Versions), d => Path.GetFileName(d).StartsWith(".__", StringComparison.Ordinal));
                Assert.Contains(log, l => l.StartsWith("Extracted -> ", StringComparison.Ordinal));
                Assert.Contains(log, l => l == "Revit starts v1.1 from now on.");
                // ... and the loader, reading the same pointer, starts the new build
                Assert.Equal(Path.Combine(res.Root, "bin", "R2024", "DCAccelerate.1.1.dll"), DCAccelerate.Loader.Locator.FindBuild(sb.Root, "2024"));
                Assert.Equal(Path.Combine(res.Root, "bin", "R2025", "DCAccelerate.1.1.dll"), DCAccelerate.Loader.Locator.FindBuild(sb.Root, "2025"));
            }
        }

        [Fact]
        public void Deploy_takes_a_zip_with_one_top_folder()
        {
            using (var sb = new Sandbox())
            {
                sb.Install("v1.0", "2024");
                Updater.SetCurrent("v1.0");
                Updater.DeployResult res = Updater.DeployZip(MakeZip(sb.Downloads, "v1.1", new[] { "2024" }, top: "DCAccelerate/"));
                Assert.Equal(Path.Combine(sb.Versions, "v1.1"), res.Root);
                Assert.True(File.Exists(Path.Combine(res.Root, "version.txt")));
                Assert.Equal("v1.1", Updater.CurrentFolder());
            }
        }

        [Fact]
        public void Reinstalling_the_same_version_gets_a_folder_of_its_own()
        {
            using (var sb = new Sandbox())
            {
                string live = sb.Install("v1.0", "2024");
                Updater.SetCurrent("v1.0");
                Updater.DeployResult res = Updater.DeployZip(MakeZip(sb.Downloads, "v1.0", new[] { "2024" }));
                Assert.NotEqual(live, res.Root);
                Assert.StartsWith(live + "_", res.Root);
                Assert.Equal(Path.GetFileName(res.Root), Updater.CurrentFolder());
                Assert.StartsWith(res.Root, DCAccelerate.Loader.Locator.FindBuild(sb.Root, "2024"));
                Assert.True(Directory.Exists(live));
            }
        }

        [Fact]
        public void A_failed_deploy_changes_nothing()
        {
            using (var sb = new Sandbox())
            {
                string live = sb.Install("v1.0", "2024");
                Updater.SetCurrent("v1.0");
                string before = sb.Pointer;

                // not a build at all
                string zip = MakeZip(sb.Downloads, "v1.1", new[] { "2024" }, withBin: false);
                RuntimeError ex = Assert.Throws<RuntimeError>(() => Updater.DeployZip(zip));
                Assert.StartsWith("Install failed:\n\n", ex.Message);
                Assert.EndsWith("\n\nNothing was changed.", ex.Message);
                Assert.Equal(before, sb.Pointer);
                Assert.Equal(new[] { live }, Directory.GetDirectories(sb.Versions));
                Assert.True(File.Exists(zip));                                   // kept for another try

                // a file that is no zip
                string junk = Path.Combine(sb.Downloads, "junk.zip");
                File.WriteAllText(junk, "not a zip");
                Assert.Throws<RuntimeError>(() => Updater.DeployZip(junk));
                Assert.Equal(before, sb.Pointer);
                Assert.Equal(new[] { live }, Directory.GetDirectories(sb.Versions));

                // the pointer cannot be written (something else sits where it goes): the new folder is removed again
                File.Delete(Updater.PointerPath);
                Directory.CreateDirectory(Updater.PointerPath);
                zip = MakeZip(sb.Downloads, "v1.1", new[] { "2024" });
                Assert.Throws<RuntimeError>(() => Updater.DeployZip(zip));
                Assert.Equal(new[] { live }, Directory.GetDirectories(sb.Versions));
                Assert.True(File.Exists(zip));
            }
        }

        [Fact]
        public void Deploy_on_a_machine_without_an_install_still_works()
        {
            using (var sb = new Sandbox())
            {
                Assert.False(Updater.IsRegistered("2024"));
                Updater.DeployResult res = Updater.DeployZip(MakeZip(sb.Downloads, "v1.1", new[] { "2024" }));
                Assert.True(Directory.Exists(res.Root));
                Assert.Equal("v1.1", Updater.CurrentFolder());
                // a zip without a version.txt lands in a folder that says so
                res = Updater.DeployZip(MakeZip(sb.Downloads, null, new[] { "2024" }));
                Assert.Equal("", res.Version);
                Assert.Equal("unversioned", Updater.CurrentFolder());

                sb.Register("2024");
                Assert.True(Updater.IsRegistered("2024"));
                Assert.False(Updater.IsRegistered("2026"));
            }
        }

        [Fact]
        public void Old_versions_are_cleaned_but_never_one_in_use()
        {
            using (var sb = new Sandbox())
            {
                string v1 = sb.Install("v1.0", "2024");
                string v2 = sb.Install("v1.1", "2024", "2026");
                string v3 = sb.Install("v1.2", "2024", "2026");
                string v4 = sb.Install("v1.3", "2024");
                string stray = Directory.CreateDirectory(Path.Combine(sb.Versions, ".__extract_20260101_000000")).FullName;
                Updater.SetCurrent("v1.3");     // what Revit starts next ...

                // ... while this session still runs v1.2 and another Revit has v1.1 loaded
                using (new FileStream(Path.Combine(v2, "bin", "R2026", "DCAccelerate.1.1.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Assert.True(Updater.InUse(v2));
                    Assert.False(Updater.InUse(v1));
                    Assert.Equal(2, Updater.CleanOldVersions(v3));
                }
                Assert.False(Directory.Exists(v1));
                Assert.False(Directory.Exists(stray));
                Assert.True(Directory.Exists(v2));
                Assert.True(Directory.Exists(v3));
                Assert.True(Directory.Exists(v4));
                Assert.Equal("v1.3", Updater.CurrentFolder());

                // once the other Revit has closed, its version goes too
                Assert.Equal(1, Updater.CleanOldVersions(v3 + Path.DirectorySeparatorChar));
                Assert.False(Directory.Exists(v2));

                // a copy that does not live in the versions folder (a developer build) cleans nothing
                string v0 = sb.Install("v0.9", "2024");
                Assert.Equal(0, Updater.CleanOldVersions(Path.Combine(sb.Config.AppData, "elsewhere", "DCAccelerate")));
                Assert.Equal(0, Updater.CleanOldVersions(null));
                Assert.True(Directory.Exists(v0));
            }
        }

        [Fact]
        public void Find_assembly_picks_the_year_folder()
        {
            using (var sb = new Sandbox())
            {
                string root = sb.Install("v1.4", "2024", "2026");
                Assert.Equal(Path.Combine(root, "bin", "R2026", "DCAccelerate.1.4.dll"), Updater.FindAssembly(root, "2026"));
                Assert.Null(Updater.FindAssembly(root, "2022"));
            }
        }
    }
}
