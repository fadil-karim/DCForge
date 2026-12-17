using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using DCAutomate.Core;
using DCAutomate.Handover;
using DCAutomate.Lib;
using Xunit;
using DCAccelerateLocator = DCAccelerate.Loader.Locator;
using DCForgeLocator = DCForge.Loader.Locator;
using Locator = DCAutomate.Loader.Locator;

namespace DCAutomate.Tests
{
    /// <summary>
    /// The names before this one. The product was called DCForge up to v1.2
    /// and DCAccelerate in v1.3, and a copy installed under one of those
    /// names still has that name's manifest, loader and folder. These tests
    /// hold what lets such a copy move on:
    ///
    ///   - every package carries, beside the add-in, the small assembly each
    ///     of those loaders can start (src/DCAutomate.Handover), and every
    ///     release carries the package under each former file name as well;
    ///   - a copy that came over that way keeps updating itself in the
    ///     former name's folder, the only place its loader looks;
    ///   - the repository is still found under the address it had first.
    ///
    /// Former\DCForgeLocator.cs and Former\DCAccelerateLocator.cs are the
    /// loader files exactly as they shipped (DCForge v1.0 to v1.2,
    /// DCAccelerate v1.3), compiled into these tests: what "that name's
    /// loader finds" is asked of the code the installed loaders really run.
    /// </summary>
    [Collection("config")]
    public class FormerNameTests
    {
        /// <summary>The loader a former name shipped with, asked through the file it was built from.</summary>
        private sealed class FormerLoader
        {
            public string SourceFile, AppClass, AssemblyPrefix, ProductFolder, PointerName;
            public Func<string, string, string> FindBuild;
            public Func<string, string, List<string>> Candidates;
        }

        private static FormerLoader LoaderOf(string former)
        {
            switch (former)
            {
                case "DCForge":
                    return new FormerLoader
                    {
                        SourceFile = "DCForgeLocator.cs",
                        AppClass = DCForgeLocator.AppClass,
                        AssemblyPrefix = DCForgeLocator.AssemblyPrefix,
                        ProductFolder = DCForgeLocator.ProductFolder,
                        PointerName = DCForgeLocator.PointerName,
                        FindBuild = DCForgeLocator.FindBuild,
                        Candidates = DCForgeLocator.Candidates,
                    };
                case "DCAccelerate":
                    return new FormerLoader
                    {
                        SourceFile = "DCAccelerateLocator.cs",
                        AppClass = DCAccelerateLocator.AppClass,
                        AssemblyPrefix = DCAccelerateLocator.AssemblyPrefix,
                        ProductFolder = DCAccelerateLocator.ProductFolder,
                        PointerName = DCAccelerateLocator.PointerName,
                        FindBuild = DCAccelerateLocator.FindBuild,
                        Candidates = DCAccelerateLocator.Candidates,
                    };
                default:
                    // a name added to Brand.FormerNames brings the loader file it shipped with
                    throw new ArgumentException("tests\\DCAutomate.Tests\\Former holds no loader file for " + former);
            }
        }

        /// <summary>Every former name, for the tests that hold for each of them.</summary>
        public static IEnumerable<object[]> Names()
        {
            return Brand.FormerNames.Select(f => new object[] { f.Name });
        }

        /// <summary>The names the product had before <paramref name="former"/> did.</summary>
        private static IEnumerable<Brand.Former> Before(Brand.Former former)
        {
            return Brand.FormerNames.SkipWhile(f => f != former).Skip(1);
        }

        private static string Number(string tag)
        {
            return tag.TrimStart('v');
        }

        /// <summary>One user's %APPDATA%, with room for every home.</summary>
        private sealed class Machine : IDisposable
        {
            public readonly ConfigSandbox Config = new ConfigSandbox();
            public readonly string Root, Addins, Downloads;

            public Machine()
            {
                Root = Path.Combine(Config.AppData, "DCAutomate");
                Addins = Path.Combine(Config.AppData, "Autodesk", "Revit", "Addins");
                Downloads = Directory.CreateDirectory(Path.Combine(Config.AppData, "Downloads")).FullName;
                Updater.VersionsDir = null;      // follow the sandboxed APPDATA
                Updater.AddinsRoot = null;
                Updater.RunningFrom(null);
            }

            /// <summary>%APPDATA%\&lt;former name&gt;: where a copy installed under that name lives.</summary>
            public string Home(Brand.Former former)
            {
                return Path.Combine(Config.AppData, former.InstallFolderName);
            }

            /// <summary>
            /// The last version released under a former name, as it lies in
            /// <paramref name="home"/>: &lt;Name&gt;.&lt;version&gt;.dll is the add-in
            /// itself, and beside it are the hand-overs for the names before.
            /// </summary>
            public string Shipped(Brand.Former former, string home, params string[] years)
            {
                string root = Path.Combine(home, "versions", former.LastVersion);
                Directory.CreateDirectory(Path.Combine(root, "content"));
                File.WriteAllText(Path.Combine(root, "version.txt"), former.LastVersion + "\n");
                File.WriteAllText(Path.Combine(root, "content", "ribbon.json"), "{}");
                foreach (string y in years)
                {
                    string bin = Directory.CreateDirectory(Path.Combine(root, "bin", "R" + y)).FullName;
                    File.WriteAllText(Path.Combine(bin, former.AssemblyPrefix + Number(former.LastVersion) + ".dll"), "add-in");
                    foreach (Brand.Former older in Before(former))
                        File.WriteAllText(Path.Combine(bin, older.AssemblyPrefix + Number(former.LastVersion) + ".dll"), "hand-over");
                }
                return root;
            }

