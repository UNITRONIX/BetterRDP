using System.Text;
using BetterRDP.Connector;

namespace BetterRDP.Connector.Tests;

public sealed class RdpInputMapperTests
{
    private static byte[] Json(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public void MouseMoveClampsAndTracksButtons()
    {
        var mapper = new RdpInputMapper();
        var events = mapper.Parse(Json("""{"type":"mouse","action":"move","x":5000,"y":-4,"buttons":1}"""), 800, 600);
        Assert.Equal(RdpInputKind.MouseMove, events[0].Kind);
        Assert.Equal(799, events[0].X);
        Assert.Equal(0, events[0].Y);
        Assert.Contains(events, e => e.Kind == RdpInputKind.MouseButtonDown && e.Button == 0);

        var release = mapper.Parse(Json("""{"type":"mouse","action":"move","x":10,"y":10,"buttons":0}"""), 800, 600);
        Assert.Contains(release, e => e.Kind == RdpInputKind.MouseButtonUp && e.Button == 0);
    }

    [Fact]
    public void MouseDownUpAndWheelMapToButtonsAndRotation()
    {
        var mapper = new RdpInputMapper();
        var down = mapper.Parse(Json("""{"type":"mouse","action":"down","x":128,"y":64,"button":2,"buttons":2}"""), 800, 600);
        Assert.Equal(RdpInputKind.MouseMove, down[0].Kind);
        Assert.Contains(down, e => e.Kind == RdpInputKind.MouseButtonDown && e.Button == 2);

        var wheelUp = mapper.Parse(Json("""{"type":"mouse","action":"wheel","delta":-1,"deltaX":0}"""), 800, 600);
        Assert.Single(wheelUp);
        Assert.Equal(RdpInputKind.MouseWheel, wheelUp[0].Kind);
        Assert.Equal(120, wheelUp[0].Rotation);
        Assert.False(wheelUp[0].Horizontal);

        var wheelX = mapper.Parse(Json("""{"type":"mouse","action":"wheel","delta":0,"deltaX":1}"""), 800, 600);
        Assert.Single(wheelX);
        Assert.Equal(120, wheelX[0].Rotation);
        Assert.True(wheelX[0].Horizontal);

        var up = mapper.Parse(Json("""{"type":"mouse","action":"up","x":129,"y":65,"button":2}"""), 800, 600);
        Assert.Contains(up, e => e.Kind == RdpInputKind.MouseButtonUp && e.Button == 2);
    }

    [Fact]
    public void KeyMappingHandlesExtendedTabF11AndIgnoresUnknown()
    {
        var mapper = new RdpInputMapper();
        var events = mapper.Parse(Json("""{"type":"key","action":"down","code":"ArrowUp","modifiers":{"shift":false}}"""), 800, 600);
        Assert.Single(events);
        Assert.Equal(RdpInputKind.KeyDown, events[0].Kind);
        Assert.Equal((byte)0x48, events[0].Scancode);
        Assert.True(events[0].Extended);

        var tab = mapper.Parse(Json("""{"type":"key","action":"down","code":"Tab"}"""), 800, 600);
        Assert.Equal((byte)0x0F, tab[0].Scancode);
        var f11 = mapper.Parse(Json("""{"type":"key","action":"up","code":"F11"}"""), 800, 600);
        Assert.Equal(RdpInputKind.KeyUp, f11[0].Kind);
        Assert.Equal((byte)0x57, f11[0].Scancode);

        Assert.Empty(mapper.Parse(Json("""{"type":"key","action":"down","code":"NotAKey"}"""), 800, 600));
        Assert.Empty(mapper.Parse(Json("""{"type":"unknown"}"""), 800, 600));
        Assert.Empty(mapper.Parse(Json("not json"), 800, 600));
    }

    [Fact]
    public void ReleaseAllReleasesPressedKeysAndButtons()
    {
        var mapper = new RdpInputMapper();
        mapper.Parse(Json("""{"type":"mouse","action":"down","x":10,"y":10,"button":0}"""), 800, 600);
        mapper.Parse(Json("""{"type":"key","action":"down","code":"KeyA"}"""), 800, 600);
        mapper.Parse(Json("""{"type":"key","action":"down","code":"Delete"}"""), 800, 600);

        var release = mapper.ReleaseAll();
        Assert.Contains(release, e => e.Kind == RdpInputKind.MouseButtonUp && e.Button == 0);
        Assert.Contains(release, e => e.Kind == RdpInputKind.KeyUp && e.Scancode == 0x1E && !e.Extended);
        Assert.Contains(release, e => e.Kind == RdpInputKind.KeyUp && e.Scancode == 0x53 && e.Extended);
        Assert.Empty(mapper.ReleaseAll());
    }
}
