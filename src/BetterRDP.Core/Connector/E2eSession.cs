using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BetterRDP.Core.Connector;

public enum E2eRole
{
    Browser = 0,
    Host = 1
}

public enum SecureFrameType : byte
{
    Control = 1,
    Video = 2,
    Input = 3,
    Clipboard = 4,
    Audio = 5
}

public sealed record E2eHello(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("epk")] string EphemeralPublicKey,
    [property: JsonPropertyName("nonce")] string Nonce);

public sealed record E2eAccept(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("hostKey")] string HostPublicKey,
    [property: JsonPropertyName("epk")] string EphemeralPublicKey,
    [property: JsonPropertyName("nonce")] string Nonce,
    [property: JsonPropertyName("sig")] string Signature);

/// <summary>
/// Browser to host end-to-end channel: ephemeral ECDH P-256, HKDF-SHA256 and
/// per-direction AES-256-GCM with strict sequential frame numbers.
/// </summary>
public sealed class E2eSession : IDisposable
{
    public const int ProtocolVersion = 1;
    public const int NonceSize = 16;
    public const int AesKeySize = 32;
    public const int AesGcmNonceSize = 12;
    public const int AesGcmTagSize = 16;
    public const int FrameHeaderSize = 10;
    public const string TranscriptPrefix = "BetterRDP-E2E-v1";
    public const string KeyDerivationInfo = "BetterRDP-E2E-v1 keys";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly E2eRole _role;
    private readonly AesGcm _sendCipher;
    private readonly AesGcm _recvCipher;
    private readonly object _sync = new();
    private ulong _sendSeq;
    private ulong _recvSeq;
    private bool _disposed;

    private E2eSession(E2eRole role, byte[] sendKey, byte[] recvKey)
    {
        _role = role;
        _sendCipher = new AesGcm(sendKey, AesGcmTagSize);
        _recvCipher = new AesGcm(recvKey, AesGcmTagSize);
    }

    public static E2eHello CreateBrowserHello(out ECDiffieHellman ephemeral, out byte[] nonce)
    {
        ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var hello = new E2eHello(
            "hello",
            ProtocolVersion,
            Convert.ToBase64String(ephemeral.ExportSubjectPublicKeyInfo()),
            Convert.ToBase64String(nonce));
        return hello;
    }

    public static E2eSession CreateHostSide(
        HostIdentity identity,
        E2eHello hello,
        out E2eAccept accept)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(hello);
        if (hello.Type != "hello" || hello.Version != ProtocolVersion)
            throw new CryptographicException("Unsupported BetterRDP handshake hello.");

        var browserEpk = DecodeBase64(hello.EphemeralPublicKey);
        var browserNonce = DecodeBase64(hello.Nonce);
        if (browserNonce.Length != NonceSize)
            throw new CryptographicException("Invalid browser handshake nonce.");

        using var ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using var browserPeer = ImportPeer(browserEpk);
        var hostEpk = ephemeral.ExportSubjectPublicKeyInfo();
        var hostNonce = RandomNumberGenerator.GetBytes(NonceSize);
        var shared = ephemeral.DeriveRawSecretAgreement(browserPeer.PublicKey);

        var (browserToHostKey, hostToBrowserKey) = DeriveKeys(shared, browserNonce, hostNonce);
        var hostPublicKey = identity.ExportPublicKeyDer();
        var transcript = BuildTranscript(browserEpk, hostEpk, browserNonce, hostNonce);
        var signature = identity.Sign(transcript);

        accept = new E2eAccept(
            "accept",
            ProtocolVersion,
            Convert.ToBase64String(hostPublicKey),
            Convert.ToBase64String(hostEpk),
            Convert.ToBase64String(hostNonce),
            Convert.ToBase64String(signature));

