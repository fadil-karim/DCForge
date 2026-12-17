using System;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace DCAccelerate.Core
{
    /// <summary>
    /// CPython 3 semantics for the one part of pyMEP that ran on CPython 3 (the
    /// conduit analysis). Everything else follows IronPython 2.7 through
    /// <see cref="Py"/>; do not use this class for code that ran inside Revit.
    /// str.format and % are not offered here: IronPython's formatter is not a
    /// CPython 3 formatter, and a correct one would be a port of its own.
    /// </summary>
    public static class Py3
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>CPython 3 repr(float): the shortest text that reads back as the same double ("0.1", "1e-05", "1e+16").</summary>
        public static string Repr(double d)
        {
            if (double.IsNaN(d)) return "nan";
            if (double.IsPositiveInfinity(d)) return "inf";
            if (double.IsNegativeInfinity(d)) return "-inf";
            if (d == 0.0) return (1.0 / d < 0.0) ? "-0.0" : "0.0";
            string digits; int exp; bool neg;
            ShortestDigits(d, out neg, out digits, out exp);
            int decpt = exp + 1;                       // value = 0.DIGITS x 10^decpt
            var sb = new StringBuilder();
            if (neg) sb.Append('-');
            if (decpt <= -4 || decpt > 16)
            {
                sb.Append(digits[0]);
                if (digits.Length > 1) sb.Append('.').Append(digits, 1, digits.Length - 1);
                sb.Append('e').Append(exp < 0 ? '-' : '+');
                int a = Math.Abs(exp);
                if (a < 10) sb.Append('0');
                sb.Append(a.ToString(Inv));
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

        /// <summary>CPython 3 str(float) - the same text as repr().</summary>
        public static string Str(double d)
        {
            return Repr(d);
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
            int e = s.IndexOf('E');
            exp = int.Parse(s.Substring(e + 1), NumberStyles.AllowLeadingSign, Inv);
            digits = s.Substring(0, e).Replace(".", "").TrimEnd('0');
            if (digits.Length == 0) digits = "0";
        }

        /// <summary>CPython 3 round(x): the nearest whole number, ties to even, as an int (a long here).</summary>
        public static long Round(double x)
        {
            if (double.IsNaN(x)) throw new ValueError("cannot convert float NaN to integer");
            if (double.IsInfinity(x)) throw new OverflowError("cannot convert float infinity to integer");
            double r = Math.Round(x, MidpointRounding.ToEven);
            if (r >= -9223372036854775808.0 && r < 9223372036854775808.0) return (long)r;
            throw new OverflowError("Python int too large for a 64-bit long");
        }

        /// <summary>
        /// CPython 3 round(x, n): the double nearest to x rounded to n decimal
        /// places, ties to even, decided on x's EXACT binary value (so
        /// round(2.675, 2) is 2.67 and round(0.125, 2) is 0.12).
        /// </summary>
        public static double Round(double x, int ndigits)
        {
            if (double.IsNaN(x) || double.IsInfinity(x) || x == 0.0) return x;
            if (ndigits > 323) return x;
            if (ndigits < -308) return 0.0 * x;
            // x = m * 2^e exactly
            long bits = BitConverter.DoubleToInt64Bits(x);
            bool neg = bits < 0;
            int be = (int)((bits >> 52) & 0x7FF);
            long frac = bits & 0xFFFFFFFFFFFFFL;
            long m = be == 0 ? frac : frac | (1L << 52);
            int e = (be == 0 ? 1 : be) - 1075;
            // value * 10^n = num / den exactly
            BigInteger num = m, den = BigInteger.One;
            if (e >= 0) num <<= e; else den <<= -e;
            if (ndigits >= 0) num *= BigInteger.Pow(10, ndigits); else den *= BigInteger.Pow(10, -ndigits);
            BigInteger rem;
            BigInteger q = BigInteger.DivRem(num, den, out rem);
            BigInteger twice = rem * 2;
            if (twice > den || (twice == den && !q.IsEven)) q += 1;
            // back: q / 10^n, correctly rounded to a double
            BigInteger rn = q, rd = BigInteger.One;
            if (ndigits >= 0) rd = BigInteger.Pow(10, ndigits); else rn *= BigInteger.Pow(10, -ndigits);
            double res = RationalToDouble(rn, rd);
            return neg ? -res : res;
        }

        /// <summary>The double nearest to p / q (p &gt;= 0, q &gt; 0), ties to even.</summary>
        private static double RationalToDouble(BigInteger p, BigInteger q)
        {
            if (p.IsZero) return 0.0;
            // scale so the quotient has 54..55 significant bits
            int shift = (int)(BitLength(q) - BitLength(p)) + 54;
            BigInteger n = shift >= 0 ? p << shift : p;
            BigInteger d = shift >= 0 ? q : q << -shift;
            BigInteger rem;
            BigInteger quo = BigInteger.DivRem(n, d, out rem);
            int qbits = (int)BitLength(quo);
            int exp = qbits - 1 - shift;              // binary exponent of the leading bit
            int keep = 53;
            if (exp < -1022) keep = 53 - (-1022 - exp);    // subnormal: fewer bits
            if (keep < 0) return 0.0;
            int drop = qbits - keep;
            BigInteger mant = quo >> drop;
            BigInteger lost = quo - (mant << drop);
            BigInteger half = drop > 0 ? BigInteger.One << (drop - 1) : BigInteger.Zero;
            bool sticky = !rem.IsZero;
            if (drop > 0 && (lost > half || (lost == half && (sticky || !mant.IsEven)))) mant += 1;
            double res = (double)mant * Math.Pow(2.0, exp - (qbits - 1) + drop);
            return res;
        }

        private static long BitLength(BigInteger v)
        {
            long n = 0;
            byte[] b = BigInteger.Abs(v).ToByteArray();
            int top = b.Length - 1;
            while (top > 0 && b[top] == 0) top--;
            n = top * 8L;
            int x = b[top];
            while (x != 0) { n++; x >>= 1; }
            return n;
        }
    }
}
