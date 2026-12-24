using System.Security.Cryptography;
using BetterRDP.Core.Connector;

namespace BetterRDP.Core.Tests;

public sealed class E2eSessionTests
{
    private static (HostIdentity Host, E2eSession HostSession, E2eSession BrowserSession, string Fingerprint) Establish(string? pinOverride = null)
    {
        var host = HostIdentity.Create();
        var hello = E2eSession.CreateBrowserHello(out var browserEphemeral, out var browserNonce);
        var hostSession = E2eSession.CreateHostSide(host, hello, out var accept);
        var browserSession = E2eSession.CreateBrowserSide(
            browserEphemeral,
            browserNonce,
            accept,
            pinOverride ?? host.FingerprintHex);
        browserEphemeral.Dispose();
        return (host, hostSession, browserSession, host.FingerprintHex);
    }

    [Fact]
    public void Handshake_establishes_matching_channels_and_fingerprint()
    {
        var (host, hostSession, browserSession, fingerprint) = Establish();
        using (host)
        using (hostSession)
        using (browserSession)
        {
            Assert.Equal(64, fingerprint.Length);
            Assert.Equal(fingerprint, HostIdentity.ComputeFingerprintHex(host.ExportPublicKeyDer()));
            Assert.Equal(E2eRole.Host, hostSession.Role);
            Assert.Equal(E2eRole.Browser, browserSession.Role);
        }
    }

    [Fact]
    public void Secure_frames_roundtrip_in_both_directions_with_sequential_sequences()
    {
        var (host, hostSession, browserSession, _) = Establish();
        using (host)
        using (hostSession)
        using (browserSession)
        {
            var login = ConnectorLoginRequest.Create("alice", "secret", 1920, 1080);
            var browserFrame = browserSession.EncryptJson(SecureFrameType.Control, login);
            var (hostType, hostPlaintext) = hostSession.Decrypt(browserFrame);
            Assert.Equal(SecureFrameType.Control, hostType);
            var decoded = hostSession.DeserializeControl<ConnectorLoginRequest>(hostPlaintext);
            Assert.Equal("alice", decoded.Username);
            Assert.Equal("secret", decoded.Password);
            Assert.Equal(1920, decoded.Width);

            var status = ConnectorStatusMessage.Ready(1920, 1080);
            var hostFrame = hostSession.EncryptJson(SecureFrameType.Control, status);
            var (browserType, browserPlaintext) = browserSession.Decrypt(hostFrame);
            Assert.Equal(SecureFrameType.Control, browserType);
            var decodedStatus = browserSession.DeserializeControl<ConnectorStatusMessage>(browserPlaintext);
            Assert.Equal("ready", decodedStatus.State);
        }
    }

    [Fact]
    public void Tampered_frame_is_rejected_and_sequence_is_not_consumed()
    {
        var (host, hostSession, browserSession, _) = Establish();
        using (host)
        using (hostSession)
        using (browserSession)
        {
            var frame = browserSession.Encrypt(SecureFrameType.Control, "hello"u8);
            frame[^1] ^= 0x01;
            Assert.Throws<CryptographicException>(() => hostSession.Decrypt(frame));

            var valid = browserSession.Encrypt(SecureFrameType.Control, "world"u8);
            var (_, payload) = hostSession.Decrypt(valid);
            Assert.Equal("world", System.Text.Encoding.UTF8.GetString(payload));
        }
    }

    [Fact]
    public void Replayed_frame_is_rejected()
    {
        var (host, hostSession, browserSession, _) = Establish();
        using (host)
        using (hostSession)
        using (browserSession)
        {
            var frame = browserSession.Encrypt(SecureFrameType.Control, "first"u8);
            hostSession.Decrypt(frame);
            Assert.Throws<CryptographicException>(() => hostSession.Decrypt(frame));
        }
    }

    [Fact]
    public void Browser_rejects_host_with_wrong_pinned_fingerprint()
    {
        var host = HostIdentity.Create();
        var hello = E2eSession.CreateBrowserHello(out var browserEphemeral, out var browserNonce);
        using var hostSession = E2eSession.CreateHostSide(host, hello, out var accept);
        using (host)
        using (browserEphemeral)
        {
            var wrong = new string('0', 64);
            Assert.Throws<CryptographicException>(() =>
                E2eSession.CreateBrowserSide(browserEphemeral, browserNonce, accept, wrong));
        }
    }

    [Fact]
    public void Identity_roundtrips_pkcs8_and_signatures_verify()
    {
        using var original = HostIdentity.Create();
        using var restored = HostIdentity.ImportPkcs8(original.ExportPkcs8());
        Assert.Equal(original.FingerprintHex, restored.FingerprintHex);

        var data = "betterrdp test payload"u8.ToArray();
        var signature = restored.Sign(data);
        Assert.True(HostIdentity.Verify(original.ExportPublicKeyDer(), data, signature));
        data[0] ^= 0x01;
        Assert.False(HostIdentity.Verify(original.ExportPublicKeyDer(), data, signature));
    }
}
