using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using DCForge.Core;
using DCForge.Lib;
using Xunit;

namespace DCForge.Tests
{
    /// <summary>
    /// The self-updater. Ports tests/test_update.py (version tags, the git
    /// refs parser, the download-URL ladder, moved repositories) and adds
    /// what the compiled add-in does differently: packages are inspected and
    /// deployed into a folder of their own, and the Revit manifests are
    /// re-pointed - or everything is put back.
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
            const string repo = "fadil-karim/DCForge";
            const string direct = "https://github.com/fadil-karim/DCForge/releases/download/v1.2.0/DCForge.zip";
            Assert.Equal(direct, Updater.ZipUrlFor(repo, "v1.2.0"));
            // the given address first; the public release address is added when it is another one
            Assert.Equal(new[] { direct }, Updater.ZipCandidates(repo, "v1.2.0", direct));
            Assert.Equal(new[] { "https://api.example/asset/1", direct }, Updater.ZipCandidates(repo, "v1.2.0", "https://api.example/asset/1"));
            // a label that is no version maps to whatever GitHub calls the latest release
            Assert.Equal(new[] { "https://github.com/fadil-karim/DCForge/releases/latest/download/DCForge.zip" },
                         Updater.ZipCandidates(repo, "latest release (no releases/tags found)", null));
        }

        [Fact]
        public void Moved_repository_is_followed()
        {
            Assert.Null(Updater.MovedTo("fadil-karim/DCForge", "fadil-karim/DCForge"));
            Assert.Null(Updater.MovedTo("Fadil-Karim/DCForge", "fadil-karim/dcforge"));
            Assert.Null(Updater.MovedTo("fadil-karim/DCForge", null));
            Assert.Null(Updater.MovedTo("fadil-karim/DCForge", ""));
            Assert.Equal("new-owner/DCForge", Updater.MovedTo("fadil-karim/DCForge", "new-owner/DCForge"));
        }

        [Fact]
        public void Repo_setting_has_its_own_key_and_ignores_pymep_addresses()
        {
            using (new ConfigSandbox())
            {
                Assert.Equal("fadil-karim/DCForge", Config.DEFAULT_GITHUB_REPO);
                Assert.Equal("fadil-karim/DCForge", Config.GetGitHubRepo());
                // pyMEP's own key is not read: the two products update from different places
                var s = new JObj();
                s["github_repo"] = "someone/pyMEP-fork";
                Config.SaveSettings(s);
                Assert.Equal("fadil-karim/DCForge", Config.GetGitHubRepo());
                s[Config.GITHUB_REPO_KEY] = "https://github.com/Someone/Fork.git";
                Config.SaveSettings(s);
                Assert.Equal("Someone/Fork", Config.GetGitHubRepo());
                // an address that publishes the pyRevit extension can never update the add-in
                s[Config.GITHUB_REPO_KEY] = "fadil-karim/pyMEP";
                Config.SaveSettings(s);
                Assert.Equal("fadil-karim/DCForge", Config.GetGitHubRepo());
            }
        }

        [Fact]
        public void Manifest_text_round_trips_awkward_paths()
        {
            const string template = "<RevitAddIns><AddIn Type=\"Application\"><Assembly>{assembly}</Assembly></AddIn></RevitAddIns>";
            const string path = "C:\\Users\\O'Brien & Sons\\AppData\\Roaming\\DCForge\\versions\\v1.2.0\\bin\\R2024\\DCForge.1.2.0.dll";
            string text = Updater.AddinText(template, path);
            Assert.DoesNotContain("& Sons", text);                      // escaped for XML
            Assert.Equal(path, Updater.AddinAssembly(text));
            Assert.Null(Updater.AddinAssembly("<RevitAddIns/>"));
            Assert.Null(Updater.AddinAssembly(null));
        }

        // ---------------------------------------------------------------
        // packages on disk
        // ---------------------------------------------------------------

        private sealed class Sandbox : IDisposable
        {
            public readonly ConfigSandbox Config = new ConfigSandbox();
            public readonly string Versions, Addins, Downloads;

            public Sandbox()
            {
                Versions = Path.Combine(Config.AppData, "DCForge", "versions");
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
                    File.WriteAllText(Path.Combine(root, "bin", "R" + y, "DCForge." + tag.TrimStart('v') + ".dll"), "dll");
                }
                return root;
            }

            /// <summary>Register the add-in with a Revit year, pointing at an installed version.</summary>
            public string Register(string year, string root)
            {
                string dir = Directory.CreateDirectory(Path.Combine(Addins, year)).FullName;
                string manifest = Path.Combine(dir, Updater.AddinFileName);
                File.WriteAllText(manifest, Updater.AddinText(Template, Updater.FindAssembly(root, year)));
                return manifest;
            }

            public void Dispose() { Config.Dispose(); }
        }

        private const string Template =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<RevitAddIns>\n  <AddIn Type=\"Application\">\n" +
            "    <Assembly>{assembly}</Assembly>\n    <FullClassName>DCForge.Framework.App</FullClassName>\n  </AddIn>\n</RevitAddIns>\n";

        /// <summary>A release package: version.txt, content\ and bin\R&lt;year&gt;\, optionally under one top folder.</summary>
        private static string MakeZip(string folder, string tag, string[] years, string top = "", bool withBin = true,
                                      bool withManifest = true, bool withTemplate = true)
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
                if (withTemplate) add("content/" + Updater.AddinTemplateName, Template);
                add("content/icons/Setup/Settings.png", "png");
                if (withBin)
                    foreach (string y in years)
                        add("bin/R" + y + "/DCForge." + (tag ?? "v0").TrimStart('v') + ".dll", "dll " + y);
            }
            return path;
        }

        [Fact]
        public void Package_is_recognised_by_its_layout()
        {
            using (var sb = new Sandbox())
            {
                Updater.PackageInfo info = Updater.InspectPackage(MakeZip(sb.Downloads, "v1.2.0", new[] { "2024", "2026" }));
                Assert.Equal("v1.2.0", info.Version);
                Assert.Equal("", info.Prefix);
                Assert.Equal(6, info.FileCount);

                // one top folder is fine too
                info = Updater.InspectPackage(MakeZip(sb.Downloads, "v1.3.0", new[] { "2024" }, top: "DCForge/"));
                Assert.Equal("v1.3.0", info.Version);
                Assert.Equal("DCForge/", info.Prefix);

                // no version.txt reads as ""
                Assert.Equal("", Updater.InspectPackage(MakeZip(sb.Downloads, null, new[] { "2024" })).Version);

                // a source archive or any other zip is not a build
                Assert.Null(Updater.InspectPackage(MakeZip(sb.Downloads, "v1.2.0", new[] { "2024" }, withBin: false)));
                Assert.Null(Updater.InspectPackage(MakeZip(sb.Downloads, "v1.2.0", new[] { "2024" }, withManifest: false)));
            }
        }

        [Fact]
        public void Deploy_lands_beside_the_live_version_and_repoints_revit()
        {
            using (var sb = new Sandbox())
            {
                string live = sb.Install("v1.0.0", "2024", "2026");
                string m24 = sb.Register("2024", live);
                string m26 = sb.Register("2026", live);
                Directory.CreateDirectory(Path.Combine(sb.Addins, "2023"));        // a Revit without the add-in
                string zip = MakeZip(sb.Downloads, "v1.1.0", new[] { "2024", "2025", "2026" });

                var log = new List<string>();
                Updater.DeployResult res = Updater.DeployZip(zip, log.Add);

                Assert.Equal("v1.1.0", res.Version);
                Assert.Equal(Path.Combine(sb.Versions, "v1.1.0"), res.Root);
                Assert.Equal(new[] { "2024", "2026" }, res.Years);                // only where it was registered
                Assert.True(File.Exists(Path.Combine(res.Root, "content", "ribbon.json")));
                Assert.Equal(Path.Combine(res.Root, "bin", "R2024", "DCForge.1.1.0.dll"), Updater.AddinAssembly(File.ReadAllText(m24)));
                Assert.Equal(Path.Combine(res.Root, "bin", "R2026", "DCForge.1.1.0.dll"), Updater.AddinAssembly(File.ReadAllText(m26)));
                Assert.False(File.Exists(Path.Combine(sb.Addins, "2023", Updater.AddinFileName)));
                Assert.False(File.Exists(Path.Combine(sb.Addins, "2025", Updater.AddinFileName)));
                // the running copy is untouched, the zip is gone, no work folder is left behind
                Assert.True(File.Exists(Path.Combine(live, "bin", "R2024", "DCForge.1.0.0.dll")));
                Assert.False(File.Exists(zip));
                Assert.DoesNotContain(Directory.GetDirectories(sb.Versions), d => Path.GetFileName(d).StartsWith(".__", StringComparison.Ordinal));
                Assert.Contains(log, l => l.StartsWith("Extracted -> ", StringComparison.Ordinal));
                Assert.Contains(log, l => l == "Revit 2024, 2026 now load the new build.");
            }
        }

        [Fact]
        public void Deploy_takes_a_zip_with_one_top_folder()
        {
            using (var sb = new Sandbox())
            {
                sb.Register("2024", sb.Install("v1.0.0", "2024"));
                Updater.DeployResult res = Updater.DeployZip(MakeZip(sb.Downloads, "v1.1.0", new[] { "2024" }, top: "DCForge/"));
                Assert.Equal(Path.Combine(sb.Versions, "v1.1.0"), res.Root);
                Assert.True(File.Exists(Path.Combine(res.Root, "version.txt")));
                Assert.Equal(new[] { "2024" }, res.Years);
            }
        }

        [Fact]
        public void Reinstalling_the_same_version_gets_a_folder_of_its_own()
        {
            using (var sb = new Sandbox())
            {
                string live = sb.Install("v1.0.0", "2024");
                string manifest = sb.Register("2024", live);
                Updater.DeployResult res = Updater.DeployZip(MakeZip(sb.Downloads, "v1.0.0", new[] { "2024" }));
                Assert.NotEqual(live, res.Root);
                Assert.StartsWith(live + "_", res.Root);
                Assert.StartsWith(res.Root, Updater.AddinAssembly(File.ReadAllText(manifest)));
                Assert.True(Directory.Exists(live));
            }
        }

        [Fact]
        public void A_year_the_build_does_not_cover_keeps_its_manifest()
        {
            using (var sb = new Sandbox())
            {
                string live = sb.Install("v1.0.0", "2022", "2024");
                string m22 = sb.Register("2022", live);
                string before = File.ReadAllText(m22);
                var log = new List<string>();
                Updater.DeployResult res = Updater.DeployZip(MakeZip(sb.Downloads, "v1.1.0", new[] { "2024" }), log.Add);
                Assert.DoesNotContain("2022", res.Years);
                Assert.Equal(before, File.ReadAllText(m22));
                Assert.Contains(log, l => l == "Revit 2022: this build has no add-in for it - left as it is.");
            }
        }

        [Fact]
        public void A_failed_deploy_changes_nothing()
        {
            using (var sb = new Sandbox())
            {
                string live = sb.Install("v1.0.0", "2024");
                string manifest = sb.Register("2024", live);
                string before = File.ReadAllText(manifest);

                // not a build at all
                string zip = MakeZip(sb.Downloads, "v1.1.0", new[] { "2024" }, withBin: false);
                RuntimeError ex = Assert.Throws<RuntimeError>(() => Updater.DeployZip(zip));
                Assert.StartsWith("Install failed:\n\n", ex.Message);
                Assert.EndsWith("\n\nNothing was changed.", ex.Message);
                Assert.Equal(before, File.ReadAllText(manifest));
                Assert.Equal(new[] { live }, Directory.GetDirectories(sb.Versions));
                Assert.True(File.Exists(zip));                                   // kept for another try

                // a build without its manifest template: the new folder is removed again
                zip = MakeZip(sb.Downloads, "v1.1.0", new[] { "2024" }, withTemplate: false);
                Assert.Throws<RuntimeError>(() => Updater.DeployZip(zip));
                Assert.Equal(before, File.ReadAllText(manifest));
                Assert.Equal(new[] { live }, Directory.GetDirectories(sb.Versions));

                // a file that is no zip
                string junk = Path.Combine(sb.Downloads, "junk.zip");
                File.WriteAllText(junk, "not a zip");
                Assert.Throws<RuntimeError>(() => Updater.DeployZip(junk));
                Assert.Equal(new[] { live }, Directory.GetDirectories(sb.Versions));
            }
        }

        [Fact]
        public void Deploy_without_any_registered_revit_still_extracts()
        {
            using (var sb = new Sandbox())
            {
                var log = new List<string>();
                Updater.DeployResult res = Updater.DeployZip(MakeZip(sb.Downloads, "v1.1.0", new[] { "2024" }), log.Add);
                Assert.Empty(res.Years);
                Assert.True(Directory.Exists(res.Root));
                Assert.Contains(log, l => l.StartsWith("No Revit manifest", StringComparison.Ordinal));
            }
        }

        [Fact]
        public void Old_versions_are_cleaned_but_never_one_in_use()
        {
            using (var sb = new Sandbox())
            {
                string v1 = sb.Install("v1.0.0", "2024");
                string v2 = sb.Install("v1.1.0", "2024", "2026");
                string v3 = sb.Install("v1.2.0", "2024", "2026");
                string stray = Directory.CreateDirectory(Path.Combine(sb.Versions, ".__extract_20260101_000000")).FullName;
                sb.Register("2024", v3);        // this Revit runs v1.2.0 ...
                sb.Register("2026", v2);        // ... and another year still points at v1.1.0

                Assert.Equal(2, Updater.CleanOldVersions(v3));
                Assert.False(Directory.Exists(v1));
                Assert.False(Directory.Exists(stray));
                Assert.True(Directory.Exists(v2));
                Assert.True(Directory.Exists(v3));
                Assert.Equal(new[] { "2024", "2026" }, Updater.InstalledYears());

                // a copy that does not live in the versions folder (a developer build) cleans nothing
                string v0 = sb.Install("v0.9.0", "2024");
                Assert.Equal(0, Updater.CleanOldVersions(Path.Combine(sb.Config.AppData, "elsewhere", "DCForge")));
                Assert.Equal(0, Updater.CleanOldVersions(null));
                Assert.True(Directory.Exists(v0));
            }
        }

        [Fact]
        public void Find_assembly_picks_the_year_folder()
        {
            using (var sb = new Sandbox())
            {
                string root = sb.Install("v1.4.0", "2024", "2026");
                Assert.Equal(Path.Combine(root, "bin", "R2026", "DCForge.1.4.0.dll"), Updater.FindAssembly(root, "2026"));
                Assert.Null(Updater.FindAssembly(root, "2022"));
            }
        }
    }
}
