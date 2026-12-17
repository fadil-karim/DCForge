using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using DCAccelerate.Loader;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The loader Revit's manifest points at (src/DCAccelerate.Loader): which
    /// build it starts, and the handful of names it shares with the setup,
    /// the updater and the add-in. The loader stays the same from release to
    /// release, so everything it relies on is pinned here.
    /// </summary>
    public class LoaderTests
    {
        private sealed class Install : IDisposable
        {
            public readonly string Root;

            public Install()
            {
                Root = Path.Combine(Path.GetTempPath(), "dcaccelerate_loader_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path.Combine(Root, "versions"));
            }

            /// <summary>A version folder with a build for each given year; returns the folder.</summary>
            public string Add(string folder, string version, params string[] years)
            {
                string dir = Path.Combine(Root, "versions", folder);
                Directory.CreateDirectory(dir);
                foreach (string y in years)
                {
                    Directory.CreateDirectory(Path.Combine(dir, "bin", "R" + y));
                    File.WriteAllText(Path.Combine(dir, "bin", "R" + y, "DCAccelerate." + version + ".dll"), "dll");
                }
                return dir;
            }

            public void Point(string text) { File.WriteAllText(Path.Combine(Root, "current.txt"), text); }

            public void Dispose()
            {
                try { Directory.Delete(Root, true); } catch (Exception) { }
            }
        }

        private static string Dll(string dir, string year, string version)
        {
            return Path.Combine(dir, "bin", "R" + year, "DCAccelerate." + version + ".dll");
        }

        [Fact]
        public void The_pointer_decides_which_version_starts()
        {
            using (var i = new Install())
            {
                string v10 = i.Add("v1.0", "1.0", "2024", "2026");
                string v11 = i.Add("v1.1", "1.1", "2024", "2026");
                i.Point("v1.0\r\n");                                    // a downgrade: older than what is on disk
                Assert.Equal(Dll(v10, "2024", "1.0"), Locator.FindBuild(i.Root, "2024"));
                Assert.Equal(Dll(v10, "2026", "1.0"), Locator.FindBuild(i.Root, "2026"));
                i.Point("v1.1");
                Assert.Equal(Dll(v11, "2024", "1.1"), Locator.FindBuild(i.Root, "2024"));
            }
        }

        [Fact]
        public void Without_a_usable_pointer_the_newest_version_starts()
        {
            using (var i = new Install())
            {
                i.Add("v1.9", "1.9", "2024");
                string v110 = i.Add("v1.10", "1.10", "2024");           // 1.10 is newer than 1.9
                i.Add("unversioned", "0", "2024");
                i.Add(".__extract_20261216_101500", "9.9", "2024");     // a work folder is never started
                Assert.Equal(Dll(v110, "2024", "1.10"), Locator.FindBuild(i.Root, "2024"));

                // a pointer that names nothing, something missing or something outside the folder is ignored
                foreach (string bad in new[] { "", "v7.7", "..", "..\\..\\elsewhere", ".__extract_20261216_101500", "v1.9/../v1.9" })
                {
                    i.Point(bad);
                    Assert.Equal(Dll(v110, "2024", "1.10"), Locator.FindBuild(i.Root, "2024"));
                }
            }
        }

        [Fact]
        public void A_reinstalled_copy_of_the_same_version_wins_by_age()
        {
            using (var i = new Install())
            {
                string first = i.Add("v1.2", "1.2", "2024");
                string again = i.Add("v1.2_20261216_101500", "1.2", "2024");
                Directory.SetLastWriteTimeUtc(first, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
                Directory.SetLastWriteTimeUtc(again, new DateTime(2026, 12, 16, 0, 0, 0, DateTimeKind.Utc));
                Assert.Equal(Dll(again, "2024", "1.2"), Locator.FindBuild(i.Root, "2024"));
            }
        }

        [Fact]
        public void A_version_without_a_build_for_this_revit_is_passed_over()
        {
            using (var i = new Install())
            {
                string v10 = i.Add("v1.0", "1.0", "2022", "2024");
                i.Add("v1.1", "1.1", "2024");                           // dropped Revit 2022
                i.Point("v1.1");
                Assert.Equal(Dll(v10, "2022", "1.0"), Locator.FindBuild(i.Root, "2022"));
                Assert.Null(Locator.FindBuild(i.Root, "2027"));
                Assert.Null(Locator.FindBuild(i.Root, ""));
                Assert.Null(Locator.FindBuild(i.Root, null));
            }
        }

        [Fact]
        public void The_other_versions_stand_by_newest_first()
        {
            using (var i = new Install())
            {
                string v10 = i.Add("v1.0", "1.0", "2024");
                string v11 = i.Add("v1.1", "1.1", "2024");
                string v12 = i.Add("v1.2", "1.2", "2024", "2026");
                string v13 = i.Add("v1.3", "1.3", "2026");              // nothing for Revit 2024
                i.Add(".__old_v0.9_20261216_101500", "0.9", "2024");

                // the named version first; should it fail to start, the rest from the newest down
                i.Point("v1.1");
                Assert.Equal(new[] { Dll(v11, "2024", "1.1"), Dll(v12, "2024", "1.2"), Dll(v10, "2024", "1.0") },
                             Locator.Candidates(i.Root, "2024"));
                Assert.Equal(new[] { Dll(v13, "2026", "1.3"), Dll(v12, "2026", "1.2") }, Locator.Candidates(i.Root, "2026"));

                // no pointer: simply newest first, every version once
                File.Delete(Path.Combine(i.Root, "current.txt"));
                Assert.Equal(new[] { Dll(v12, "2024", "1.2"), Dll(v11, "2024", "1.1"), Dll(v10, "2024", "1.0") },
                             Locator.Candidates(i.Root, "2024"));
                Assert.Empty(Locator.Candidates(i.Root, "2022"));

                Assert.Equal("v1.2", Locator.FolderOf(Dll(v12, "2024", "1.2")));
                Assert.Equal("", Locator.FolderOf(null) ?? "");
            }
        }

        [Fact]
        public void Only_the_versioned_assembly_is_the_add_in()
        {
            using (var i = new Install())
            {
                string v17 = i.Add("v1.7", "1.7", "2024");
                string bin = Path.Combine(v17, "bin", "R2024");
                // what a later build might ship beside the add-in must never be started in its place
                foreach (string other in new[] { "DCAccelerate.Core.dll", "DCAccelerate.Zeta.dll", "DCAccelerate..dll", "DCAccelerate.dll", "DCAccelerate.1.7.dll.bak", "Other.9.9.dll" })
                    File.WriteAllText(Path.Combine(bin, other), "dll");
                Assert.Equal(Dll(v17, "2024", "1.7"), Locator.FindBuild(i.Root, "2024"));
                Assert.Equal(Dll(v17, "2024", "1.7"), Updater.FindAssembly(v17, "2024"));

                // two builds in one folder (a copy gone wrong): the higher version, by number
                File.WriteAllText(Path.Combine(bin, "DCAccelerate.1.10.dll"), "dll");
                Assert.Equal(Dll(v17, "2024", "1.10"), Locator.FindBuild(i.Root, "2024"));
                Assert.Equal(Dll(v17, "2024", "1.10"), Updater.FindAssembly(v17, "2024"));

                // a folder with companions only has no build
                string odd = i.Add("v1.8", "Core", "2024");
                Assert.Null(Locator.BuildIn(odd, "2024"));
                Assert.Null(Updater.FindAssembly(odd, "2024"));
            }
        }

        [Fact]
        public void Nothing_installed_is_no_build()
        {
            Assert.Null(Locator.FindBuild(Path.Combine(Path.GetTempPath(), "dcaccelerate_missing_" + Guid.NewGuid().ToString("N")), "2024"));
            Assert.Null(Locator.FindBuild(null, "2024"));
            using (var i = new Install())
                Assert.Null(Locator.FindBuild(i.Root, "2024"));
        }

        [Fact]
        public void Folder_names_order_by_their_leading_version()
        {
            Assert.Equal(new[] { 1, 10 }, Locator.VersionKey("v1.10"));
            Assert.Equal(new[] { 1, 10 }, Locator.VersionKey("v1.10_20261216_101500"));
            Assert.Equal(new[] { 2, 0, 3 }, Locator.VersionKey("V2.0.3"));
            Assert.Equal(new[] { 7 }, Locator.VersionKey("7."));
            Assert.Empty(Locator.VersionKey("unversioned"));
            Assert.Empty(Locator.VersionKey("v"));
            Assert.Empty(Locator.VersionKey(""));
            Assert.Empty(Locator.VersionKey(null));
            Assert.True(Locator.Compare(new[] { 1, 9 }, new[] { 1, 10 }) < 0);
            Assert.True(Locator.Compare(new[] { 1, 2 }, new[] { 1, 2, 0 }) < 0);
            Assert.True(Locator.Compare(new int[0], new[] { 0 }) < 0);
            Assert.Equal(0, Locator.Compare(new[] { 1, 2 }, new[] { 1, 2 }));
            // the same order the updater gives its version tags
            foreach (string[] pair in new[] { new[] { "v1.9", "v1.10" }, new[] { "v1.2", "v1.2.0" }, new[] { "v0.9.9", "v1.0" } })
                Assert.Equal(Math.Sign(Updater.CompareKeys(Updater.VersionKey(pair[0]), Updater.VersionKey(pair[1]))),
                             Math.Sign(Locator.Compare(Locator.VersionKey(pair[0]), Locator.VersionKey(pair[1]))));
        }

        [Fact]
        public void Loader_and_updater_share_their_names()
        {
            Assert.Equal(Updater.PointerName, Locator.PointerName);
            Assert.Equal(Brand.InstallFolderName, Locator.ProductFolder);
            Assert.Equal(Brand.Name + ".", Locator.AssemblyPrefix);
            Assert.Equal(Brand.Name + ".*.dll", Locator.AssemblyPattern);
            foreach (string name in new[] { "v1.0", "v1.0_20261216_101500", "unversioned", "", null, ".", "..", ".__old_v1", "a\\b", "a/b",
                                            "c:", "x*", "y?", "\"q\"", "<", ">", "|", "tab\t", new string('v', 200), new string('v', 201) })
                Assert.Equal(Updater.IsFolderName(name), Locator.IsFolderName(name));
        }

        [Fact]
        public void The_manifest_names_the_loader_and_the_loader_names_the_add_in()
        {
            string repo = FrameworkCoreTests.RepoRoot();
            string manifest = File.ReadAllText(Path.Combine(repo, "installer", Updater.AddinFileName));
            // Revit resolves the assembly next to the manifest, so the manifest is the same on every machine
            Assert.Contains("<Assembly>" + Updater.LoaderFolderName + "\\" + Updater.LoaderFileName + "</Assembly>", manifest);
            Assert.Contains("<FullClassName>DCAccelerate.Loader.Startup</FullClassName>", manifest);
            Assert.Contains("<AddIn Type=\"Application\">", manifest);
            Assert.Matches(new Regex(@"<AddInId>[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}</AddInId>"), manifest);

            string startup = File.ReadAllText(Path.Combine(repo, "src", "DCAccelerate.Loader", "Startup.cs"));
            Assert.Contains("namespace DCAccelerate.Loader", startup);
            Assert.Contains("public sealed class Startup : IExternalApplication", startup);
            string project = File.ReadAllText(Path.Combine(repo, "src", "DCAccelerate.Loader", "DCAccelerate.Loader.csproj"));
            Assert.Contains("<AssemblyName>" + Path.GetFileNameWithoutExtension(Updater.LoaderFileName) + "</AssemblyName>", project);

            // the one name every build of the add-in must keep
            Assert.Equal("DCAccelerate.Framework.App", Locator.AppClass);
            string app = File.ReadAllText(Path.Combine(repo, "src", "DCAccelerate", "Framework", "App.cs"));
            Assert.Contains("namespace DCAccelerate.Framework", app);
            Assert.Contains("public sealed class App : IExternalApplication", app);
        }

        /// <summary>
        /// The loader's sources and its version move together. The setup
        /// replaces an installed loader only when LoaderVersion goes up - so
        /// a changed loader under an unchanged number would leave old and
        /// new installs running different loaders that call themselves the
        /// same. And every new number costs each user one more "load this
        /// unsigned add-in?" question from Revit, so think twice.
        ///
        /// If this test fails you changed the loader: raise LoaderVersion in
        /// DCAccelerate.Loader.csproj, then update both constants below.
        /// </summary>
        [Fact]
        public void The_loader_only_changes_together_with_its_version()
        {
            const string pinnedVersion = "1.1.0";
            const string pinnedSources = "6902c37c8b9beef8f81688f4c66834a60d7b885a2582cd839eca02e8b8e42172";

            string dir = Path.Combine(FrameworkCoreTests.RepoRoot(), "src", "DCAccelerate.Loader");
            string project = File.ReadAllText(Path.Combine(dir, "DCAccelerate.Loader.csproj"));
            Assert.Contains("<LoaderVersion>" + pinnedVersion + "</LoaderVersion>", project);

            var text = new StringBuilder();
            foreach (string file in Directory.GetFiles(dir, "*.cs").OrderBy(Path.GetFileName, StringComparer.Ordinal))
                text.Append(Path.GetFileName(file)).Append('\n').Append(File.ReadAllText(file).Replace("\r\n", "\n")).Append('\n');
            string actual;
            using (SHA256 sha = SHA256.Create())
                actual = string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString())).Select(b => b.ToString("x2")));
            Assert.True(pinnedSources == actual,
                        "The loader's sources changed (now " + actual + "). Raise LoaderVersion in DCAccelerate.Loader.csproj and pin the new values here.");
        }
    }
}
