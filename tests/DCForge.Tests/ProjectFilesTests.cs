using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DCForge.Core;
using DCForge.Lib;
using Xunit;

namespace DCForge.Tests
{
    /// <summary>
    /// The per-project file store. Port of tests/test_project_files.py
    /// (class ProjectFiles), one test per Python test, followed by checks
    /// the Python suite does not have: the registry layout, the files a
    /// second slot still needs, and what a hand-damaged registry does.
    /// Every test works in a folder of its own under a sandboxed APPDATA.
    /// </summary>
    [Collection("config")]
    public class ProjectFilesTests : IDisposable
    {
        private readonly ConfigSandbox _sb;
        private readonly string tmp;
        private readonly string @base;
        private readonly string src;

        public ProjectFilesTests()
        {
            _sb = new ConfigSandbox();
            tmp = Directory.CreateDirectory(Path.Combine(_sb.AppData, "tmp")).FullName;
            @base = Path.Combine(tmp, "project_files");
            src = Path.Combine(tmp, "HEL18 utilities.xml");
            File.WriteAllText(src, "<LandXML/>");
        }

        public void Dispose()
        {
            _sb.Dispose();
        }

        private string RegistryFile { get { return Path.Combine(@base, ProjectFiles.REGISTRY); } }

        private void WriteRegistry(string json)
        {
            ProjectFiles.EnsureDir(@base);
            File.WriteAllText(RegistryFile, json);
        }

        // ---------------------------------------------------------------
        // tests/test_project_files.py :: ProjectFiles
        // ---------------------------------------------------------------

        [Fact]
        public void test_store_and_resolve()
        {
            string dest = ProjectFiles.StoreFile(@base, "dashboard_data", src);
            Assert.True(File.Exists(dest));
            Assert.Equal(dest, ProjectFiles.SlotFile(@base, "dashboard_data"));
            // the original stays where it was
            Assert.True(File.Exists(src));
        }

        [Fact]
        public void test_empty_slot_is_none()
        {
            Assert.Null(ProjectFiles.SlotFile(@base, "dashboard_data"));
            var rows = ProjectFiles.ListEntries(@base);
            Assert.Equal("dashboard_data", rows[0].slot);
            Assert.Null(rows[0].name);
        }

        [Fact]
        public void test_replace_deletes_the_old_copy()
        {
            ProjectFiles.StoreFile(@base, "dashboard_data", src);
            string src2 = Path.Combine(tmp, "newer.xml");
            File.WriteAllText(src2, "<LandXML v2/>");
            string dest2 = ProjectFiles.StoreFile(@base, "dashboard_data", src2);
            Assert.Equal(dest2, ProjectFiles.SlotFile(@base, "dashboard_data"));
            Assert.False(File.Exists(Path.Combine(@base, "HEL18 utilities.xml")));
        }

        [Fact]
        public void test_remove_slot_deletes_copy()
        {
            string dest = ProjectFiles.StoreFile(@base, "dashboard_data", src);
            Assert.True(ProjectFiles.RemoveSlot(@base, "dashboard_data"));
            Assert.Null(ProjectFiles.SlotFile(@base, "dashboard_data"));
            Assert.False(File.Exists(dest));
            Assert.False(ProjectFiles.RemoveSlot(@base, "dashboard_data"));
        }

        [Fact]
        public void test_missing_file_reported_not_crashed()
        {
            string dest = ProjectFiles.StoreFile(@base, "dashboard_data", src);
            File.Delete(dest);
            Assert.Null(ProjectFiles.SlotFile(@base, "dashboard_data"));
            var rows = ProjectFiles.ListEntries(@base);
            Assert.Equal("HEL18 utilities.xml", rows[0].name);
            Assert.False(rows[0].exists);
        }

        [Fact]
        public void test_corrupt_registry_recovers()
        {
            ProjectFiles.EnsureDir(@base);
            File.WriteAllText(RegistryFile, "{not json");
            JObj reg = ProjectFiles.LoadRegistry(@base);
            Assert.Equal("{\"slots\": {}}", Json.Dumps(reg));
            ProjectFiles.StoreFile(@base, "dashboard_data", src);
            Assert.NotNull(ProjectFiles.SlotFile(@base, "dashboard_data"));
        }

        // ---------------------------------------------------------------
        // beyond the Python suite
        // ---------------------------------------------------------------

