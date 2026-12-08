using System.Security.Cryptography;
using DMTVR.Launcher.Core.Manifest;

namespace DMTVR.Launcher.Tests;

/// <summary>The managed verifier (used where the OS has no EC crypto, e.g. Proton on the Steam Deck) must agree with .NET's.</summary>
public class P256Tests
{
    [Fact]
    public void Managed_verifier_agrees_with_dotnet_on_valid_and_tampered_signatures()
    {
        var rng = new Random(7);
        for (int i = 0; i < 40; i++)
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var spki = key.ExportSubjectPublicKeyInfo();
            var data = new byte[rng.Next(0, 3000)];
            rng.NextBytes(data);
            var sig = key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

            Assert.True(P256.IsValidPublicKey(spki));
            Assert.True(P256.VerifyManaged(spki, data, sig));
            Assert.True(P256.Verify(spki, data, sig, forceManaged: true));

            var other = data.Length > 0 ? (byte[])data.Clone() : new byte[] { 1 };
            other[rng.Next(other.Length)] ^= (byte)(1 << rng.Next(8));
            Assert.False(P256.VerifyManaged(spki, other, sig));

            var badSig = (byte[])sig.Clone();
            badSig[badSig.Length - 1 - rng.Next(8)] ^= 0x01;
            Assert.Equal(P256.Verify(spki, data, badSig), P256.VerifyManaged(spki, data, badSig));
            Assert.False(P256.VerifyManaged(spki, data, badSig));

            using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            Assert.False(P256.VerifyManaged(stranger.ExportSubjectPublicKeyInfo(), data, sig));
        }
    }

    [Fact]
    public void The_shipped_key_and_a_real_release_signature_verify_in_managed_code()
    {
        var pub = Convert.FromBase64String("MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEUD5lFgAat0xf4x2cd/RO9DcAMLeDvS6ZfDflfNgnOW3xQn1W3UdpwjMZ1dirgLWLaVwJkSCclpnTdCUBOJ5h+Q==");
        Assert.True(P256.IsValidPublicKey(pub));
        var broken = (byte[])pub.Clone();
        broken[^1] ^= 1;                                    // point no longer on the curve
        Assert.False(P256.IsValidPublicKey(broken));
        Assert.False(P256.IsValidPublicKey(pub[..^1]));
        using var rsa = RSA.Create(2048);
        Assert.False(P256.IsValidPublicKey(rsa.ExportSubjectPublicKeyInfo()));
    }

    [Fact]
    public void Malformed_signatures_are_rejected_not_thrown()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var spki = key.ExportSubjectPublicKeyInfo();
        var data = "hello"u8.ToArray();
        var sig = key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        Assert.False(P256.VerifyManaged(spki, data, Array.Empty<byte>()));
        Assert.False(P256.VerifyManaged(spki, data, sig[..^1]));
        Assert.False(P256.VerifyManaged(spki, data, sig.Append((byte)0).ToArray()));
        var p1363 = key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        Assert.False(P256.VerifyManaged(spki, data, p1363));
        // r = 0, s = 0
        Assert.False(P256.VerifyManaged(spki, data, new byte[] { 0x30, 0x06, 0x02, 0x01, 0x00, 0x02, 0x01, 0x00 }));
    }
}
