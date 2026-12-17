using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    public static partial class ConduitAnalysis
    {
        /// <summary>
        /// The arithmetic and number text of the interpreter the conduit
        /// analysis ran on - CPython 3 with numpy, NOT the IronPython 2.7 that
        /// <see cref="Py"/> reproduces - written out so that the results are
        /// the same to the last bit on every .NET runtime:
        ///
        ///  * numpy: np.dot / np.linalg.norm (a fused-multiply-add chain, as
        ///    numpy's BLAS computes them), np.cross, np.mean (column sums and
        ///    pairwise sums), np.clip;
        ///  * CPython 3: round() half to even, math.degrees / radians, float %,
        ///    the built-in sum() of floats (compensated since 3.12), x ** 2;
        ///  * number text: float(str), repr(float) and "{:.Nf}" with exact
        ///    decimal arithmetic, so that neither depends on how a runtime
        ///    parses or prints doubles (.NET Framework 4.8 rounds through 15
        ///    significant digits).
        ///
        /// Public only so that the unit tests can pin every piece against
        /// values taken from Python.
        /// </summary>
        public static class Num
        {
            // =============================================================
            // fused multiply-add: round(a * b + c) with ONE rounding
            // =============================================================

            private const double Splitter = 134217729.0;        // 2^27 + 1 (Veltkamp split)

            /// <summary>
            /// C fma(a, b, c): a * b + c rounded once. numpy's BLAS dot kernel
            /// runs on it, and netstandard2.0 has no Math.FusedMultiplyAdd.
            /// </summary>
            public static double Fma(double a, double b, double c)
            {
                if (double.IsNaN(a) || double.IsNaN(b) || double.IsNaN(c)) return a * b + c;
                if (double.IsInfinity(a) || double.IsInfinity(b)) return a * b + c;
                if (double.IsInfinity(c)) return c;
                if (a == 0.0 || b == 0.0) return a * b + c;      // the product is an exact zero
                if (c == 0.0) return a * b;                      // one rounding, the sign of the product

                int ea = (int)((BitConverter.DoubleToInt64Bits(a) >> 52) & 0x7FF);
                int eb = (int)((BitConverter.DoubleToInt64Bits(b) >> 52) & 0x7FF);
                int ec = (int)((BitConverter.DoubleToInt64Bits(c) >> 52) & 0x7FF);
                // |a|, |b| in [2^-480, 2^481) and |c| in [2^-900, 2^1001): nothing below can overflow or underflow
                if (ea >= 543 && ea <= 1503 && eb >= 543 && eb <= 1503 && ec >= 123 && ec <= 2023)
                {
                    // Dekker: p + pl == a * b exactly
                    double p = a * b;
                    double t = Splitter * a;
                    double ah = t - (t - a);
                    double al = a - ah;
                    t = Splitter * b;
                    double bh = t - (t - b);
                    double bl = b - bh;
                    double pl = ((ah * bh - p) + ah * bl + al * bh) + al * bl;
                    // Knuth: th + tl == c + p exactly
                    double th = c + p;
                    double bv = th - c;
                    double tl = (c - (th - bv)) + (p - bv);
                    // Boldo-Melquiond: the two low parts added with rounding to odd, then one rounding to nearest
                    double v = tl + pl;
                    double bb = v - tl;
                    double err = (tl - (v - bb)) + (pl - bb);
                    if (err != 0.0)
                    {
                        long vb = BitConverter.DoubleToInt64Bits(v);
                        if ((vb & 1L) == 0L)
                        {
                            vb += ((err > 0.0) == (v > 0.0)) ? 1L : -1L;
                            v = BitConverter.Int64BitsToDouble(vb);
                        }
                    }
                    return th + v;
                }
                return FmaExact(a, b, c);
            }

            /// <summary>a * b + c with integer arithmetic (any finite operands, a and b not zero).</summary>
            private static double FmaExact(double a, double b, double c)
            {
                long ma, mb, mc;
                int xa, xb, xc;
                Decompose(a, out ma, out xa);
                Decompose(b, out mb, out xb);
                Decompose(c, out mc, out xc);
                BigInteger prod = (BigInteger)ma * mb;
                int xp = xa + xb;
                if (mc == 0) return RoundToDouble(prod, xp);
                int x = Math.Min(xp, xc);
                BigInteger sum = (prod << (xp - x)) + ((BigInteger)mc << (xc - x));
                if (sum.IsZero) return 0.0;                      // exact cancellation: +0 in round-to-nearest
                return RoundToDouble(sum, x);
            }

            /// <summary>x == m * 2^e with a signed integer m of at most 53 bits.</summary>
            private static void Decompose(double x, out long m, out int e)
            {
                long bits = BitConverter.DoubleToInt64Bits(x);
                int be = (int)((bits >> 52) & 0x7FF);
                long frac = bits & 0xFFFFFFFFFFFFFL;
                if (be == 0) { m = frac; e = -1074; }
                else { m = frac | (1L << 52); e = be - 1075; }
                if (bits < 0) m = -m;
            }

            private static int BitLength(BigInteger n)
            {
                byte[] bytes = BigInteger.Abs(n).ToByteArray();      // little-endian, maybe one zero byte on top
                int i = bytes.Length - 1;
                while (i > 0 && bytes[i] == 0) i--;
                int top = bytes[i], bits = 0;
                while (top != 0) { bits++; top >>= 1; }
                return i * 8 + bits;
            }

            /// <summary>n * 2^e rounded to the nearest double, ties to even (n not zero).</summary>
            private static double RoundToDouble(BigInteger n, int e)
            {
                bool neg = n.Sign < 0;
                BigInteger mag = BigInteger.Abs(n);
                int top = BitLength(mag) - 1 + e;               // the value lies in [2^top, 2^(top+1))
                if (top > 1024) return neg ? double.NegativeInfinity : double.PositiveInfinity;
                int q = Math.Max(top - 52, -1074);              // the exponent of the last kept bit
                int shift = q - e;
                BigInteger m;
                if (shift <= 0) m = mag << (-shift);
                else
                {
                    m = mag >> shift;
                    BigInteger rem = mag - (m << shift);
                    BigInteger half = BigInteger.One << (shift - 1);
                    int cmp = rem.CompareTo(half);
                    if (cmp > 0 || (cmp == 0 && !m.IsEven)) m += BigInteger.One;
                }
                long mant = (long)m;
                if (mant == (1L << 53)) { mant = 1L << 52; q += 1; }
                if (mant >= (1L << 52))
                {
                    if (q + 52 > 1023) return neg ? double.NegativeInfinity : double.PositiveInfinity;
                    long bits = ((long)(q + 1075) << 52) | (mant - (1L << 52));
                    double r = BitConverter.Int64BitsToDouble(bits);
                    return neg ? -r : r;
                }
                double sub = BitConverter.Int64BitsToDouble(mant);   // subnormal (q == -1074), or zero
                return neg ? -sub : sub;
            }

            // =============================================================
            // numpy on small float64 vectors
            // =============================================================

            /// <summary>
            /// np.dot(a, b) of two float64 vectors of 2 or 3 elements, as numpy's BLAS
            /// computes it on every machine with FMA: s = 0.0, then s = fma(a[i], b[i], s).
            /// </summary>
            public static double Dot(double[] a, double[] b)
            {
                if (a.Length != b.Length)
                    throw new ValueError(Py.Fmt("shapes ({},) and ({},) not aligned: {} (dim 0) != {} (dim 0)",
                                                a.Length, b.Length, a.Length, b.Length));
                double s = 0.0;
                for (int i = 0; i < a.Length; i++) s = Fma(a[i], b[i], s);
                return s;
            }

            /// <summary>np.linalg.norm(v): sqrt(np.dot(v, v)).</summary>
            public static double Norm(double[] v)
            {
                return Math.Sqrt(Dot(v, v));
            }

            /// <summary>np.cross(a, b) of two 3-vectors: plain products and differences, no FMA.</summary>
            public static double[] Cross(double[] a, double[] b)
            {
                return new[]
                {
                    a[1] * b[2] - a[2] * b[1],
                    a[2] * b[0] - a[0] * b[2],
                    a[0] * b[1] - a[1] * b[0],
                };
            }

            /// <summary>a - b, element by element.</summary>
            public static double[] Sub(double[] a, double[] b)
            {
                var r = new double[a.Length];
                for (int i = 0; i < r.Length; i++) r[i] = a[i] - b[i];
                return r;
            }

            /// <summary>a + b, element by element.</summary>
            public static double[] Add(double[] a, double[] b)
            {
                var r = new double[a.Length];
                for (int i = 0; i < r.Length; i++) r[i] = a[i] + b[i];
                return r;
            }

            /// <summary>a * s (and s * a), element by element.</summary>
            public static double[] Mul(double[] a, double s)
            {
                var r = new double[a.Length];
                for (int i = 0; i < r.Length; i++) r[i] = a[i] * s;
                return r;
            }

            /// <summary>a / s, element by element.</summary>
            public static double[] Div(double[] a, double s)
            {
                var r = new double[a.Length];
                for (int i = 0; i < r.Length; i++) r[i] = a[i] / s;
                return r;
            }

            /// <summary>-a, element by element (0.0 becomes -0.0, like numpy).</summary>
            public static double[] Neg(double[] a)
            {
                var r = new double[a.Length];
                for (int i = 0; i < r.Length; i++) r[i] = -a[i];
                return r;
            }

            /// <summary>arr.copy().</summary>
            public static double[] Copy(double[] a)
            {
                return (double[])a.Clone();
            }

            /// <summary>
            /// np.mean(rows, axis=0): every column is summed row after row from 0.0
            /// and divided by the number of rows (so a lone -0.0 comes out as 0.0).
            /// </summary>
            public static double[] MeanAxis0(IList<double[]> rows)
            {
                int n = rows.Count;
                int width = rows[0].Length;
                var r = new double[width];
                for (int i = 0; i < n; i++)
                {
                    double[] row = rows[i];
                    for (int k = 0; k < width; k++) r[k] = r[k] + row[k];
                }
                for (int k = 0; k < width; k++) r[k] = r[k] / n;
                return r;
            }

            /// <summary>np.mean(values) of a 1-D list: numpy's pairwise sum added to 0.0, divided by the count.</summary>
            public static double Mean(IList<double> values)
            {
                int n = values.Count;
                return (0.0 + PairwiseSum(values, 0, n)) / n;
            }

            /// <summary>numpy's pairwise_sum: plain below 8 items, eight accumulators up to 128, halves above.</summary>
            private static double PairwiseSum(IList<double> a, int start, int n)
            {
                if (n < 8)
                {
                    double res = 0.0;
                    for (int i = 0; i < n; i++) res += a[start + i];
                    return res;
                }
                if (n <= 128)
                {
                    double r0 = a[start], r1 = a[start + 1], r2 = a[start + 2], r3 = a[start + 3];
                    double r4 = a[start + 4], r5 = a[start + 5], r6 = a[start + 6], r7 = a[start + 7];
                    int i;
                    for (i = 8; i < n - (n % 8); i += 8)
                    {
                        r0 += a[start + i]; r1 += a[start + i + 1]; r2 += a[start + i + 2]; r3 += a[start + i + 3];
                        r4 += a[start + i + 4]; r5 += a[start + i + 5]; r6 += a[start + i + 6]; r7 += a[start + i + 7];
                    }
                    double res = ((r0 + r1) + (r2 + r3)) + ((r4 + r5) + (r6 + r7));
                    for (; i < n; i++) res += a[start + i];
                    return res;
                }
                int n2 = n / 2;
                n2 -= n2 % 8;
                return PairwiseSum(a, start, n2) + PairwiseSum(a, start + n2, n - n2);
            }

            /// <summary>np.clip(x, lo, hi) of one value: NaN passes through.</summary>
            public static double Clip(double x, double lo, double hi)
            {
                if (x < lo) return lo;
                if (x > hi) return hi;
                return x;
            }

            // =============================================================
            // CPython 3 built-ins
            // =============================================================

            /// <summary>sum(values) of np.float64 items: 0 + x0 + x1 + ... one after the other.</summary>
            public static double SumSequential(IEnumerable<double> values)
            {
                double s = 0.0;
                foreach (double x in values) s = s + x;
                return s;
            }

            /// <summary>
            /// sum(values) of Python floats: CPython 3.12+ adds them with Neumaier's
            /// compensation (earlier versions added them plainly).
            /// </summary>
            public static double SumFloats(IEnumerable<double> values)
            {
                bool first = true;
                double f = 0.0, c = 0.0;
                foreach (double x in values)
                {
                    if (first) { f = 0.0 + x; first = false; continue; }     // int 0 + x
                    double t = f + x;
                    if (Math.Abs(f) >= Math.Abs(x)) c += (f - t) + x;
                    else c += (x - t) + f;
                    f = t;
                }
                if (first) return 0.0;
                if (c != 0.0 && !double.IsNaN(c) && !double.IsInfinity(c)) f += c;
                return f;
            }

            /// <summary>max(values): the first largest, compared with &gt; like Python (a NaN never wins or loses).</summary>
            public static double Max(IList<double> values)
            {
                if (values.Count == 0) throw new ValueError("max() iterable argument is empty");
                double best = values[0];
                for (int i = 1; i < values.Count; i++) if (values[i] > best) best = values[i];
                return best;
            }

            /// <summary>min(values): the first smallest, compared with &lt; like Python.</summary>
            public static double Min(IList<double> values)
            {
                if (values.Count == 0) throw new ValueError("min() iterable argument is empty");
                double best = values[0];
                for (int i = 1; i < values.Count; i++) if (values[i] < best) best = values[i];
                return best;
            }

            /// <summary>max(a, b): a unless b is greater.</summary>
            public static double Max(double a, double b) { return b > a ? b : a; }

            /// <summary>min(a, b): a unless b is smaller.</summary>
            public static double Min(double a, double b) { return b < a ? b : a; }

            /// <summary>
            /// round(x) of Python 3: half to even, and an int - so never -0.0. NaN and the
            /// infinities raise like Python.
            /// </summary>
            public static double Round(double x)
            {
                if (double.IsNaN(x)) throw new ValueError("cannot convert float NaN to integer");
                if (double.IsInfinity(x)) throw new OverflowException("cannot convert float infinity to integer");
                double r = Math.Round(x, MidpointRounding.ToEven);
                return r == 0.0 ? 0.0 : r;
            }

            private const double RadToDeg = 180.0 / Math.PI;
            private const double DegToRad = Math.PI / 180.0;

            /// <summary>math.degrees(x) of CPython: x * (180 / pi).</summary>
            public static double Degrees(double x) { return x * RadToDeg; }

            /// <summary>math.radians(x) of CPython: x * (pi / 180).</summary>
            public static double Radians(double x) { return x * DegToRad; }

            /// <summary>x % y for Python floats: the sign of y, and a zero result is +0.0 for a positive y.</summary>
            public static double Mod(double x, double y)
            {
                if (y == 0.0) throw new DivideByZeroException("division by zero");
                double mod = x % y;                              // C fmod
                if (mod != 0.0)
                {
                    if ((y < 0.0) != (mod < 0.0)) mod += y;
                }
                else mod = CopySign(0.0, y);
                return mod;
            }

            /// <summary>math.copysign(x, y).</summary>
            public static double CopySign(double x, double y)
            {
                long xb = BitConverter.DoubleToInt64Bits(x) & long.MaxValue;
                long yb = BitConverter.DoubleToInt64Bits(y) & long.MinValue;
                return BitConverter.Int64BitsToDouble(xb | yb);
            }

            /// <summary>x ** 2 for an np.float64: C pow(x, 2.0), which is not always x * x.</summary>
            public static double Sq(double x)
            {
                return Math.Pow(x, 2.0);
            }

            /// <summary>x ** 2 for a Python float: pow(x, 2.0), and an OverflowError when a finite x overflows.</summary>
            public static double SqChecked(double x)
            {
                double r = Math.Pow(x, 2.0);
                if (double.IsInfinity(r) && !double.IsInfinity(x))
                    throw new OverflowException("(34, 'Numerical result out of range')");
                return r;
            }

            // =============================================================
            // str methods (Python 3 character sets)
            // =============================================================

            /// <summary>str.isspace() of one code point (Python 3's table, not .NET's).</summary>
            public static bool IsSpace(int c)
            {
                if (c <= 0x20) return (c >= 0x09 && c <= 0x0D) || (c >= 0x1C && c <= 0x20);
                if (c < 0x1680) return c == 0x85 || c == 0xA0;
                return c == 0x1680 || (c >= 0x2000 && c <= 0x200A) || c == 0x2028 || c == 0x2029
                       || c == 0x202F || c == 0x205F || c == 0x3000;
            }

            /// <summary>s.strip() with Python 3's whitespace.</summary>
            public static string Strip(string s)
            {
                int a = 0, b = s.Length;
                while (a < b && IsSpace(s[a])) a++;
                while (b > a && IsSpace(s[b - 1])) b--;
                return (a == 0 && b == s.Length) ? s : s.Substring(a, b - a);
            }

            private static bool IsLineBreak(char c)
            {
                return (c >= 0x0A && c <= 0x0D) || (c >= 0x1C && c <= 0x1E) || c == 0x85 || c == 0x2028 || c == 0x2029;
            }

            /// <summary>s.splitlines() of Python 3: also splits on VT, FF, FS, GS, RS, NEL, LS and PS.</summary>
            public static List<string> SplitLines(string s)
            {
                var res = new List<string>();
                int i = 0, n = s.Length;
                while (i < n)
                {
                    int j = i;
                    while (j < n && !IsLineBreak(s[j])) j++;
                    res.Add(s.Substring(i, j - i));
                    if (j < n)
                    {
                        if (s[j] == '\r' && j + 1 < n && s[j + 1] == '\n') j++;
                        j++;
                    }
                    i = j;
                }
                return res;
            }

            /// <summary>repr(str) of Python 3 (for the text of a ValueError).</summary>
            public static string ReprStr(string s)
            {
                char q = (s.IndexOf('\'') >= 0 && s.IndexOf('"') < 0) ? '"' : '\'';
                var sb = new StringBuilder();
                sb.Append(q);
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    if (c == q || c == '\\') { sb.Append('\\').Append(c); continue; }
                    if (c == '\t') { sb.Append("\\t"); continue; }
                    if (c == '\n') { sb.Append("\\n"); continue; }
                    if (c == '\r') { sb.Append("\\r"); continue; }
                    if (c < 0x20 || c == 0x7F) { sb.Append("\\x").Append(((int)c).ToString("x2", Py.Inv)); continue; }
                    if (c < 0x7F) { sb.Append(c); continue; }
                    if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                    {
                        if (IsPrintable(CharUnicodeInfo.GetUnicodeCategory(s, i))) sb.Append(c).Append(s[i + 1]);
                        else sb.Append("\\U").Append(char.ConvertToUtf32(c, s[i + 1]).ToString("x8", Py.Inv));
                        i++;
                        continue;
                    }
                    if (!char.IsSurrogate(c) && IsPrintable(CharUnicodeInfo.GetUnicodeCategory(c))) sb.Append(c);
                    else if (c <= 0xFF) sb.Append("\\x").Append(((int)c).ToString("x2", Py.Inv));
                    else sb.Append("\\u").Append(((int)c).ToString("x4", Py.Inv));
                }
                sb.Append(q);
                return sb.ToString();
            }

            private static bool IsPrintable(UnicodeCategory cat)
            {
                switch (cat)
                {
                    case UnicodeCategory.Control:
                    case UnicodeCategory.Format:
                    case UnicodeCategory.Surrogate:
                    case UnicodeCategory.PrivateUse:
                    case UnicodeCategory.OtherNotAssigned:
                    case UnicodeCategory.LineSeparator:
                    case UnicodeCategory.ParagraphSeparator:
                    case UnicodeCategory.SpaceSeparator:
                        return false;
                    default:
                        return true;
                }
            }

            // =============================================================
            // float(str)
            // =============================================================

            /// <summary>float(text) of CPython 3; a ValueError with Python's message when the text is not a number.</summary>
            public static double ParseFloat(string text)
            {
                double v;
                if (!TryParseFloat(text, out v))
                    throw new ValueError("could not convert string to float: " + ReprStr(text));
                return v;
            }

            /// <summary>
            /// float(text) of CPython 3 without the exception: surrounding whitespace,
            /// "1_000.5", Unicode digits, inf / infinity / nan - and the correctly rounded
            /// double, whatever the runtime's own parser would make of the digits.
            /// </summary>
            public static bool TryParseFloat(string text, out double value)
            {
                value = 0.0;
                if (text == null) return false;

                // non-ASCII text: every Unicode space becomes ' ', every Unicode decimal digit its ASCII digit
                string t = text;
                bool ascii = true;
                for (int i = 0; i < t.Length; i++) if (t[i] >= 0x80) { ascii = false; break; }
                if (!ascii)
                {
                    var tb = new StringBuilder(t.Length);
                    for (int i = 0; i < t.Length; i++)
                    {
                        char ch = t[i];
                        if (ch < 127) { tb.Append(ch); continue; }
                        bool pair = char.IsHighSurrogate(ch) && i + 1 < t.Length && char.IsLowSurrogate(t[i + 1]);
                        int cp = pair ? char.ConvertToUtf32(ch, t[i + 1]) : ch;
                        if (IsSpace(cp)) { tb.Append(' '); continue; }
                        int dec = char.IsSurrogate(ch) && !pair ? -1 : CharUnicodeInfo.GetDecimalDigitValue(t, i);
                        if (dec < 0) { tb.Append('?'); break; }
                        tb.Append((char)('0' + dec));
                        if (pair) i++;
                    }
                    t = tb.ToString();
                }

                // an underscore may only stand between two digits
                if (t.IndexOf('_') >= 0)
                {
                    var db = new StringBuilder(t.Length);
                    char prev = '\0';
                    foreach (char p in t)
                    {
                        if (p == '\0') return false;
                        if (p == '_')
                        {
                            if (!(prev >= '0' && prev <= '9')) return false;
                        }
                        else
                        {
                            db.Append(p);
                            if (prev == '_' && !(p >= '0' && p <= '9')) return false;
                        }
                        prev = p;
                    }
                    if (prev == '_') return false;
                    t = db.ToString();
                }

                // C whitespace around the number
                int s0 = 0, last = t.Length;
                while (s0 < last && IsCSpace(t[s0])) s0++;
                if (s0 == last) return false;
                while (s0 < last - 1 && IsCSpace(t[last - 1])) last--;

                int pos = s0;
                bool neg = false;
                if (t[pos] == '-') { neg = true; pos++; }
                else if (t[pos] == '+') pos++;

                var digits = new StringBuilder();
                int fracLen = 0;
                bool any = false;
                while (pos < last && t[pos] >= '0' && t[pos] <= '9') { digits.Append(t[pos]); pos++; any = true; }
                if (pos < last && t[pos] == '.')
                {
                    pos++;
                    while (pos < last && t[pos] >= '0' && t[pos] <= '9') { digits.Append(t[pos]); pos++; fracLen++; any = true; }
                }
                if (!any)
                {
                    // nothing numeric: "inf", "infinity" or "nan" behind the optional sign
                    int w = (t[s0] == '-' || t[s0] == '+') ? s0 + 1 : s0;
                    string word = t.Substring(w, last - w).ToLowerInvariant();
                    if (word == "inf" || word == "infinity")
                    {
                        value = neg ? double.NegativeInfinity : double.PositiveInfinity;
                        return true;
                    }
                    if (word == "nan")
                    {
                        value = BitConverter.Int64BitsToDouble(neg ? unchecked((long)0xFFF8000000000000UL) : 0x7FF8000000000000L);
                        return true;
                    }
                    return false;
                }

                long exp = 0;
                if (pos < last && (t[pos] == 'e' || t[pos] == 'E'))
                {
                    int p2 = pos + 1;
                    bool eneg = false;
                    if (p2 < last && (t[p2] == '-' || t[p2] == '+')) { eneg = t[p2] == '-'; p2++; }
                    int edigits = 0;
                    long absExp = 0;
                    while (p2 < last && t[p2] >= '0' && t[p2] <= '9')
                    {
                        if (absExp < 1100000000L) absExp = absExp * 10 + (t[p2] - '0');
                        p2++; edigits++;
                    }
                    if (edigits > 0)                             // an exponent needs a digit, or the 'e' is not part of the number
                    {
                        if (absExp > 1100000000L) absExp = 1100000000L;
                        exp = eneg ? -absExp : absExp;
                        pos = p2;
                    }
                }
                if (pos != last) return false;

                value = DecimalToDouble(neg, digits.ToString(), exp - fracLen);
                return true;
            }

            private static bool IsCSpace(char c)
            {
                return c == ' ' || (c >= '\t' && c <= '\r');
            }

            /// <summary>(-1)^neg * digits * 10^exp10, correctly rounded.</summary>
            private static double DecimalToDouble(bool neg, string digits, long exp10)
            {
                int a = 0, b = digits.Length;
                while (a < b && digits[a] == '0') a++;
                while (b > a && digits[b - 1] == '0') { b--; exp10++; }
                if (a == b) return neg ? -0.0 : 0.0;
                int nd = b - a;
                double r;
                if (nd + exp10 > 310) r = double.PositiveInfinity;
                else if (nd + exp10 < -326) r = 0.0;
                else
                {
                    BigInteger d = BigInteger.Parse(digits.Substring(a, nd), NumberStyles.None, Py.Inv);
                    if (exp10 >= 0) r = RoundToDouble(d * BigInteger.Pow(10, (int)exp10), 0);
                    else
                    {
                        BigInteger den = BigInteger.Pow(10, (int)(-exp10));
                        int shift = Math.Max(0, 66 - (BitLength(d) - BitLength(den)));
                        BigInteger rem;
                        BigInteger quo = BigInteger.DivRem(d << shift, den, out rem);
                        // one sticky bit below the quotient keeps "exactly half" apart from "a little more"
                        r = RoundToDouble((quo << 1) + (rem.IsZero ? BigInteger.Zero : BigInteger.One), -shift - 1);
                    }
                }
                return neg ? -r : r;
            }

            // =============================================================
            // repr(float) and "{:.Nf}"
            // =============================================================

            /// <summary>
            /// repr(x) / str(x) of a Python 3 float: the shortest digits that read back as
            /// the same double ("0.1", "1e-05", "5.684341886080802e-14", "1e+16").
            /// </summary>
            public static string Repr(double d)
            {
                if (double.IsNaN(d)) return "nan";
                if (double.IsPositiveInfinity(d)) return "inf";
                if (double.IsNegativeInfinity(d)) return "-inf";
                bool neg = BitConverter.DoubleToInt64Bits(d) < 0;
                if (d == 0.0) return neg ? "-0.0" : "0.0";

                string digits;
                int decpt;                                       // the value is 0.DIGITS x 10^decpt
                ShortestDigits(Math.Abs(d), out digits, out decpt);

                var sb = new StringBuilder(26);
                if (neg) sb.Append('-');
                if (decpt <= -4 || decpt > 16)
                {
                    sb.Append(digits[0]);
                    if (digits.Length > 1) sb.Append('.').Append(digits, 1, digits.Length - 1);
                    int e = decpt - 1;
                    sb.Append('e').Append(e < 0 ? '-' : '+');
                    int ae = Math.Abs(e);
                    if (ae < 10) sb.Append('0');
                    sb.Append(ae.ToString(Py.Inv));
                }
                else if (decpt <= 0) sb.Append("0.").Append('0', -decpt).Append(digits);
                else if (decpt >= digits.Length) sb.Append(digits).Append('0', decpt - digits.Length).Append(".0");
                else sb.Append(digits, 0, decpt).Append('.').Append(digits, decpt, digits.Length - decpt);
                return sb.ToString();
            }

            /// <summary>
            /// The digits of repr(): David Gay's shortest-round-trip rules as CPython runs
            /// them (mode 0), with exact integers. v is positive and finite.
            /// </summary>
            private static void ShortestDigits(double v, out string digits, out int decpt)
            {
                long bits = BitConverter.DoubleToInt64Bits(v);
                int be = (int)((bits >> 52) & 0x7FF);
                long f = bits & 0xFFFFFFFFFFFFFL;
                int e;
                if (be == 0) e = -1074;
                else { f |= 1L << 52; e = be - 1075; }
                bool even = (f & 1L) == 0L;
                bool lowCloser = f == (1L << 52) && be > 1;     // a power of two: the double below is half as far away

                // v == r / s; the neighbours' midpoints are (r - mlo) / s and (r + mhi) / s
                BigInteger r, s, mlo, mhi;
                if (e >= 0)
                {
                    if (!lowCloser) { r = (BigInteger)f << (e + 1); s = 2; mhi = BigInteger.One << e; mlo = mhi; }
                    else { r = (BigInteger)f << (e + 2); s = 4; mhi = BigInteger.One << (e + 1); mlo = BigInteger.One << e; }
                }
                else
                {
                    if (!lowCloser) { r = (BigInteger)f << 1; s = BigInteger.One << (1 - e); mhi = 1; mlo = 1; }
                    else { r = (BigInteger)f << 2; s = BigInteger.One << (2 - e); mhi = 2; mlo = 1; }
                }

                // k = floor(log10(v)): estimated, then corrected exactly
                int k = (int)Math.Floor(Math.Log10(v));
                if (k >= 0) s *= BigInteger.Pow(10, k);
                else
                {
                    BigInteger p = BigInteger.Pow(10, -k);
                    r *= p; mlo *= p; mhi *= p;
                }
                while (r < s) { r *= 10; mlo *= 10; mhi *= 10; k--; }
                while (r >= s * 10) { s *= 10; k++; }

                var sb = new StringBuilder(18);
                while (true)
                {
                    BigInteger rem;
                    int dig = (int)BigInteger.DivRem(r, s, out rem);
                    r = rem;
                    int j = r.CompareTo(mlo);
                    int j1 = (r + mhi).CompareTo(s);
                    if (j1 == 0 && even)
                    {
                        // the upper midpoint itself reads back as v: up, unless the digit as it stands is close enough
                        if (dig == 9 || j > 0) dig++;
                        Emit(sb, dig, ref k);
                        break;
                    }
                    if (j < 0 || (j == 0 && even))
                    {
                        if (!r.IsZero && j1 > 0)
                        {
                            // both the digit and the next one read back as v: the nearer one, a tie to the even digit
                            int c = (r << 1).CompareTo(s);
                            if (c > 0 || (c == 0 && (dig & 1) == 1)) dig++;
                        }
                        Emit(sb, dig, ref k);
                        break;
                    }
                    if (j1 > 0)
                    {
                        Emit(sb, dig + 1, ref k);
                        break;
                    }
                    sb.Append((char)('0' + dig));
                    r *= 10; mlo *= 10; mhi *= 10;
                }
                digits = sb.ToString();
                decpt = k + 1;
            }

            /// <summary>The last digit; a 10 carries into the digits before it (9.99 -> 10.0).</summary>
            private static void Emit(StringBuilder sb, int dig, ref int k)
            {
                if (dig < 10) { sb.Append((char)('0' + dig)); return; }
                int i = sb.Length - 1;
                while (i >= 0 && sb[i] == '9') i--;
                if (i < 0)
                {
                    sb.Length = 0;
                    sb.Append('1');
                    k++;
                    return;
                }
                sb.Length = i + 1;
                sb[i] = (char)(sb[i] + 1);
            }

            /// <summary>
            /// "{:.Nf}".format(x) of CPython: the exact binary value rounded half to even
            /// at the N-th decimal ("0.12" for 0.125, "2.67" for 2.675, "-0.00" for -0.001).
            /// </summary>
            public static string Fixed(double x, int decimals)
            {
                if (double.IsNaN(x)) return "nan";
                if (double.IsPositiveInfinity(x)) return "inf";
                if (double.IsNegativeInfinity(x)) return "-inf";
                long m;
                int e;
                Decompose(x, out m, out e);
                bool neg = BitConverter.DoubleToInt64Bits(x) < 0;
                BigInteger n = BigInteger.Abs((BigInteger)m) * BigInteger.Pow(10, decimals);
                if (e >= 0) n <<= e;
                else
                {
                    BigInteger q = n >> (-e);
                    BigInteger rem = n - (q << (-e));
                    int cmp = rem.CompareTo(BigInteger.One << (-e - 1));
                    if (cmp > 0 || (cmp == 0 && !q.IsEven)) q += BigInteger.One;
                    n = q;
                }
                string s = n.ToString(Py.Inv);
                var sb = new StringBuilder(s.Length + 4);
                if (neg) sb.Append('-');
                if (decimals == 0) return sb.Append(s).ToString();
                if (s.Length <= decimals) s = new string('0', decimals + 1 - s.Length) + s;
                sb.Append(s, 0, s.Length - decimals).Append('.').Append(s, s.Length - decimals, decimals);
                return sb.ToString();
            }

            /// <summary>
            /// "...".format(*args) with Python 3's values, for the fields this package
            /// uses: {} and {:.Nf}. Strings and ints print as they are, a float under {}
            /// as its repr, None as "None".
            /// </summary>
            public static string Fmt(string format, params object[] args)
            {
                var sb = new StringBuilder(format.Length + 16);
                int next = 0;
                int i = 0;
                while (i < format.Length)
                {
                    char c = format[i];
                    if (c != '{') { sb.Append(c); i++; continue; }
                    int close = format.IndexOf('}', i);
                    if (close < 0) throw new ValueError("Single '{' encountered in format string");
                    string field = format.Substring(i + 1, close - i - 1);
                    if (next >= args.Length)
                        throw new IndexOutOfRangeException("Replacement index " + next.ToString(Py.Inv) + " out of range for positional args tuple");
                    object arg = args[next++];
                    if (field.Length == 0) sb.Append(Str(arg));
                    else if (field.Length == 4 && field[0] == ':' && field[1] == '.' && field[3] == 'f' && field[2] >= '0' && field[2] <= '9')
                        sb.Append(Fixed(ToDouble(arg), field[2] - '0'));
                    else throw new ValueError("unsupported format field {" + field + "}");
                    i = close + 1;
                }
                return sb.ToString();
            }

            /// <summary>str(x) of Python 3 for the values this package prints.</summary>
            public static string Str(object o)
            {
                if (o == null) return "None";
                var s = o as string;
                if (s != null) return s;
                if (o is double) return Repr((double)o);
                if (o is bool) return (bool)o ? "True" : "False";
                if (o is int) return ((int)o).ToString(Py.Inv);
                if (o is long) return ((long)o).ToString(Py.Inv);
                return Convert.ToString(o, Py.Inv);
            }

            private static double ToDouble(object o)
            {
                if (o is double) return (double)o;
                if (o is int) return (int)o;
                if (o is long) return (long)o;
                throw new ValueError("Unknown format code 'f' for object of type '" + (o == null ? "NoneType" : o.GetType().Name) + "'");
            }
        }
    }
}
