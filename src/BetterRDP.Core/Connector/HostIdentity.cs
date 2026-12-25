using System.Security.Cryptography;
using System.Text;

namespace BetterRDP.Core.Connector;

public sealed class HostIdentity : IDisposable
{
    private readonly ECDsa _key;

    private HostIdentity(ECDsa key) => _key = key;

    public static HostIdentity Create()
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return new HostIdentity(key);
    }

    public static HostIdentity ImportPkcs8(byte[] pkcs8)
    {
        var key = ECDsa.Create();
        key.ImportPkcs8PrivateKey(pkcs8, out _);
        EnsureP256(key);
        return new HostIdentity(key);
    }

    public static HostIdentity FromKey(ECDsa key)
    {
        EnsureP256(key);
        return new HostIdentity(key);
    }

    public byte[] ExportPkcs8() => _key.ExportPkcs8PrivateKey();

    public byte[] ExportPublicKeyDer() => _key.ExportSubjectPublicKeyInfo();

    public string FingerprintHex => ComputeFingerprintHex(ExportPublicKeyDer());

    public byte[] Sign(ReadOnlySpan<byte> data) =>
        _key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    public byte[] SignDer(ReadOnlySpan<byte> data) =>
        _key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

    public static string ComputeFingerprintHex(byte[] subjectPublicKeyInfoDer) =>
        Convert.ToHexString(SHA256.HashData(subjectPublicKeyInfoDer)).ToLowerInvariant();

    public static bool Verify(byte[] hostPublicKeyDer, ReadOnlySpan<byte> data, byte[] signature)
    {
        using var verifier = ECDsa.Create();
        verifier.ImportSubjectPublicKeyInfo(hostPublicKeyDer, out _);
        return verifier.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    internal static void EnsureP256(ECDsa key)
    {
        var curve = key.ExportParameters(false).Curve;
        if (!curve.IsNamed || curve.Oid?.Value != ECCurve.NamedCurves.nistP256.Oid.Value)
        {
            throw new CryptographicException("BetterRDP identity keys must use NIST P-256.");
        }
    }

    public void Dispose() => _key.Dispose();
}
