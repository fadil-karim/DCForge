using System;
using System.IO;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Port of tests/test_chamber_links_home.py: the chamber-section links
    /// file must live in the durable per-model home
    /// (%APPDATA%\pyRevit\pyMEP_exports\&lt;model&gt;\), not inside the
    /// extension folder an update replaces - and a file left by an older
    /// version must be picked up once, never overwriting a live one.
    ///
    /// The Python points pymep_config's LEGACY_EXPORTS_ROOT at a temp folder;
    /// here Config.LegacyExtensionRoot is pointed at one, so
    /// Config.LegacyExportsRoot (its "exports" folder) plays legacy_root.
    ///
    /// Added: the load / save round trip, the read errors and the chamber
    /// frame maths, checked against values from the Python original.
    /// </summary>
    [Collection("config")]
    public class ChamberLinksTests
    {
        private sealed class Doc : ChamberLinks.ILinksDoc
        {
            public string Title { get { return "Linked Model"; } }
        }

        private sealed class Home : IDisposable
        {
            public readonly ConfigSandbox Sandbox;
            public readonly string LegacyExt;

            public Home()
            {
                Sandbox = new ConfigSandbox();
                LegacyExt = Directory.CreateDirectory(
                    Path.Combine(Path.GetTempPath(), "dca_legacy_" + Path.GetRandomFileName())).FullName;
                Config.LegacyExtensionRoot = LegacyExt;
            }

            public string LegacyRoot { get { return Config.LegacyExportsRoot; } }

            public void Dispose()
            {
                Sandbox.Dispose();
                try { Directory.Delete(LegacyExt, true); } catch (Exception) { }
            }
        }

        [Fact]
        public void test_lives_in_the_durable_home()
        {
            using (var h = new Home())
            {
                string path = ChamberLinks.LinksPath(new Doc());
                Assert.StartsWith(Config.ExportsRoot, path);
                Assert.StartsWith(Path.Combine(h.Sandbox.AppData, "pyRevit", "pyMEP_exports"), path);
                Assert.False(path.StartsWith(h.LegacyRoot, StringComparison.Ordinal));
                Assert.Equal("chamber_section_links.json", Path.GetFileName(path));
                Assert.True(Directory.Exists(Path.GetDirectoryName(path)));
                Assert.False(File.Exists(path));   // nothing to rescue
            }
        }

        [Fact]
        public void test_rescues_a_file_left_inside_the_extension()
        {
            using (var h = new Home())
            {
                string oldDir = Path.Combine(h.LegacyRoot, ChamberLinks.SafeName("Linked Model"));
                Directory.CreateDirectory(oldDir);
                File.WriteAllText(Path.Combine(oldDir, "chamber_section_links.json"),
                                  "{\"12\": {\"chamber_mark\": \"LV1/Z1\"}}");
                string path = ChamberLinks.LinksPath(new Doc());
                Assert.True(File.Exists(path));
                Assert.Contains("LV1/Z1", File.ReadAllText(path));
                // and the copy is in the durable home, not the legacy one
                Assert.StartsWith(Config.ExportsRoot, path);
            }
        }

        [Fact]
        public void test_never_overwrites_a_live_file()
        {
            using (var h = new Home())
            {
                string path = ChamberLinks.LinksPath(new Doc());
                File.WriteAllText(path, "{\"live\": true}");
                string oldDir = Path.Combine(h.LegacyRoot, ChamberLinks.SafeName("Linked Model"));
                Directory.CreateDirectory(oldDir);
                File.WriteAllText(Path.Combine(oldDir, "chamber_section_links.json"), "{\"stale\": true}");
                string again = ChamberLinks.LinksPath(new Doc());
                Assert.Equal(path, again);
                Assert.Contains("live", File.ReadAllText(path));
            }
        }

        // ------------------------------------------------------------------
        // added: load / save
        // ------------------------------------------------------------------

        [Fact]
        public void Load_absent_file_is_empty_and_save_round_trips()
        {
            using (new Home())
            {
                Assert.Empty(ChamberLinks.LoadLinks(new Doc()));
                var data = new JObj
                {
                    { "b", new JObj { { "x", new JArr { 1.5, 2L, -0.25 } }, { "m", "LV1/Z1" } } },
                    { "a", 1L },
                };
                string path = ChamberLinks.SaveLinks(new Doc(), data);
                Assert.Equal(ChamberLinks.LinksPath(new Doc()), path);
                Assert.False(File.Exists(path + ".tmp"));
                // pymep_json.dump(data, f, indent=2, sort_keys=True) under IronPython 2.7.12:
                // the item separator stays ", " with an indent, so lines end in a space
                Assert.Equal("{\n  \"a\": 1, \n  \"b\": {\n    \"m\": \"LV1/Z1\", \n    \"x\": [\n      1.5, \n      2, \n      -0.25\n    ]\n  }\n}",
                             PyFile.Read(path));
                JObj back = ChamberLinks.LoadLinks(new Doc());
                Assert.Equal(1L, back["a"]);
                Assert.Equal("LV1/Z1", ((JObj)back["b"])["m"]);
                // a second save replaces the live file
                ChamberLinks.SaveLinks(new Doc(), new JObj { { "c", true } });
                Assert.True(ChamberLinks.LoadLinks(new Doc()).ContainsKey("c"));
            }
        }

        [Fact]
        public void Load_corrupt_or_non_object_file_raises()
        {
            using (new Home())
            {
                string path = ChamberLinks.LinksPath(new Doc());
                File.WriteAllText(path, "{not json");
                var ex = Assert.Throws<ChamberLinks.LinksReadError>(() => ChamberLinks.LoadLinks(new Doc()));
                Assert.StartsWith("Links file exists but could not be read/parsed: " + path, ex.Message);
                File.WriteAllText(path, "[1, 2]");
                ex = Assert.Throws<ChamberLinks.LinksReadError>(() => ChamberLinks.LoadLinks(new Doc()));
                Assert.Equal("Links file does not contain a JSON object: " + path, ex.Message);
            }
        }

        [Fact]
        public void SafeName_keeps_letters_digits_and_space_underscore_dash_dot()
        {
            Assert.Equal("Linked Model", ChamberLinks.SafeName("Linked Model"));
            Assert.Equal("a_b_c.rvt", ChamberLinks.SafeName("a/b:c.rvt"));
            Assert.Equal("model", ChamberLinks.SafeName("  "));
            Assert.Equal("model", ChamberLinks.SafeName(""));
        }

        // ------------------------------------------------------------------
        // added: the chamber frame (golden values from the Python)
        // ------------------------------------------------------------------

        [Fact]
        public void WorldToLocal_and_back()
        {
            var local = ChamberLinks.WorldToLocal((10.0, 5.0, 1.0), 0.5, (12.5, 3.0, 4.0));
            Assert.Equal(1.2351053275175259, local.lx, 12);
            Assert.Equal(-2.953728970291253, local.ly, 12);
            Assert.Equal(3.0, local.dz);
            var world = ChamberLinks.LocalToWorld((10.0, 5.0, 1.0), 0.5, (local.lx, local.ly, local.dz));
            Assert.Equal(12.5, world.x, 12);
            Assert.Equal(3.0, world.y, 12);
            Assert.Equal(4.0, world.z, 12);
        }

        [Fact]
        public void MakeRecord_and_TargetPoseFromRecord()
        {
            JObj rec = ChamberLinks.MakeRecord("LV1/Z1 SIDE A", null, 4711L, (10.0, 5.0, 1.0), 0.5,
                                               (12.5, 3.0, 4.0), 1.25);
            Assert.Equal("LV1/Z1 SIDE A", rec["section_name"]);
            Assert.Equal("", rec["chamber_mark"]);
            Assert.Equal(4711L, rec["chamber_eid"]);
            Assert.Equal(0.75, (double)rec["rel_angle_rad"], 12);
            Assert.Equal(Py.Degrees(0.75), (double)rec["rel_angle_deg"], 12);
            var mm = (JArr)rec["local_offset_mm"];
            Assert.Equal(1.2351053275175259 * 304.8, (double)mm[0], 9);
            Assert.Equal(3.0 * 304.8, (double)mm[2], 9);

            // the chamber moved by (1, 2, 0) and turned a further 0.25 rad
            var tp = ChamberLinks.TargetPoseFromRecord(rec, (11.0, 7.0, 1.0), 0.75);
            Assert.NotNull(tp);
            var back = ChamberLinks.WorldToLocal((11.0, 7.0, 1.0), 0.75, tp.Value.targetOrigin);
            Assert.Equal(1.2351053275175259, back.lx, 12);
            Assert.Equal(-2.953728970291253, back.ly, 12);
            Assert.Equal(1.5, tp.Value.targetAngle, 12);
        }

        [Fact]
        public void TargetPoseFromRecord_without_a_usable_offset_is_none()
        {
            Assert.Null(ChamberLinks.TargetPoseFromRecord(new JObj(), (0.0, 0.0, 0.0), 0.0));
            Assert.Null(ChamberLinks.TargetPoseFromRecord(
                new JObj { { "local_offset_ft", new JArr() } }, (0.0, 0.0, 0.0), 0.0));
            Assert.Null(ChamberLinks.TargetPoseFromRecord(
                new JObj { { "local_offset_ft", new JArr { 1.0, 2.0 } } }, (0.0, 0.0, 0.0), 0.0));
            // rel_angle_rad defaults to 0; whole numbers count as numbers
            var tp = ChamberLinks.TargetPoseFromRecord(
                new JObj { { "local_offset_ft", new JArr { 1L, 0L, 2L } } }, (1.0, 1.0, 1.0), 0.0);
            Assert.Equal((2.0, 1.0, 3.0), tp.Value.targetOrigin);
            Assert.Equal(0.0, tp.Value.targetAngle);
        }
    }
}