        [Fact]
        public void Slot_label_falls_back_to_the_key()
        {
            Assert.Equal("project_files.json", ProjectFiles.REGISTRY);
            Assert.Equal(new[] { ("dashboard_data", "Dashboard data (Civil 3D LandXML)") }, ProjectFiles.SLOTS);
            Assert.Equal("Dashboard data (Civil 3D LandXML)", ProjectFiles.SlotLabel("dashboard_data"));
            Assert.Equal("something_else", ProjectFiles.SlotLabel("something_else"));
            Assert.Null(ProjectFiles.SlotLabel(null));
        }

        [Fact]
        public void Ensure_dir_creates_the_folder_once()
        {
            Assert.False(Directory.Exists(@base));
            Assert.Equal(@base, ProjectFiles.EnsureDir(@base));
            Assert.True(Directory.Exists(@base));
            Assert.Equal(@base, ProjectFiles.EnsureDir(@base));
        }

        [Fact]
        public void Store_rejects_what_is_not_a_file()
        {
            string missing = Path.Combine(tmp, "nope.xml");
            var ex = Assert.Throws<ValueError>(() => ProjectFiles.StoreFile(@base, "dashboard_data", missing));
            Assert.Equal("Not a file: " + missing, ex.Message);
            // a folder is not a file either
            ex = Assert.Throws<ValueError>(() => ProjectFiles.StoreFile(@base, "dashboard_data", tmp));
            Assert.Equal("Not a file: " + tmp, ex.Message);
            // nothing was created on the way out
            Assert.False(Directory.Exists(@base));
        }

        [Fact]
        public void Registry_is_laid_out_like_the_python_one()
        {
            DateTime before = DateTime.Now.AddSeconds(-1);
            string dest = ProjectFiles.StoreFile(@base, "dashboard_data", src);
            DateTime after = DateTime.Now.AddSeconds(1);

            string text = File.ReadAllText(RegistryFile);
            Assert.DoesNotContain(text, c => c > 0x7e);
            // json.dump(reg, f, indent=2, sort_keys=True): two-space indent, keys in order
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            Assert.Equal(9, lines.Length);
            Assert.Equal("{", lines[0]);
            Assert.Equal("  \"slots\": {", lines[1]);
            Assert.Equal("    \"dashboard_data\": {", lines[2]);
            Assert.StartsWith("      \"added\": \"", lines[3]);
            Assert.StartsWith("      \"file\": \"HEL18 utilities.xml\"", lines[4]);
            Assert.StartsWith("      \"source\": ", lines[5]);
            Assert.Equal("    }", lines[6]);
            Assert.Equal("  }", lines[7]);
            Assert.Equal("}", lines[8]);

            JObj reg = ProjectFiles.LoadRegistry(@base);
            var entry = (JObj)((JObj)reg["slots"])["dashboard_data"];
            Assert.Equal(new[] { "added", "file", "source" }, entry.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
            Assert.Equal("HEL18 utilities.xml", entry["file"]);
            Assert.Equal(Path.GetFullPath(src), entry["source"]);
            Assert.Equal(Path.Combine(@base, "HEL18 utilities.xml"), dest);

            // datetime.datetime.now().isoformat() under IronPython: local time, milliseconds, no fraction when zero
            string added = (string)entry["added"];
            Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d{3}000)?$", added);
            DateTime stamp = DateTime.Parse(added, Py.Inv);
            Assert.InRange(stamp, before, after);
        }

