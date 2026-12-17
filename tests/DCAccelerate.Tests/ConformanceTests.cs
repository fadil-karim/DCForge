using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DCAccelerate.Core;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The add-in itself cannot be loaded outside Revit, so the conventions
    /// the ribbon depends on are checked against the sources: a command that
    /// is in the wrong namespace, lacks its [Transaction] attribute or is
    /// missing from the ribbon manifest would only show up as a dead button.
    /// </summary>
    public class ConformanceTests
    {
        private static string Root { get { return FrameworkCoreTests.RepoRoot(); } }

        private static RibbonManifest Manifest()
        {
            return RibbonManifest.Load(Path.Combine(Root, "content", "ribbon.json"), Brand.Name, "v0.0.0");
        }

        private static IEnumerable<string> Sources(string relDir, string pattern)
        {
            string dir = Path.Combine(Root, relDir.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(dir)) return Enumerable.Empty<string>();
            string sep = Path.DirectorySeparatorChar.ToString();
            return Directory.GetFiles(dir, pattern, SearchOption.AllDirectories)
                .Where(f => !f.Contains(sep + "obj" + sep) && !f.Contains(sep + "bin" + sep))
                .OrderBy(f => f, StringComparer.Ordinal);
        }

        private static string Rel(string path)
        {
            return path.Substring(Root.Length).TrimStart(Path.DirectorySeparatorChar).Replace(Path.DirectorySeparatorChar, '/');
        }

        [Fact]
        public void Every_command_file_follows_the_command_conventions()
        {
            RibbonManifest manifest = Manifest();
            var problems = new List<string>();
            foreach (string file in Sources("src/DCAccelerate/Commands", "*Command.cs"))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                string src = File.ReadAllText(file);
                string rel = Rel(file);
                if (!Regex.IsMatch(src, @"^namespace DCAccelerate\.Commands\b", RegexOptions.Multiline))
                    problems.Add(rel + ": not in namespace DCAccelerate.Commands");
                var decl = new Regex(@"\[Transaction\(TransactionMode\.Manual\)\]\s*(?:\[[^\]]*\]\s*)*public\s+(?:sealed\s+)?(?:partial\s+)?class\s+"
                                     + Regex.Escape(name) + @"\s*:\s*DcaCommand\b");
                if (!decl.IsMatch(src))
                    problems.Add(rel + ": needs '[Transaction(TransactionMode.Manual)] public sealed class " + name + " : DcaCommand'");
                if (!Regex.IsMatch(src, @"protected\s+override\s+void\s+Run\s*\(\s*\)"))
                    problems.Add(rel + ": needs 'protected override void Run()'");
                RibbonItemDef button = manifest.FindByClass("DCAccelerate.Commands." + name);
                if (button == null)
                {
                    problems.Add(rel + ": DCAccelerate.Commands." + name + " is not a button in content/ribbon.json");
                    continue;
                }
                string folder = Path.GetFileName(Path.GetDirectoryName(file));
                string panel = manifest.PanelOf(button).Key;
                if (folder != panel) problems.Add(rel + ": belongs in src/DCAccelerate/Commands/" + panel + "/");
            }
            Assert.True(problems.Count == 0, string.Join("\n", problems));
        }

        /// <summary>
        /// The other direction: a button in the ribbon with no command behind
        /// it. pyMEP has 61 buttons; every one of them has to be here.
        /// </summary>
        [Fact]
        public void Every_ribbon_button_has_its_command()
        {
            RibbonManifest manifest = Manifest();
            var files = new HashSet<string>(
                Sources("src/DCAccelerate/Commands", "*Command.cs").Select(f => Path.GetFileNameWithoutExtension(f)),
                StringComparer.Ordinal);
            List<RibbonItemDef> buttons = manifest.Buttons().ToList();
            Assert.Equal(61, buttons.Count);
            var missing = new List<string>();
            foreach (RibbonItemDef button in buttons)
            {
                const string prefix = "DCAccelerate.Commands.";
                if (!button.Class.StartsWith(prefix, StringComparison.Ordinal))
                {
                    missing.Add(button.Class + ": not a DCAccelerate.Commands class");
                    continue;
                }
                string name = button.Class.Substring(prefix.Length);
                if (!files.Contains(name))
                    missing.Add(button.Class + ": no src/DCAccelerate/Commands/" + manifest.PanelOf(button).Key + "/" + name + ".cs");
            }
            Assert.True(missing.Count == 0, string.Join("\n", missing));
        }

        [Fact]
        public void Every_dialog_has_its_class_and_setup_call()
        {
            var problems = new List<string>();
            foreach (string xaml in Sources("src/DCAccelerate/UI", "*.xaml"))
            {
                string name = Path.GetFileNameWithoutExtension(xaml);
                string rel = Rel(xaml);
                string markup = File.ReadAllText(xaml);
                if (!markup.Contains("x:Class=\"DCAccelerate.UI." + name + "\""))
                    problems.Add(rel + ": needs x:Class=\"DCAccelerate.UI." + name + "\"");
                string codeBehind = xaml + ".cs";
                if (!File.Exists(codeBehind))
                {
                    problems.Add(rel + ": no code-behind " + name + ".xaml.cs");
                    continue;
                }
                string code = File.ReadAllText(codeBehind);
                if (!Regex.IsMatch(code, @"^namespace DCAccelerate\.UI\b", RegexOptions.Multiline))
                    problems.Add(Rel(codeBehind) + ": not in namespace DCAccelerate.UI");
                if (!code.Contains("InitializeComponent()")) problems.Add(Rel(codeBehind) + ": never calls InitializeComponent()");
                if (!code.Contains("Wpf.Setup(this")) problems.Add(Rel(codeBehind) + ": never calls Wpf.Setup(this)");
            }
            Assert.True(problems.Count == 0, string.Join("\n", problems));
        }

        [Fact]
        public void The_pure_logic_stays_free_of_revit_and_wpf()
        {
            var problems = new List<string>();
            foreach (string file in Sources("src/DCAccelerate.Core", "*.cs"))
            {
                string src = File.ReadAllText(file);
                if (Regex.IsMatch(src, @"^\s*using\s+(?:\w+\s*=\s*)?(?:Autodesk\.|System\.Windows\b|DCAccelerate\.Framework\b|DCAccelerate\.UI\b)", RegexOptions.Multiline))
                    problems.Add(Rel(file) + ": the Core project must not use Revit, WPF or the add-in framework");
            }
            Assert.True(problems.Count == 0, string.Join("\n", problems));
        }

        [Fact]
        public void Sources_hold_no_invisible_characters()
        {
            // zero-width and private-use characters, a stray BOM in the middle of a
            // file, soft hyphens: invisible in an editor and a diff, fatal in a
            // string comparison. Write them as backslash-u escapes instead.
            var problems = new List<string>();
            var files = Sources("src", "*.cs").Concat(Sources("src", "*.xaml")).Concat(Sources("tests", "*.cs"));
            foreach (string file in files)
            {
                string text = File.ReadAllText(file);
                for (int i = 0; i < text.Length; i++)
                {
                    int c = text[i];
                    bool bad = (c >= 0x200B && c <= 0x200F) || (c >= 0x202A && c <= 0x202E) || (c >= 0x2060 && c <= 0x2064)
                               || c == 0x00AD || c == 0x2028 || c == 0x2029 || (c >= 0xE000 && c <= 0xF8FF)
                               || (c == 0xFEFF && i > 0) || (c < 0x20 && c != 0x09 && c != 0x0D && c != 0x0A);
                    if (!bad) continue;
                    int line = text.Take(i).Count(ch => ch == '\n') + 1;
                    problems.Add(Py.Fmt("{}:{}: U+{:04X}", Rel(file), line, c));
                    break;
                }
            }
            Assert.True(problems.Count == 0, string.Join("\n", problems));
        }

        [Fact]
        public void Command_classes_are_unique_and_well_named()
        {
            RibbonManifest manifest = Manifest();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (RibbonItemDef b in manifest.Buttons())
            {
                Assert.Matches(@"^DCAccelerate\.Commands\.[A-Z][A-Za-z0-9]*Command$", b.Class);
                Assert.True(seen.Add(b.Class), "two buttons share " + b.Class);
            }
            Assert.Equal(61, seen.Count);
        }
    }
}
