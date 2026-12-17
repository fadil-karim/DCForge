using System;
using System.Collections.Generic;
using System.IO;
using DCAccelerate.Core;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>Tests that swap Config's process-wide paths must not run in parallel.</summary>
    [CollectionDefinition("config", DisableParallelization = true)]
    public class ConfigCollection { }

    /// <summary>A sandbox APPDATA / install root for the duration of one test.</summary>
    public sealed class ConfigSandbox : IDisposable
    {
        public readonly string AppData;
        public readonly string ExtRoot;
        private readonly string _oldAppData, _oldExt, _oldLegacy;

        public ConfigSandbox()
        {
            AppData = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "dca_" + Path.GetRandomFileName())).FullName;
            ExtRoot = Directory.CreateDirectory(Path.Combine(AppData, "install")).FullName;
            _oldAppData = Config.AppDataOverride;
            _oldExt = Config.ExtRoot;
            _oldLegacy = Config.LegacyExtensionRoot;
            Config.AppDataOverride = AppData;
            Config.ExtRoot = ExtRoot;
            Config.LegacyExtensionRoot = Path.Combine(AppData, "pyRevit", "Extensions", "pyMEP.extension");
        }

        public void Dispose()
        {
            Config.AppDataOverride = _oldAppData;
            Config.ExtRoot = _oldExt;
            Config.LegacyExtensionRoot = null;
            try { Directory.Delete(AppData, true); } catch (Exception) { }
        }
    }

    /// <summary>
    /// Port of tests/test_exports_home.py plus the settings getters: the
    /// exports home must live in %APPDATA% (so an update can't wipe the
    /// tracking registries / project files) and MergeCopy must rescue legacy
    /// data WITHOUT overwriting live files.
    /// </summary>
    [Collection("config")]
    public class ConfigTests
    {
        [Fact]
        public void Root_is_outside_the_install_folder()
        {
            using (var sb = new ConfigSandbox())
            {
                Assert.Equal(Path.Combine(sb.AppData, "pyRevit", "pyMEP_exports"), Config.ExportsRoot);
                Assert.NotEqual(Config.ExportsRoot, Config.LegacyExportsRoot);
                Assert.False(Config.ExportsRoot.StartsWith(Config.ExtRoot, StringComparison.Ordinal));
                Assert.Equal(Path.Combine(sb.AppData, "pyRevit", "pyMEP_settings.json"), Config.ConfigFile);
            }
        }

        [Fact]
        public void Merge_copy_rescues_without_overwriting()
        {
            using (new ConfigSandbox())
            {
                string src = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "dca_s_" + Path.GetRandomFileName())).FullName;
                string dst = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "dca_d_" + Path.GetRandomFileName())).FullName;
                try
                {
                    Directory.CreateDirectory(Path.Combine(src, "Model", "project_files"));
                    File.WriteAllText(Path.Combine(src, "Model", "project_files", "node_branches.json"), "{\"branches\": [\"old\"]}");
                    File.WriteAllText(Path.Combine(src, "Model", "stale.json"), "stale");
                    // the live home already has a NEWER registry - it must win
                    Directory.CreateDirectory(Path.Combine(dst, "Model", "project_files"));
                    File.WriteAllText(Path.Combine(dst, "Model", "project_files", "node_branches.json"), "{\"branches\": [\"live\"]}");

                    int n = Config.MergeCopy(src, dst);
                    Assert.Equal(1, n);                         // only stale.json came over
                    Assert.Contains("live", File.ReadAllText(Path.Combine(dst, "Model", "project_files", "node_branches.json")));
                    Assert.True(File.Exists(Path.Combine(dst, "Model", "stale.json")));
                }
                finally
                {
                    Directory.Delete(src, true);
                    Directory.Delete(dst, true);
                }
            }
        }

        [Fact]
        public void Default_folder_rescues_legacy()
        {
            using (new ConfigSandbox())
            {
                string legacy = Path.Combine(Config.LegacyExportsRoot, "TrackedModel", "project_files");
                Directory.CreateDirectory(legacy);
                File.WriteAllText(Path.Combine(legacy, "node_branches.json"), "{\"branches\": [1]}");
                string folder = Config.GetDefaultExportFolder("TrackedModel.rvt");
                Assert.StartsWith(Config.ExportsRoot, folder);
                Assert.True(File.Exists(Path.Combine(folder, "project_files", "node_branches.json")));
            }
        }

        [Fact]
        public void Safe_folder_name()
        {
            Assert.Equal("Untitled", Config.SafeFolderName(""));
            Assert.Equal("Untitled", Config.SafeFolderName(null));
            Assert.Equal("Model", Config.SafeFolderName("Model.rvt"));
            Assert.Equal("Model", Config.SafeFolderName("Model.RVT"));
            Assert.Equal("A_B_C", Config.SafeFolderName("A/B:C"));
            Assert.Equal("Untitled", Config.SafeFolderName("   "));
            Assert.Equal("x_y", Config.SafeFolderName(" x?y "));
        }

        [Fact]
        public void Settings_round_trip_and_defaults()
        {
            using (new ConfigSandbox())
            {
                Assert.Empty(Config.LoadSettings());
                Assert.Equal("RHD_Du_Rectangular", Config.GetDuctTypeName());
                Assert.Equal("Supply Air", Config.GetDuctSystemTypeName());
                Assert.Equal("PE SDR11 - Drainage", Config.GetPipeTypeName());
                Assert.Equal("SEWER BATTERY DRAINAGE", Config.GetPipeSystemTypeName());
                Assert.Equal("LVL 0.00", Config.GetPipeHostLevelName());
                Assert.Equal(500.0, Config.GetAnnotatePipeOffsetMm());
                Assert.Equal(new[] { 3498151.6589, 5554088.8918, 0.0, 40.36 }, Config.GetLandXmlSurveyTransform());
                Assert.True(Config.GetAutoCloseOutput());
                Assert.False(Config.GetHideOutput());
                Assert.Equal("", Config.GetGitHubToken());
                Assert.Equal(Brand.DefaultGitHubRepo, Config.GetGitHubRepo());

                var s = new JObj
                {
                    { "duct_type_name", "  My Duct  " }, { "pipe_host_level", "" }, { "annotate_pipe_offset_mm", "750" },
                    { "landxml_off_e_m", "100.5" }, { "landxml_off_n_m", 200L }, { "landxml_off_z_m", "" },
                    { "landxml_rot_deg", "abc" }, { "auto_close_output", "no" }, { "hide_output", "Yes" },
                    { "github_repo", "fadil-karim/pyMEP" }, { "name", "B\u00e9ton" },
                };
                Config.SaveSettings(s);
                Assert.True(File.Exists(Config.ConfigFile));
                Assert.Equal("My Duct", Config.GetDuctTypeName());
                Assert.Equal("LVL 0.00", Config.GetPipeHostLevelName());
                Assert.Equal(750.0, Config.GetAnnotatePipeOffsetMm());
                Assert.Equal(new[] { 100.5, 200.0, 0.0, 40.36 }, Config.GetLandXmlSurveyTransform());
                Assert.False(Config.GetAutoCloseOutput());
                Assert.True(Config.GetHideOutput());
                Assert.Equal("B\u00e9ton", Config.LoadSettings().GetStr("name"));
                // pyMEP's own repo key is left alone and never drives this add-in's updates
                Assert.Equal(Brand.DefaultGitHubRepo, Config.GetGitHubRepo());

                s["annotate_pipe_offset_mm"] = -5L;
                Config.SaveSettings(s);
                Assert.Equal(500.0, Config.GetAnnotatePipeOffsetMm());
            }
        }

        [Fact]
        public void Old_settings_file_is_read_as_a_fallback()
        {
            using (new ConfigSandbox())
            {
                Directory.CreateDirectory(Config.DataDir);
                File.WriteAllText(Config.OldConfigFile, "{\"pipe_type_name\": \"Old Pipe\"}");
                Assert.Equal("Old Pipe", Config.GetPipeTypeName());
                File.WriteAllText(Config.ConfigFile, "{ not json");
                Assert.Empty(Config.LoadSettings());
            }
        }

        [Fact]
        public void Normalize_github_repo()
        {
            Assert.Equal(Brand.DefaultGitHubRepo, Config.NormalizeGitHubRepo(null));
            Assert.Equal(Brand.DefaultGitHubRepo, Config.NormalizeGitHubRepo("  "));
            Assert.Equal("me/fork", Config.NormalizeGitHubRepo("https://github.com/me/fork.git"));
            Assert.Equal("me/fork", Config.NormalizeGitHubRepo("HTTP://www.GitHub.com/me/fork/"));
            Assert.Equal("me/fork", Config.NormalizeGitHubRepo(" me/fork "));
            Assert.Equal(Brand.DefaultGitHubRepo, Config.NormalizeGitHubRepo("ottomanlabsai/pymep"));
            Assert.Equal(Brand.DefaultGitHubRepo, Config.NormalizeGitHubRepo("https://github.com/fadil-karim/pyMEP"));
        }

        [Fact]
        public void Newest_dashboard_html_by_kind()
        {
            using (new ConfigSandbox())
            {
                Assert.Equal("", Config.GetDashboardHtml());
                Directory.CreateDirectory(Config.DashboardDir);
                string a = Path.Combine(Config.DashboardDir, "utilities_v1.html");
                string b = Path.Combine(Config.DashboardDir, "utilities_v2.HTML");
                string c = Path.Combine(Config.DashboardDir, "Drainage3D.html");
                File.WriteAllText(a, "a"); File.WriteAllText(b, "b"); File.WriteAllText(c, "c");
                File.WriteAllText(Path.Combine(Config.DashboardDir, "notes.txt"), "x");
                File.SetLastWriteTimeUtc(a, new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc));
                File.SetLastWriteTimeUtc(b, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
                File.SetLastWriteTimeUtc(c, new DateTime(2023, 1, 1, 0, 0, 0, DateTimeKind.Utc));
                Assert.Equal(b, Config.GetDashboardHtml());
                Assert.Equal(c, Config.GetDrainageDashboardHtml());
                Config.SaveSettings(new JObj { { "dashboard_html_path", a }, { "drainage_dashboard_html_path", "C:\\nope.html" } });
                Assert.Equal(a, Config.GetDashboardHtml());
                Assert.Equal(c, Config.GetDrainageDashboardHtml());
            }
        }

        [Fact]
        public void Layer_workset_map_round_trips()
        {
            using (new ConfigSandbox())
            {
                Assert.Empty(Config.GetDashboardLayerWorksetMap());
                Config.SaveDashboardLayerWorksetMap(new Dictionary<string, object> { { "SW", "Storm" }, { "FW", "Foul" } });
                var m = Config.GetDashboardLayerWorksetMap();
                Assert.Equal("Storm", m.GetStr("SW"));
                Assert.Equal("Foul", m.GetStr("FW"));
            }
        }

        [Fact]
        public void Flags_stored_as_strings()
        {
            Assert.True(Config.Flag("TRUE"));
            Assert.True(Config.Flag(" on "));
            Assert.True(Config.Flag("1"));
            Assert.False(Config.Flag("0"));
            Assert.False(Config.Flag("off"));
            Assert.True(Config.Flag(true));
            Assert.True(Config.Flag(1L));
            Assert.False(Config.Flag(null));
        }

        [Fact]
        public void Csv_helpers()
        {
            Assert.Equal("", Csv.Fmt(null));
            Assert.Equal("1.2", Csv.Fmt(1.23));
            Assert.Equal("1.235", Csv.Fmt(1.23456, 3));
            Assert.Equal(150.0, Csv.CeilTo50(101));
            Assert.Equal(100.0, Csv.CeilTo50(100));
            string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".csv");
            try
            {
                Csv.WriteCsv(path, "id,name,note", new[] { "1,\"Smith, J\",ok", "2,\"say \"\"hi\"\"\",", "3,short" });
                var rows = Csv.ReadCsvDicts(path);
                Assert.Equal(3, rows.Count);
                Assert.Equal("Smith, J", rows[0]["name"]);
                Assert.Equal("say \"hi\"", rows[1]["name"]);
                Assert.Equal("", rows[1]["note"]);
                Assert.Null(rows[2]["note"]);
            }
            finally { File.Delete(path); }
            Assert.Equal("a,\"b,c\",\"d\"\"e\",,1.5,3", PyCsv.FormatRow(new object[] { "a", "b,c", "d\"e", null, 1.5, 3 }));
        }
    }
}