        [Fact]
        public void Reads_a_registry_the_python_original_wrote()
        {
            // byte for byte what pymep_project_files.store_file writes under IronPython 2.7
            // (", " + newline between items); only the source path is this test's own
            ProjectFiles.EnsureDir(@base);
            File.Copy(src, Path.Combine(@base, "HEL18 utilities.xml"));
            WriteRegistry("{\n  \"slots\": {\n    \"dashboard_data\": {\n" +
                          "      \"added\": \"2026-12-16T19:39:56.087000\", \n" +
                          "      \"file\": \"HEL18 utilities.xml\", \n" +
                          "      \"source\": " + Json.Dumps(src) + "\n    }\n  }\n}");

            string dest = Path.Combine(@base, "HEL18 utilities.xml");
            Assert.Equal(dest, ProjectFiles.SlotFile(@base, "dashboard_data"));
            var row = ProjectFiles.ListEntries(@base).Single();
            Assert.Equal(("dashboard_data", "Dashboard data (Civil 3D LandXML)", "HEL18 utilities.xml", true, false), row);
            Assert.Equal((dest, "fresh"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
            // untouched by a "fresh" refresh
            var entry = (JObj)((JObj)ProjectFiles.LoadRegistry(@base)["slots"])["dashboard_data"];
            Assert.Equal("2026-12-16T19:39:56.087000", entry["added"]);
        }

        [Fact]
        public void Storing_the_stored_copy_itself_copies_nothing()
        {
            string dest = ProjectFiles.StoreFile(@base, "dashboard_data", src);
            File.WriteAllText(dest, "<LandXML edited-in-place/>");
            Assert.Equal(dest, ProjectFiles.StoreFile(@base, "dashboard_data", dest));
            Assert.Equal("<LandXML edited-in-place/>", File.ReadAllText(dest));
            var entry = (JObj)((JObj)ProjectFiles.LoadRegistry(@base)["slots"])["dashboard_data"];
            Assert.Equal(Path.GetFullPath(dest), entry["source"]);
            // its own source: never newer than itself
            Assert.Equal((dest, "fresh"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
            Assert.False(ProjectFiles.ListEntries(@base)[0].stale);
        }

        [Fact]
        public void Same_name_from_another_folder_replaces_the_content_in_place()
        {
            string dest = ProjectFiles.StoreFile(@base, "dashboard_data", src);
            string other = Directory.CreateDirectory(Path.Combine(tmp, "other")).FullName;
            string src2 = Path.Combine(other, "HEL18 utilities.xml");
            File.WriteAllText(src2, "<LandXML from-elsewhere/>");
            Assert.Equal(dest, ProjectFiles.StoreFile(@base, "dashboard_data", src2));
            // old name == new name: the copy was overwritten, not deleted
            Assert.Equal("<LandXML from-elsewhere/>", File.ReadAllText(dest));
            var entry = (JObj)((JObj)ProjectFiles.LoadRegistry(@base)["slots"])["dashboard_data"];
            Assert.Equal(Path.GetFullPath(src2), entry["source"]);
        }

        [Fact]
        public void A_copy_another_slot_still_uses_is_kept()
        {
            string dest = ProjectFiles.StoreFile(@base, "dashboard_data", src);
            ProjectFiles.StoreFile(@base, "second_slot", src);
            Assert.Equal(dest, ProjectFiles.SlotFile(@base, "second_slot"));

            // replace: "second_slot" still points at the old copy
            string src2 = Path.Combine(tmp, "newer.xml");
            File.WriteAllText(src2, "<LandXML v2/>");
            ProjectFiles.StoreFile(@base, "dashboard_data", src2);
            Assert.True(File.Exists(dest));

            // remove: same rule, then the last reference goes and so does the file
            ProjectFiles.StoreFile(@base, "dashboard_data", src);
            Assert.True(ProjectFiles.RemoveSlot(@base, "dashboard_data"));
            Assert.True(File.Exists(dest));
            Assert.True(ProjectFiles.RemoveSlot(@base, "second_slot"));
            Assert.False(File.Exists(dest));
            Assert.Equal("{\"slots\": {}}", Json.Dumps(ProjectFiles.LoadRegistry(@base)));
        }

        [Fact]
        public void Registry_that_is_not_the_expected_shape_starts_fresh()
        {
            foreach (string text in new[] { "[1, 2]", "\"text\"", "{}", "{\"slots\": []}", "{\"slots\": null}", "" })
            {
                WriteRegistry(text);
                Assert.Equal("{\"slots\": {}}", Json.Dumps(ProjectFiles.LoadRegistry(@base)));
            }
            // other top-level keys ride along
            WriteRegistry("{\"note\": \"kept\", \"slots\": {}}");
            Assert.Equal("kept", ProjectFiles.LoadRegistry(@base)["note"]);
        }

        [Fact]
        public void Entry_that_is_not_an_object_fails_like_python()
        {
            // reg["slots"].get(slot, {}).get("file") on a str / a list / None
            WriteRegistry("{\"slots\": {\"dashboard_data\": \"HEL18 utilities.xml\"}}");
            var ex = Assert.Throws<ProjectFiles.AttributeError>(() => ProjectFiles.SlotFile(@base, "dashboard_data"));
            Assert.Equal("'str' object has no attribute 'get'", ex.Message);
            Assert.Throws<ProjectFiles.AttributeError>(() => ProjectFiles.ListEntries(@base));
            Assert.Throws<ProjectFiles.AttributeError>(() => ProjectFiles.RefreshSlot(@base, "dashboard_data"));
            Assert.Throws<ProjectFiles.AttributeError>(() => ProjectFiles.StoreFile(@base, "dashboard_data", src));

            WriteRegistry("{\"slots\": {\"dashboard_data\": [1]}}");
            ex = Assert.Throws<ProjectFiles.AttributeError>(() => ProjectFiles.SlotFile(@base, "dashboard_data"));
            Assert.Equal("'list' object has no attribute 'get'", ex.Message);
            // remove_slot pops and saves BEFORE it trips over the entry
            Assert.Throws<ProjectFiles.AttributeError>(() => ProjectFiles.RemoveSlot(@base, "dashboard_data"));
            Assert.Equal("{\"slots\": {}}", Json.Dumps(ProjectFiles.LoadRegistry(@base)));

            WriteRegistry("{\"slots\": {\"dashboard_data\": null}}");
            ex = Assert.Throws<ProjectFiles.AttributeError>(() => ProjectFiles.SlotFile(@base, "dashboard_data"));
            Assert.Equal("'NoneType' object has no attribute 'get'", ex.Message);
            // ...but "or {}" makes refresh_slot treat it as empty, and remove_slot reports nothing removed
            Assert.Equal(((string)null, "empty"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
            Assert.False(ProjectFiles.RemoveSlot(@base, "dashboard_data"));
            Assert.Equal("{\"slots\": {\"dashboard_data\": null}}", Json.Dumps(ProjectFiles.LoadRegistry(@base)));

            // empty values of other kinds are "empty" for refresh_slot too
            foreach (string empty in new[] { "\"\"", "0", "false", "[]", "{}" })
            {
                WriteRegistry("{\"slots\": {\"dashboard_data\": " + empty + "}}");
                Assert.Equal(((string)null, "empty"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
            }
        }

        [Fact]
        public void File_name_that_is_not_text_fails_or_counts_as_unset()
        {
            // falsy: unset
            foreach (string empty in new[] { "null", "\"\"", "0", "0.0", "false", "[]", "{}" })
            {
                WriteRegistry("{\"slots\": {\"dashboard_data\": {\"file\": " + empty + "}}}");
                Assert.Null(ProjectFiles.SlotFile(@base, "dashboard_data"));
                Assert.Equal(((string)null, "empty"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
                var row = ProjectFiles.ListEntries(@base)[0];
                Assert.False(row.exists);
                Assert.False(row.stale);
                Assert.True(string.IsNullOrEmpty(row.name));
            }
            // truthy but not text: ntpath.join raises
            WriteRegistry("{\"slots\": {\"dashboard_data\": {\"file\": [1]}}}");
            var lex = Assert.Throws<ProjectFiles.TypeError>(() => ProjectFiles.SlotFile(@base, "dashboard_data"));
            Assert.Equal("unsupported operand type(s) for +: 'str' and 'list'", lex.Message);
            WriteRegistry("{\"slots\": {\"dashboard_data\": {\"file\": {\"a\": 1}}}}");
            Assert.Throws<KeyError>(() => ProjectFiles.SlotFile(@base, "dashboard_data"));
            WriteRegistry("{\"slots\": {\"dashboard_data\": {\"file\": 5}}}");
            var ex = Assert.Throws<ProjectFiles.TypeError>(() => ProjectFiles.SlotFile(@base, "dashboard_data"));
            Assert.Equal("object of type 'int' has no len()", ex.Message);
            Assert.Throws<ProjectFiles.TypeError>(() => ProjectFiles.ListEntries(@base));
            Assert.Throws<ProjectFiles.TypeError>(() => ProjectFiles.RefreshSlot(@base, "dashboard_data"));
            // remove_slot swallows it (the delete sits in a try) and still removes the slot
            Assert.True(ProjectFiles.RemoveSlot(@base, "dashboard_data"));
            Assert.Equal("{\"slots\": {}}", Json.Dumps(ProjectFiles.LoadRegistry(@base)));
        }

        [Fact]
        public void Source_that_is_not_text_fails_like_python()
        {
            string dest = ProjectFiles.StoreFile(@base, "dashboard_data", src);
            // os.path.isfile(5) raises TypeError under IronPython
            WriteRegistry("{\"slots\": {\"dashboard_data\": {\"file\": \"HEL18 utilities.xml\", \"source\": 5}}}");
            var ex = Assert.Throws<ProjectFiles.TypeError>(() => ProjectFiles.RefreshSlot(@base, "dashboard_data"));
            Assert.Equal("expected str, got int", ex.Message);
            Assert.Throws<ProjectFiles.TypeError>(() => ProjectFiles.ListEntries(@base));
            // an empty one is simply "no source"
            foreach (string empty in new[] { "null", "\"\"", "0", "[]" })
            {
                WriteRegistry("{\"slots\": {\"dashboard_data\": {\"file\": \"HEL18 utilities.xml\", \"source\": " + empty + "}}}");
                Assert.Equal((dest, "no_source"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
                Assert.False(ProjectFiles.ListEntries(@base)[0].stale);
            }
        }

        [Fact]
        public void Works_in_the_models_export_folder()
        {
            // what the Project Files button passes: <exports>/<model>/project_files
            string exports = Config.GetExportFolder("HEL18 Station.rvt");
            Assert.StartsWith(_sb.AppData, exports);
            string b = Path.Combine(exports, "project_files");
            string dest = ProjectFiles.StoreFile(b, "dashboard_data", src);
            Assert.Equal(Path.Combine(_sb.AppData, "pyRevit", "pyMEP_exports", "HEL18 Station", "project_files", "HEL18 utilities.xml"), dest);
            Assert.Equal((dest, "fresh"), ProjectFiles.RefreshSlot(b, "dashboard_data"));
        }
    }

    /// <summary>
    /// Port of tests/test_project_files.py (class RefreshSlot): the stored
    /// copy follows the file it was stored FROM - the dashboard opens
    /// through RefreshSlot, so a re-exported LandXML shows its new heights
    /// without a manual re-store. Followed by the timing rule and the
    /// failure case the Python suite leaves out.
    /// </summary>
    [Collection("config")]
    public class ProjectFilesRefreshSlotTests : IDisposable
    {
        private readonly ConfigSandbox _sb;
        private readonly string tmp;
        private readonly string @base;
        private readonly string src;

        public ProjectFilesRefreshSlotTests()
        {
            _sb = new ConfigSandbox();
            tmp = Directory.CreateDirectory(Path.Combine(_sb.AppData, "tmp")).FullName;
            @base = Path.Combine(tmp, "project_files");
            src = Path.Combine(tmp, "HEL18 utilities.xml");
            File.WriteAllText(src, "<LandXML elevSump='48.51'/>");
        }

        public void Dispose()
        {
            _sb.Dispose();
        }

        private static string _read(string path)
        {
            return File.ReadAllText(path);
        }

        [Fact]
        public void test_empty_slot()
        {
            Assert.Equal(((string)null, "empty"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
        }

        [Fact]
        public void test_unchanged_source_is_fresh()
        {
            string dest = ProjectFiles.StoreFile(@base, "dashboard_data", src);
            var (path, status) = ProjectFiles.RefreshSlot(@base, "dashboard_data");
            Assert.Equal((dest, "fresh"), (path, status));
        }

        [Fact]
        public void test_changed_source_refreshes_the_copy()
        {
            string dest = ProjectFiles.StoreFile(@base, "dashboard_data", src);
            // the XML is re-exported with new heights (newer + different)
            File.WriteAllText(src, "<LandXML elevSump='47.20' revised='yes'/>");
            File.SetLastAccessTime(src, DateTime.Now);
            File.SetLastWriteTime(src, DateTime.Now);
            var (path, status) = ProjectFiles.RefreshSlot(@base, "dashboard_data");
            Assert.Equal((dest, "refreshed"), (path, status));
            Assert.Contains("47.20", _read(dest));
            // and once refreshed it reads as fresh again
            Assert.Equal((dest, "fresh"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
        }

        [Fact]
        public void test_legacy_entry_without_source()
        {
            string dest = ProjectFiles.StoreFile(@base, "dashboard_data", src);
            JObj reg = ProjectFiles.LoadRegistry(@base);
            ((JObj)((JObj)reg["slots"])["dashboard_data"]).Remove("source");
            ProjectFiles.SaveRegistry(@base, reg);
            Assert.Equal((dest, "no_source"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
        }

        [Fact]
        public void test_moved_source_keeps_the_copy()
        {
            string dest = ProjectFiles.StoreFile(@base, "dashboard_data", src);
            File.Delete(src);
            Assert.Equal((dest, "no_source"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
            Assert.True(File.Exists(dest));
        }

        [Fact]
        public void test_list_entries_flags_the_stale_copy()
        {
            ProjectFiles.StoreFile(@base, "dashboard_data", src);
            Assert.False(ProjectFiles.ListEntries(@base)[0].stale);
            File.WriteAllText(src, "<LandXML elevSump='47.20' revised='yes'/>");
            Assert.True(ProjectFiles.ListEntries(@base)[0].stale);
        }

        // ---------------------------------------------------------------
        // beyond the Python suite
        // ---------------------------------------------------------------

        [Fact]
        public void Refresh_stamps_the_entry_and_keeps_its_other_fields()
        {
            string dest = ProjectFiles.StoreFile(@base, "dashboard_data", src);
            JObj reg = ProjectFiles.LoadRegistry(@base);
            var entry = (JObj)((JObj)reg["slots"])["dashboard_data"];
            entry["added"] = "2001-02-03T04:05:06";
            entry["note"] = "kept";
            ProjectFiles.SaveRegistry(@base, reg);

            File.WriteAllText(src, "<LandXML elevSump='47.20' revised='yes'/>");
            Assert.Equal((dest, "refreshed"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));

            entry = (JObj)((JObj)ProjectFiles.LoadRegistry(@base)["slots"])["dashboard_data"];
            Assert.Equal("kept", entry["note"]);
            Assert.Equal("HEL18 utilities.xml", entry["file"]);
            Assert.Equal(Path.GetFullPath(src), entry["source"]);
            Assert.NotEqual("2001-02-03T04:05:06", entry["added"]);
            Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d{3}000)?$", (string)entry["added"]);
        }

        [Fact]
        public void Copy_takes_the_sources_time_in_whole_seconds()
        {
            // IronPython's os.stat reports whole seconds, and shutil.copy2 hands those to the copy
            var stamp = new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc).AddMilliseconds(890);
            File.SetLastWriteTimeUtc(src, stamp);
            string dest = ProjectFiles.StoreFile(@base, "dashboard_data", src);
            Assert.Equal(new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc), File.GetLastWriteTimeUtc(dest));
            Assert.Equal(_read(src), _read(dest));
            Assert.Equal((dest, "fresh"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
        }

        [Fact]
        public void Same_size_source_is_newer_only_when_two_whole_seconds_ahead()
        {
            var stamp = new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(src, stamp);
            string dest = ProjectFiles.StoreFile(@base, "dashboard_data", src);

            // s.st_mtime > d.st_mtime + 1.0, both in whole seconds
            File.SetLastWriteTimeUtc(src, stamp.AddSeconds(1));
            Assert.Equal((dest, "fresh"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
            Assert.False(ProjectFiles.ListEntries(@base)[0].stale);
            File.SetLastWriteTimeUtc(src, stamp.AddSeconds(1).AddMilliseconds(999));
            Assert.Equal((dest, "fresh"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
            File.SetLastWriteTimeUtc(src, stamp.AddSeconds(2));
            Assert.True(ProjectFiles.ListEntries(@base)[0].stale);
            Assert.Equal((dest, "refreshed"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
            Assert.Equal(stamp.AddSeconds(2), File.GetLastWriteTimeUtc(dest));
            Assert.Equal((dest, "fresh"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));

            // an OLDER source of the same size is not "newer"; a different size always is
            File.SetLastWriteTimeUtc(src, stamp.AddSeconds(-60));
            Assert.Equal((dest, "fresh"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
            File.WriteAllText(src, "<LandXML elevSump='1'/>");
            File.SetLastWriteTimeUtc(src, stamp.AddSeconds(-60));
            Assert.Equal((dest, "refreshed"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
            Assert.Equal("<LandXML elevSump='1'/>", _read(dest));
        }

        [Fact]
        public void Locked_copy_reports_failed_and_keeps_the_old_content()
        {
            string dest = ProjectFiles.StoreFile(@base, "dashboard_data", src);
            File.WriteAllText(src, "<LandXML elevSump='47.20' revised='yes'/>");
            using (new FileStream(dest, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.Equal((dest, "failed"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
            }
            Assert.Contains("48.51", _read(dest));
            // still flagged, and the next launch gets it
            Assert.True(ProjectFiles.ListEntries(@base)[0].stale);
            Assert.Equal((dest, "refreshed"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
            Assert.Contains("47.20", _read(dest));
        }

        [Fact]
        public void Stored_copy_gone_from_disk_is_empty()
        {
            string dest = ProjectFiles.StoreFile(@base, "dashboard_data", src);
            File.Delete(dest);
            Assert.Equal(((string)null, "empty"), ProjectFiles.RefreshSlot(@base, "dashboard_data"));
        }
    }
}
