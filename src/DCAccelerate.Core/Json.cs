using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace DCAccelerate.Core
{
    /// <summary>
    /// A JSON object: a string-keyed dictionary that remembers insertion
    /// order (so files are written back in the order they were read or
    /// built). Values are JObj, JArr, string, long, double, bool or null -
    /// exactly what Python's json module hands back (dict, list, unicode,
    /// int, float, bool, None), so the ported code keeps the Python shape.
    /// </summary>
    public sealed class JObj : IDictionary<string, object>
    {
        private readonly List<string> _keys = new List<string>();
        private readonly Dictionary<string, object> _map = new Dictionary<string, object>(StringComparer.Ordinal);

        public JObj() { }

        /// <summary>A shallow copy of another mapping (Python dict(other)).</summary>
        public JObj(IEnumerable<KeyValuePair<string, object>> other)
        {
            if (other != null) foreach (var kv in other) this[kv.Key] = kv.Value;
        }

        /// <summary>d[key]: KeyError when absent on read; add-or-replace on write.</summary>
        public object this[string key]
        {
            get
            {
                object v;
                if (!_map.TryGetValue(key, out v)) throw new KeyError(key);
                return v;
            }
            set
            {
                if (!_map.ContainsKey(key)) _keys.Add(key);
                _map[key] = value;
            }
        }

        public int Count { get { return _keys.Count; } }
        public bool IsReadOnly { get { return false; } }
        public ICollection<string> Keys { get { return _keys.AsReadOnly(); } }
        public ICollection<object> Values { get { return _keys.Select(k => _map[k]).ToList(); } }

        public void Add(string key, object value)
        {
            if (_map.ContainsKey(key)) throw new ArgumentException("duplicate key: " + key);
            _keys.Add(key);
            _map[key] = value;
        }

        public void Add(KeyValuePair<string, object> item) { Add(item.Key, item.Value); }
        public bool ContainsKey(string key) { return key != null && _map.ContainsKey(key); }
        public bool TryGetValue(string key, out object value)
        {
            if (key == null) { value = null; return false; }
            return _map.TryGetValue(key, out value);
        }

        public bool Remove(string key)
        {
            if (key == null || !_map.Remove(key)) return false;
            _keys.Remove(key);
            return true;
        }

        public bool Remove(KeyValuePair<string, object> item) { return Remove(item.Key); }
        public void Clear() { _keys.Clear(); _map.Clear(); }
        public bool Contains(KeyValuePair<string, object> item)
        {
            object v;
            return _map.TryGetValue(item.Key, out v) && Equals(v, item.Value);
        }

        public void CopyTo(KeyValuePair<string, object>[] array, int arrayIndex)
        {
            foreach (var k in _keys) array[arrayIndex++] = new KeyValuePair<string, object>(k, _map[k]);
        }

        public IEnumerator<KeyValuePair<string, object>> GetEnumerator()
        {
            // snapshot: Python code happily mutates values while looping over items()
            foreach (var k in _keys.ToArray())
            {
                object v;
                if (_map.TryGetValue(k, out v)) yield return new KeyValuePair<string, object>(k, v);
            }
        }

        IEnumerator IEnumerable.GetEnumerator() { return GetEnumerator(); }

        // ---- Python-style accessors --------------------------------------

        /// <summary>d.get(key, default).</summary>
        public object Get(string key, object dflt = null)
        {
            object v;
            return TryGetValue(key, out v) ? v : dflt;
        }

        /// <summary>d.get(key) as text: a string value as is, a number / bool the way str() prints it, else the default.</summary>
        public string GetStr(string key, string dflt = null)
        {
            object v;
            if (!TryGetValue(key, out v) || v == null) return dflt;
            var s = v as string;
            if (s != null) return s;
            if (v is JObj || v is JArr) return dflt;
            return Py.Str(v);
        }

        /// <summary>d.get(key) as a float: numbers and numeric strings convert, anything else gives the default.</summary>
        public double GetDouble(string key, double dflt = 0.0)
        {
            object v;
            double d;
            if (TryGetValue(key, out v) && !(v is bool) && Py.TryFloat(v, out d)) return d;
            return dflt;
        }

        /// <summary>d.get(key) as a float, or null when absent / not a number.</summary>
        public double? GetDoubleOrNull(string key)
        {
            object v;
            double d;
            if (TryGetValue(key, out v) && !(v is bool) && Py.TryFloat(v, out d)) return d;
            return null;
        }

        /// <summary>d.get(key) as an int: whole numbers (and floats, truncated) convert, anything else gives the default.</summary>
        public int GetInt(string key, int dflt = 0)
        {
            object v;
            if (!TryGetValue(key, out v) || v == null) return dflt;
            if (v is long) return (int)(long)v;
            if (v is int) return (int)v;
            if (v is double) return (int)Math.Truncate((double)v);
            var s = v as string;
            int i;
            if (s != null && Py.TryInt(s, out i)) return i;
            return dflt;
        }

        /// <summary>d.get(key) as a long (ElementId values), or the default.</summary>
        public long GetLong(string key, long dflt = 0)
        {
            object v;
            if (!TryGetValue(key, out v) || v == null) return dflt;
            if (v is long) return (long)v;
            if (v is int) return (int)v;
            if (v is double) return (long)Math.Truncate((double)v);
            var s = v as string;
            long i;
            if (s != null && Py.TryInt(s, out i)) return i;
            return dflt;
        }

        /// <summary>bool(d.get(key, default)) - Python truthiness of the stored value.</summary>
        public bool GetBool(string key, bool dflt = false)
        {
            object v;
            if (!TryGetValue(key, out v)) return dflt;
            return Py.Truthy(v);
        }

        /// <summary>d.get(key) when it is an object, else null.</summary>
        public JObj GetObj(string key)
        {
            object v;
            return TryGetValue(key, out v) ? v as JObj : null;
        }

        /// <summary>d.get(key) when it is an array, else null.</summary>
        public JArr GetArr(string key)
        {
            object v;
            return TryGetValue(key, out v) ? v as JArr : null;
        }

        /// <summary>d.setdefault(key, default).</summary>
        public object SetDefault(string key, object dflt)
        {
            object v;
            if (TryGetValue(key, out v)) return v;
            this[key] = dflt;
            return dflt;
        }

        /// <summary>d.pop(key, default).</summary>
        public object Pop(string key, object dflt = null)
        {
            object v;
            if (!TryGetValue(key, out v)) return dflt;
            Remove(key);
            return v;
        }

        /// <summary>d.update(other).</summary>
        public void Update(IEnumerable<KeyValuePair<string, object>> other)
        {
            if (other == null) return;
            foreach (var kv in other) this[kv.Key] = kv.Value;
        }

        public override string ToString() { return Json.Dumps(this); }
    }

    /// <summary>A JSON array (Python list). Items are JObj, JArr, string, long, double, bool or null.</summary>
    public sealed class JArr : List<object>
    {
        public JArr() { }
        public JArr(IEnumerable<object> items) : base(items) { }

        /// <summary>A JArr from any sequence (strings, numbers, nested values).</summary>
        public static JArr From(IEnumerable items)
        {
            var a = new JArr();
            if (items != null) foreach (var x in items) a.Add(x);
            return a;
        }

        public override string ToString() { return Json.Dumps(this); }
    }

    /// <summary>
    /// JSON reading and writing with Python's json module as the reference:
    /// whole numbers stay whole (1 never becomes 1.0), floats print the way
    /// repr() prints them, and text is written pure ASCII (non-ASCII as
    /// \uXXXX) so no codec can mangle a settings or registry file.
    /// </summary>
    public static class Json
    {
        // =================================================================
        // reading
        // =================================================================

        /// <summary>json.loads(text). Raises ValueError on malformed JSON.</summary>
        public static object Parse(string text)
        {
            if (text == null) throw new ValueError("No JSON object could be decoded");
            var p = new Parser(text);
            p.SkipWs();
            object v = p.ReadValue();
            p.SkipWs();
            if (!p.AtEnd) throw new ValueError("Extra data at position " + p.Pos.ToString(Py.Inv));
            return v;
        }

        /// <summary>json.loads(text) when the document is an object; null when it is anything else.</summary>
        public static JObj ParseObj(string text) { return Parse(text) as JObj; }

        /// <summary>json.load(open(path)): UTF-8 (a BOM is tolerated). Raises on a missing file or malformed JSON.</summary>
        public static object Load(string path)
        {
            return Parse(PyFile.Read(path));
        }

        /// <summary>The object stored in a JSON file; null when the file is missing, unreadable or not an object.</summary>
        public static JObj LoadObjOrNull(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                return Load(path) as JObj;
            }
            catch (Exception) { return null; }
        }

        private sealed class Parser
        {
            private readonly string _s;
            public int Pos;
            public Parser(string s) { _s = s; Pos = 0; if (s.Length > 0 && s[0] == '\uFEFF') Pos = 1; }
            public bool AtEnd { get { return Pos >= _s.Length; } }

            public void SkipWs()
            {
                while (Pos < _s.Length)
                {
                    char c = _s[Pos];
                    if (c == ' ' || c == '\t' || c == '\n' || c == '\r') Pos++; else break;
                }
            }

            private ValueError Err(string what)
            {
                return new ValueError(what + " at position " + Pos.ToString(Py.Inv));
            }

            public object ReadValue()
            {
                if (AtEnd) throw Err("Unexpected end of JSON");
                char c = _s[Pos];
                switch (c)
                {
                    case '{': return ReadObject();
                    case '[': return ReadArray();
                    case '"': return ReadString();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    case 'N': Expect("NaN"); return double.NaN;
                    case 'I': Expect("Infinity"); return double.PositiveInfinity;
                    default:
                        if (c == '-' && Pos + 1 < _s.Length && _s[Pos + 1] == 'I')
                        {
                            Pos++; Expect("Infinity"); return double.NegativeInfinity;
                        }
                        if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber();
                        throw Err("Unexpected character '" + c + "'");
                }
            }

            private void Expect(string word)
            {
                if (string.CompareOrdinal(_s, Pos, word, 0, word.Length) != 0) throw Err("Invalid literal");
                Pos += word.Length;
            }

            private JObj ReadObject()
            {
                var o = new JObj();
                Pos++;
                SkipWs();
                if (!AtEnd && _s[Pos] == '}') { Pos++; return o; }
                while (true)
                {
                    SkipWs();
                    if (AtEnd || _s[Pos] != '"') throw Err("Expecting property name");
                    string key = ReadString();
                    SkipWs();
                    if (AtEnd || _s[Pos] != ':') throw Err("Expecting ':'");
                    Pos++;
                    SkipWs();
                    o[key] = ReadValue();
                    SkipWs();
                    if (AtEnd) throw Err("Unterminated object");
                    if (_s[Pos] == ',') { Pos++; continue; }
                    if (_s[Pos] == '}') { Pos++; return o; }
                    throw Err("Expecting ',' or '}'");
                }
            }

            private JArr ReadArray()
            {
                var a = new JArr();
                Pos++;
                SkipWs();
                if (!AtEnd && _s[Pos] == ']') { Pos++; return a; }
                while (true)
                {
                    SkipWs();
                    a.Add(ReadValue());
                    SkipWs();
                    if (AtEnd) throw Err("Unterminated array");
                    if (_s[Pos] == ',') { Pos++; continue; }
                    if (_s[Pos] == ']') { Pos++; return a; }
                    throw Err("Expecting ',' or ']'");
                }
            }

            private string ReadString()
            {
                Pos++;                                  // opening quote
                StringBuilder sb = null;
                int start = Pos;
                while (true)
                {
                    if (AtEnd) throw Err("Unterminated string");
                    char c = _s[Pos];
                    if (c == '"')
                    {
                        string tail = _s.Substring(start, Pos - start);
                        Pos++;
                        return sb == null ? tail : sb.Append(tail).ToString();
                    }
                    if (c == '\\')
                    {
                        if (sb == null) sb = new StringBuilder();
                        sb.Append(_s, start, Pos - start);
                        Pos++;
                        if (AtEnd) throw Err("Unterminated string");
                        char e = _s[Pos++];
                        switch (e)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (Pos + 4 > _s.Length) throw Err("Invalid \\u escape");
                                int code;
                                if (!int.TryParse(_s.Substring(Pos, 4), NumberStyles.AllowHexSpecifier, Py.Inv, out code))
                                    throw Err("Invalid \\u escape");
                                sb.Append((char)code);
                                Pos += 4;
                                break;
                            default: throw Err("Invalid \\escape");
                        }
                        start = Pos;
                        continue;
                    }
                    Pos++;
                }
            }

            private object ReadNumber()
            {
                int start = Pos;
                bool isFloat = false;
                if (_s[Pos] == '-') Pos++;
                while (Pos < _s.Length)
                {
                    char c = _s[Pos];
                    if (c >= '0' && c <= '9') { Pos++; continue; }
                    if (c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-') { isFloat = true; Pos++; continue; }
                    break;
                }
                string t = _s.Substring(start, Pos - start);
                if (!isFloat)
                {
                    long l;
                    if (long.TryParse(t, NumberStyles.AllowLeadingSign, Py.Inv, out l)) return l;
                }
                double d;
                if (double.TryParse(t, NumberStyles.Float, Py.Inv, out d))
                {
                    // float(text) keeps the sign of "-0.0"; .NET Framework's parser drops it.
                    if (d == 0.0 && t.Length > 0 && t[0] == '-') return -0.0;
                    return d;
                }
                throw Err("Invalid number '" + t + "'");
            }
        }

        // =================================================================
        // writing
        // =================================================================

        /// <summary>
        /// json.dumps(value, indent=..., sort_keys=..., separators=...) exactly as
        /// IronPython 2.7's json module writes it: floats with repr() (17
        /// significant digits), whole numbers with str() (no L), ", " between
        /// items - also when indent is given, so every line that ends in a comma
        /// ends in ", " - and ": " after keys, unless separators say otherwise.
        /// ensureAscii true writes non-ASCII as \uXXXX (pyMEP's ASCII-safe writer).
        /// </summary>
        public static string Dumps(object value, int? indent = null, bool sortKeys = false, bool ensureAscii = true,
                                   string itemSeparator = ", ", string keySeparator = ": ")
        {
            var sb = new StringBuilder();
            var w = new Writer { Indent = indent, SortKeys = sortKeys, Ascii = ensureAscii,
                                 ItemSep = itemSeparator ?? ", ", KeySep = keySeparator ?? ": " };
            w.Write(sb, value, 0);
            return sb.ToString();
        }

        /// <summary>
        /// Write a JSON file the way pyMEP does: ASCII-only text, so accented
        /// names survive any reader. Text-mode newlines (CRLF on Windows).
        /// </summary>
        public static void Dump(object value, string path, int? indent = null, bool sortKeys = false)
        {
            PyFile.Write(path, Dumps(value, indent, sortKeys, true));
        }

        /// <summary>Non-ASCII chars -> \uXXXX JSON escapes (safe on whole JSON text: only string contents change).</summary>
        public static string AsciiEscape(string text)
        {
            StringBuilder sb = null;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c < 0x80) { if (sb != null) sb.Append(c); continue; }
                if (sb == null) { sb = new StringBuilder(text.Length + 16); sb.Append(text, 0, i); }
                sb.Append("\\u").Append(((int)c).ToString("x4", Py.Inv));
            }
            return sb == null ? text : sb.ToString();
        }

        private sealed class Writer
        {
            public int? Indent;
            public bool SortKeys, Ascii;
            public string ItemSep, KeySep;

            public void Write(StringBuilder sb, object v, int level)
            {
                if (v == null) { sb.Append("null"); return; }
                var s = v as string;
                if (s != null) { WriteString(sb, s, Ascii); return; }
                if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
                if (v is double || v is float || v is decimal) { WriteFloat(sb, Py.Float(v)); return; }
                if (v is int || v is long || v is short || v is byte || v is sbyte || v is ushort || v is uint || v is ulong
                    || v is System.Numerics.BigInteger)
                {
                    sb.Append(Py.Str(v));
                    return;
                }
                if (v is char) { WriteString(sb, ((char)v).ToString(), Ascii); return; }
                if (v is Enum) { WriteString(sb, v.ToString(), Ascii); return; }

                var sd = v as IEnumerable<KeyValuePair<string, object>>;
                if (sd != null)
                {
                    var pairs = new List<KeyValuePair<object, object>>();
                    foreach (var kv in sd) pairs.Add(new KeyValuePair<object, object>(kv.Key, kv.Value));
                    WriteObject(sb, pairs, level);
                    return;
                }
                var d = v as IDictionary;
                if (d != null)
                {
                    var pairs = new List<KeyValuePair<object, object>>();
                    foreach (DictionaryEntry e in d) pairs.Add(new KeyValuePair<object, object>(e.Key, e.Value));
                    WriteObject(sb, pairs, level);
                    return;
                }
                var en = v as IEnumerable;
                if (en != null)
                {
                    var items = new List<object>();
                    foreach (var x in en) items.Add(x);
                    if (items.Count == 0) { sb.Append("[]"); return; }
                    sb.Append('[');
                    for (int i = 0; i < items.Count; i++)
                    {
                        if (i > 0) sb.Append(ItemSep);
                        NewLine(sb, level + 1);
                        Write(sb, items[i], level + 1);
                    }
                    NewLine(sb, level);
                    sb.Append(']');
                    return;
                }
                throw new TypeError(Py.Repr(v) + " is not JSON serializable");
            }

            private void WriteObject(StringBuilder sb, List<KeyValuePair<object, object>> list, int level)
            {
                if (list.Count == 0) { sb.Append("{}"); return; }
                // sorted(dct.items(), key=lambda kv: kv[0]) - on the keys as they are, before they become text
                if (SortKeys) list = Py.Sorted(list, p => p.Key);
                sb.Append('{');
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0) sb.Append(ItemSep);
                    NewLine(sb, level + 1);
                    WriteString(sb, KeyText(list[i].Key), Ascii);
                    sb.Append(KeySep);
                    Write(sb, list[i].Value, level + 1);
                }
                NewLine(sb, level);
                sb.Append('}');
            }

            private void NewLine(StringBuilder sb, int level)
            {
                if (Indent == null) return;
                sb.Append('\n').Append(' ', Indent.Value * level);
            }
        }

        private static string KeyText(object key)
        {
            var s = key as string;
            if (s != null) return s;
            if (key == null) return "null";
            if (key is bool) return (bool)key ? "true" : "false";
            if (key is double || key is float || key is decimal)
            {
                double d = Py.Float(key);
                var sb = new StringBuilder();
                WriteFloat(sb, d);
                return sb.ToString();
            }
            return Py.Str(key);
        }

        private static void WriteFloat(StringBuilder sb, double d)
        {
            if (double.IsNaN(d)) sb.Append("NaN");
            else if (double.IsPositiveInfinity(d)) sb.Append("Infinity");
            else if (double.IsNegativeInfinity(d)) sb.Append("-Infinity");
            else sb.Append(Py.ReprFloat(d));
        }

        private static void WriteString(StringBuilder sb, string s, bool ascii)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20 || (ascii && c >= 0x80))
                            sb.Append("\\u").Append(((int)c).ToString("x4", Py.Inv));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }

    /// <summary>
    /// Text files the way the Python sources read and write them.
    /// Always UTF-8 without a byte-order mark.
    /// </summary>
    public static class PyFile
    {
        /// <summary>
        /// os.path.getmtime(path) as IronPython 2.7.12 gives it on Windows: an int of
        /// WHOLE seconds since the epoch. Its stat computes
        /// (long)(ticks / 10000000.0 - 62135596800.0) from the UTC write time, and so does
        /// this, in the same double arithmetic. Raises when the path does not exist.
        /// </summary>
        public static long GetMtime(string path)
        {
            DateTime t;
            if (File.Exists(path)) t = File.GetLastWriteTimeUtc(path);
            else if (Directory.Exists(path)) t = Directory.GetLastWriteTimeUtc(path);
            else throw new IOException(Py.Fmt("[Errno 2] No such file or directory: '{0}'", path));
            return (long)((double)t.Ticks / 10000000.0 - 62135596800.0);
        }

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        /// <summary>
        /// open(path).read(): UTF-8 text (BOM dropped; bytes that are not valid
        /// UTF-8 fall back to Windows-1252), with every line ending read as "\n".
        /// </summary>
        public static string Read(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            return Decode(bytes).Replace("\r\n", "\n").Replace('\r', '\n');
        }

        /// <summary>The text of a file exactly as stored (no newline translation).</summary>
        public static string ReadRaw(string path)
        {
            return Decode(File.ReadAllBytes(path));
        }

        /// <summary>
        /// open(path, "rb").read().decode("utf-8-sig", "replace"): a leading BOM
        /// dropped, bytes that are not valid UTF-8 become U+FFFD (IronPython's
        /// decode uses the same .NET replacement fallback), line endings kept.
        /// </summary>
        public static string ReadUtf8Sig(string path)
        {
            byte[] raw = File.ReadAllBytes(path);
            int skip = (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
            return new UTF8Encoding(false, false).GetString(raw, skip, raw.Length - skip);
        }

        private static string Decode(byte[] bytes)
        {
            int skip = (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) ? 3 : 0;
            try
            {
                return new UTF8Encoding(false, true).GetString(bytes, skip, bytes.Length - skip);
            }
            catch (DecoderFallbackException)
            {
                // an ANSI file (Excel "CSV (comma delimited)"): Latin-1 keeps every byte
                var sb = new StringBuilder(bytes.Length);
                for (int i = skip; i < bytes.Length; i++) sb.Append((char)bytes[i]);
                return sb.ToString();
            }
        }

        /// <summary>
        /// open(path, "w").write(text).
        /// newline null  = text mode: "\n" becomes the platform line ending (CRLF on Windows);
        /// newline "\n" or "" = written exactly as given.
        /// </summary>
        public static void Write(string path, string text, string newline = null)
        {
            if (newline == null && Environment.NewLine != "\n")
                text = text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
            File.WriteAllText(path, text, Utf8NoBom);
        }

        /// <summary>open(path, "a").write(text), text mode.</summary>
        public static void Append(string path, string text, string newline = null)
        {
            if (newline == null && Environment.NewLine != "\n")
                text = text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
            File.AppendAllText(path, text, Utf8NoBom);
        }
    }
}
