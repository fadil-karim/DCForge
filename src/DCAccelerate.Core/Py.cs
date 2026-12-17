// Parts of this file (the modulo, degrees, radians and hypot arithmetic and
// the float-to-int conversion) are derived from IronPython 2.7.12,
// Copyright (c) .NET Foundation and Contributors, licensed under the Apache
// License, Version 2.0, and modified for DCAccelerate. See THIRD-PARTY-NOTICES.txt.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;

namespace DCAccelerate.Core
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

    /// <summary>Python's TypeError (an InvalidCastException, so code that used that stand-in still catches it).</summary>
    public class TypeError : InvalidCastException
    {
        public TypeError() { }
        public TypeError(string message) : base(message) { }
        public TypeError(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>Python's AttributeError, for ports of code that raises / catches it by name.</summary>
    public class AttributeError : Exception
    {
        public AttributeError() { }
        public AttributeError(string message) : base(message) { }
        public AttributeError(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>Python's IndexError, for ports of code that raises / catches it by name.</summary>
    public class IndexError : Exception
    {
        public IndexError() { }
        public IndexError(string message) : base(message) { }
        public IndexError(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>Python's OverflowError (an OverflowException, so catch (OverflowException) still sees it).</summary>
    public class OverflowError : OverflowException
    {
        public OverflowError() { }
        public OverflowError(string message) : base(message) { }
        public OverflowError(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>Python's ZeroDivisionError (a DivideByZeroException). IronPython's message is .NET's.</summary>
    public class ZeroDivisionError : DivideByZeroException
    {
        public ZeroDivisionError() : base("Attempted to divide by zero.") { }
        public ZeroDivisionError(string message) : base(message) { }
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

        /// <summary>
        /// IronPython 2.7 str(o): floats "%.12g" with ".0" after a whole number,
        /// bools True/False, None, ints and longs as digits (no L), containers
        /// as their repr().
        /// </summary>
        public static string Str(object o)
        {
            if (o == null) return "None";
            var s = o as string;
            if (s != null) return s;
            object v = PyIron.Norm(o);
            if (v is bool) return (bool)v ? "True" : "False";
            if (v is double) return PyIron.DoubleStr((double)v);
            if (v is int) return ((int)v).ToString(Inv);
            if (v is BigInteger) return ((BigInteger)v).ToString(Inv);
            s = v as string;
            if (s != null) return s;
            if (o is Enum) return o.ToString();
            if (o is IDictionary || o is IDictionary<string, object> || (o is IEnumerable) || IsTuple(o)) return Repr(o);
            var f = o as IFormattable;
            if (f != null) return f.ToString(null, Inv);
            return o.ToString();
        }

        /// <summary>IronPython 2.7 repr(o): floats with 17 significant digits, longs (beyond 32 bits) with an L.</summary>
        public static string Repr(object o)
        {
            if (o == null) return "None";
            var s = o as string;
            if (s != null) return ReprString(s);
            object v = PyIron.Norm(o);
            if (v is bool) return (bool)v ? "True" : "False";
            if (v is double) return PyIron.DoubleRepr((double)v);
            if (v is int) return ((int)v).ToString(Inv);
            if (v is BigInteger) return ((BigInteger)v).ToString(Inv) + "L";
            s = v as string;
            if (s != null) return ReprString(s);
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
                   o is ushort || o is uint || o is ulong || o is BigInteger;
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

        /// <summary>
        /// A float32 widened the way its shortest decimal form reads (1.1f -> 1.1,
        /// not 1.10000002384186). IronPython would print a System.Single with its
        /// own SingleOps; pyMEP never formats one, so DCAccelerate treats it as that float.
        /// </summary>
        internal static double FloatToDoubleShort(float f)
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

        /// <summary>IronPython 2.7 str(float): "%.12g", always a decimal point ("3.0", "0.1", "1e+16").</summary>
        public static string StrFloat(double d)
        {
            return PyIron.DoubleStr(d);
        }

        /// <summary>
        /// IronPython 2.7 repr(float): "%.17g" ("0.10000000000000001",
        /// "123456.78900000000", "1e+16"), or the .NET round-trip text when that
        /// does not read back. For CPython 3's shortest form see <see cref="Py3.Repr"/>.
        /// </summary>
        public static string ReprFloat(double d)
        {
            return PyIron.DoubleRepr(d);
        }

        private static bool IsNegative(double d)
        {
            return d < 0.0 || (d == 0.0 && 1.0 / d < 0.0);
        }

        // =================================================================
        // number formatting
        // =================================================================

        /// <summary>Fixed-point text, e.g. F(3.14159, 2) -> "3.14": exactly "{:.2f}".format(value) under IronPython.</summary>
        public static string F(double value, int decimals)
        {
            return PyIron.DoubleFormat(value, "." + decimals.ToString(Inv) + "f");
        }

        /// <summary>"%.{precision}g" % value under IronPython (NOT "{:g}", which IronPython rounds differently).</summary>
        public static string G(double value, int precision = 6)
        {
            return new PyIron.PercentFormatter("%." + precision.ToString(Inv) + "g", value, false).Format();
        }

        // =================================================================
        // round / int / float
        // =================================================================

        /// <summary>IronPython 2.7 round(x): half away from zero, returns a float.</summary>
        public static double Round(double x)
        {
            return PyIron.Round(x, 0, MidpointRounding.AwayFromZero);
        }

        /// <summary>IronPython 2.7 round(x, n): scale by 10^n, round half away from zero, scale back (OverflowError when that overflows).</summary>
        public static double Round(double x, int ndigits)
        {
            try { return PyIron.CheckMath(x, PyIron.Round(x, ndigits, MidpointRounding.AwayFromZero)); }
            catch (ArgumentException ex) { throw new ValueError(ex.Message); }   // IronPython maps .NET argument errors to ValueError
        }

        /// <summary>int(round(x)) - the usual "nearest whole number" idiom.</summary>
        public static int RoundInt(double x)
        {
            return Int(Round(x));
        }

        /// <summary>
        /// Python int(x) on a float: truncates toward zero. inf -> OverflowError,
        /// nan -> ValueError (IronPython's messages); a value beyond 32 bits, which
        /// Python would turn into a long, -> OverflowError (use <see cref="Long(double)"/>).
        /// </summary>
        public static int Int(double x)
        {
            if (-2147483648.0 <= x && x <= 2147483647.0) return (int)x;
            if (double.IsInfinity(x)) throw new OverflowError("cannot convert float infinity to integer");
            if (double.IsNaN(x)) throw new ValueError("cannot convert float NaN to integer");
            throw new OverflowError("int(" + ReprFloat(x) + ") is a Python long, beyond a 32-bit int");
        }

        /// <summary>Python int(x) / long(x) on a float, as a 64-bit whole number (OverflowError beyond that).</summary>
        public static long Long(double x)
        {
            if (double.IsInfinity(x)) throw new OverflowError("cannot convert float infinity to integer");
            if (double.IsNaN(x)) throw new ValueError("cannot convert float NaN to integer");
            if (x >= -9223372036854775808.0 && x < 9223372036854775808.0) return (long)x;
            throw new OverflowError("long int too large to convert to int");
        }

        /// <summary>
        /// Python int("12") as IronPython 2.7 parses it (LiteralParser.ParseIntegerSign,
        /// base 10): whitespace (char.IsWhiteSpace) around the number and after the sign,
        /// ASCII and Arabic-Indic digits. Raises ValueError with IronPython's text:
        /// "invalid literal for int() with base 10: 'x1'" when no digit starts the number
        /// or a letter follows the digits, "invalid integer number literal" when anything
        /// else is left over ("1.5", "1 2").
        /// </summary>
        public static int Int(string s)
        {
            long v;
            string error = ParseIntIron(s ?? "", out v);
            if (error != null) throw new ValueError(error);
            return checked((int)v);
        }

        /// <summary>Python int(text) as a 64-bit whole number: Py.Int's parsing and ValueError texts.</summary>
        public static long Long(string s)
        {
            long v;
            string error = ParseIntIron(s ?? "", out v);
            if (error != null) throw new ValueError(error);
            return v;
        }

        public static bool TryInt(string s, out long value)
        {
            value = 0;
            if (s == null) return false;
            return ParseIntIron(s, out value) == null;
        }

        // IronPython 2.7.12 LiteralParser.ParseIntegerSign / ParseIntegerStart /
        // ParseIntegerEnd for base 10; null when it parses, else the ValueError text.
        // Past 64 bits IronPython returns a long; here that is a failure.
        private static string ParseIntIron(string text, out long value)
        {
            value = 0;
            int len = text.Length, i = 0;
            int sign = 1;
            while (i < len && char.IsWhiteSpace(text, i)) i++;
            if (i < len && (text[i] == '+' || text[i] == '-'))
            {
                if (text[i] == '-') sign = -1;
                i++;
            }
            while (i < len && char.IsWhiteSpace(text, i)) i++;
            int first = i;
            long num = 0;
            while (true)
            {
                if (i >= len)
                {
                    if (first == i) return "invalid literal for int() with base 10: " + ReprString(text);
                    break;
                }
                char c = text[i];
                int d;
                if (c >= '0' && c <= '9') d = c - '0';
                else if (c >= (char)0x0660 && c <= (char)0x0669) d = c - 0x0660;
                else if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'))
                {
                    if (c != 'l' && c != 'L') return "invalid literal for int() with base 10: " + ReprString(text);
                    break;
                }
                else break;
                try { num = checked(num * 10 + sign * d); }
                catch (OverflowException) { return "invalid literal for int() with base 10: " + ReprString(text); }
                i++;
            }
            while (i < len && char.IsWhiteSpace(text, i)) i++;
            if (i < len) return "invalid integer number literal";
            value = num;
            return null;
        }

        public static bool TryInt(string s, out int value)
        {
            long v;
            value = 0;
            if (!TryInt(s, out v) || v < int.MinValue || v > int.MaxValue) return false;
            value = (int)v;
            return true;
        }

        /// <summary>Python float("1.5") as IronPython parses it: raises ValueError "invalid literal for float(): text".</summary>
        public static double Float(string s)
        {
            if (s == null) throw new TypeError("float() argument must be a string or a number");
            return PyIron.FloatFromString(s);
        }

        /// <summary>Python float(x) for a value that may be a number, a numeric string or a bool. Raises ValueError / TypeError otherwise.</summary>
        public static double Float(object o)
        {
            var s = o as string;
            if (s != null) return Float(s);
            double v;
            if (!TryFloat(o, out v)) throw new TypeError("float() argument must be a string or a number");
            return v;
        }

        /// <summary>
        /// Python float(text) without the exception - IronPython's parser: decimal
        /// point only, optional exponent, leading / trailing whitespace allowed,
        /// "inf" / "nan" / "infinity" accepted, never a comma.
        /// </summary>
        public static bool TryFloat(string s, out double value)
        {
            value = 0.0;
            if (s == null) return false;
            try
            {
                value = PyIron.FloatFromString(s);
                return true;
            }
            catch (ValueError)
            {
                value = 0.0;
                return false;
            }
        }

        public static bool TryFloat(object o, out double value)
        {
            value = 0.0;
            if (o == null) return false;
            if (o is double) { value = (double)o; return true; }
            if (o is float) { value = FloatToDoubleShort((float)o); return true; }
            if (o is bool) { value = (bool)o ? 1.0 : 0.0; return true; }
            if (o is decimal) { value = (double)(decimal)o; return true; }
            if (o is BigInteger) { value = (double)(BigInteger)o; return true; }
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
            if (b == 0) throw new ZeroDivisionError();
            int q = a / b;
            if ((a % b != 0) && ((a < 0) != (b < 0))) q--;
            return q;
        }

        public static long FloorDiv(long a, long b)
        {
            if (b == 0) throw new ZeroDivisionError();
            long q = a / b;
            if ((a % b != 0) && ((a < 0) != (b < 0))) q--;
            return q;
        }

        /// <summary>Python a // b for floats (ZeroDivisionError on 0.0).</summary>
        public static double FloorDiv(double a, double b)
        {
            if (b == 0.0) throw new ZeroDivisionError();
            return Math.Floor(a / b);
        }

        /// <summary>Python a % b for ints (result takes the sign of b).</summary>
        public static int Mod(int a, int b)
        {
            if (b == 0) throw new ZeroDivisionError();
            int r = a % b;
            if (r != 0 && ((r < 0) != (b < 0))) r += b;
            return r;
        }

        public static long Mod(long a, long b)
        {
            if (b == 0) throw new ZeroDivisionError();
            long r = a % b;
            if (r != 0 && ((r < 0) != (b < 0))) r += b;
            return r;
        }

        /// <summary>Python a % b for floats as IronPython computes it (Math.IEEERemainder, then the sign of b).</summary>
        public static double Mod(double a, double b)
        {
            if (b == 0.0) throw new ZeroDivisionError();
            double r = Math.IEEERemainder(a, b);
            if (r != 0.0)
            {
                if ((b < 0.0) != (r < 0.0)) r += b;
            }
            else r = PyIron.CopySign(0.0, b);
            return r;
        }

        /// <summary>math.degrees(r) as IronPython computes it: r / (pi / 180).</summary>
        public static double Degrees(double radians) { return PyIron.CheckMath(radians, radians / (Math.PI / 180.0)); }

        /// <summary>math.radians(d) as IronPython computes it: d * (pi / 180).</summary>
        public static double Radians(double degrees) { return PyIron.CheckMath(degrees, degrees * (Math.PI / 180.0)); }

        /// <summary>math.hypot(x, y) as IronPython computes it: the larger times sqrt(1 + (smaller / larger)^2).</summary>
        public static double Hypot(double x, double y)
        {
            if (double.IsInfinity(x) || double.IsInfinity(y)) return double.PositiveInfinity;
            return PyIron.CheckMath(x, y, PyIron.Hypot(x, y));
        }

        /// <summary>math.copysign(x, y).</summary>
        public static double CopySign(double x, double y)
        {
            return PyIron.CopySign(x, y);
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

        /// <summary>
        /// The characters IronPython 2.7's str methods (split, strip, isspace)
        /// treat as whitespace: .NET's char.IsWhiteSpace without U+001C..U+001F.
        /// </summary>
        public static bool IsPyWhiteSpace(char c)
        {
            return char.IsWhiteSpace(c) && (c < (char)0x1c || c > (char)0x1f);
        }

        /// <summary>s.split(): on runs of whitespace, no empty strings.</summary>
        public static List<string> Split(string s)
        {
            var res = new List<string>();
            if (s == null) return res;
            int i = 0, n = s.Length;
            while (i < n)
            {
                while (i < n && IsPyWhiteSpace(s[i])) i++;
                if (i >= n) break;
                int j = i;
                while (j < n && !IsPyWhiteSpace(s[j])) j++;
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

        /// <summary>
        /// s.splitlines() as IronPython 2.7 does it: splits on \n, \r\n, \r and
        /// U+2028 only (not on \v, \f, U+0085 or U+2029); no trailing empty line.
        /// </summary>
        public static List<string> SplitLines(string s)
        {
            var res = new List<string>();
            if (string.IsNullOrEmpty(s)) return res;
            int start = 0, i = 0, n = s.Length;
            while (i < n)
            {
                char c = s[i];
                if (c == '\n' || c == '\r' || c == (char)0x2028)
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

        /// <summary>s.strip(chars): strips any of the given characters from both ends (Python whitespace when chars is null).</summary>
        public static string Strip(string s, string chars = null)
        {
            if (s == null) return null;
            return RStrip(LStrip(s, chars), chars);
        }

        public static string LStrip(string s, string chars = null)
        {
            if (s == null) return null;
            int i = 0;
            while (i < s.Length && (chars == null ? IsPyWhiteSpace(s[i]) : chars.IndexOf(s[i]) >= 0)) i++;
            return i == 0 ? s : s.Substring(i);
        }

        public static string RStrip(string s, string chars = null)
        {
            if (s == null) return null;
            int e = s.Length;
            while (e > 0 && (chars == null ? IsPyWhiteSpace(s[e - 1]) : chars.IndexOf(s[e - 1]) >= 0)) e--;
            return e == s.Length ? s : s.Substring(0, e);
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
            foreach (char c in s) if (!IsPyWhiteSpace(c)) return false;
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
        /// "...".format(*args) exactly as IronPython 2.7 formats it, with the
        /// ORIGINAL Python format string: {} {0} {1:.2f} {:>8} {:,} {:.{}f} {!r}
        /// {0[key]} {0.attr} {{ }}. Pass an array or list that is ONE argument as
        /// (object)list. IronPython quirks are kept: "{:.2f}".format(5) raises
        /// ValueError (precision with an int), "{:g}" rounds half away from zero,
        /// "{:5}".format(True) is "    1".
        /// </summary>
        public static string Fmt(string format, params object[] args)
        {
            try { return new PyIron.NewFormatter(args ?? new object[] { null }, null).ReplaceText(format); }
            catch (ArgumentException ex) { throw new ValueError(ex.Message); }   // IronPython maps .NET argument errors to ValueError
        }

        /// <summary>"...".format(*args, **kwargs): {name} fields read from <paramref name="kwargs"/>.</summary>
        public static string FmtKw(string format, IDictionary<string, object> kwargs, params object[] args)
        {
            try { return new PyIron.NewFormatter(args ?? new object[] { null }, kwargs).ReplaceText(format); }
            catch (ArgumentException ex) { throw new ValueError(ex.Message); }
        }

        /// <summary>Python's format(value, spec), e.g. Format(3.14159, ".2f"), Format(42, "05d"), Format("ab", ">6").</summary>
        public static string Format(object value, string spec)
        {
            try { return PyIron.FormatValue(value, spec ?? ""); }
            catch (ArgumentException ex) { throw new ValueError(ex.Message); }
        }

        internal static object GetAttrForFormat(object o, string attr)
        {
            if (o == null) throw new AttributeError("'NoneType' object has no attribute '" + attr + "'");
            var sd = o as IDictionary<string, object>;
            object v;
            if (sd != null && sd.TryGetValue(attr, out v)) return v;
            var t = o.GetType();
            var pi = t.GetProperty(attr, BindingFlags.Public | BindingFlags.Instance);
            if (pi != null) return pi.GetValue(o, null);
            var fi = t.GetField(attr, BindingFlags.Public | BindingFlags.Instance);
            if (fi != null) return fi.GetValue(o);
            throw new AttributeError("object has no attribute '" + attr + "'");
        }

        internal static object GetItemForFormat(object o, string key)
        {
            int idx;
            bool isInt = int.TryParse(key, NumberStyles.Integer, Inv, out idx);
            var list = o as IList;
            if (list != null && isInt)
            {
                int k = idx < 0 ? list.Count + idx : idx;
                if (k < 0 || k >= list.Count) throw new IndexError("list index out of range");
                return list[k];
            }
            if (IsTuple(o) && isInt)
            {
                var items = TupleItems(o);
                int k = idx < 0 ? items.Count + idx : idx;
                if (k < 0 || k >= items.Count) throw new IndexError("tuple index out of range");
                return items[k];
            }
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
                if (isInt && d.Contains(idx)) return d[idx];
                if (d.Contains(key)) return d[key];
                throw new KeyError(key);
            }
            var s = o as string;
            if (s != null && isInt)
            {
                int k = idx < 0 ? s.Length + idx : idx;
                if (k < 0 || k >= s.Length) throw new IndexError("string index out of range");
                return s[k].ToString();
            }
            throw new TypeError("object is not subscriptable");
        }

        // =================================================================
        // the % operator
        // =================================================================

        /// <summary>
        /// Python's "..." % (args) exactly as IronPython 2.7 formats it, with the
        /// ORIGINAL format string: %s %r %d %i %f %e %g %x %o %c %% with flags,
        /// width and precision; %(name)s when the single argument is a mapping.
        /// The arguments are the tuple on the right of %; TypeError when some
        /// are left over or missing, as in Python.
        /// </summary>
        public static string Pct(string format, params object[] args)
        {
            try
            {
                if (args == null) return new PyIron.PercentFormatter(format, null, false).Format();
                if (args.Length == 1 && (args[0] is IDictionary || args[0] is IDictionary<string, object>))
                    return new PyIron.PercentFormatter(format, args[0], false).Format();
                return new PyIron.PercentFormatter(format, args, true).Format();
            }
            catch (ArgumentException ex) { throw new ValueError(ex.Message); }   // IronPython maps .NET argument errors to ValueError
        }
    }
}
