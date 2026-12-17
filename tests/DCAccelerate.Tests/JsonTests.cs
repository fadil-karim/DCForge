using System.Collections.Generic;
using System.IO;
using System.Linq;
using DCAccelerate.Core;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Port of tests/test_json_ascii.py: whatever goes in, the text on disk
    /// is pure ASCII and reading it back gives the exact original strings.
    /// </summary>
    public class JsonTests
    {
        private static readonly string[] Names =
        {
            "B\u00e9ton arm\u00e9", "R\u00e9seau EU", "\u00dcberlauf", "\u96e8\u6c34",
            "plain ascii", "emoji \U0001F600"
        };

        [Fact]
        public void Ascii_passes_through()
        {
            Assert.Equal("{\"a\": 1}", Json.AsciiEscape("{\"a\": 1}"));
        }

        [Fact]
        public void Latin1_char_escapes()
        {
            Assert.Equal("B\\u00e9ton", Json.AsciiEscape("B\u00e9ton"));
        }

        [Fact]
        public void Astral_char_becomes_surrogate_pair()
        {
            Assert.Equal("\\ud83d\\ude00", Json.AsciiEscape("\U0001F600"));
        }

        [Fact]
        public void Output_is_pure_ascii()
        {
            string text = Json.Dumps(new JObj { { "names", JArr.From(Names) } }, 2);
            Assert.True(text.All(c => c < 128), "non-ASCII char survived into the JSON text");
        }

        [Fact]
        public void Round_trip_exact()
        {
            string text = Json.Dumps(new JObj { { "names", JArr.From(Names) } }, null, true);
            var back = ((JObj)Json.Parse(text)).GetArr("names").Cast<string>().ToArray();
            Assert.Equal(Names, back);
        }

        [Fact]
        public void Dump_writes_same_text()
        {
            string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".json");
            try
            {
                Json.Dump(new JObj { { "n", "caf\u00e9" } }, path, 2);
                Assert.True(File.ReadAllBytes(path).All(b => b < 128));
                Assert.Equal("caf\u00e9", ((JObj)Json.Load(path)).GetStr("n"));
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void Sort_keys()
        {
            string text = Json.Dumps(new JObj { { "b", 1 }, { "a", 2 } }, null, true);
            Assert.True(text.IndexOf("\"a\"") < text.IndexOf("\"b\""));
        }

        [Fact]
        public void Whole_numbers_stay_whole_and_floats_stay_floats()
        {
            var o = (JObj)Json.Parse("{\"i\": 3, \"f\": 3.0, \"e\": 1e3, \"neg\": -2, \"big\": 9007199254740993}");
            Assert.IsType<long>(o["i"]);
            Assert.IsType<double>(o["f"]);
            Assert.IsType<double>(o["e"]);
            Assert.Equal(9007199254740993L, o["big"]);
            Assert.Equal("{\"i\": 3, \"f\": 3.0, \"e\": 1000.0, \"neg\": -2, \"big\": 9007199254740993}", Json.Dumps(o));
            Assert.Equal(3, o.GetInt("f"));
            Assert.Equal(3.0, o.GetDouble("i"));
            Assert.Equal("3", o.GetStr("i"));
        }

        [Fact]
        public void Object_keeps_insertion_order_and_python_accessors()
        {
            var o = new JObj();
            o["z"] = 1; o["a"] = 2; o["m"] = 3;
            o["z"] = 9;                                   // replace keeps position
            Assert.Equal(new[] { "z", "a", "m" }, o.Keys.ToArray());
            o.Remove("a");
            o["a"] = 5;
            Assert.Equal(new[] { "z", "m", "a" }, o.Keys.ToArray());
            Assert.Throws<KeyError>(() => o["missing"]);
            Assert.Null(o.Get("missing"));
            Assert.Equal("d", o.GetStr("missing", "d"));
            Assert.Equal(7, o.SetDefault("n", 7));
            Assert.Equal(7, o.SetDefault("n", 8));
            Assert.Equal(7, o.Pop("n"));
            Assert.False(o.ContainsKey("n"));
            Assert.False(o.GetBool("flag"));
            o["flag"] = "x";
            Assert.True(o.GetBool("flag"));
        }

        [Fact]
        public void Malformed_json_raises_value_error()
        {
            Assert.Throws<ValueError>(() => Json.Parse("{\"a\": }"));
            Assert.Throws<ValueError>(() => Json.Parse("[1, 2"));
            Assert.Throws<ValueError>(() => Json.Parse("{\"a\": 1} x"));
            Assert.Throws<ValueError>(() => Json.Parse(""));
            Assert.Null(Json.LoadObjOrNull(Path.Combine(Path.GetTempPath(), "does-not-exist-" + Path.GetRandomFileName())));
        }

        [Fact]
        public void Bom_and_whitespace_are_tolerated()
        {
            var o = (JObj)Json.Parse("\uFEFF \r\n{ \"a\" : [ 1 , 2 ] }\n");
            Assert.Equal(2, o.GetArr("a").Count);
        }

        [Fact]
        public void Generic_dictionaries_and_lists_serialize()
        {
            var d = new Dictionary<string, double> { { "w", 1.5 }, { "h", 2.0 } };
            Assert.Equal("{\"w\": 1.5, \"h\": 2.0}", Json.Dumps(d));
            Assert.Equal("[1, 2, 3]", Json.Dumps(new List<int> { 1, 2, 3 }));
            Assert.Equal("[\"a\", \"b\"]", Json.Dumps(new[] { "a", "b" }));
            Assert.Equal("[]", Json.Dumps(new List<string>()));
            Assert.Equal("{}", Json.Dumps(new JObj(), 2));
        }

        [Fact]
        public void ReadUtf8Sig_drops_the_bom_and_replaces_bad_bytes()
        {
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllBytes(path, new byte[] { 0xEF, 0xBB, 0xBF, (byte)'a', 0xC3, 0xA9, 0xFF, (byte)'\r', (byte)'\n' });
                Assert.Equal("a\u00e9\ufffd\r\n", PyFile.ReadUtf8Sig(path));
            }
            finally { File.Delete(path); }
        }
    }
}
