using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;

namespace DCForge.Core
{
    /// <summary>Python's ValueError, for ports of code that raises / catches it by name.</summary>
    public class ValueError : Exception
    {
        public ValueError() { }
        public ValueError(string message) : base(message) { }
        public ValueError(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>Python's KeyError, for ports of code that raises / catches it by name.</summary>
    public class KeyError : Exception
    {
        public KeyError() { }
        public KeyError(string message) : base(message) { }
    }

    /// <summary>Python's RuntimeError, for ports of code that raises / catches it by name.</summary>
    public class RuntimeError : Exception
    {
        public RuntimeError() { }
        public RuntimeError(string message) : base(message) { }
        public RuntimeError(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>
    /// Python semantics, reproduced exactly, for code ported from pyMEP's
    /// IronPython 2.7 sources: str()/repr() of numbers, str.format and the
    /// % operator (so every message keeps its original format string),
    /// round(), int()/float() parsing, floor division and the string
    /// methods whose .NET namesakes behave differently.
    ///
    /// Everything here is culture-invariant: a German or French Windows
    /// must print and parse "1.5", never "1,5".
    /// </summary>
    public static partial class Py
    {
        public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // =================================================================
        // truthiness
        // =================================================================

        /// <summary>Python truthiness: None, False, 0, 0.0, "" and empty containers are false.</summary>
        public static bool Truthy(object o)
        {
            if (o == null) return false;
            if (o is bool) return (bool)o;
            if (o is string) return ((string)o).Length > 0;
            if (o is double) return (double)o != 0.0;
            if (o is float) return (float)o != 0f;
            if (o is int) return (int)o != 0;
            if (o is long) return (long)o != 0L;
            if (o is decimal) return (decimal)o != 0m;
            if (o is ICollection) return ((ICollection)o).Count > 0;
            if (o is IEnumerable)
            {
                foreach (var _ in (IEnumerable)o) return true;
                return false;
            }
            return true;
        }

        // =================================================================
        // str() / repr()
        // =================================================================

        /// <summary>Python 2 str(o): floats print with 12 significant digits, bools as True/False, None as None.</summary>
        public static string Str(object o)
        {
            if (o == null) return "None";
            var s = o as string;
            if (s != null) return s;
            if (o is bool) return (bool)o ? "True" : "False";
            if (o is double) return StrFloat((double)o);
            if (o is float) return StrFloat(FloatToDouble((float)o));
            if (o is decimal) return ((decimal)o).ToString(Inv);
            if (o is char) return ((char)o).ToString();
            if (IsIntegral(o)) return ((IFormattable)o).ToString(null, Inv);
            if (o is Enum) return o.ToString();
            if (o is IDictionary || o is IDictionary<string, object> || (o is IEnumerable) || IsTuple(o)) return Repr(o);
            var f = o as IFormattable;
            if (f != null) return f.ToString(null, Inv);
            return o.ToString();
        }

        /// <summary>Python 2 (IronPython) repr(o).</summary>
        public static string Repr(object o)
        {
            if (o == null) return "None";
            var s = o as string;
            if (s != null) return ReprString(s);
            if (o is bool) return (bool)o ? "True" : "False";
            if (o is double) return ReprFloat((double)o);
            if (o is float) return ReprFloat(FloatToDouble((float)o));
            if (o is char) return ReprString(((char)o).ToString());
            if (IsIntegral(o)) return ((IFormattable)o).ToString(null, Inv);
            if (IsTuple(o))
            {
                var items = TupleItems(o);
                if (items.Count == 1) return "(" + Repr(items[0]) + ",)";
                return "(" + string.Join(", ", items.Select(Repr)) + ")";
            }
            var sd = o as IDictionary<string, object>;
            if (sd != null)
            {
                var parts = new List<string>();
                foreach (var e in sd) parts.Add(ReprString(e.Key) + ": " + Repr(e.Value));
                return "{" + string.Join(", ", parts) + "}";
            }
            var d = o as IDictionary;
            if (d != null)
            {
                var parts = new List<string>();
                foreach (DictionaryEntry e in d) parts.Add(Repr(e.Key) + ": " + Repr(e.Value));
                return "{" + string.Join(", ", parts) + "}";
            }
            if (IsSet(o))
            {
                var parts = new List<string>();
                foreach (var x in (IEnumerable)o) parts.Add(Repr(x));
                return "set([" + string.Join(", ", parts) + "])";
            }
            var en = o as IEnumerable;
            if (en != null)
            {
                var parts = new List<string>();
                foreach (var x in en) parts.Add(Repr(x));
                return "[" + string.Join(", ", parts) + "]";
            }
            return Str(o);
        }

        private static bool IsIntegral(object o)
        {
            return o is int || o is long || o is short || o is byte || o is sbyte ||
                   o is ushort || o is uint || o is ulong;
        }

        private static bool IsTuple(object o)
        {
            var t = o.GetType();
            if (!t.IsGenericType) return false;
            var n = t.FullName ?? "";
            return n.StartsWith("System.ValueTuple`", StringComparison.Ordinal) ||
                   n.StartsWith("System.Tuple`", StringComparison.Ordinal);
        }

        private static List<object> TupleItems(object o)
        {
            var res = new List<object>();
            var t = o.GetType();
            for (int i = 1; i <= 8; i++)
            {
                string name = i == 8 ? "Rest" : "Item" + i.ToString(Inv);
                var fi = t.GetField(name);
                if (fi != null) { res.Add(fi.GetValue(o)); continue; }
                var pi = t.GetProperty(name);
                if (pi != null) { res.Add(pi.GetValue(o, null)); continue; }
                break;
            }
            return res;
        }

        private static bool IsSet(object o)
        {
            foreach (var i in o.GetType().GetInterfaces())
                if (i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ISet<>)) return true;
            return false;
        }

        /// <summary>A float32 widened the way its shortest decimal form reads (1.1f -> 1.1, not 1.10000002384186).</summary>
        private static double FloatToDouble(float f)
        {
            if (float.IsNaN(f) || float.IsInfinity(f)) return f;
            return double.Parse(f.ToString("R", Inv), NumberStyles.Float, Inv);
        }

        /// <summary>repr() of a string the way IronPython 2.7 prints it: 'text', with a u prefix only when non-ASCII.</summary>
        public static string ReprString(string s)
        {
            bool hasSingle = s.IndexOf('\'') >= 0, hasDouble = s.IndexOf('"') >= 0;
            char q = (hasSingle && !hasDouble) ? '"' : '\'';
            var sb = new StringBuilder();
            bool nonAscii = false;
            foreach (char c in s)
            {
                if (c == q || c == '\\') { sb.Append('\\').Append(c); }
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c < 0x20 || c == 0x7f) sb.Append("\\x").Append(((int)c).ToString("x2", Inv));
                else if (c < 0x80) sb.Append(c);
                else if (c <= 0xff) { nonAscii = true; sb.Append("\\x").Append(((int)c).ToString("x2", Inv)); }
                else { nonAscii = true; sb.Append("\\u").Append(((int)c).ToString("x4", Inv)); }
            }
            return (nonAscii ? "u" : "") + q + sb + q;
        }

        /// <summary>Python 2 str(float): 12 significant digits, always a decimal point ("3.0", "0.1", "1e+16").</summary>
        public static string StrFloat(double d)
        {
            return AddDotZero(FormatG(d, 12, false));
        }

        private static string AddDotZero(string s)
        {
            foreach (char c in s)
                if (c == '.' || c == 'e' || c == 'n' || c == 'i') return s;   // 1.5 / 1e+16 / nan / inf
            return s + ".0";
        }

        /// <summary>Python repr(float): the shortest text that reads back as the same double ("0.1", "1e-05", "1e+16").</summary>
        public static string ReprFloat(double d)
        {
            if (double.IsNaN(d)) return "nan";
            if (double.IsPositiveInfinity(d)) return "inf";
            if (double.IsNegativeInfinity(d)) return "-inf";
            if (d == 0.0) return IsNegative(d) ? "-0.0" : "0.0";
            string digits; int exp; bool neg;
            ShortestDigits(d, out neg, out digits, out exp);
            int decpt = exp + 1;                       // value = 0.DIGITS x 10^decpt
            var sb = new StringBuilder();
            if (neg) sb.Append('-');
            if (decpt <= -4 || decpt > 16)
            {
                sb.Append(digits[0]);
                if (digits.Length > 1) sb.Append('.').Append(digits, 1, digits.Length - 1);
                AppendExp(sb, exp);
            }
            else if (decpt <= 0)
            {
                sb.Append("0.").Append('0', -decpt).Append(digits);
            }
            else if (decpt >= digits.Length)
            {
                sb.Append(digits).Append('0', decpt - digits.Length).Append(".0");
            }
            else
            {
                sb.Append(digits, 0, decpt).Append('.').Append(digits, decpt, digits.Length - decpt);
            }
            return sb.ToString();
        }

        private static void AppendExp(StringBuilder sb, int exp)
        {
            sb.Append('e').Append(exp < 0 ? '-' : '+');
            int a = Math.Abs(exp);
            if (a < 10) sb.Append('0');
            sb.Append(a.ToString(Inv));
        }

        private static bool IsNegative(double d)
        {
            return d < 0.0 || (d == 0.0 && 1.0 / d < 0.0);
        }

        /// <summary>Shortest round-tripping significant digits of |d| (no trailing zeros) and the decimal exponent of the first digit.</summary>
        private static void ShortestDigits(double d, out bool neg, out string digits, out int exp)
        {
            neg = d < 0.0;
            double a = Math.Abs(d);
            string s = null;
            // 15 digits always survive text -> double -> text for a normal double, so the
            // 15-digit form (zeros trimmed) IS the shortest one when it reads back equal;
            // subnormals carry fewer bits, so they are searched from one digit up.
            int from = a < 2.2250738585072014e-308 ? 1 : 15;
            for (int p = from; p <= 17; p++)
            {
                s = a.ToString("E" + (p - 1).ToString(Inv), Inv);
                double back;
                if (double.TryParse(s, NumberStyles.Float, Inv, out back) && back == a) break;
            }
            SplitExp(s, out digits, out exp);
            digits = digits.TrimEnd('0');
            if (digits.Length == 0) digits = "0";
        }

        /// <summary>"d.dddE+xxx" -> ("dddd", exponent).</summary>
        private static void SplitExp(string s, out string digits, out int exp)
        {
            int e = s.IndexOf('E');
            string mant = s.Substring(0, e);
            exp = int.Parse(s.Substring(e + 1), NumberStyles.AllowLeadingSign, Inv);
            digits = mant.Replace(".", "").Replace("-", "");
        }

        // =================================================================
        // number formatting
        // =================================================================

        /// <summary>Fixed-point text, e.g. F(3.14159, 2) -> "3.14" (Python "{:.2f}").</summary>
        public static string F(double value, int decimals)
        {
            if (double.IsNaN(value)) return "nan";
            if (double.IsInfinity(value)) return value > 0 ? "inf" : "-inf";
            return value.ToString("F" + decimals.ToString(Inv), Inv);
        }

        /// <summary>Python "%g" / "{:g}": <paramref name="precision"/> significant digits, trailing zeros dropped.</summary>
        public static string G(double value, int precision = 6)
        {
            return FormatG(value, precision, false);
        }

        internal static string FormatG(double x, int precision, bool alt)
        {
            if (double.IsNaN(x)) return "nan";
            if (double.IsPositiveInfinity(x)) return "inf";
            if (double.IsNegativeInfinity(x)) return "-inf";
            if (precision <= 0) precision = 1;
            bool neg = IsNegative(x);
            double a = Math.Abs(x);
            string digits; int exp;
            if (a == 0.0) { digits = new string('0', precision); exp = 0; }
            else SplitExp(a.ToString("E" + (precision - 1).ToString(Inv), Inv), out digits, out exp);

            var sb = new StringBuilder();
            if (neg) sb.Append('-');
            if (exp >= -4 && exp < precision)
            {
                string ip, fp;
                if (exp >= 0) { ip = digits.Substring(0, exp + 1); fp = digits.Substring(exp + 1); }
                else { ip = "0"; fp = new string('0', -exp - 1) + digits; }
                if (!alt) fp = fp.TrimEnd('0');
                sb.Append(ip);
                if (fp.Length > 0 || alt) sb.Append('.').Append(fp);
            }
            else
            {
                string fp = digits.Substring(1);
                if (!alt) fp = fp.TrimEnd('0');
                sb.Append(digits[0]);
                if (fp.Length > 0 || alt) sb.Append('.').Append(fp);
                AppendExp(sb, exp);
            }
            return sb.ToString();
        }

        private static string FormatE(double x, int precision, bool upper)
        {
            if (double.IsNaN(x)) return upper ? "NAN" : "nan";
            if (double.IsInfinity(x)) return (x < 0 ? "-" : "") + (upper ? "INF" : "inf");
            string pat = precision > 0 ? "0." + new string('0', precision) : "0";
            string s = x.ToString(pat + "e+00", Inv);
            return upper ? s.ToUpperInvariant() : s;
        }

        // =================================================================
        // round / int / float
        // =================================================================

        /// <summary>IronPython 2.7 round(x): half away from zero, returns a float.</summary>
        public static double Round(double x)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) return x;
            return Math.Round(x, MidpointRounding.AwayFromZero);
        }

