using System;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;

namespace RynthCore.App.Avalonia;

/// <summary>
/// ECDSA P-256 / SHA-256 signature check in plain managed code, for the update feed (RynthUpdater.VerifyEnvelope).
/// Used only when Windows' own crypto refuses: under Wine / Proton, importing an EC public key through CNG fails with
/// NTE_NOT_SUPPORTED (0x80090029), so the launcher showed "Couldn't check for updates" on every Linux install.
/// Verifying only: no secret is involved, so timing doesn't matter. Affine coordinates; one check takes a few ms.
/// </summary>
internal static class P256Verify
{
    private static readonly BigInteger P = Hex("ffffffff00000001000000000000000000000000ffffffffffffffffffffffff");
    private static readonly BigInteger N = Hex("ffffffff00000000ffffffffffffffffbce6faada7179e84f3b9cac2fc632551");
    private static readonly BigInteger B = Hex("5ac635d8aa3a93e7b3ebbd55769886bc651d06b0cc53b0f63bce3c3e27d2604b");
    private static readonly (BigInteger X, BigInteger Y) G =
        (Hex("6b17d1f2e12c4247f8bce6e563a440f277037d812deb33a0f4a13945d898c296"),
         Hex("4fe342e2fe1a7f9b8ee7eb4a7c0f9e162bce33576b315ececbb6406837bf51f5"));

    // SubjectPublicKeyInfo of an uncompressed P-256 key: this DER header, then 0x04, X (32 bytes), Y (32 bytes).
    private static readonly byte[] SpkiHeader = Convert.FromHexString("3059301306072a8648ce3d020106082a8648ce3d03010703420004");

    /// <summary>Does <paramref name="sig"/> (r||s, 64 bytes, IEEE P1363) sign <paramref name="data"/> under the P-256 key
    /// <paramref name="spki"/> (SubjectPublicKeyInfo)? Anything malformed is simply not valid.</summary>
    public static bool Verify(byte[] spki, byte[] data, byte[] sig)
    {
        if (spki == null || spki.Length != SpkiHeader.Length + 64 || !spki.AsSpan(0, SpkiHeader.Length).SequenceEqual(SpkiHeader))
            return false;
        if (sig == null || sig.Length != 64) return false;
        var q = (X: U(spki.AsSpan(SpkiHeader.Length, 32)), Y: U(spki.AsSpan(SpkiHeader.Length + 32, 32)));
        if (!OnCurve(q)) return false;
        BigInteger r = U(sig.AsSpan(0, 32)), s = U(sig.AsSpan(32, 32));
        if (r.IsZero || s.IsZero || r >= N || s >= N) return false;
        BigInteger e = U(SHA256.HashData(data));
        BigInteger w = BigInteger.ModPow(s, N - 2, N);
        var sum = Add(Mul(G, e * w % N), Mul(q, r * w % N));
        return sum.HasValue && Mod(sum.Value.X, N) == r;
    }

    private static BigInteger Hex(string h) => BigInteger.Parse("0" + h, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    private static BigInteger U(ReadOnlySpan<byte> b) => new BigInteger(b, isUnsigned: true, isBigEndian: true);
    private static BigInteger Mod(BigInteger a, BigInteger m) { a %= m; return a.Sign < 0 ? a + m : a; }
    private static BigInteger Inv(BigInteger a) => BigInteger.ModPow(Mod(a, P), P - 2, P);

    private static bool OnCurve((BigInteger X, BigInteger Y) p)
    {
        if (p.X.Sign < 0 || p.X >= P || p.Y.Sign < 0 || p.Y >= P) return false;
        return Mod(p.Y * p.Y - (p.X * p.X * p.X - 3 * p.X + B), P).IsZero;
    }

    // null = the point at infinity
    private static (BigInteger X, BigInteger Y)? Add((BigInteger X, BigInteger Y)? a, (BigInteger X, BigInteger Y)? b)
    {
        if (!a.HasValue) return b;
        if (!b.HasValue) return a;
        var (x1, y1) = a.Value; var (x2, y2) = b.Value;
        BigInteger l;
        if (x1 == x2)
        {
            if (Mod(y1 + y2, P).IsZero) return null;                      // P + (-P)
            l = Mod((3 * x1 * x1 - 3) * Inv(2 * y1), P);                   // doubling (a = -3)
        }
        else l = Mod((y2 - y1) * Inv(x2 - x1), P);
        BigInteger x3 = Mod(l * l - x1 - x2, P);
        return (x3, Mod(l * (x1 - x3) - y1, P));
    }

    private static (BigInteger X, BigInteger Y)? Mul((BigInteger X, BigInteger Y) p, BigInteger k)
    {
        (BigInteger X, BigInteger Y)? acc = null, run = p;
        for (; k.Sign > 0; k >>= 1)
        {
            if (!k.IsEven) acc = Add(acc, run);
            run = Add(run, run);
        }
        return acc;
    }
}
