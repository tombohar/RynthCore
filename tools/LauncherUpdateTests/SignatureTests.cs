using System.Numerics;
using System.Security.Cryptography;
using RynthCore.App.Avalonia;

/// <summary>
/// The managed ECDSA P-256 check the launcher falls back on under Wine / Proton (P256Verify.cs): it must say exactly what
/// Windows' own does, above all no to anything not signed by the key.
/// </summary>
internal static class SignatureTests
{
    public static void Run(Action<bool, string> check)
    {
        var rng = new Random(20261221);
        int agreed = 0, refused = 0;
        const int rounds = 40;
        for (int i = 0; i < rounds; i++)
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            byte[] spki = key.ExportSubjectPublicKeyInfo(), data = new byte[rng.Next(0, 5000)];
            rng.NextBytes(data);
            byte[] sig = key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            if (P256Verify.Verify(spki, data, sig)) agreed++;

            byte[] badSig = (byte[])sig.Clone(); badSig[rng.Next(64)] ^= (byte)(1 << rng.Next(8));
            byte[] badData = data.Append((byte)0).ToArray();
            byte[] badKey = (byte[])spki.Clone(); badKey[27 + rng.Next(64)] ^= 1;
            if (!P256Verify.Verify(spki, data, badSig) && !P256Verify.Verify(spki, badData, sig)
                && !P256Verify.Verify(other.ExportSubjectPublicKeyInfo(), data, sig) && !P256Verify.Verify(badKey, data, sig)) refused++;
        }
        check(agreed == rounds, $"every good signature passes ({agreed}/{rounds})");
        check(refused == rounds, $"a changed signature, changed data, another key and a changed key are refused ({refused}/{rounds})");

        using var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        byte[] pub = k.ExportSubjectPublicKeyInfo(), msg = { 1, 2, 3 };
        byte[] good = k.SignData(msg, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        byte[] order = Convert.FromHexString("ffffffff00000000ffffffffffffffffbce6faada7179e84f3b9cac2fc632551");
        byte[] With(byte[] r, byte[] s) => r.Concat(s).ToArray();
        byte[] r0 = good[..32], s0 = good[32..], zero = new byte[32];
        check(!P256Verify.Verify(pub, msg, new byte[64]), "all zeros is no signature");
        check(!P256Verify.Verify(pub, msg, With(zero, s0)) && !P256Verify.Verify(pub, msg, With(r0, zero)), "nor is r or s of 0");
        check(!P256Verify.Verify(pub, msg, With(order, s0)) && !P256Verify.Verify(pub, msg, With(r0, order)), "nor r or s of the group's order");
        // r + n is the same number mod n: accepting it would take two spellings of one signature
        BigInteger rn = new BigInteger(r0, true, true) + new BigInteger(order, true, true);
        if (rn.GetByteCount(true) <= 32)
            check(!P256Verify.Verify(pub, msg, With(rn.ToByteArray(true, true), s0)), "nor r past the order");
        check(!P256Verify.Verify(pub, msg, good[..63]) && !P256Verify.Verify(pub, msg, Array.Empty<byte>()), "nor one of another length");
        check(!P256Verify.Verify(pub[..90], msg, good) && !P256Verify.Verify(Array.Empty<byte>(), msg, good), "a cut key signs nothing");
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        check(!P256Verify.Verify(p384.ExportSubjectPublicKeyInfo(), msg, good), "nor does a key of another curve");
    }
}