        /// <summary>IronPython 2.7 round(x, n): scale by 10^n, round half away from zero, scale back.</summary>
        public static double Round(double x, int ndigits)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) return x;
            if (ndigits >= 0)
            {
                if (ndigits > 308) return x;
                double p = Math.Pow(10.0, ndigits);
                return Math.Round(x * p, MidpointRounding.AwayFromZero) / p;
            }
            if (ndigits >= -308)
            {
                double p = Math.Pow(10.0, -ndigits);
                return Math.Round(x / p, MidpointRounding.AwayFromZero) * p;
            }
            return IsNegative(x) ? -0.0 : 0.0;
        }

        /// <summary>int(round(x)) - the usual "nearest whole number" idiom.</summary>
        public static int RoundInt(double x)
        {
            return (int)Round(x);
        }

        /// <summary>Python int(x) on a float: truncates toward zero.</summary>
        public static int Int(double x)
        {
            return (int)Math.Truncate(x);
        }

        /// <summary>Python int("12"): surrounding whitespace allowed, digits only. Raises ValueError otherwise.</summary>
        public static int Int(string s)
        {
            long v;
            if (!TryInt(s, out v)) throw new ValueError("invalid literal for int() with base 10: " + ReprString(s ?? ""));
            return checked((int)v);
        }

        public static bool TryInt(string s, out long value)
        {
            value = 0;
            if (s == null) return false;
            string t = s.Trim();
            if (t.Length == 0) return false;
            int i = (t[0] == '+' || t[0] == '-') ? 1 : 0;
            if (i == t.Length) return false;
            for (int k = i; k < t.Length; k++) if (t[k] < '0' || t[k] > '9') return false;
            return long.TryParse(t, NumberStyles.AllowLeadingSign, Inv, out value);
        }

        public static bool TryInt(string s, out int value)
        {
            long v;
            value = 0;
            if (!TryInt(s, out v) || v < int.MinValue || v > int.MaxValue) return false;
            value = (int)v;
            return true;
        }

        /// <summary>Python float("1.5"): raises ValueError when the text is not a number.</summary>
        public static double Float(string s)
        {
            double v;
            if (!TryFloat(s, out v)) throw new ValueError("could not convert string to float: " + (s ?? ""));
            return v;
        }

        /// <summary>Python float(x) for a value that may be a number, a numeric string or a bool. Raises ValueError otherwise.</summary>
        public static double Float(object o)
        {
            double v;
            if (!TryFloat(o, out v)) throw new ValueError("could not convert to float: " + Str(o));
            return v;
        }

        /// <summary>
        /// Python float(text) without the exception: decimal point only, optional exponent,
        /// surrounding whitespace allowed, "inf"/"nan" accepted - and never a comma.
        /// </summary>
        public static bool TryFloat(string s, out double value)
        {
            value = 0.0;
            if (s == null) return false;
            string t = s.Trim();
            if (t.Length == 0) return false;
            string low = t.ToLowerInvariant();
            string body = (low[0] == '+' || low[0] == '-') ? low.Substring(1) : low;
            if (body == "inf" || body == "infinity")
            {
                value = low[0] == '-' ? double.NegativeInfinity : double.PositiveInfinity;
                return true;
            }
            if (body == "nan") { value = double.NaN; return true; }
            // digits, one optional '.', optional exponent - nothing else (no thousands
            // separators, no hex, no currency), whatever .NET would otherwise accept
            int i = (t[0] == '+' || t[0] == '-') ? 1 : 0;
            int digits = 0; bool dot = false;
            for (; i < t.Length; i++)
            {
                char c = t[i];
                if (c >= '0' && c <= '9') { digits++; continue; }
                if (c == '.' && !dot) { dot = true; continue; }
                break;
            }
            if (digits == 0) return false;
            if (i < t.Length)
            {
                if (t[i] != 'e' && t[i] != 'E') return false;
                i++;
                if (i < t.Length && (t[i] == '+' || t[i] == '-')) i++;
                int ed = 0;
                for (; i < t.Length; i++)
                {
                    if (t[i] < '0' || t[i] > '9') return false;
                    ed++;
                }
                if (ed == 0) return false;
            }
            if (double.TryParse(t, NumberStyles.Float, Inv, out value)) return true;
            // syntactically a number but out of range on older runtimes: Python gives +-inf
            value = t[0] == '-' ? double.NegativeInfinity : double.PositiveInfinity;
            return true;
        }

        public static bool TryFloat(object o, out double value)
        {
            value = 0.0;
            if (o == null) return false;
            if (o is double) { value = (double)o; return true; }
            if (o is float) { value = FloatToDouble((float)o); return true; }
            if (o is bool) { value = (bool)o ? 1.0 : 0.0; return true; }
            if (o is decimal) { value = (double)(decimal)o; return true; }
            if (IsIntegral(o)) { value = Convert.ToDouble(o, Inv); return true; }
            var s = o as string;
            if (s != null) return TryFloat(s, out value);
            return false;
        }

        /// <summary>float(text) or a fallback when the text is not a number (the "try: float(x) except: default" idiom).</summary>
        public static double FloatOr(object o, double fallback)
        {
            double v;
            return TryFloat(o, out v) ? v : fallback;
        }

        // =================================================================
        // integer / float arithmetic that differs from C#
        // =================================================================

        /// <summary>Python a // b for ints (floors toward negative infinity; C# truncates toward zero).</summary>
        public static int FloorDiv(int a, int b)
        {
            int q = a / b;
            if ((a % b != 0) && ((a < 0) != (b < 0))) q--;
            return q;
        }

        public static long FloorDiv(long a, long b)
        {
            long q = a / b;
            if ((a % b != 0) && ((a < 0) != (b < 0))) q--;
            return q;
        }

        /// <summary>Python a // b for floats.</summary>
        public static double FloorDiv(double a, double b)
        {
            return Math.Floor(a / b);
        }

        /// <summary>Python a % b for ints (result takes the sign of b).</summary>
        public static int Mod(int a, int b)
        {
            int r = a % b;
            if (r != 0 && ((r < 0) != (b < 0))) r += b;
            return r;
        }

        public static long Mod(long a, long b)
        {
            long r = a % b;
            if (r != 0 && ((r < 0) != (b < 0))) r += b;
            return r;
        }

        /// <summary>Python a % b for floats (result takes the sign of b).</summary>
        public static double Mod(double a, double b)
        {
            double r = a % b;   // C# % is fmod: sign of a
            if (r != 0.0 && ((r < 0.0) != (b < 0.0))) r += b;
            return r;
        }

        public static double Degrees(double radians) { return radians * 180.0 / Math.PI; }
        public static double Radians(double degrees) { return degrees * Math.PI / 180.0; }

        /// <summary>math.hypot(x, y).</summary>
        public static double Hypot(double x, double y) { return Math.Sqrt(x * x + y * y); }

        /// <summary>math.copysign(x, y).</summary>
        public static double CopySign(double x, double y)
        {
            double a = Math.Abs(x);
            return IsNegative(y) ? -a : a;
        }

        /// <summary>max(lo, min(hi, v)).</summary>
        public static double Clamp(double v, double lo, double hi)
        {
            return Math.Max(lo, Math.Min(hi, v));
        }

        public static int Clamp(int v, int lo, int hi)
        {
            return Math.Max(lo, Math.Min(hi, v));
        }

        // =================================================================
        // strings
        // =================================================================

        /// <summary>s.split(): on runs of whitespace, no empty strings.</summary>
        public static List<string> Split(string s)
        {
            var res = new List<string>();
            if (s == null) return res;
            int i = 0, n = s.Length;
            while (i < n)
            {
                while (i < n && char.IsWhiteSpace(s[i])) i++;
                if (i >= n) break;
                int j = i;
                while (j < n && !char.IsWhiteSpace(s[j])) j++;
                res.Add(s.Substring(i, j - i));
                i = j;
            }
            return res;
        }

        /// <summary>s.split(sep[, maxsplit]): empty strings are kept, exactly like Python.</summary>
        public static List<string> Split(string s, string sep, int maxsplit = -1)
        {
            if (string.IsNullOrEmpty(sep)) throw new ValueError("empty separator");
            var res = new List<string>();
            int start = 0;
            while (maxsplit < 0 || res.Count < maxsplit)
            {
                int i = s.IndexOf(sep, start, StringComparison.Ordinal);
                if (i < 0) break;
                res.Add(s.Substring(start, i - start));
                start = i + sep.Length;
            }
            res.Add(s.Substring(start));
            return res;
        }

        /// <summary>s.rsplit(sep[, maxsplit]).</summary>
        public static List<string> RSplit(string s, string sep, int maxsplit = -1)
        {
            if (string.IsNullOrEmpty(sep)) throw new ValueError("empty separator");
            var res = new List<string>();
            int end = s.Length;
            while (maxsplit < 0 || res.Count < maxsplit)
            {
                int i = end - sep.Length >= 0 ? s.LastIndexOf(sep, end - 1, StringComparison.Ordinal) : -1;
                if (end == 0) i = -1;
                if (i < 0) break;
                res.Add(s.Substring(i + sep.Length, end - i - sep.Length));
                end = i;
            }
            res.Add(s.Substring(0, end));
            res.Reverse();
            return res;
        }

        /// <summary>s.splitlines(): splits on \n, \r\n and \r; no trailing empty line.</summary>
        public static List<string> SplitLines(string s)
        {
            var res = new List<string>();
            if (string.IsNullOrEmpty(s)) return res;
            int start = 0, i = 0, n = s.Length;
            while (i < n)
            {
                char c = s[i];
                if (c == '\n' || c == '\r')
                {
                    res.Add(s.Substring(start, i - start));
                    if (c == '\r' && i + 1 < n && s[i + 1] == '\n') i++;
                    start = i + 1;
                }
                i++;
            }
            if (start < n) res.Add(s.Substring(start));
            return res;
        }

        /// <summary>s.partition(sep): (head, sep, tail), or (s, "", "") when sep is absent.</summary>
        public static string[] Partition(string s, string sep)
        {
            int i = s.IndexOf(sep, StringComparison.Ordinal);
            if (i < 0) return new[] { s, "", "" };
            return new[] { s.Substring(0, i), sep, s.Substring(i + sep.Length) };
        }

        /// <summary>s.rpartition(sep): (head, sep, tail), or ("", "", s) when sep is absent.</summary>
        public static string[] RPartition(string s, string sep)
        {
            int i = s.LastIndexOf(sep, StringComparison.Ordinal);
            if (i < 0) return new[] { "", "", s };
            return new[] { s.Substring(0, i), sep, s.Substring(i + sep.Length) };
        }

        /// <summary>s.strip(chars): strips any of the given characters from both ends (whitespace when chars is null).</summary>
        public static string Strip(string s, string chars = null)
        {
            if (s == null) return null;
            return chars == null ? s.Trim() : s.Trim(chars.ToCharArray());
        }

        public static string LStrip(string s, string chars = null)
        {
            if (s == null) return null;
            return chars == null ? s.TrimStart() : s.TrimStart(chars.ToCharArray());
        }

        public static string RStrip(string s, string chars = null)
        {
            if (s == null) return null;
            return chars == null ? s.TrimEnd() : s.TrimEnd(chars.ToCharArray());
        }

        /// <summary>Ordinal s.startswith(prefix) (the .NET default is culture-sensitive).</summary>
        public static bool StartsWith(string s, string prefix)
        {
            return s != null && prefix != null && s.StartsWith(prefix, StringComparison.Ordinal);
        }

        /// <summary>Ordinal s.endswith(suffix).</summary>
        public static bool EndsWith(string s, string suffix)
        {
            return s != null && suffix != null && s.EndsWith(suffix, StringComparison.Ordinal);
        }

        /// <summary>sub in s (ordinal).</summary>
        public static bool In(string sub, string s)
        {
            return s != null && sub != null && s.IndexOf(sub, StringComparison.Ordinal) >= 0;
        }

        /// <summary>s.find(sub[, start]): ordinal, -1 when absent.</summary>
        public static int Find(string s, string sub, int start = 0)
        {
            if (start < 0) start = Math.Max(0, s.Length + start);
            if (start > s.Length) return -1;
            return s.IndexOf(sub, start, StringComparison.Ordinal);
        }

        /// <summary>s.rfind(sub): ordinal, -1 when absent.</summary>
        public static int RFind(string s, string sub)
        {
            return s.LastIndexOf(sub, StringComparison.Ordinal);
        }

        /// <summary>s.count(sub): non-overlapping occurrences.</summary>
        public static int Count(string s, string sub)
        {
            if (string.IsNullOrEmpty(sub)) return s.Length + 1;
            int n = 0, i = 0;
            while ((i = s.IndexOf(sub, i, StringComparison.Ordinal)) >= 0) { n++; i += sub.Length; }
            return n;
        }

        /// <summary>s * n.</summary>
        public static string Mul(string s, int n)
        {
            if (n <= 0 || string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length * n);
            for (int i = 0; i < n; i++) sb.Append(s);
            return sb.ToString();
        }

        /// <summary>s.zfill(width).</summary>
        public static string ZFill(string s, int width)
        {
            if (s.Length >= width) return s;
            if (s.Length > 0 && (s[0] == '-' || s[0] == '+'))
                return s[0] + new string('0', width - s.Length) + s.Substring(1);
            return new string('0', width - s.Length) + s;
        }

        /// <summary>s.capitalize(): first character upper, the rest lower.</summary>
        public static string Capitalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return s.Substring(0, 1).ToUpperInvariant() + s.Substring(1).ToLowerInvariant();
        }

        /// <summary>s.title(): each run of letters gets a leading capital.</summary>
        public static string Title(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new StringBuilder(s.Length);
            bool prevCased = false;
            foreach (char c in s)
            {
                if (char.IsLetter(c))
                {
                    sb.Append(prevCased ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c));
                    prevCased = true;
                }
                else { sb.Append(c); prevCased = false; }
            }
            return sb.ToString();
        }

        /// <summary>s.isdigit(): non-empty and all digits.</summary>
        public static bool IsDigit(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s) if (!char.IsDigit(c)) return false;
            return true;
        }

        /// <summary>s.isalpha(): non-empty and all letters.</summary>
        public static bool IsAlpha(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s) if (!char.IsLetter(c)) return false;
            return true;
        }

        /// <summary>s.isalnum(): non-empty and all letters or digits.</summary>
        public static bool IsAlnum(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s) if (!char.IsLetterOrDigit(c)) return false;
            return true;
        }

        /// <summary>s.isspace(): non-empty and all whitespace.</summary>
        public static bool IsSpace(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s) if (!char.IsWhiteSpace(c)) return false;
            return true;
        }

        /// <summary>s[start:stop] with Python's negative / out-of-range index rules.</summary>
        public static string Slice(string s, int? start = null, int? stop = null)
        {
            int n = s.Length;
            int a = NormIndex(start, n, 0), b = NormIndex(stop, n, n);
            return b > a ? s.Substring(a, b - a) : "";
        }

        /// <summary>list[start:stop] with Python's negative / out-of-range index rules (a new list).</summary>
        public static List<T> Slice<T>(IList<T> list, int? start = null, int? stop = null)
        {
            int n = list.Count;
            int a = NormIndex(start, n, 0), b = NormIndex(stop, n, n);
            var res = new List<T>(Math.Max(0, b - a));
            for (int i = a; i < b; i++) res.Add(list[i]);
            return res;
        }

        private static int NormIndex(int? idx, int n, int dflt)
        {
            if (idx == null) return dflt;
            int i = idx.Value;
            if (i < 0) i += n;
            if (i < 0) i = 0;
            if (i > n) i = n;
            return i;
        }

        /// <summary>list[i] with Python's negative index rule.</summary>
        public static T At<T>(IList<T> list, int index)
        {
            return list[index < 0 ? list.Count + index : index];
        }

        // =================================================================
        // dictionaries and sequences
        // =================================================================

        /// <summary>d.get(key, default).</summary>
        public static TV Get<TK, TV>(IDictionary<TK, TV> d, TK key, TV dflt = default(TV))
        {
            TV v;
            if (d != null && key != null && d.TryGetValue(key, out v)) return v;
            return dflt;
        }

        /// <summary>d.setdefault(key, default).</summary>
        public static TV SetDefault<TK, TV>(IDictionary<TK, TV> d, TK key, TV dflt)
        {
            TV v;
            if (d.TryGetValue(key, out v)) return v;
            d[key] = dflt;
            return dflt;
        }

        /// <summary>d.pop(key, default).</summary>
        public static TV Pop<TK, TV>(IDictionary<TK, TV> d, TK key, TV dflt = default(TV))
        {
            TV v;
            if (d.TryGetValue(key, out v)) { d.Remove(key); return v; }
            return dflt;
        }

        /// <summary>min(items, key=f): the FIRST smallest, like Python. Throws ValueError on an empty sequence.</summary>
        public static T MinBy<T, TKey>(IEnumerable<T> items, Func<T, TKey> key)
        {
            var cmp = KeyComparer<TKey>();
            bool any = false; T best = default(T); TKey bk = default(TKey);
            foreach (var it in items)
            {
                var k = key(it);
                if (!any || cmp.Compare(k, bk) < 0) { best = it; bk = k; any = true; }
            }
            if (!any) throw new ValueError("min() arg is an empty sequence");
            return best;
        }

        /// <summary>max(items, key=f): the FIRST largest, like Python. Throws ValueError on an empty sequence.</summary>
        public static T MaxBy<T, TKey>(IEnumerable<T> items, Func<T, TKey> key)
        {
            var cmp = KeyComparer<TKey>();
            bool any = false; T best = default(T); TKey bk = default(TKey);
            foreach (var it in items)
            {
                var k = key(it);
                if (!any || cmp.Compare(k, bk) > 0) { best = it; bk = k; any = true; }
            }
            if (!any) throw new ValueError("max() arg is an empty sequence");
            return best;
        }

        /// <summary>
        /// list.sort(key=f) / sorted(list, key=f): STABLE, like Python (List.Sort is not).
        /// Keys compare the way Python compares them: strings ordinally, tuples
        /// item by item - so a key may be a value tuple such as (name, size) -
        /// and None (null) before everything else.
        /// </summary>
        public static void Sort<T, TKey>(List<T> list, Func<T, TKey> key, bool reverse = false)
        {
            var cmp = KeyComparer<TKey>();
            var sorted = reverse ? list.OrderByDescending(key, cmp).ToList() : list.OrderBy(key, cmp).ToList();
            list.Clear();
            list.AddRange(sorted);
        }

        /// <summary>list.sort() without a key (strings ordinal, tuples item by item). Stable.</summary>
        public static void Sort<T>(List<T> list, bool reverse = false)
        {
            Sort(list, x => x, reverse);
        }

        /// <summary>sorted(items, key=f): a new, stably sorted list. String keys compare ordinally.</summary>
        public static List<T> Sorted<T, TKey>(IEnumerable<T> items, Func<T, TKey> key, bool reverse = false)
        {
            var cmp = KeyComparer<TKey>();
            return reverse ? items.OrderByDescending(key, cmp).ToList() : items.OrderBy(key, cmp).ToList();
        }

        /// <summary>sorted(items) for strings (ordinal, like Python) or any IComparable.</summary>
        public static List<T> Sorted<T>(IEnumerable<T> items, bool reverse = false)
        {
            var cmp = KeyComparer<T>();
            return reverse ? items.OrderByDescending(x => x, cmp).ToList() : items.OrderBy(x => x, cmp).ToList();
        }

        /// <summary>
        /// The comparer behind Sort / Sorted / MinBy / MaxBy - also handy for
        /// OrderBy(key, Py.KeyComparer&lt;TKey&gt;()) and ThenBy.
        /// </summary>
        public static IComparer<TKey> KeyComparer<TKey>()
        {
            Type t = typeof(TKey);
            if (t == typeof(string)) return (IComparer<TKey>)(object)StringComparer.Ordinal;
            if (t == typeof(object) || typeof(IStructuralComparable).IsAssignableFrom(t)) return PyOrder<TKey>.Instance;
            Type inner = Nullable.GetUnderlyingType(t);
            if (inner != null && typeof(IStructuralComparable).IsAssignableFrom(inner)) return PyOrder<TKey>.Instance;
            return Comparer<TKey>.Default;
        }

        /// <summary>Python's ordering of two values: -1, 0 or 1 (strings ordinal, tuples item by item, None first).</summary>
        public static int Cmp(object a, object b)
        {
            return PyOrder.Instance.Compare(a, b);
        }

        private sealed class PyOrder<TKey> : IComparer<TKey>
        {
            public static readonly PyOrder<TKey> Instance = new PyOrder<TKey>();
            public int Compare(TKey a, TKey b) { return PyOrder.Instance.Compare(a, b); }
        }

        private sealed class PyOrder : IComparer
        {
            public static readonly PyOrder Instance = new PyOrder();

            public int Compare(object a, object b)
            {
                if (ReferenceEquals(a, b)) return 0;
                if (a == null) return -1;
                if (b == null) return 1;
                var sa = a as string;
                var sb = b as string;
                if (sa != null && sb != null) return Math.Sign(string.CompareOrdinal(sa, sb));
                if (IsNumber(a) && IsNumber(b))
                {
                    if (a is double || a is float || b is double || b is float || a is decimal || b is decimal)
                        return Convert.ToDouble(a, Inv).CompareTo(Convert.ToDouble(b, Inv));
                    return Convert.ToInt64(a, Inv).CompareTo(Convert.ToInt64(b, Inv));
                }
                // lists and arrays: item by item, the shorter one first on a tie
                var la = a as IList;
                var lb = b as IList;
                if (la != null && lb != null)
                {
                    int n = Math.Min(la.Count, lb.Count);
                    for (int i = 0; i < n; i++)
                    {
                        int c = Compare(la[i], lb[i]);
                        if (c != 0) return c;
                    }
                    return la.Count.CompareTo(lb.Count);
                }
                // tuples
                var ta = a as IStructuralComparable;
                if (ta != null && a.GetType() == b.GetType()) return Math.Sign(ta.CompareTo(b, this));
                var ca = a as IComparable;
                if (ca != null && a.GetType() == b.GetType()) return Math.Sign(ca.CompareTo(b));
                // Python 2 orders values of different kinds by type name
                return Math.Sign(string.CompareOrdinal(a.GetType().Name, b.GetType().Name));
            }

            private static bool IsNumber(object o)
            {
                return o is int || o is long || o is double || o is float || o is short || o is byte
                    || o is uint || o is ulong || o is ushort || o is sbyte || o is decimal || o is bool;
            }
        }

        // =================================================================
        // str.format
        // =================================================================

        /// <summary>
        /// Python's "...".format(*args) with the ORIGINAL Python format string:
        /// {} {0} {1:.2f} {:>8} {:,} {:.{}f} {!r} {0[key]} {0.attr} {{ }}.
        /// Pass an array or list that is ONE argument as (object)list.
        /// </summary>
        public static string Fmt(string format, params object[] args)
        {
            return FormatImpl(format, args ?? new object[] { null }, null);
        }

        /// <summary>"...".format(*args, **kwargs): {name} fields read from <paramref name="kwargs"/>.</summary>
        public static string FmtKw(string format, IDictionary<string, object> kwargs, params object[] args)
        {
            return FormatImpl(format, args ?? new object[] { null }, kwargs);
        }

        private static string FormatImpl(string format, object[] args, IDictionary<string, object> kwargs)
        {
            var sb = new StringBuilder(format.Length + 16);
            int auto = 0;
            int i = 0, n = format.Length;
            while (i < n)
            {
                char c = format[i];
                if (c == '{')
                {
                    if (i + 1 < n && format[i + 1] == '{') { sb.Append('{'); i += 2; continue; }
                    int depth = 1, j = i + 1;
                    while (j < n && depth > 0)
                    {
                        if (format[j] == '{') depth++;
                        else if (format[j] == '}') depth--;
                        if (depth > 0) j++;
                    }
                    if (j >= n) throw new ValueError("Single '{' encountered in format string");
                    string field = format.Substring(i + 1, j - i - 1);
                    sb.Append(FormatField(field, args, kwargs, ref auto));
                    i = j + 1;
                }
                else if (c == '}')
                {
                    if (i + 1 < n && format[i + 1] == '}') { sb.Append('}'); i += 2; continue; }
                    throw new ValueError("Single '}' encountered in format string");
                }
                else { sb.Append(c); i++; }
            }
            return sb.ToString();
        }

        private static string FormatField(string field, object[] args, IDictionary<string, object> kwargs, ref int auto)
        {
            // split  name [!conv] [:spec]  - the first ':' or '!' outside [...] ends the name
            int k = 0, bracket = 0;
            while (k < field.Length)
            {
                char c = field[k];
                if (c == '[') bracket++;
                else if (c == ']') bracket--;
                else if (bracket == 0 && (c == ':' || c == '!')) break;
                k++;
            }
            string name = field.Substring(0, k);
            char conv = '\0';
            string spec = "";
            if (k < field.Length && field[k] == '!')
            {
                if (k + 1 >= field.Length) throw new ValueError("end of format while looking for conversion specifier");
                conv = field[k + 1];
                k += 2;
            }
            if (k < field.Length && field[k] == ':') spec = field.Substring(k + 1);

            object value = ResolveField(name, args, kwargs, ref auto);
            if (spec.IndexOf('{') >= 0) spec = FormatImplNested(spec, args, kwargs, ref auto);
            if (conv == 'r') value = Repr(value);
            else if (conv == 's') value = Str(value);
            else if (conv != '\0') throw new ValueError("Unknown conversion specifier " + conv);
            return Format(value, spec);
        }

        private static string FormatImplNested(string spec, object[] args, IDictionary<string, object> kwargs, ref int auto)
        {
            var sb = new StringBuilder();
            int i = 0;
            while (i < spec.Length)
            {
                if (spec[i] == '{')
                {
                    int j = spec.IndexOf('}', i);
                    if (j < 0) throw new ValueError("unmatched '{' in format spec");
                    sb.Append(Str(ResolveField(spec.Substring(i + 1, j - i - 1), args, kwargs, ref auto)));
                    i = j + 1;
                }
                else sb.Append(spec[i++]);
            }
            return sb.ToString();
        }

        private static object ResolveField(string name, object[] args, IDictionary<string, object> kwargs, ref int auto)
        {
            // first component: up to '.' or '['
            int k = 0;
            while (k < name.Length && name[k] != '.' && name[k] != '[') k++;
            string head = name.Substring(0, k);
            object value;
            if (head.Length == 0)
            {
                if (auto >= args.Length) throw new ValueError("tuple index out of range");
                value = args[auto++];
            }
            else if (char.IsDigit(head[0]))
            {
                int idx = int.Parse(head, Inv);
                if (idx >= args.Length) throw new ValueError("tuple index out of range");
                value = args[idx];
            }
            else
            {
                if (kwargs == null || !kwargs.TryGetValue(head, out value)) throw new KeyError(head);
            }
            while (k < name.Length)
            {
                if (name[k] == '.')
                {
                    int e = k + 1;
                    while (e < name.Length && name[e] != '.' && name[e] != '[') e++;
                    value = GetAttr(value, name.Substring(k + 1, e - k - 1));
                    k = e;
                }
                else
                {
                    int e = name.IndexOf(']', k);
                    if (e < 0) throw new ValueError("Missing ']' in format string");
                    value = GetItem(value, name.Substring(k + 1, e - k - 1));
                    k = e + 1;
                }
            }
            return value;
        }

        private static object GetAttr(object o, string attr)
        {
            if (o == null) throw new ValueError("'NoneType' object has no attribute '" + attr + "'");
            var sd = o as IDictionary<string, object>;
            object v;
            if (sd != null && sd.TryGetValue(attr, out v)) return v;
            var t = o.GetType();
            var pi = t.GetProperty(attr, BindingFlags.Public | BindingFlags.Instance);
            if (pi != null) return pi.GetValue(o, null);
            var fi = t.GetField(attr, BindingFlags.Public | BindingFlags.Instance);
            if (fi != null) return fi.GetValue(o);
            throw new ValueError("object has no attribute '" + attr + "'");
        }

        private static object GetItem(object o, string key)
        {
            int idx;
            bool isInt = int.TryParse(key, NumberStyles.AllowLeadingSign, Inv, out idx);
            var list = o as IList;
            if (list != null && isInt) return list[idx < 0 ? list.Count + idx : idx];
            if (IsTuple(o) && isInt) return TupleItems(o)[idx];
            var sd = o as IDictionary<string, object>;
            if (sd != null)
            {
                object v;
                if (sd.TryGetValue(key, out v)) return v;
                throw new KeyError(key);
            }
            var d = o as IDictionary;
            if (d != null)
            {
                if (d.Contains(key)) return d[key];
                if (isInt && d.Contains(idx)) return d[idx];
                throw new KeyError(key);
            }
            var s = o as string;
            if (s != null && isInt) return s[idx < 0 ? s.Length + idx : idx].ToString();
            throw new ValueError("object is not subscriptable");
        }

        // ---- format(value, spec) ----------------------------------------

        private struct Spec
        {
            public char Fill, Align, Sign, Type;
            public bool Alt, Zero, Comma, HasFill;
            public int Width, Precision;       // -1 = not given
        }

        private static Spec ParseSpec(string spec)
        {
            var s = new Spec { Fill = ' ', Align = '\0', Sign = '-', Type = '\0', Width = -1, Precision = -1 };
            int i = 0, n = spec.Length;
            if (n >= 2 && IsAlign(spec[1])) { s.Fill = spec[0]; s.HasFill = true; s.Align = spec[1]; i = 2; }
            else if (n >= 1 && IsAlign(spec[0])) { s.Align = spec[0]; i = 1; }
            if (i < n && (spec[i] == '+' || spec[i] == '-' || spec[i] == ' ')) s.Sign = spec[i++];
            if (i < n && spec[i] == '#') { s.Alt = true; i++; }
            if (i < n && spec[i] == '0')
            {
                s.Zero = true;
                if (!s.HasFill) s.Fill = '0';
                if (s.Align == '\0') s.Align = '=';
                i++;
            }
            int w = 0; bool hasW = false;
            while (i < n && spec[i] >= '0' && spec[i] <= '9') { w = w * 10 + (spec[i] - '0'); i++; hasW = true; }
            if (hasW) s.Width = w;
            if (i < n && spec[i] == ',') { s.Comma = true; i++; }
            if (i < n && spec[i] == '.')
            {
                i++;
                int p = 0; bool hasP = false;
                while (i < n && spec[i] >= '0' && spec[i] <= '9') { p = p * 10 + (spec[i] - '0'); i++; hasP = true; }
                if (!hasP) throw new ValueError("Format specifier missing precision");
                s.Precision = p;
            }
            if (i < n) { s.Type = spec[i]; i++; }
            if (i < n) throw new ValueError("Invalid format specifier");
            return s;
        }

        private static bool IsAlign(char c) { return c == '<' || c == '>' || c == '^' || c == '='; }

        /// <summary>Python's format(value, spec), e.g. Format(3.14159, ".2f"), Format(42, "05d"), Format("ab", ">6").</summary>
        public static string Format(object value, string spec)
        {
            if (string.IsNullOrEmpty(spec)) return Str(value);
            var s = ParseSpec(spec);

            if (value is bool)
            {
                // a bool is an int to format(): "{:5}".format(True) is "    1"
                if (s.Type == 's') return PadText(TruncText((bool)value ? "True" : "False", s), s, '<');
                value = (bool)value ? 1 : 0;
            }
            if (value is float) value = FloatToDouble((float)value);
            if (value is decimal) value = (double)(decimal)value;

            if (IsIntegral(value))
            {
                if ("eEfFgG%".IndexOf(s.Type) >= 0 && s.Type != '\0')
                    return FormatFloatSpec(Convert.ToDouble(value, Inv), s);
                return FormatIntSpec(value, s);
            }
            if (value is double) return FormatFloatSpec((double)value, s);

            if (s.Type != '\0' && s.Type != 's')
                throw new ValueError("Unknown format code '" + s.Type + "' for object of type 'str'");
            return PadText(TruncText(Str(value), s), s, '<');
        }

        private static string TruncText(string text, Spec s)
        {
            return (s.Precision >= 0 && text.Length > s.Precision) ? text.Substring(0, s.Precision) : text;
        }

        private static string PadText(string text, Spec s, char defaultAlign)
        {
            if (s.Width < 0 || text.Length >= s.Width) return text;
            char align = s.Align == '\0' || s.Align == '=' ? defaultAlign : s.Align;
            int pad = s.Width - text.Length;
            if (align == '<') return text + new string(s.Fill, pad);
            if (align == '>') return new string(s.Fill, pad) + text;
            int left = pad / 2;
            return new string(s.Fill, left) + text + new string(s.Fill, pad - left);
        }

        private static string FormatIntSpec(object value, Spec s)
        {
            bool neg; string digits;
            if (value is ulong)
            {
                neg = false;
                digits = IntDigits((ulong)value, s.Type);
            }
            else
            {
                long v = Convert.ToInt64(value, Inv);
                neg = v < 0;
                ulong mag = neg ? (ulong)(-(v + 1)) + 1UL : (ulong)v;
                digits = IntDigits(mag, s.Type);
            }
            string prefix = "";
            if (s.Alt)
            {
                if (s.Type == 'x') prefix = "0x";
                else if (s.Type == 'X') prefix = "0X";
                else if (s.Type == 'o') prefix = "0o";
                else if (s.Type == 'b') prefix = "0b";
            }
            if (s.Comma) digits = GroupThousands(digits);
            return PadNumber(neg, prefix + digits, s);
        }

        private static string IntDigits(ulong mag, char type)
        {
            switch (type)
            {
                case '\0': case 'd': case 'n': return mag.ToString(Inv);
                case 'x': return mag.ToString("x", Inv);
                case 'X': return mag.ToString("X", Inv);
                case 'o': return Convert.ToString((long)mag, 8);
                case 'b': return Convert.ToString((long)mag, 2);
                case 'c': return ((char)mag).ToString();
                default: throw new ValueError("Unknown format code '" + type + "' for object of type 'int'");
            }
        }

        private static string FormatFloatSpec(double x, Spec s)
        {
            bool neg = IsNegative(x) && !double.IsNaN(x);
            double a = neg ? -x : x;
            string body;
            int prec = s.Precision;
            switch (s.Type)
            {
                case 'f': case 'F':
                    body = F(a, prec < 0 ? 6 : prec);
                    if (s.Type == 'F') body = body.ToUpperInvariant();
                    break;
                case 'e': case 'E':
                    body = FormatE(a, prec < 0 ? 6 : prec, s.Type == 'E');
                    break;
                case 'g': case 'G': case 'n':
                    body = FormatG(a, prec < 0 ? 6 : prec, s.Alt);
                    if (s.Type == 'G') body = body.ToUpperInvariant();
                    break;
                case '%':
                    body = F(a * 100.0, prec < 0 ? 6 : prec) + "%";
                    break;
                case '\0':
                    body = AddDotZero(FormatG(a, prec < 0 ? 12 : prec, false));
                    break;
                default:
                    throw new ValueError("Unknown format code '" + s.Type + "' for object of type 'float'");
            }
            // a value that formats to all zeros keeps the sign .NET gives it:
            // negative zero text only when the runtime itself prints one
            if (neg && IsAllZero(body)) neg = F(x, prec < 0 ? 6 : prec).StartsWith("-", StringComparison.Ordinal);
            if (s.Comma)
            {
                int cut = body.IndexOfAny(new[] { '.', 'e', 'E', '%' });
                body = cut < 0 ? GroupThousands(body) : GroupThousands(body.Substring(0, cut)) + body.Substring(cut);
            }
            return PadNumber(neg, body, s);
        }

        private static bool IsAllZero(string body)
        {
            foreach (char c in body)
                if (c >= '1' && c <= '9') return false;
            return body.IndexOf("inf", StringComparison.OrdinalIgnoreCase) < 0 &&
                   body.IndexOf("nan", StringComparison.OrdinalIgnoreCase) < 0;
        }

        private static string GroupThousands(string digits)
        {
            if (digits.Length <= 3) return digits;
            foreach (char c in digits) if (c < '0' || c > '9') return digits;   // inf / nan
            var sb = new StringBuilder();
            int first = digits.Length % 3;
            if (first > 0) sb.Append(digits, 0, first);
            for (int i = first; i < digits.Length; i += 3)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(digits, i, 3);
            }
            return sb.ToString();
        }

        private static string PadNumber(bool neg, string body, Spec s)
        {
            string sign = neg ? "-" : (s.Sign == '+' ? "+" : (s.Sign == ' ' ? " " : ""));
            int len = sign.Length + body.Length;
            if (s.Width < 0 || len >= s.Width) return sign + body;
            int pad = s.Width - len;
            char align = s.Align == '\0' ? '>' : s.Align;
            switch (align)
            {
                case '<': return sign + body + new string(s.Fill, pad);
                case '=': return sign + new string(s.Fill, pad) + body;
                case '^':
                    int left = pad / 2;
                    return new string(s.Fill, left) + sign + body + new string(s.Fill, pad - left);
                default: return new string(s.Fill, pad) + sign + body;
            }
        }

        // =================================================================
        // the % operator
        // =================================================================

        /// <summary>
        /// Python's "..." % (args) with the ORIGINAL format string:
        /// %s %r %d %i %f %e %g %x %c %% with flags, width and precision
        /// (and %(name)s when the single argument is a string-keyed dictionary).
        /// </summary>
        public static string Pct(string format, params object[] args)
        {
            if (args == null) args = new object[] { null };
            IDictionary<string, object> map = args.Length == 1 ? args[0] as IDictionary<string, object> : null;
            var sb = new StringBuilder(format.Length + 16);
            int ai = 0, i = 0, n = format.Length;
            while (i < n)
            {
                char c = format[i];
                if (c != '%') { sb.Append(c); i++; continue; }
                i++;
                if (i >= n) throw new ValueError("incomplete format");
                if (format[i] == '%') { sb.Append('%'); i++; continue; }

                object value = null; bool haveValue = false;
                if (format[i] == '(')
                {
                    int e = format.IndexOf(')', i);
                    if (e < 0) throw new ValueError("incomplete format key");
                    string key = format.Substring(i + 1, e - i - 1);
                    if (map == null || !map.TryGetValue(key, out value)) throw new KeyError(key);
                    haveValue = true;
                    i = e + 1;
                }
                bool left = false, plus = false, space = false, alt = false, zero = false;
                for (; i < n; i++)
                {
                    char f = format[i];
                    if (f == '-') left = true;
                    else if (f == '+') plus = true;
                    else if (f == ' ') space = true;
                    else if (f == '#') alt = true;
                    else if (f == '0') zero = true;
                    else break;
                }
                int width = -1, prec = -1;
                if (i < n && format[i] == '*')
                {
                    width = Convert.ToInt32(NextArg(args, ref ai), Inv);
                    if (width < 0) { left = true; width = -width; }
                    i++;
                }
                else
                {
                    int w = 0; bool hw = false;
                    while (i < n && format[i] >= '0' && format[i] <= '9') { w = w * 10 + (format[i] - '0'); i++; hw = true; }
                    if (hw) width = w;
                }
                if (i < n && format[i] == '.')
                {
                    i++;
                    if (i < n && format[i] == '*') { prec = Convert.ToInt32(NextArg(args, ref ai), Inv); i++; }
                    else
                    {
                        int p = 0;
                        while (i < n && format[i] >= '0' && format[i] <= '9') { p = p * 10 + (format[i] - '0'); i++; }
                        prec = p;
                    }
                }
                while (i < n && (format[i] == 'l' || format[i] == 'L' || format[i] == 'h')) i++;
                if (i >= n) throw new ValueError("incomplete format");
                char type = format[i++];
                if (!haveValue) value = NextArg(args, ref ai);

                var s = new Spec
                {
                    Fill = ' ', Align = left ? '<' : '>', Sign = plus ? '+' : (space ? ' ' : '-'),
                    Alt = alt, Width = width, Precision = prec, Type = type
                };
                if (zero && !left) { s.Fill = '0'; s.Align = '='; }
                switch (type)
                {
                    case 's':
                        sb.Append(PadText(TruncText(Str(value), s), new Spec { Fill = ' ', Align = s.Align, Width = width }, '>'));
                        break;
                    case 'r':
                        sb.Append(PadText(TruncText(Repr(value), s), new Spec { Fill = ' ', Align = s.Align, Width = width }, '>'));
                        break;
                    case 'c':
                        string ch = value is string ? (string)value : ((char)Convert.ToInt32(value, Inv)).ToString();
                        sb.Append(PadText(ch, new Spec { Fill = ' ', Align = s.Align, Width = width }, '>'));
                        break;
                    case 'd': case 'i': case 'u':
                        {
                            long iv = PctToLong(value);
                            string digits = (iv < 0 ? (ulong)(-(iv + 1)) + 1UL : (ulong)iv).ToString(Inv);
                            if (prec > digits.Length) digits = new string('0', prec - digits.Length) + digits;
                            sb.Append(PadNumber(iv < 0, digits, s));
                            break;
                        }
                    case 'x': case 'X': case 'o':
                        {
                            long iv = PctToLong(value);
                            ulong mag = iv < 0 ? (ulong)(-(iv + 1)) + 1UL : (ulong)iv;
                            string digits = type == 'o' ? Convert.ToString((long)mag, 8)
                                : mag.ToString(type == 'x' ? "x" : "X", Inv);
                            if (prec > digits.Length) digits = new string('0', prec - digits.Length) + digits;
                            if (alt) digits = (type == 'o' ? "0" : (type == 'x' ? "0x" : "0X")) + digits;
                            sb.Append(PadNumber(iv < 0, digits, s));
                            break;
                        }
                    case 'f': case 'F': case 'e': case 'E': case 'g': case 'G':
                        {
                            double dv;
                            if (!TryFloat(value, out dv) || value is string)
                                throw new ValueError("float argument required, not " + (value == null ? "NoneType" : value.GetType().Name));
                            sb.Append(FormatFloatSpec(dv, s));
                            break;
                        }
                    default:
                        throw new ValueError("unsupported format character '" + type + "'");
                }
            }
            return sb.ToString();
        }

        private static object NextArg(object[] args, ref int ai)
        {
            if (ai >= args.Length) throw new ValueError("not enough arguments for format string");
            return args[ai++];
        }

        private static long PctToLong(object value)
        {
            if (value is bool) return (bool)value ? 1 : 0;
            if (value is double) return (long)Math.Truncate((double)value);
            if (value is float) return (long)Math.Truncate((float)value);
            if (value is decimal) return (long)Math.Truncate((decimal)value);
            if (value != null && IsIntegral(value)) return Convert.ToInt64(value, Inv);
            throw new ValueError("%d format: a number is required, not " + (value == null ? "NoneType" : value.GetType().Name));
        }
    }
}
