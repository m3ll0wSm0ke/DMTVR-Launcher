using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DMTVR.Launcher.Core.Manifest;

/// <summary>A public key the launcher trusts for release manifests (ECDSA P-256, SubjectPublicKeyInfo, base64).</summary>
public sealed record TrustedKey(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("publicKey")] string PublicKey);

/// <summary>
/// dmtvr-manifest.json.sig: {"keyId": "...", "signature": base64(ECDSA-P256-SHA256 over the exact manifest bytes)}.
/// The private key never leaves the publisher's PC; the launcher only holds public keys, so a replaced
/// manifest or pack is detected even if someone could change the release.
/// </summary>
public static class ManifestSignature
{
    sealed record SigFile(
        [property: JsonPropertyName("keyId")] string KeyId,
        [property: JsonPropertyName("signature")] string Signature);

    public static byte[] Sign(byte[] manifest, ECDsa privateKey, string keyId)
    {
        var sig = privateKey.SignData(manifest, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return JsonSerializer.SerializeToUtf8Bytes(new SigFile(keyId, Convert.ToBase64String(sig)));
    }

    /// <summary>Throws unless the signature is valid for one of the trusted keys.</summary>
    public static void Verify(byte[] manifest, byte[] signatureFile, IReadOnlyList<TrustedKey> trusted)
    {
        SigFile sig;
        try { sig = JsonSerializer.Deserialize<SigFile>(signatureFile) ?? throw new JsonException(); }
        catch (JsonException) { throw new InvalidDataException("The release signature file could not be read."); }
        var key = trusted.FirstOrDefault(k => k.Id == sig.KeyId)
                  ?? throw new InvalidDataException($"The release is signed with an unknown key ('{sig.KeyId}').");
        byte[] raw;
        try { raw = Convert.FromBase64String(sig.Signature); }
        catch (FormatException) { throw new InvalidDataException("The release signature is malformed."); }
        using var ec = ECDsa.Create();
        ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key.PublicKey), out _);
        if (!ec.VerifyData(manifest, raw, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
            throw new InvalidDataException("The release signature does not match: the files may have been tampered with.");
    }

    public static (string privatePem, string publicKeyBase64) CreateKeyPair()
    {
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (ec.ExportPkcs8PrivateKeyPem(), Convert.ToBase64String(ec.ExportSubjectPublicKeyInfo()));
    }
}