            /// <summary>
            /// A DCAutomate package as installer\build.ps1 lays it out: the
            /// add-in and, beside it, the hand-over for each former name -
            /// less the names in <paramref name="without"/>.
            /// </summary>
            public string Package(string tag, string[] years, params string[] without)
            {
                string path = Path.Combine(Downloads, Updater.PackageName);
                if (File.Exists(path)) File.Delete(path);
                using (ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create))
                {
                    Action<string, string> add = (name, text) =>
                    {
                        using (var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false))) w.Write(text);
                    };
                    add("version.txt", tag + "\n");
                    add("content/ribbon.json", "{\"tab\": \"{brand}\", \"panels\": []}");
                    foreach (string y in years)
                    {
                        add("bin/R" + y + "/DCAutomate." + Number(tag) + ".dll", "add-in " + y);
                        foreach (Brand.Former former in Brand.FormerNames)
                            if (!without.Contains(former.Name))
                                add("bin/R" + y + "/" + former.AssemblyPrefix + Number(tag) + ".dll", "hand-over " + y);
                    }
                }
                return path;
            }

            /// <summary>The package unpacked as a version folder of <paramref name="home"/>, and made its current one.</summary>
            public string Unpack(string zip, string home, string folder)
            {
                string dir = Path.Combine(home, "versions", folder);
                ZipFile.ExtractToDirectory(zip, dir);
                File.WriteAllText(Path.Combine(home, "current.txt"), folder + "\r\n");
                return dir;
            }

            public void Register(string year, string addin, string loaderFolder, string loaderFile)
            {
                string dir = Directory.CreateDirectory(Path.Combine(Addins, year, loaderFolder)).FullName;
                File.WriteAllText(Path.Combine(dir, loaderFile), "loader");
                File.WriteAllText(Path.Combine(Addins, year, addin), "<RevitAddIns/>");
            }

            public void Dispose()
            {
                Updater.RunningFrom(null);
                Updater.VersionsDir = null;
                Updater.AddinsRoot = null;
                Config.Dispose();
            }
        }

        private static string Dll(string versionDir, string year, string name)
        {
            return Path.Combine(versionDir, "bin", "R" + year, name);
        }

        // ---------------------------------------------------------------
        // the names
        // ---------------------------------------------------------------

        [Fact]
        public void The_former_names_are_DCAccelerate_and_DCForge()
        {
            // newest first - installer\build.ps1 and installer\DCAutomate.iss list them the same way
            Assert.Equal(new[] { "DCAccelerate", "DCForge" }, Brand.FormerNames.Select(f => f.Name).ToArray());
            Assert.Equal(new[] { "v1.3", "v1.2" }, Brand.FormerNames.Select(f => f.LastVersion).ToArray());
            Assert.Same(Brand.FormerNames[0], Brand.FormerNamed("DCAccelerate"));
            Assert.Same(Brand.FormerNames[1], Brand.FormerNamed("dcforge"));
            Assert.Null(Brand.FormerNamed(Brand.Name));
            Assert.Null(Brand.FormerNamed(""));
            Assert.Null(Brand.FormerNamed(null));

            // what a hand-over hands over to is the add-in as DCAutomate's own loader knows it
            Assert.Equal(Locator.AssemblyPrefix, Beside.BuildPrefix);
            Assert.Equal(Locator.AppClass, Beside.BuildAppClass);
            Assert.Equal(Brand.Name + ".", Beside.BuildPrefix);

            // no loader ever takes another one's file
            var prefixes = new List<string> { Locator.AssemblyPrefix };
            prefixes.AddRange(Brand.FormerNames.Select(f => LoaderOf(f.Name).AssemblyPrefix));
            for (int i = 0; i < prefixes.Count; i++)
                for (int j = 0; j < prefixes.Count; j++)
                    Assert.False(i != j && prefixes[i].StartsWith(prefixes[j], StringComparison.OrdinalIgnoreCase),
                                 prefixes[i] + "* would also be taken for " + prefixes[j] + "*");
        }

        [Theory]
        [InlineData("DCForge", "DCForge.Framework.App", "DCForge.", "DCForge.zip", "DCForge-Setup.exe",
                    "DCForge.addin", "DCForge.Loader.dll", "dcforge_github_repo")]
        [InlineData("DCAccelerate", "DCAccelerate.Framework.App", "DCAccelerate.", "DCAccelerate.zip", "DCAccelerate-Setup.exe",
                    "DCAccelerate.addin", "DCAccelerate.Loader.dll", "dcaccelerate_github_repo")]
        public void A_former_name_goes_by_what_it_shipped_with(string name, string appClass, string prefix, string package,
                                                               string setup, string addin, string loaderFile, string repoKey)
        {
            Brand.Former former = Brand.FormerNamed(name);
            FormerLoader loader = LoaderOf(name);
            // what that name's loader asks for, in the words of the file it was built from ...
            Assert.Equal(appClass, loader.AppClass);
            Assert.Equal(prefix, loader.AssemblyPrefix);
            Assert.Equal(name, loader.ProductFolder);
            Assert.Equal("current.txt", loader.PointerName);
            // ... is what its hand-over is named after
            Assert.Equal(loader.AppClass, Beside.FormerAppClass(name));
            Assert.Equal(loader.AssemblyPrefix, Beside.FormerPrefix(name));
            Assert.Equal(loader.AppClass, former.AppClass);
            Assert.Equal(loader.AssemblyPrefix, former.AssemblyPrefix);
            Assert.Equal(loader.ProductFolder, former.InstallFolderName);
            Assert.Equal(Updater.PointerName, loader.PointerName);

            // the files a copy installed under that name has, and the release file it looks for
            Assert.Equal(package, former.PackageName);
            Assert.Equal(setup, former.SetupName);
            Assert.Equal(addin, former.AddinFileName);
            Assert.Equal(name, former.LoaderFolderName);
            Assert.Equal(loaderFile, former.LoaderFileName);
            Assert.Equal(repoKey, former.GitHubRepoKey);
            Assert.NotEqual(Updater.PackageName, former.PackageName);
            Assert.NotEqual(Updater.SetupName, former.SetupName);
            Assert.NotEqual(Updater.AddinFileName, former.AddinFileName);
        }

        [Theory]
        // SHA-256 of src/DCForge.Loader/Locator.cs in the v1.0, v1.1 and v1.2 releases
        [InlineData("DCForge", "3072f51a3d3304d9d1acd04e456caf5516374e1c0764dbd6df15ab4cc14cf071")]
        // and of src/DCAccelerate.Loader/Locator.cs in the v1.3 release
        [InlineData("DCAccelerate", "25cfb12a9d93d02beb0cbb4fffe7db32f606eb967fc8d85c8d54dfc246b6b7ea")]
        public void The_loader_file_kept_for_these_tests_is_the_one_that_shipped(string name, string shipped)
        {
            string file = LoaderOf(name).SourceFile;
            string path = Path.Combine(FrameworkCoreTests.RepoRoot(), "tests", "DCAutomate.Tests", "Former", file);
            string text = File.ReadAllText(path).Replace("\r\n", "\n");
            string actual;
            using (SHA256 sha = SHA256.Create())
                actual = string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(text)).Select(b => b.ToString("x2")));
            Assert.True(shipped == actual,
                        "Former\\" + file + " was edited (now " + actual + "). It stands for the loaders already installed: restore it.");
        }

        [Fact]
        public void There_is_one_loader_file_and_one_hand_over_for_each_former_name()
        {
            string repo = FrameworkCoreTests.RepoRoot();
            string[] names = Brand.FormerNames.Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

            string[] kept = Directory.GetFiles(Path.Combine(repo, "tests", "DCAutomate.Tests", "Former"), "*.cs")
                                     .Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert.Equal(names.Select(n => LoaderOf(n).SourceFile).ToArray(), kept);

            string project = Path.Combine(repo, "src", "DCAutomate.Handover");
            string[] built = Directory.GetDirectories(project).Where(d => File.Exists(Path.Combine(d, "App.cs")))
                                      .Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert.Equal(names, built);

            string text = File.ReadAllText(Path.Combine(project, "DCAutomate.Handover.csproj"));
            Assert.Contains("<AssemblyName>$(FormerName).$(DcaVersion)</AssemblyName>", text);
            Assert.Contains("<Compile Include=\"$(FormerName)/*.cs\" />", text);
            // the add-in keeps the name every hand-over derives from its own
            string addin = File.ReadAllText(Path.Combine(repo, "src", "DCAutomate", "DCAutomate.csproj"));
            Assert.Contains("<AssemblyName>" + Brand.Name + ".$(DcaVersion)</AssemblyName>", addin);
        }

        [Theory]
        [MemberData(nameof(Names))]
        public void The_hand_over_starts_the_build_beside_it(string name)
        {
            string dir = Path.Combine(Path.GetTempPath(), "versions", "v1.4", "bin", "R2025");
            Assert.Equal(Path.Combine(dir, "DCAutomate.1.4.dll"), Beside.BuildPath(Path.Combine(dir, name + ".1.4.dll"), name));
            Assert.Equal(Path.Combine(dir, "DCAutomate.1.10.dll"),
                         Beside.BuildPath(Path.Combine(dir, name.ToLowerInvariant() + ".1.10.dll"), name));
            // the text that name's Install Update shows in brackets: one clause, no full stop
            string reason = Beside.NotWhileRevitRuns(name);
            Assert.StartsWith(name + " is called " + Brand.Name + " ", reason);
            Assert.False(reason.EndsWith(".", StringComparison.Ordinal));

            string app = File.ReadAllText(Path.Combine(FrameworkCoreTests.RepoRoot(), "src", "DCAutomate.Handover", name, "App.cs"));
            Assert.Contains("namespace " + name + ".Framework", app);
            Assert.Contains("public sealed class App : IExternalApplication", app);
            Assert.Contains("private const string Former = \"" + name + "\";", app);
            Assert.Contains("public static string SwitchIn(UIApplication uiapp)", app);
        }

        // ---------------------------------------------------------------
        // one version folder, a loader for every name
        // ---------------------------------------------------------------

        [Fact]
        public void Each_loader_starts_its_own_file_from_the_same_package()
        {
            using (var m = new Machine())
            {
                string zip = m.Package("v1.4", new[] { "2022", "2025" });
                string own = m.Unpack(zip, m.Root, "v1.4");               // where the DCAutomate setup puts it
                Assert.Equal(Dll(own, "2025", "DCAutomate.1.4.dll"), Locator.FindBuild(m.Root, "2025"));
                Assert.Equal(Dll(own, "2022", "DCAutomate.1.4.dll"), Locator.FindBuild(m.Root, "2022"));
                Assert.Null(Locator.FindBuild(m.Root, "2024"));         // no build for that Revit

                foreach (Brand.Former former in Brand.FormerNames)
                {
                    FormerLoader loader = LoaderOf(former.Name);
                    string home = m.Home(former);
                    string there = m.Unpack(zip, home, "v1.4");           // where that name's Install Update puts it
                    string handover = former.Name + ".1.4.dll";

                    // that name's loader takes its own hand-over and nothing else in the folder
                    Assert.Equal(Dll(there, "2025", handover), loader.FindBuild(home, "2025"));
                    Assert.Equal(Dll(there, "2022", handover), loader.FindBuild(home, "2022"));
                    Assert.Null(loader.FindBuild(home, "2024"));

                    // and the hand-over finds the add-in next to itself
                    Assert.Equal(Dll(there, "2025", "DCAutomate.1.4.dll"), Beside.BuildPath(loader.FindBuild(home, "2025"), former.Name));
                    Assert.True(File.Exists(Beside.BuildPath(loader.FindBuild(home, "2025"), former.Name)));

                    // the version it came from stands by, as for any update
                    string before = m.Shipped(former, home, "2025");
                    Assert.Equal(new[] { Dll(there, "2025", handover), Dll(before, "2025", former.Name + "." + Number(former.LastVersion) + ".dll") },
                                 loader.Candidates(home, "2025"));
                }
            }
        }

        /// <summary>
        /// The longest way round: installed as DCForge, updated to v1.3 while
        /// that was called DCAccelerate, updated again. Such a copy never
        /// left DCForge's folder, and DCForge's loader still starts it.
        /// </summary>
        [Fact]
        public void A_copy_that_changed_its_name_twice_is_still_started_by_its_first_loader()
        {
            using (var m = new Machine())
            {
                Brand.Former forge = Brand.FormerNamed("DCForge"), accelerate = Brand.FormerNamed("DCAccelerate");
                string home = m.Home(forge);
                string v12 = m.Shipped(forge, home, "2025");
                string v13 = m.Shipped(accelerate, home, "2025");       // DCAccelerate.1.3.dll and, for this loader, DCForge.1.3.dll
                Assert.True(File.Exists(Dll(v13, "2025", "DCAccelerate.1.3.dll")));
                Assert.True(File.Exists(Dll(v13, "2025", "DCForge.1.3.dll")));
                string v14 = m.Unpack(m.Package("v1.4", new[] { "2025" }), home, "v1.4");

                Assert.Equal(new[] { Dll(v14, "2025", "DCForge.1.4.dll"), Dll(v13, "2025", "DCForge.1.3.dll"), Dll(v12, "2025", "DCForge.1.2.dll") },
                             LoaderOf(forge.Name).Candidates(home, "2025"));
                // v1.3's Install Update, which did the installing, asks the file under ITS name to take over the session
                Assert.True(File.Exists(Dll(v14, "2025", "DCAccelerate.1.4.dll")));
                // and the new version knows whose folder it is in
                Updater.RunningFrom(v14);
                Assert.Same(forge, Updater.InstalledAs);
                Assert.Equal(Dll(v14, "2025", "DCForge.1.4.dll"), Updater.FindStartable(v14, "2025"));
            }
        }

        [Theory]
        [MemberData(nameof(Names))]
        public void A_package_without_its_hand_over_is_nothing_to_that_name_s_loader(string name)
        {
            using (var m = new Machine())
            {
                Brand.Former former = Brand.FormerNamed(name);
                string home = m.Home(former);
                string before = m.Shipped(former, home, "2025");
                string there = m.Unpack(m.Package("v1.4", new[] { "2025" }, name), home, "v1.4");
                Assert.Equal(Brand.FormerNames.Length, Directory.GetFiles(Path.Combine(there, "bin", "R2025")).Length);
                // the pointer names v1.4, but nothing in it is that loader's to start - not the add-in, not
                // another name's hand-over: the version before goes on running
                Assert.Equal(new[] { Dll(before, "2025", name + "." + Number(former.LastVersion) + ".dll") },
                             LoaderOf(name).Candidates(home, "2025"));
            }
        }

        // ---------------------------------------------------------------
        // a copy that came over keeps updating itself where it is
        // ---------------------------------------------------------------

        [Theory]
        [MemberData(nameof(Names))]
        public void A_copy_installed_under_a_former_name_is_known_by_where_it_runs_from(string name)
        {
            using (var m = new Machine())
            {
                Brand.Former former = Brand.FormerNamed(name);
                string versions = Path.Combine(m.Home(former), "versions");
                Assert.Same(former, Updater.FormerHomeOf(Path.Combine(versions, "v1.4")));
                Assert.Same(former, Updater.FormerHomeOf(Path.Combine(versions, "v1.4") + Path.DirectorySeparatorChar));
                Assert.Same(former, Updater.FormerHomeOf(Path.Combine(versions, "v1.4_20261217_101500")));
                // Windows does not care about case
                Assert.Same(former, Updater.FormerHomeOf(Path.Combine(m.Config.AppData, name.ToLowerInvariant(), "VERSIONS", "v1.4")));

                Assert.Null(Updater.FormerHomeOf(Path.Combine(m.Root, "versions", "v1.4")));      // the DCAutomate setup's home
                Assert.Null(Updater.FormerHomeOf(versions));                                       // not a version folder
                Assert.Null(Updater.FormerHomeOf(Path.Combine(versions, "v1.4", "bin")));
                Assert.Null(Updater.FormerHomeOf(Path.Combine(m.Config.AppData, "work", name, "versions", "v1.4")));
                Assert.Null(Updater.FormerHomeOf(""));
                Assert.Null(Updater.FormerHomeOf(null));

                // and each name's folder is that name's
                foreach (Brand.Former other in Brand.FormerNames)
                    Assert.Same(other, Updater.FormerHomeOf(Path.Combine(m.Home(other), "versions", "v1.4")));
            }
        }

        [Theory]
        [MemberData(nameof(Names))]
        public void It_updates_itself_in_the_folder_its_loader_looks_in(string name)
        {
            using (var m = new Machine())
            {
                Brand.Former former = Brand.FormerNamed(name);
                Brand.Former[] others = Brand.FormerNames.Where(f => f != former).ToArray();
                string home = m.Home(former);
                string running = m.Unpack(m.Package("v1.4", new[] { "2024" }), home, "v1.4");
                Updater.RunningFrom(running);
                Assert.True(Updater.UnderFormerName);
                Assert.Same(former, Updater.InstalledAs);
                Assert.Equal(Path.Combine(home, "versions"), Updater.VersionsDir);
                Assert.Equal(Path.Combine(home, "current.txt"), Updater.PointerPath);
                Assert.Equal("v1.4", Updater.CurrentFolder());

                // "registered" asks for the loader that starts THIS copy
                Assert.False(Updater.IsRegistered("2024"));
                m.Register("2024", Updater.AddinFileName, Updater.LoaderFolderName, Updater.LoaderFileName);
                foreach (Brand.Former other in others)
                    m.Register("2024", other.AddinFileName, other.LoaderFolderName, other.LoaderFileName);
                Assert.False(Updater.IsRegistered("2024"));
                m.Register("2024", former.AddinFileName, former.LoaderFolderName, former.LoaderFileName);
                Assert.True(Updater.IsRegistered("2024"));

                Updater.DeployResult res = Updater.DeployZip(m.Package("v1.5", new[] { "2024" }), null, "2024");
                Assert.Equal("v1.5", res.Version);
                Assert.Equal(Path.Combine(home, "versions", "v1.5"), res.Root);
                Assert.Equal("v1.5\r\n", File.ReadAllText(Path.Combine(home, "current.txt")));
                // no other home was started on the side
                Assert.False(Directory.Exists(m.Root));
                foreach (Brand.Former other in others)
                    Assert.False(Directory.Exists(m.Home(other)));

                // what that name's loader starts next, and what the running session switches to
                Assert.Equal(Dll(res.Root, "2024", name + ".1.5.dll"), LoaderOf(name).FindBuild(home, "2024"));
                Assert.Equal(Dll(res.Root, "2024", name + ".1.5.dll"), Updater.FindStartable(res.Root, "2024"));
                Assert.Equal(Dll(res.Root, "2024", "DCAutomate.1.5.dll"), Updater.FindAssembly(res.Root, "2024"));

                // the version it ran before goes at the next start, like any other
                Assert.Equal(1, Updater.CleanOldVersions(res.Root));
                Assert.False(Directory.Exists(running));
            }
        }

        [Fact]
        public void A_copy_installed_by_the_DCAutomate_setup_is_untouched_by_all_this()
        {
            using (var m = new Machine())
            {
                string running = m.Unpack(m.Package("v1.4", new[] { "2024" }), m.Root, "v1.4");
                foreach (Brand.Former former in Brand.FormerNames)      // left over from before the move
                    m.Shipped(former, m.Home(former), "2024");
                Updater.RunningFrom(running);
                Assert.False(Updater.UnderFormerName);
                Assert.Null(Updater.InstalledAs);
                Assert.Equal(Path.Combine(m.Root, "versions"), Updater.VersionsDir);
                foreach (Brand.Former former in Brand.FormerNames)
                    m.Register("2024", former.AddinFileName, former.LoaderFolderName, former.LoaderFileName);
                Assert.False(Updater.IsRegistered("2024"));
                m.Register("2024", Updater.AddinFileName, Updater.LoaderFolderName, Updater.LoaderFileName);
                Assert.True(Updater.IsRegistered("2024"));

                Updater.DeployResult res = Updater.DeployZip(m.Package("v1.5", new[] { "2024" }), null, "2024");
                Assert.Equal(Path.Combine(m.Root, "versions", "v1.5"), res.Root);
                Assert.Equal(Dll(res.Root, "2024", "DCAutomate.1.5.dll"), Updater.FindStartable(res.Root, "2024"));
                Assert.Equal(Dll(res.Root, "2024", "DCAutomate.1.5.dll"), Locator.FindBuild(m.Root, "2024"));
                // a former name's folder is not this copy's to clear out
                Updater.CleanOldVersions(res.Root);
                foreach (Brand.Former former in Brand.FormerNames)
                    Assert.True(Directory.Exists(Path.Combine(m.Home(former), "versions", former.LastVersion)));
            }
        }

        [Theory]
        [MemberData(nameof(Names))]
        public void A_package_the_installed_loader_could_not_start_is_not_installed(string name)
        {
            using (var m = new Machine())
            {
                // a copy that came over from that name, offered a package without its hand-over
                Brand.Former former = Brand.FormerNamed(name);
                string home = m.Home(former);
                string running = m.Unpack(m.Package("v1.4", new[] { "2024" }), home, "v1.4");
                Updater.RunningFrom(running);
                string zip = m.Package("v1.9", new[] { "2024" }, name);
                RuntimeError ex = Assert.Throws<RuntimeError>(() => Updater.DeployZip(zip, null, "2024"));
                Assert.Contains("installed as " + name + " ", ex.Message);
                Assert.Contains(Updater.SetupName, ex.Message);
                Assert.Contains("Nothing was changed.", ex.Message);
                Assert.Equal("v1.4", Updater.CurrentFolder());
                Assert.Equal(new[] { running }, Directory.GetDirectories(Path.Combine(home, "versions")));
                Assert.True(File.Exists(zip));                           // kept: nothing was installed from it

                // no build at all for the running Revit
                zip = m.Package("v1.9", new[] { "2026" });
                ex = Assert.Throws<RuntimeError>(() => Updater.DeployZip(zip, null, "2024"));
                Assert.Contains("no build for Revit 2024", ex.Message);
                Assert.DoesNotContain(Updater.SetupName, ex.Message);
                Assert.Equal("v1.4", Updater.CurrentFolder());

                // the same for a copy in DCAutomate's own home
                Updater.RunningFrom(null);
                ex = Assert.Throws<RuntimeError>(() => Updater.DeployZip(zip, null, "2024"));
                Assert.Contains("no build for Revit 2024", ex.Message);
                Assert.False(Directory.Exists(Path.Combine(m.Root, "versions", "v1.9")));
                Assert.Null(Updater.CurrentFolder());

                // asked without a Revit year, the package's layout alone decides - as it always did
                Updater.DeployResult res = Updater.DeployZip(zip);
                Assert.Equal(Path.Combine(m.Root, "versions", "v1.9"), res.Root);
                Assert.Equal("v1.9", Updater.CurrentFolder());
            }
        }

        // ---------------------------------------------------------------
        // the built files
        // ---------------------------------------------------------------

        /// <summary>
        /// Where a build of the add-in is on this machine, its hand-overs
        /// have to be there too and be what the loader and the Install Update
        /// of each former name expect: read from the file's metadata, nothing
        /// is loaded. tools/check.sh builds them all for every Revit year
        /// before the tests run; on a checkout with nothing built there is
        /// nothing to judge.
        /// </summary>
        [Fact]
        public void A_built_hand_over_is_what_its_former_name_expects()
        {
            string repo = FrameworkCoreTests.RepoRoot();
            string number = File.ReadAllText(Path.Combine(repo, "version.txt")).Trim().TrimStart('v', 'V');
            var problems = new List<string>();
            foreach (string yearDir in Directory.Exists(Path.Combine(repo, "src", "DCAutomate", "bin"))
                         ? Directory.GetDirectories(Path.Combine(repo, "src", "DCAutomate", "bin"), "R*")
                         : new string[0])
            {
                string year = Path.GetFileName(yearDir);
                foreach (string configDir in Directory.GetDirectories(yearDir))
                {
                    if (!File.Exists(Path.Combine(configDir, Brand.Name + "." + number + ".dll"))) continue;
                    string config = Path.GetFileName(configDir);
                    foreach (Brand.Former former in Brand.FormerNames)
                    {
                        string what = year + " " + config + ", " + former.Name + ": ";
                        string dll = Path.Combine(repo, "src", "DCAutomate.Handover", "bin", former.Name, year, config,
                                                  former.AssemblyPrefix + number + ".dll");
                        if (!File.Exists(dll))
                        {
                            problems.Add(what + "the add-in is built, this hand-over is not (" + dll + ")");
                            continue;
                        }
                        foreach (string flaw in Flaws(dll, former.Name + "." + number, former.AppClass))
                            problems.Add(what + flaw);
                    }
                }
            }
            Assert.True(problems.Count == 0, string.Join("\n", problems));
        }

        private static List<string> Flaws(string dll, string expectedName, string appClass)
        {
            var flaws = new List<string>();
            using (FileStream stream = File.OpenRead(dll))
            using (var pe = new PEReader(stream))
            {
                MetadataReader md = pe.GetMetadataReader();
                string name = md.GetString(md.GetAssemblyDefinition().Name);
                if (name != expectedName) flaws.Add("the assembly is called " + name + ", not " + expectedName);

                TypeDefinition? found = null;
                foreach (TypeDefinitionHandle handle in md.TypeDefinitions)
                {
                    TypeDefinition t = md.GetTypeDefinition(handle);
                    if (md.GetString(t.Namespace) + "." + md.GetString(t.Name) == appClass) found = t;
                }
                if (found == null)
                {
                    flaws.Add("there is no class " + appClass);
                    return flaws;
                }
                TypeDefinition app = found.Value;
                if ((app.Attributes & TypeAttributes.VisibilityMask) != TypeAttributes.Public)
                    flaws.Add(appClass + " is not public");

                bool isApplication = false;
                foreach (InterfaceImplementationHandle handle in app.GetInterfaceImplementations())
                    if (IsRevitType(md, md.GetInterfaceImplementation(handle).Interface, "IExternalApplication")) isApplication = true;
                if (!isApplication) flaws.Add(appClass + " is not a Revit IExternalApplication");

                bool creatable = false, switchIn = false;
                foreach (MethodDefinitionHandle handle in app.GetMethods())
                {
                    MethodDefinition method = md.GetMethodDefinition(handle);
                    bool isPublic = (method.Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public;
                    bool isStatic = (method.Attributes & MethodAttributes.Static) != 0;
                    BlobReader signature = md.GetBlobReader(method.Signature);
                    signature.ReadSignatureHeader();
                    int parameters = signature.ReadCompressedInteger();
                    string methodName = md.GetString(method.Name);
                    if (methodName == ".ctor" && isPublic && parameters == 0) creatable = true;
                    if (methodName == "SwitchIn" && isPublic && isStatic && parameters == 1
                        && signature.ReadSignatureTypeCode() == SignatureTypeCode.String
                        && signature.ReadSignatureTypeCode() == SignatureTypeCode.TypeHandle
                        && IsRevitType(md, signature.ReadTypeHandle(), "UIApplication"))
                        switchIn = true;
                }
                if (!creatable) flaws.Add(appClass + " has no public constructor without parameters");
                if (!switchIn) flaws.Add(appClass + " has no public static string SwitchIn(UIApplication)");
            }
            return flaws;
        }

        private static bool IsRevitType(MetadataReader md, EntityHandle handle, string name)
        {
            if (handle.Kind != HandleKind.TypeReference) return false;
            TypeReference type = md.GetTypeReference((TypeReferenceHandle)handle);
            return md.GetString(type.Namespace) == "Autodesk.Revit.UI" && md.GetString(type.Name) == name;
        }

        // ---------------------------------------------------------------
        // the repository under the addresses it had before
        // ---------------------------------------------------------------

        [Fact]
        public void The_built_in_address_falls_back_to_the_first_one()
        {
            Assert.Equal("fadil-karim/digital-construction-automation", Brand.DefaultGitHubRepo);
            Assert.Equal("fadil-karim/DCForge", Brand.FormerGitHubRepo);
            Assert.Equal(new[] { "fadil-karim/DCForge", "fadil-karim/Accelerated-Digital-Construction" }, Brand.FormerGitHubRepos);
            foreach (string before in Brand.FormerGitHubRepos)
                Assert.NotEqual(before.ToLowerInvariant(), Brand.DefaultGitHubRepo.ToLowerInvariant());

            Assert.Equal(Brand.FormerGitHubRepo, Updater.FallbackRepo(Brand.DefaultGitHubRepo));
            Assert.Equal(Brand.FormerGitHubRepo, Updater.FallbackRepo(" " + Brand.DefaultGitHubRepo.ToUpperInvariant() + " "));
            // only the built-in address: a repository somebody chose is theirs to get right
            Assert.Null(Updater.FallbackRepo("some-owner/Some-Fork"));
            Assert.Null(Updater.FallbackRepo(Brand.FormerGitHubRepo));
            Assert.Null(Updater.FallbackRepo(""));
            Assert.Null(Updater.FallbackRepo(null));

            // downloads that need no API: the built-in address first, then the same file under the first one
            string own = "https://github.com/" + Brand.DefaultGitHubRepo + "/releases/download/v1.4/DCAutomate.zip";
            string former = "https://github.com/fadil-karim/DCForge/releases/download/v1.4/DCAutomate.zip";
            Assert.Equal(new[] { own, former }, Updater.ZipCandidates(Brand.DefaultGitHubRepo, "v1.4", own));
            Assert.Equal(new[] { "https://api.example/asset/1", own, former },
                         Updater.ZipCandidates(Brand.DefaultGitHubRepo, "v1.4", "https://api.example/asset/1"));
            Assert.Equal(new[]
                         {
                             "https://github.com/" + Brand.DefaultGitHubRepo + "/releases/latest/download/DCAutomate.zip",
                             "https://github.com/fadil-karim/DCForge/releases/latest/download/DCAutomate.zip",
                         },
                         Updater.ZipCandidates(Brand.DefaultGitHubRepo, "latest release (no releases/tags found)", null));
        }

        [Fact]
        public void A_setting_saved_under_a_former_name_is_still_read()
        {
            using (new ConfigSandbox())
            {
                Assert.Equal("dcautomate_github_repo", Config.GITHUB_REPO_KEY);
                Assert.Equal(new[] { "dcaccelerate_github_repo", "dcforge_github_repo" }, Config.FORMER_GITHUB_REPO_KEYS);

                var s = new JObj();
                Assert.Null(Config.SavedGitHubRepo(s));
                foreach (string key in Config.FORMER_GITHUB_REPO_KEYS)
                {
                    s = new JObj();
                    s[key] = "https://github.com/Someone/Fork.git";
                    Config.SaveSettings(s);
                    Assert.Equal("Someone/Fork", Config.GetGitHubRepo());
                    Assert.NotNull(Config.SavedGitHubRepo(s));

                    // the key of today wins once it is set
                    s[Config.GITHUB_REPO_KEY] = "someone/other-fork";
                    Config.SaveSettings(s);
                    Assert.Equal("someone/other-fork", Config.GetGitHubRepo());
                    s[Config.GITHUB_REPO_KEY] = "";
                    Config.SaveSettings(s);
                    Assert.Equal("Someone/Fork", Config.GetGitHubRepo());
                }

                // of two former keys, the one written last counts: the newer name's
                s = new JObj();
                s["dcforge_github_repo"] = "someone/first-fork";
                s["dcaccelerate_github_repo"] = "someone/second-fork";
                Config.SaveSettings(s);
                Assert.Equal("someone/second-fork", Config.GetGitHubRepo());

                // what the settings window of each earlier version saved - the address built into it - reads as
                // the one built in today, under any key
                foreach (string key in Config.FORMER_GITHUB_REPO_KEYS.Concat(new[] { Config.GITHUB_REPO_KEY }))
                    foreach (string before in Brand.FormerGitHubRepos)
                    {
                        s = new JObj();
                        s[key] = before;
                        Config.SaveSettings(s);
                        Assert.Equal(Config.DEFAULT_GITHUB_REPO, Config.GetGitHubRepo());
                    }
                Assert.Equal(Config.DEFAULT_GITHUB_REPO, Config.NormalizeGitHubRepo("https://github.com/Fadil-Karim/dcforge.git"));
                Assert.Equal(Config.DEFAULT_GITHUB_REPO,
                             Config.NormalizeGitHubRepo("https://github.com/fadil-karim/accelerated-digital-construction"));
                // somebody else's repository of that name does not
                Assert.Equal("other-owner/DCForge", Config.NormalizeGitHubRepo("other-owner/DCForge"));
                Assert.Equal("other-owner/Accelerated-Digital-Construction",
                             Config.NormalizeGitHubRepo("other-owner/Accelerated-Digital-Construction"));
            }
        }

        // ---------------------------------------------------------------
        // what the build and the setup do about it
        // ---------------------------------------------------------------

        [Fact]
        public void Every_release_carries_the_hand_overs_and_the_package_under_each_former_name()
        {
            string repo = FrameworkCoreTests.RepoRoot();
            string list = "@(" + string.Join(", ", Brand.FormerNames.Select(f => "\"" + f.Name + "\"")) + ")";

            string build = File.ReadAllText(Path.Combine(repo, "installer", "build.ps1"));
            Assert.Contains("$formerNames = " + list, build);
            Assert.Contains("\"DCAutomate.Handover\"", build);                 // built for every year and former name ...
            Assert.Contains("\"-p:FormerName=$former\"", build);
            Assert.Contains("\"$former.$appVersion.dll\"", build);             // ... staged beside the add-in ...
            Assert.Contains("\"$former.zip\"", build);                         // ... and the package under each other name

            string check = File.ReadAllText(Path.Combine(repo, "tools", "check.sh"));
            string devInstall = File.ReadAllText(Path.Combine(repo, "tools", "dev-install.ps1"));
            string trial = File.ReadAllText(Path.Combine(repo, "installer", "trial.ps1"));
            string props = File.ReadAllText(Path.Combine(repo, "Directory.Build.props"));
            Assert.Contains("foreach ($former in " + list + ")", devInstall);
            Assert.Contains("<FormerName Condition=\"'$(FormerName)' == ''\">" + Brand.FormerNames[0].Name + "</FormerName>", props);
            foreach (Brand.Former former in Brand.FormerNames)
            {
                Assert.Contains(" src/DCAutomate.Handover:" + former.Name, check);
                Assert.Contains("Name = \"" + former.Name + "\"; Tag = \"" + former.LastVersion + "\";", trial);
            }

            string publish = File.ReadAllText(Path.Combine(repo, "tools", "publish-release.sh"));
            var files = new List<string> { Updater.SetupName, Updater.PackageName };
            files.AddRange(Brand.FormerNames.Select(f => f.PackageName));
            foreach (string file in files)
                Assert.Contains("dist/" + file, publish);
            // what it reads back from the release is those names as GitHub's list sorts them
            Assert.Contains("\"" + string.Join(", ", files.OrderBy(n => n, StringComparer.Ordinal)) + "\"", publish);

            foreach (string workflow in new[] { "build.yml", "release.yml" })
            {
                string text = File.ReadAllText(Path.Combine(repo, ".github", "workflows", workflow));
                foreach (string file in files)
                    Assert.Contains("dist/" + file, text);
                // and the way over is tried from the last setup of each former name
                foreach (Brand.Former former in Brand.FormerNames)
                {
                    Assert.Contains("gh release download " + former.LastVersion + " ", text);
                    Assert.Contains("--pattern " + former.SetupName + " ", text);
                    Assert.Contains("installer\\trial.ps1 -FormerSetup dist\\former\\" + former.SetupName, text);
                }
            }
        }

        [Fact]
        public void The_setup_takes_the_place_of_a_copy_installed_under_a_former_name()
        {
            string setup = File.ReadAllText(Path.Combine(FrameworkCoreTests.RepoRoot(), "installer", "DCAutomate.iss"));
            // the same product to Windows (one entry under Apps), in a folder of its own
            Assert.Contains("AppId={{796E7EF6-0592-498B-A9AD-FC7AF0369A89}", setup);
            Assert.Contains("DefaultDirName={userappdata}\\" + Brand.InstallFolderName, setup);
            Assert.Contains("UsePreviousAppDir=no", setup);

            // it knows every former name, in Brand's order ...
            Assert.Contains("FormerCount = " + Brand.FormerNames.Length + ";", setup);
            int at = setup.IndexOf("function FormerName(I: Integer): String;", StringComparison.Ordinal);
            Assert.True(at >= 0, "installer\\DCAutomate.iss has no FormerName function");
            foreach (Brand.Former former in Brand.FormerNames)
            {
                at = setup.IndexOf("Result := '" + former.Name + "'", at, StringComparison.Ordinal);
                Assert.True(at >= 0, "installer\\DCAutomate.iss does not name " + former.Name + " where Brand.FormerNames has it");
            }
            // ... and clears away what each left with Revit and under %APPDATA%
            Assert.Contains("DeleteFile(Dir + '\\' + Former + '.addin')", setup);
            Assert.Contains("DeleteFile(Dir + '\\' + Former + '\\' + Former + '.Loader.dll')", setup);
            Assert.Contains("Result := ExpandConstant('{userappdata}') + '\\' + FormerName(I);", setup);
            Assert.Contains("DelTree(FormerDir(I), True, True, True);", setup);
            foreach (Brand.Former former in Brand.FormerNames)
            {
                Assert.Equal(former.Name + ".addin", former.AddinFileName);
                Assert.Equal(former.Name + "\\" + former.Name + ".Loader.dll", former.LoaderFolderName + "\\" + former.LoaderFileName);
            }
        }
    }
}
