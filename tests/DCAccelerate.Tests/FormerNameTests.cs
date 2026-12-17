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
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;
using FormerLocator = DCForge.Loader.Locator;
using Handover = DCForge.Framework.Beside;
using Locator = DCAccelerate.Loader.Locator;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The name before this one. Up to v1.2 the product was called DCForge,
    /// and a copy installed under that name still has DCForge's manifest,
    /// loader and folder. These tests hold what lets such a copy move on:
    ///
    ///   - every package carries, beside the add-in, the small assembly
    ///     DCForge's loader can start (src/DCAccelerate.Handover), and every
    ///     release carries the package under DCForge's file name as well;
    ///   - a copy that came over that way keeps updating itself in DCForge's
    ///     folder, the only place its loader looks;
    ///   - the repository is still found under the address it had before.
    ///
    /// Former\DCForgeLocator.cs is the loader file exactly as it shipped in
    /// DCForge v1.0 to v1.2, compiled into these tests: what "DCForge's
    /// loader finds" is asked of the code the installed loaders really run.
    /// </summary>
    [Collection("config")]
    public class FormerNameTests
    {
        /// <summary>One user's %APPDATA%, with room for both homes.</summary>
        private sealed class Machine : IDisposable
        {
            public readonly ConfigSandbox Config = new ConfigSandbox();
            public readonly string FormerRoot, Root, Addins, Downloads;

            public Machine()
            {
                FormerRoot = Path.Combine(Config.AppData, "DCForge");
                Root = Path.Combine(Config.AppData, "DCAccelerate");
                Addins = Path.Combine(Config.AppData, "Autodesk", "Revit", "Addins");
                Downloads = Directory.CreateDirectory(Path.Combine(Config.AppData, "Downloads")).FullName;
                Updater.VersionsDir = null;      // follow the sandboxed APPDATA
                Updater.AddinsRoot = null;
                Updater.RunningFrom(null);
            }

            /// <summary>A version as DCForge installed it: DCForge.&lt;version&gt;.dll is the add-in itself.</summary>
            public string InstallDCForge(string tag, params string[] years)
            {
                string root = Path.Combine(FormerRoot, "versions", tag);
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

            /// <summary>
            /// A DCAccelerate package as installer\build.ps1 lays it out: the
            /// add-in and, beside it, the hand-over under DCForge's name.
            /// </summary>
            public string Package(string tag, string[] years, bool handover = true)
            {
                string path = Path.Combine(Downloads, Updater.PackageName);
                if (File.Exists(path)) File.Delete(path);
                string number = tag.TrimStart('v');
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
                        add("bin/R" + y + "/DCAccelerate." + number + ".dll", "add-in " + y);
                        if (handover) add("bin/R" + y + "/DCForge." + number + ".dll", "hand-over " + y);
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
        public void The_former_names_are_the_ones_DCForge_shipped_with()
        {
            // what DCForge's loader asks for, in the words of the file it was built from ...
            Assert.Equal("DCForge.Framework.App", FormerLocator.AppClass);
            Assert.Equal("DCForge.", FormerLocator.AssemblyPrefix);
            Assert.Equal("DCForge", FormerLocator.ProductFolder);
            Assert.Equal("current.txt", FormerLocator.PointerName);
            // ... is what the hand-over is named after
            Assert.Equal(FormerLocator.AppClass, Handover.FormerAppClass);
            Assert.Equal(FormerLocator.AssemblyPrefix, Handover.FormerPrefix);
            Assert.Equal(Brand.FormerName + ".", Handover.FormerPrefix);
            Assert.Equal(FormerLocator.ProductFolder, Brand.FormerInstallFolderName);
            Assert.Equal(FormerLocator.PointerName, Updater.PointerName);

            // what it hands over to is the add-in as DCAccelerate's own loader knows it
            Assert.Equal(Locator.AssemblyPrefix, Handover.BuildPrefix);
            Assert.Equal(Locator.AppClass, Handover.BuildAppClass);
            Assert.Equal(Brand.Name + ".", Handover.BuildPrefix);

            // the two loaders never take each other's file
            Assert.NotEqual(Locator.AssemblyPrefix, FormerLocator.AssemblyPrefix);
            Assert.False(Locator.AssemblyPrefix.StartsWith(FormerLocator.AssemblyPrefix, StringComparison.OrdinalIgnoreCase));
            Assert.False(FormerLocator.AssemblyPrefix.StartsWith(Locator.AssemblyPrefix, StringComparison.OrdinalIgnoreCase));

            // the files a copy installed as DCForge has, and the release file it looks for
            Assert.Equal("DCForge.zip", Updater.FormerPackageName);
            Assert.Equal("DCForge.addin", Updater.FormerAddinFileName);
            Assert.Equal("DCForge", Updater.FormerLoaderFolderName);
            Assert.Equal("DCForge.Loader.dll", Updater.FormerLoaderFileName);
            Assert.NotEqual(Updater.PackageName, Updater.FormerPackageName);
        }

        [Fact]
        public void The_loader_file_kept_for_these_tests_is_the_one_that_shipped()
        {
            // SHA-256 of src/DCForge.Loader/Locator.cs in the v1.0, v1.1 and v1.2 releases
            const string shipped = "3072f51a3d3304d9d1acd04e456caf5516374e1c0764dbd6df15ab4cc14cf071";
            string path = Path.Combine(FrameworkCoreTests.RepoRoot(), "tests", "DCAccelerate.Tests", "Former", "DCForgeLocator.cs");
            string text = File.ReadAllText(path).Replace("\r\n", "\n");
            string actual;
            using (SHA256 sha = SHA256.Create())
                actual = string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(text)).Select(b => b.ToString("x2")));
            Assert.True(shipped == actual,
                        "Former\\DCForgeLocator.cs was edited (now " + actual + "). It stands for the loaders already installed: restore it.");
        }

        [Fact]
        public void The_hand_over_starts_the_build_beside_it()
        {
            string dir = Path.Combine(Path.GetTempPath(), "versions", "v1.3", "bin", "R2025");
            Assert.Equal(Path.Combine(dir, "DCAccelerate.1.3.dll"), Handover.BuildPath(Path.Combine(dir, "DCForge.1.3.dll")));
            Assert.Equal(Path.Combine(dir, "DCAccelerate.1.10.dll"), Handover.BuildPath(Path.Combine(dir, "dcforge.1.10.dll")));
            // the text DCForge's Install Update shows in brackets: one clause, no full stop
            Assert.False(Handover.NotWhileRevitRuns.EndsWith(".", StringComparison.Ordinal));
            Assert.Contains(Brand.Name, Handover.NotWhileRevitRuns);

            string repo = FrameworkCoreTests.RepoRoot();
            string app = File.ReadAllText(Path.Combine(repo, "src", "DCAccelerate.Handover", "App.cs"));
            Assert.Contains("namespace DCForge.Framework", app);
            Assert.Contains("public sealed class App : IExternalApplication", app);
            Assert.Contains("public static string SwitchIn(UIApplication uiapp)", app);
            string project = File.ReadAllText(Path.Combine(repo, "src", "DCAccelerate.Handover", "DCAccelerate.Handover.csproj"));
            Assert.Contains("<AssemblyName>" + Brand.FormerName + ".$(DcaVersion)</AssemblyName>", project);
            // the add-in keeps the name the hand-over derives from its own
            string addin = File.ReadAllText(Path.Combine(repo, "src", "DCAccelerate", "DCAccelerate.csproj"));
            Assert.Contains("<AssemblyName>" + Brand.Name + ".$(DcaVersion)</AssemblyName>", addin);
        }

        // ---------------------------------------------------------------
        // one version folder, two loaders
        // ---------------------------------------------------------------

        [Fact]
        public void Each_loader_starts_its_own_file_from_the_same_package()
        {
            using (var m = new Machine())
            {
                string zip = m.Package("v1.3", new[] { "2022", "2025" });
                string former = m.Unpack(zip, m.FormerRoot, "v1.3");      // where DCForge's Install Update puts it
                string own = m.Unpack(zip, m.Root, "v1.3");               // where the DCAccelerate setup puts it

                // DCForge's loader takes the hand-over, DCAccelerate's the add-in itself
                Assert.Equal(Dll(former, "2025", "DCForge.1.3.dll"), FormerLocator.FindBuild(m.FormerRoot, "2025"));
                Assert.Equal(Dll(former, "2022", "DCForge.1.3.dll"), FormerLocator.FindBuild(m.FormerRoot, "2022"));
                Assert.Equal(Dll(own, "2025", "DCAccelerate.1.3.dll"), Locator.FindBuild(m.Root, "2025"));
                Assert.Equal(Dll(own, "2022", "DCAccelerate.1.3.dll"), Locator.FindBuild(m.Root, "2022"));
                Assert.Null(FormerLocator.FindBuild(m.FormerRoot, "2024"));     // no build for that Revit
                Assert.Null(Locator.FindBuild(m.Root, "2024"));

                // and the hand-over finds the add-in next to itself
                Assert.Equal(Dll(former, "2025", "DCAccelerate.1.3.dll"),
                             Handover.BuildPath(FormerLocator.FindBuild(m.FormerRoot, "2025")));
                Assert.True(File.Exists(Handover.BuildPath(FormerLocator.FindBuild(m.FormerRoot, "2025"))));

                // the DCForge version it came from stands by, as for any update
                string v12 = m.InstallDCForge("v1.2", "2025");
                Assert.Equal(new[] { Dll(former, "2025", "DCForge.1.3.dll"), Dll(v12, "2025", "DCForge.1.2.dll") },
                             FormerLocator.Candidates(m.FormerRoot, "2025"));
            }
        }

        [Fact]
        public void A_package_without_the_hand_over_is_nothing_to_DCForge_s_loader()
        {
            using (var m = new Machine())
            {
                string v12 = m.InstallDCForge("v1.2", "2025");
                m.Unpack(m.Package("v1.3", new[] { "2025" }, handover: false), m.FormerRoot, "v1.3");
                // the pointer names v1.3, but there is nothing in it that loader starts: v1.2 goes on running
                Assert.Equal(new[] { Dll(v12, "2025", "DCForge.1.2.dll") }, FormerLocator.Candidates(m.FormerRoot, "2025"));
            }
        }

        // ---------------------------------------------------------------
        // a copy that came over keeps updating itself where it is
        // ---------------------------------------------------------------

        [Fact]
        public void A_copy_installed_as_DCForge_is_known_by_where_it_runs_from()
        {
            using (var m = new Machine())
            {
                string versions = Path.Combine(m.FormerRoot, "versions");
                Assert.True(Updater.LivesUnderFormerName(Path.Combine(versions, "v1.3")));
                Assert.True(Updater.LivesUnderFormerName(Path.Combine(versions, "v1.3") + Path.DirectorySeparatorChar));
                Assert.True(Updater.LivesUnderFormerName(Path.Combine(versions, "v1.3_20261217_101500")));
                // Windows does not care about case
                Assert.True(Updater.LivesUnderFormerName(Path.Combine(m.Config.AppData, "dcforge", "VERSIONS", "v1.3")));

                Assert.False(Updater.LivesUnderFormerName(Path.Combine(m.Root, "versions", "v1.3")));      // the DCAccelerate setup's home
                Assert.False(Updater.LivesUnderFormerName(versions));                                       // not a version folder
                Assert.False(Updater.LivesUnderFormerName(Path.Combine(versions, "v1.3", "bin")));
                Assert.False(Updater.LivesUnderFormerName(Path.Combine(m.Config.AppData, "work", "DCForge", "versions", "v1.3")));
                Assert.False(Updater.LivesUnderFormerName(""));
                Assert.False(Updater.LivesUnderFormerName(null));
            }
        }

        [Fact]
        public void It_updates_itself_in_the_folder_its_loader_looks_in()
        {
            using (var m = new Machine())
            {
                string running = m.Unpack(m.Package("v1.3", new[] { "2024" }), m.FormerRoot, "v1.3");
                Updater.RunningFrom(running);
                Assert.True(Updater.UnderFormerName);
                Assert.Equal(Path.Combine(m.FormerRoot, "versions"), Updater.VersionsDir);
                Assert.Equal(Path.Combine(m.FormerRoot, "current.txt"), Updater.PointerPath);
                Assert.Equal("v1.3", Updater.CurrentFolder());

                // "registered" asks for the loader that starts THIS copy
                Assert.False(Updater.IsRegistered("2024"));
                m.Register("2024", Updater.AddinFileName, Updater.LoaderFolderName, Updater.LoaderFileName);
                Assert.False(Updater.IsRegistered("2024"));
                m.Register("2024", Updater.FormerAddinFileName, Updater.FormerLoaderFolderName, Updater.FormerLoaderFileName);
                Assert.True(Updater.IsRegistered("2024"));

                Updater.DeployResult res = Updater.DeployZip(m.Package("v1.4", new[] { "2024" }), null, "2024");
                Assert.Equal("v1.4", res.Version);
                Assert.Equal(Path.Combine(m.FormerRoot, "versions", "v1.4"), res.Root);
                Assert.Equal("v1.4\r\n", File.ReadAllText(Path.Combine(m.FormerRoot, "current.txt")));
                Assert.False(Directory.Exists(m.Root));                 // DCAccelerate's own home was not started on the side

                // what DCForge's loader starts next, and what the running session switches to
                Assert.Equal(Dll(res.Root, "2024", "DCForge.1.4.dll"), FormerLocator.FindBuild(m.FormerRoot, "2024"));
                Assert.Equal(Dll(res.Root, "2024", "DCForge.1.4.dll"), Updater.FindStartable(res.Root, "2024"));
                Assert.Equal(Dll(res.Root, "2024", "DCAccelerate.1.4.dll"), Updater.FindAssembly(res.Root, "2024"));

                // the version it ran before goes at the next start, like any other
                Assert.Equal(1, Updater.CleanOldVersions(res.Root));
                Assert.False(Directory.Exists(running));
            }
        }

        [Fact]
        public void A_copy_installed_by_the_DCAccelerate_setup_is_untouched_by_all_this()
        {
            using (var m = new Machine())
            {
                string running = m.Unpack(m.Package("v1.3", new[] { "2024" }), m.Root, "v1.3");
                m.InstallDCForge("v1.2", "2024");                       // left over from before the move
                Updater.RunningFrom(running);
                Assert.False(Updater.UnderFormerName);
                Assert.Equal(Path.Combine(m.Root, "versions"), Updater.VersionsDir);
                m.Register("2024", Updater.FormerAddinFileName, Updater.FormerLoaderFolderName, Updater.FormerLoaderFileName);
                Assert.False(Updater.IsRegistered("2024"));
                m.Register("2024", Updater.AddinFileName, Updater.LoaderFolderName, Updater.LoaderFileName);
                Assert.True(Updater.IsRegistered("2024"));

                Updater.DeployResult res = Updater.DeployZip(m.Package("v1.4", new[] { "2024" }), null, "2024");
                Assert.Equal(Path.Combine(m.Root, "versions", "v1.4"), res.Root);
                Assert.Equal(Dll(res.Root, "2024", "DCAccelerate.1.4.dll"), Updater.FindStartable(res.Root, "2024"));
                Assert.Equal(Dll(res.Root, "2024", "DCAccelerate.1.4.dll"), Locator.FindBuild(m.Root, "2024"));
                // DCForge's folder is not this copy's to clear out
                Updater.CleanOldVersions(res.Root);
                Assert.True(Directory.Exists(Path.Combine(m.FormerRoot, "versions", "v1.2")));
            }
        }

        [Fact]
        public void A_package_the_installed_loader_could_not_start_is_not_installed()
        {
            using (var m = new Machine())
            {
                // a copy that came over from DCForge, offered a package without the hand-over
                string running = m.Unpack(m.Package("v1.3", new[] { "2024" }), m.FormerRoot, "v1.3");
                Updater.RunningFrom(running);
                string zip = m.Package("v1.9", new[] { "2024" }, handover: false);
                RuntimeError ex = Assert.Throws<RuntimeError>(() => Updater.DeployZip(zip, null, "2024"));
                Assert.Contains("installed as DCForge", ex.Message);
                Assert.Contains(Updater.SetupName, ex.Message);
                Assert.Contains("Nothing was changed.", ex.Message);
                Assert.Equal("v1.3", Updater.CurrentFolder());
                Assert.Equal(new[] { running }, Directory.GetDirectories(Path.Combine(m.FormerRoot, "versions")));
                Assert.True(File.Exists(zip));                           // kept: nothing was installed from it

                // no build at all for the running Revit
                zip = m.Package("v1.9", new[] { "2026" });
                ex = Assert.Throws<RuntimeError>(() => Updater.DeployZip(zip, null, "2024"));
                Assert.Contains("no build for Revit 2024", ex.Message);
                Assert.DoesNotContain(Updater.SetupName, ex.Message);
                Assert.Equal("v1.3", Updater.CurrentFolder());

                // the same for a copy in DCAccelerate's own home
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
        // the built file
        // ---------------------------------------------------------------

        /// <summary>
        /// Where a build of the add-in is on this machine, its hand-over has
        /// to be there too and be what DCForge's loader and Install Update
        /// expect: read from the file's metadata, nothing is loaded.
        /// tools/check.sh builds both for every Revit year before the tests
        /// run; on a checkout with nothing built there is nothing to judge.
        /// </summary>
        [Fact]
        public void A_built_hand_over_is_what_DCForge_expects()
        {
            string repo = FrameworkCoreTests.RepoRoot();
            string number = File.ReadAllText(Path.Combine(repo, "version.txt")).Trim().TrimStart('v', 'V');
            var problems = new List<string>();
            foreach (string yearDir in Directory.Exists(Path.Combine(repo, "src", "DCAccelerate", "bin"))
                         ? Directory.GetDirectories(Path.Combine(repo, "src", "DCAccelerate", "bin"), "R*")
                         : new string[0])
            {
                string year = Path.GetFileName(yearDir);
                foreach (string configDir in Directory.GetDirectories(yearDir))
                {
                    if (!File.Exists(Path.Combine(configDir, Brand.Name + "." + number + ".dll"))) continue;
                    string config = Path.GetFileName(configDir);
                    string dll = Path.Combine(repo, "src", "DCAccelerate.Handover", "bin", year, config, Brand.FormerName + "." + number + ".dll");
                    if (!File.Exists(dll))
                    {
                        problems.Add(year + " " + config + ": the add-in is built, its hand-over is not (" + dll + ")");
                        continue;
                    }
                    foreach (string flaw in Flaws(dll, Brand.FormerName + "." + number))
                        problems.Add(year + " " + config + ": " + flaw);
                }
            }
            Assert.True(problems.Count == 0, string.Join("\n", problems));
        }

        private static List<string> Flaws(string dll, string expectedName)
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
                    if (md.GetString(t.Namespace) + "." + md.GetString(t.Name) == Handover.FormerAppClass) found = t;
                }
                if (found == null)
                {
                    flaws.Add("there is no class " + Handover.FormerAppClass);
                    return flaws;
                }
                TypeDefinition app = found.Value;
                if ((app.Attributes & TypeAttributes.VisibilityMask) != TypeAttributes.Public)
                    flaws.Add(Handover.FormerAppClass + " is not public");

                bool isApplication = false;
                foreach (InterfaceImplementationHandle handle in app.GetInterfaceImplementations())
                    if (IsRevitType(md, md.GetInterfaceImplementation(handle).Interface, "IExternalApplication")) isApplication = true;
                if (!isApplication) flaws.Add(Handover.FormerAppClass + " is not a Revit IExternalApplication");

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
                if (!creatable) flaws.Add(Handover.FormerAppClass + " has no public constructor without parameters");
                if (!switchIn) flaws.Add(Handover.FormerAppClass + " has no public static string SwitchIn(UIApplication)");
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
        // the repository under the address it had before
        // ---------------------------------------------------------------

        [Fact]
        public void The_built_in_address_falls_back_to_the_one_before()
        {
            Assert.Equal("fadil-karim/DCForge", Brand.FormerGitHubRepo);
            Assert.NotEqual(Brand.FormerGitHubRepo.ToLowerInvariant(), Brand.DefaultGitHubRepo.ToLowerInvariant());

            Assert.Equal(Brand.FormerGitHubRepo, Updater.FallbackRepo(Brand.DefaultGitHubRepo));
            Assert.Equal(Brand.FormerGitHubRepo, Updater.FallbackRepo(" " + Brand.DefaultGitHubRepo.ToUpperInvariant() + " "));
            // only the built-in address: a repository somebody chose is theirs to get right
            Assert.Null(Updater.FallbackRepo("some-owner/Some-Fork"));
            Assert.Null(Updater.FallbackRepo(Brand.FormerGitHubRepo));
            Assert.Null(Updater.FallbackRepo(""));
            Assert.Null(Updater.FallbackRepo(null));

            // downloads that need no API: the built-in address first, then the same file under the former one
            string own = "https://github.com/" + Brand.DefaultGitHubRepo + "/releases/download/v1.3/DCAccelerate.zip";
            string former = "https://github.com/fadil-karim/DCForge/releases/download/v1.3/DCAccelerate.zip";
            Assert.Equal(new[] { own, former }, Updater.ZipCandidates(Brand.DefaultGitHubRepo, "v1.3", own));
            Assert.Equal(new[] { "https://api.example/asset/1", own, former },
                         Updater.ZipCandidates(Brand.DefaultGitHubRepo, "v1.3", "https://api.example/asset/1"));
            Assert.Equal(new[]
                         {
                             "https://github.com/" + Brand.DefaultGitHubRepo + "/releases/latest/download/DCAccelerate.zip",
                             "https://github.com/fadil-karim/DCForge/releases/latest/download/DCAccelerate.zip",
                         },
                         Updater.ZipCandidates(Brand.DefaultGitHubRepo, "latest release (no releases/tags found)", null));
        }

        [Fact]
        public void A_setting_saved_under_the_former_name_is_still_read()
        {
            using (new ConfigSandbox())
            {
                Assert.Equal("dcaccelerate_github_repo", Config.GITHUB_REPO_KEY);
                Assert.Equal("dcforge_github_repo", Config.FORMER_GITHUB_REPO_KEY);

                var s = new JObj();
                Assert.Null(Config.SavedGitHubRepo(s));
                s[Config.FORMER_GITHUB_REPO_KEY] = "https://github.com/Someone/Fork.git";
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

                // this repository's own former address reads as the built-in one, under either key
                s = new JObj();
                s[Config.FORMER_GITHUB_REPO_KEY] = "fadil-karim/DCForge";
                Config.SaveSettings(s);
                Assert.Equal(Config.DEFAULT_GITHUB_REPO, Config.GetGitHubRepo());
                Assert.Equal(Config.DEFAULT_GITHUB_REPO, Config.NormalizeGitHubRepo("https://github.com/Fadil-Karim/dcforge.git"));
                // somebody else's repository of that name does not
                Assert.Equal("other-owner/DCForge", Config.NormalizeGitHubRepo("other-owner/DCForge"));
            }
        }

        // ---------------------------------------------------------------
        // what the build and the setup do about it
        // ---------------------------------------------------------------

        [Fact]
        public void Every_release_carries_the_hand_over_and_the_package_under_its_former_name()
        {
            string repo = FrameworkCoreTests.RepoRoot();
            string build = File.ReadAllText(Path.Combine(repo, "installer", "build.ps1"));
            Assert.Contains("\"DCAccelerate.Handover\"", build);                          // built for every year ...
            Assert.Contains("\"" + Brand.FormerName + ".$appVersion.dll\"", build);     // ... and staged beside the add-in
            Assert.Contains("\"" + Updater.FormerPackageName + "\"", build);            // the package's second name

            string check = File.ReadAllText(Path.Combine(repo, "tools", "check.sh"));
            Assert.Contains("src/DCAccelerate.Handover", check);

            string publish = File.ReadAllText(Path.Combine(repo, "tools", "publish-release.sh"));
            Assert.Contains("dist/" + Updater.SetupName, publish);
            Assert.Contains("dist/" + Updater.PackageName, publish);
            Assert.Contains("dist/" + Updater.FormerPackageName, publish);
            // what it reads back from the release is the three names as GitHub's list sorts them
            string[] names = { Updater.SetupName, Updater.PackageName, Updater.FormerPackageName };
            Array.Sort(names, StringComparer.Ordinal);
            Assert.Contains("\"" + string.Join(", ", names) + "\"", publish);

            foreach (string workflow in new[] { "build.yml", "release.yml" })
            {
                string text = File.ReadAllText(Path.Combine(repo, ".github", "workflows", workflow));
                Assert.Contains("dist/" + Updater.SetupName, text);
                Assert.Contains("dist/" + Updater.PackageName, text);
                Assert.Contains("dist/" + Updater.FormerPackageName, text);
            }
        }

        [Fact]
        public void The_setup_takes_the_place_of_a_copy_installed_as_DCForge()
        {
            string setup = File.ReadAllText(Path.Combine(FrameworkCoreTests.RepoRoot(), "installer", "DCAccelerate.iss"));
            // the same product to Windows (one entry under Apps), in a folder of its own
            Assert.Contains("AppId={{796E7EF6-0592-498B-A9AD-FC7AF0369A89}", setup);
            Assert.Contains("DefaultDirName={userappdata}\\" + Brand.InstallFolderName, setup);
            Assert.Contains("UsePreviousAppDir=no", setup);
            // and it clears away what the former name left with Revit and under %APPDATA%
            Assert.Contains("'" + Updater.FormerAddinFileName + "'", setup);
            Assert.Contains("'" + Updater.FormerLoaderFolderName + "\\" + Updater.FormerLoaderFileName + "'", setup);
            Assert.Contains("'{userappdata}\\" + Brand.FormerInstallFolderName + "'", setup);
        }
    }
}