        return new E2eSession(E2eRole.Host, hostToBrowserKey, browserToHostKey);
    }

    public static E2eSession CreateBrowserSide(
        ECDiffieHellman ephemeral,
        byte[] browserNonce,
        E2eAccept accept,
        string pinnedFingerprintHex)
    {
        ArgumentNullException.ThrowIfNull(ephemeral);
        ArgumentNullException.ThrowIfNull(browserNonce);
        ArgumentNullException.ThrowIfNull(accept);
        if (accept.Type != "accept" || accept.Version != ProtocolVersion)
            throw new CryptographicException("Unsupported BetterRDP handshake accept.");

        var hostPublicKey = DecodeBase64(accept.HostPublicKey);
        var actualFingerprint = HostIdentity.ComputeFingerprintHex(hostPublicKey);
        if (!string.Equals(actualFingerprint, NormalizeFingerprint(pinnedFingerprintHex), StringComparison.Ordinal))
            throw new CryptographicException("Host identity fingerprint does not match the pinned value.");

        var hostEpk = DecodeBase64(accept.EphemeralPublicKey);
        var hostNonce = DecodeBase64(accept.Nonce);
        if (hostNonce.Length != NonceSize)
            throw new CryptographicException("Invalid host handshake nonce.");
        var signature = DecodeBase64(accept.Signature);

        var browserEpk = ephemeral.ExportSubjectPublicKeyInfo();
        var transcript = BuildTranscript(browserEpk, hostEpk, browserNonce, hostNonce);
        if (!HostIdentity.Verify(hostPublicKey, transcript, signature))
            throw new CryptographicException("Host handshake signature is invalid.");

        using var hostPeer = ImportPeer(hostEpk);
        var shared = ephemeral.DeriveRawSecretAgreement(hostPeer.PublicKey);
        var (browserToHostKey, hostToBrowserKey) = DeriveKeys(shared, browserNonce, hostNonce);
        return new E2eSession(E2eRole.Browser, browserToHostKey, hostToBrowserKey);
    }

    public static byte[] BuildTranscript(
        byte[] browserEpk,
        byte[] hostEpk,
        byte[] browserNonce,
        byte[] hostNonce)
    {
        var text = string.Join('\n',
            TranscriptPrefix,
            Convert.ToBase64String(browserEpk),
            Convert.ToBase64String(hostEpk),
            Convert.ToBase64String(browserNonce),
            Convert.ToBase64String(hostNonce));
        return Encoding.UTF8.GetBytes(text);
    }

    public byte[] Encrypt(SecureFrameType type, ReadOnlySpan<byte> plaintext)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var seq = _sendSeq++;
            var frame = new byte[FrameHeaderSize + plaintext.Length + AesGcmTagSize];
            frame[0] = ProtocolVersion;
            frame[1] = (byte)type;
            BinaryPrimitives.WriteUInt64BigEndian(frame.AsSpan(2, 8), seq);
            var nonce = BuildNonce(seq);
            var ciphertext = frame.AsSpan(FrameHeaderSize, plaintext.Length);
            var tag = frame.AsSpan(FrameHeaderSize + plaintext.Length, AesGcmTagSize);
            _sendCipher.Encrypt(nonce, plaintext, ciphertext, tag, frame.AsSpan(0, FrameHeaderSize));
            return frame;
        }
    }

    public (SecureFrameType Type, byte[] Plaintext) Decrypt(ReadOnlySpan<byte> frame)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (frame.Length < FrameHeaderSize + AesGcmTagSize)
                throw new CryptographicException("Secure frame is truncated.");
            if (frame[0] != ProtocolVersion)
                throw new CryptographicException("Unsupported secure frame version.");
            var type = (SecureFrameType)frame[1];
            var seq = BinaryPrimitives.ReadUInt64BigEndian(frame.Slice(2, 8));
            if (seq != _recvSeq)
                throw new CryptographicException("Secure frame sequence is out of order.");
            _recvSeq++;

            var cipherLength = frame.Length - FrameHeaderSize - AesGcmTagSize;
            var plaintext = new byte[cipherLength];
            var nonce = BuildNonce(seq);
            try
            {
                _recvCipher.Decrypt(
                    nonce,
                    frame.Slice(FrameHeaderSize, cipherLength),
                    frame.Slice(FrameHeaderSize + cipherLength, AesGcmTagSize),
                    plaintext,
                    frame.Slice(0, FrameHeaderSize));
            }
            catch (CryptographicException)
            {
                throw new CryptographicException("Secure frame authentication failed.");
            }
            return (type, plaintext);
        }
    }

    public byte[] EncryptJson<T>(SecureFrameType type, T message)
        where T : notnull
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(message, JsonOptions);
        return Encrypt(type, json);
    }

    public T DeserializeControl<T>(byte[] plaintext)
    {
        return JsonSerializer.Deserialize<T>(plaintext, JsonOptions)
            ?? throw new CryptographicException("Control message is empty.");
    }

    private static byte[] BuildNonce(ulong seq)
    {
        var nonce = new byte[AesGcmNonceSize];
        BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4, 8), seq);
        return nonce;
    }

    private static (byte[] BrowserToHost, byte[] HostToBrowser) DeriveKeys(
        byte[] sharedSecret,
        byte[] browserNonce,
        byte[] hostNonce)
    {
        var salt = new byte[browserNonce.Length + hostNonce.Length];
        browserNonce.CopyTo(salt, 0);
        hostNonce.CopyTo(salt, browserNonce.Length);
        var material = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            sharedSecret,
            AesKeySize * 2,
            salt,
            Encoding.UTF8.GetBytes(KeyDerivationInfo));
        return (material[..AesKeySize], material[AesKeySize..]);
    }

    private static ECDiffieHellman ImportPeer(byte[] spki)
    {
        var peer = ECDiffieHellman.Create();
        try
        {
            peer.ImportSubjectPublicKeyInfo(spki, out _);
            var curve = peer.ExportParameters(false).Curve;
            if (!curve.IsNamed || curve.Oid?.Value != ECCurve.NamedCurves.nistP256.Oid.Value)
                throw new CryptographicException("Peer key must use NIST P-256.");
            return peer;
        }
        catch
        {
            peer.Dispose();
            throw;
        }
    }

    private static byte[] DecodeBase64(string value)
    {
        try
        {
            return Convert.FromBase64String(value);
        }
        catch (FormatException exception)
        {
            throw new CryptographicException("Invalid base64 in handshake.", exception);
        }
    }

    private static string NormalizeFingerprint(string value) =>
        (value ?? string.Empty).Replace(":", string.Empty).Trim().ToLowerInvariant();

    public E2eRole Role => _role;

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            _sendCipher.Dispose();
            _recvCipher.Dispose();
        }
    }
}
