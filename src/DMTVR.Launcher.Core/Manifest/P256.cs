using System.Numerics;
using System.Security.Cryptography;

namespace DMTVR.Launcher.Core.Manifest;

/// <summary>
/// ECDSA P-256 / SHA-256 signature checks. Uses the operating system's crypto when it can; where that is missing
/// (Wine / Proton on Linux and the Steam Deck can't import EC keys), the same check runs in plain managed code below
/// (FIPS 186-4 verification, public values only: nothing secret is handled, so timing doesn't matter).
/// </summary>
public static class P256
{
    // SubjectPublicKeyInfo DER header for an uncompressed P-256 key (id-ecPublicKey, prime256v1), then 04 || X || Y.
    static readonly byte[] SpkiPrefix = Convert.FromHexString("3059301306072A8648CE3D020106082A8648CE3D030107034200");

    static readonly BigInteger P = Hex("FFFFFFFF00000001000000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFF");
    static readonly BigInteger A = P - 3;
    static readonly BigInteger B = Hex("5AC635D8AA3A93E7B3EBBD55769886BC651D06B0CC53B0F63BCE3C3E27D2604B");
    static readonly BigInteger N = Hex("FFFFFFFF00000000FFFFFFFFFFFFFFFFBCE6FAADA7179E84F3B9CAC2FC632551");
    static readonly (BigInteger X, BigInteger Y) G = (Hex("6B17D1F2E12C4247F8BCE6E563A440F277037D812DEB33A0F4A13945D898C296"),
                                                       Hex("4FE342E2FE1A7F9B8EE7EB4A7C0F9E162BCE33576B315ECECBB6406837BF51F5"));

    static BigInteger Hex(string h) => new(Convert.FromHexString(h), isUnsigned: true, isBigEndian: true);

    /// <summary>True if <paramref name="spki"/> is an uncompressed P-256 public key whose point is on the curve.</summary>
    public static bool IsValidPublicKey(byte[] spki) => TryParseKey(spki, out _);

    /// <summary>Checks an RFC 3279 DER signature over <paramref name="data"/>. False for a wrong or malformed signature.</summary>
    public static bool Verify(byte[] spki, byte[] data, byte[] derSignature, bool forceManaged = false)
    {
        if (!forceManaged)
        {
            try
            {
                using var ec = ECDsa.Create();
                ec.ImportSubjectPublicKeyInfo(spki, out _);
                return ec.VerifyData(data, derSignature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
            }
            catch (Exception e) when (e is CryptographicException or PlatformNotSupportedException or NotSupportedException or EntryPointNotFoundException or DllNotFoundException)
            {
                // The system can't do EC here (e.g. Wine); fall through to the managed check.
            }
        }
        return VerifyManaged(spki, data, derSignature);
    }

    internal static bool VerifyManaged(byte[] spki, byte[] data, byte[] derSignature)
    {
        if (!TryParseKey(spki, out var q) || !TryParseDer(derSignature, out var r, out var s)) return false;
        if (r <= 0 || r >= N || s <= 0 || s >= N) return false;
        var e = new BigInteger(SHA256.HashData(data), isUnsigned: true, isBigEndian: true);
        var w = BigInteger.ModPow(s, N - 2, N);
        var u1 = e * w % N;
        var u2 = r * w % N;
        var point = Add(Multiply(u1, G), Multiply(u2, q));
        return point is { } pt && pt.X % N == r;
    }

    static bool TryParseKey(byte[] spki, out (BigInteger X, BigInteger Y) q)
    {
        q = default;
        if (spki.Length != SpkiPrefix.Length + 65 || !spki.AsSpan(0, SpkiPrefix.Length).SequenceEqual(SpkiPrefix) || spki[SpkiPrefix.Length] != 0x04) return false;
        var x = new BigInteger(spki.AsSpan(SpkiPrefix.Length + 1, 32), isUnsigned: true, isBigEndian: true);
        var y = new BigInteger(spki.AsSpan(SpkiPrefix.Length + 33, 32), isUnsigned: true, isBigEndian: true);
        if (x >= P || y >= P) return false;
        if (Mod(y * y - (x * x * x + A * x + B)) != 0) return false;   // on the curve
        q = (x, y);
        return true;
    }

    /// <summary>Strict DER: SEQUENCE { INTEGER r, INTEGER s }, minimal positive integers, nothing left over.</summary>
    static bool TryParseDer(byte[] d, out BigInteger r, out BigInteger s)
    {
        r = s = 0;
        if (d.Length < 8 || d[0] != 0x30 || d[1] != d.Length - 2 || d[1] >= 0x80) return false;
        int i = 2;
        return ReadInt(d, ref i, out r) && ReadInt(d, ref i, out s) && i == d.Length;
    }

    static bool ReadInt(byte[] d, ref int i, out BigInteger v)
    {
        v = 0;
        if (i + 2 > d.Length || d[i] != 0x02) return false;
        int len = d[i + 1];
        if (len == 0 || len > 33 || i + 2 + len > d.Length) return false;
        var body = d.AsSpan(i + 2, len);
        if ((body[0] & 0x80) != 0) return false;                               // negative
        if (len > 1 && body[0] == 0 && (body[1] & 0x80) == 0) return false;    // not minimal
        v = new BigInteger(body, isUnsigned: true, isBigEndian: true);
        i += 2 + len;
        return true;
    }

    static BigInteger Mod(BigInteger v) { var m = v % P; return m.Sign < 0 ? m + P : m; }
    static BigInteger Inverse(BigInteger v) => BigInteger.ModPow(Mod(v), P - 2, P);

    // Affine points; null is the point at infinity.
    static (BigInteger X, BigInteger Y)? Add((BigInteger X, BigInteger Y)? a, (BigInteger X, BigInteger Y)? b)
    {
        if (a is not { } p1) return b;
        if (b is not { } p2) return a;
        BigInteger l;
        if (p1.X == p2.X)
        {
            if (Mod(p1.Y + p2.Y) == 0) return null;                            // P + (-P)
            l = Mod(3 * p1.X * p1.X + A) * Inverse(2 * p1.Y);                  // doubling
        }
        else l = Mod(p2.Y - p1.Y) * Inverse(p2.X - p1.X);
        var x = Mod(l * l - p1.X - p2.X);
        return (x, Mod(l * (p1.X - x) - p1.Y));
    }

    static (BigInteger X, BigInteger Y)? Multiply(BigInteger k, (BigInteger X, BigInteger Y) point)
    {
        (BigInteger X, BigInteger Y)? result = null, addend = point;
        for (; k > 0; k >>= 1)
        {
            if (!k.IsEven) result = Add(result, addend);
            addend = Add(addend, addend);
        }
        return result;
    }
}
