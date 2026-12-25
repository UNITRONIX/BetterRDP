using System.Text.Json;

namespace BetterRDP.Connector;

public enum RdpInputKind
{
    MouseMove,
    MouseButtonDown,
    MouseButtonUp,
    MouseWheel,
    KeyDown,
    KeyUp
}

public sealed record RdpInputEvent(
    RdpInputKind Kind,
    ushort X = 0,
    ushort Y = 0,
    int Button = 0,
    short Rotation = 0,
    bool Horizontal = false,
    byte Scancode = 0,
    bool Extended = false);

/// <summary>
/// Maps the web viewer's small JSON input protocol to RDP fastpath operations
/// and tracks pressed keys/buttons so they can be released on focus loss.
/// </summary>
public sealed class RdpInputMapper
{
    private static readonly Dictionary<string, (byte Code, bool Extended)> KeyMap = BuildKeyMap();

    private readonly HashSet<int> _mouseButtons = new();
    private readonly HashSet<int> _pressedKeys = new();
    private ushort _lastX;
    private ushort _lastY;

    public IReadOnlyList<RdpInputEvent> Parse(byte[] json, int width, int height)
    {
        var events = new List<RdpInputEvent>();
        if (json.Length == 0) return events;
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return events;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return events;
            var type = GetString(root, "type");
            if (string.Equals(type, "mouse", StringComparison.OrdinalIgnoreCase))
                HandleMouse(root, width, height, events);
            else if (string.Equals(type, "key", StringComparison.OrdinalIgnoreCase))
                HandleKey(root, events);
        }
        return events;
    }

    public IReadOnlyList<RdpInputEvent> ReleaseAll()
    {
        var events = new List<RdpInputEvent>();
        foreach (var key in _pressedKeys.OrderBy(k => k).ToArray())
        {
            events.Add(new RdpInputEvent(
                RdpInputKind.KeyUp,
                Scancode: (byte)(key & 0xFF),
                Extended: (key & 0x100) != 0));
        }
        _pressedKeys.Clear();
        foreach (var button in _mouseButtons.OrderBy(b => b).ToArray())
        {
            events.Add(new RdpInputEvent(RdpInputKind.MouseButtonUp, Button: button));
        }
        _mouseButtons.Clear();
        return events;
    }

    private void HandleMouse(JsonElement root, int width, int height, List<RdpInputEvent> events)
    {
        var action = GetString(root, "action");
        if (string.Equals(action, "wheel", StringComparison.OrdinalIgnoreCase))
        {
            var delta = GetInt(root, "delta");
            var deltaX = GetInt(root, "deltaX");
            if (delta != 0)
                events.Add(new RdpInputEvent(RdpInputKind.MouseWheel, Rotation: ToWheelUnits(-delta), Horizontal: false));
            if (deltaX != 0)
                events.Add(new RdpInputEvent(RdpInputKind.MouseWheel, Rotation: ToWheelUnits(deltaX), Horizontal: true));
            return;
        }

        var x = ClampCoordinate(GetInt(root, "x"), width);
        var y = ClampCoordinate(GetInt(root, "y"), height);
        _lastX = x;
        _lastY = y;

        if (string.Equals(action, "move", StringComparison.OrdinalIgnoreCase))
        {
            events.Add(new RdpInputEvent(RdpInputKind.MouseMove, X: x, Y: y));
            if (TryGetInt(root, "buttons", out var buttons))
                ReconcileButtons(buttons, x, y, events);
            return;
        }

        if (string.Equals(action, "down", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(action, "up", StringComparison.OrdinalIgnoreCase))
        {
            events.Add(new RdpInputEvent(RdpInputKind.MouseMove, X: x, Y: y));
            var button = GetInt(root, "button");
            if (button is < 0 or > 4) button = 0;
            if (string.Equals(action, "down", StringComparison.OrdinalIgnoreCase))
            {
                if (_mouseButtons.Add(button))
                    events.Add(new RdpInputEvent(RdpInputKind.MouseButtonDown, Button: button));
            }
            else
            {
                _mouseButtons.Remove(button);
                events.Add(new RdpInputEvent(RdpInputKind.MouseButtonUp, Button: button));
            }
        }
    }

    private void ReconcileButtons(int mask, int x, int y, List<RdpInputEvent> events)
    {
        var desired = new HashSet<int>();
        if ((mask & 0x01) != 0) desired.Add(0);
        if ((mask & 0x04) != 0) desired.Add(1);
        if ((mask & 0x02) != 0) desired.Add(2);
        if ((mask & 0x08) != 0) desired.Add(3);
        if ((mask & 0x10) != 0) desired.Add(4);

        foreach (var button in _mouseButtons.Where(b => !desired.Contains(b)).ToArray())
        {
            _mouseButtons.Remove(button);
            events.Add(new RdpInputEvent(RdpInputKind.MouseButtonUp, Button: button));
        }
        foreach (var button in desired.Where(b => !_mouseButtons.Contains(b)).OrderBy(b => b))
        {
            _mouseButtons.Add(button);
            events.Add(new RdpInputEvent(RdpInputKind.MouseButtonDown, X: (ushort)x, Y: (ushort)y, Button: button));
        }
    }

    private void HandleKey(JsonElement root, List<RdpInputEvent> events)
    {
        var action = GetString(root, "action");
        var code = GetString(root, "code");
        if (string.IsNullOrEmpty(code) || !KeyMap.TryGetValue(code, out var mapped))
            return;

        var keyId = mapped.Code | (mapped.Extended ? 0x100 : 0);
        if (string.Equals(action, "down", StringComparison.OrdinalIgnoreCase))
        {
            _pressedKeys.Add(keyId);
            events.Add(new RdpInputEvent(RdpInputKind.KeyDown, Scancode: mapped.Code, Extended: mapped.Extended));
        }
        else if (string.Equals(action, "up", StringComparison.OrdinalIgnoreCase))
        {
            _pressedKeys.Remove(keyId);
            events.Add(new RdpInputEvent(RdpInputKind.KeyUp, Scancode: mapped.Code, Extended: mapped.Extended));
        }
    }

    private static ushort ClampCoordinate(int value, int size)
    {
        if (value <= 0) return 0;
        var max = size > 0 ? size - 1 : ushort.MaxValue;
        return (ushort)Math.Min(value, max);
    }

    private static short ToWheelUnits(int notches)
    {
        var value = notches * 120;
        if (value > short.MaxValue) return short.MaxValue;
        if (value < short.MinValue) return short.MinValue;
        return (short)value;
    }

    private static string? GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;

    private static int GetInt(JsonElement root, string name) =>
        TryGetInt(root, name, out var value) ? value : 0;

    private static bool TryGetInt(JsonElement root, string name, out int value)
    {
        value = 0;
        if (!root.TryGetProperty(name, out var element)) return false;
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value)) return true;
        if (element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out var d))
        {
            value = (int)Math.Round(d);
            return true;
        }
        return false;
    }

    private static Dictionary<string, (byte Code, bool Extended)> BuildKeyMap()
    {
        var map = new Dictionary<string, (byte, bool)>(StringComparer.Ordinal)
        {
            ["Escape"] = (0x01, false),
            ["Digit1"] = (0x02, false),
            ["Digit2"] = (0x03, false),
            ["Digit3"] = (0x04, false),
            ["Digit4"] = (0x05, false),
            ["Digit5"] = (0x06, false),
            ["Digit6"] = (0x07, false),
            ["Digit7"] = (0x08, false),
            ["Digit8"] = (0x09, false),
            ["Digit9"] = (0x0A, false),
            ["Digit0"] = (0x0B, false),
            ["Minus"] = (0x0C, false),
            ["Equal"] = (0x0D, false),
            ["Backspace"] = (0x0E, false),
            ["Tab"] = (0x0F, false),
            ["KeyQ"] = (0x10, false),
            ["KeyW"] = (0x11, false),
            ["KeyE"] = (0x12, false),
            ["KeyR"] = (0x13, false),
            ["KeyT"] = (0x14, false),
            ["KeyY"] = (0x15, false),
            ["KeyU"] = (0x16, false),
            ["KeyI"] = (0x17, false),
            ["KeyO"] = (0x18, false),
            ["KeyP"] = (0x19, false),
            ["BracketLeft"] = (0x1A, false),
            ["BracketRight"] = (0x1B, false),
            ["Enter"] = (0x1C, false),
            ["ControlLeft"] = (0x1D, false),
            ["KeyA"] = (0x1E, false),
            ["KeyS"] = (0x1F, false),
            ["KeyD"] = (0x20, false),
            ["KeyF"] = (0x21, false),
            ["KeyG"] = (0x22, false),
            ["KeyH"] = (0x23, false),
            ["KeyJ"] = (0x24, false),
            ["KeyK"] = (0x25, false),
            ["KeyL"] = (0x26, false),
            ["Semicolon"] = (0x27, false),
            ["Quote"] = (0x28, false),
            ["Backquote"] = (0x29, false),
            ["ShiftLeft"] = (0x2A, false),
            ["Backslash"] = (0x2B, false),
            ["KeyZ"] = (0x2C, false),
            ["KeyX"] = (0x2D, false),
            ["KeyC"] = (0x2E, false),
            ["KeyV"] = (0x2F, false),
            ["KeyB"] = (0x30, false),
            ["KeyN"] = (0x31, false),
            ["KeyM"] = (0x32, false),
            ["Comma"] = (0x33, false),
            ["Period"] = (0x34, false),
            ["Slash"] = (0x35, false),
            ["ShiftRight"] = (0x36, false),
            ["NumpadMultiply"] = (0x37, false),
            ["AltLeft"] = (0x38, false),
            ["Space"] = (0x39, false),
            ["CapsLock"] = (0x3A, false),
            ["F1"] = (0x3B, false),
            ["F2"] = (0x3C, false),
            ["F3"] = (0x3D, false),
            ["F4"] = (0x3E, false),
            ["F5"] = (0x3F, false),
            ["F6"] = (0x40, false),
            ["F7"] = (0x41, false),
            ["F8"] = (0x42, false),
            ["F9"] = (0x43, false),
            ["F10"] = (0x44, false),
            ["NumLock"] = (0x45, false),
            ["ScrollLock"] = (0x46, false),
            ["Numpad7"] = (0x47, false),
            ["Numpad8"] = (0x48, false),
            ["Numpad9"] = (0x49, false),
            ["NumpadSubtract"] = (0x4A, false),
            ["Numpad4"] = (0x4B, false),
            ["Numpad5"] = (0x4C, false),
            ["Numpad6"] = (0x4D, false),
            ["NumpadAdd"] = (0x4E, false),
            ["Numpad1"] = (0x4F, false),
            ["Numpad2"] = (0x50, false),
            ["Numpad3"] = (0x51, false),
            ["Numpad0"] = (0x52, false),
            ["NumpadDecimal"] = (0x53, false),
            ["IntlBackslash"] = (0x56, false),
            ["F11"] = (0x57, false),
            ["F12"] = (0x58, false),
            ["NumpadEnter"] = (0x1C, true),
            ["ControlRight"] = (0x1D, true),
            ["NumpadDivide"] = (0x35, true),
            ["PrintScreen"] = (0x37, true),
            ["AltRight"] = (0x38, true),
            ["Home"] = (0x47, true),
            ["ArrowUp"] = (0x48, true),
            ["PageUp"] = (0x49, true),
            ["ArrowLeft"] = (0x4B, true),
            ["ArrowRight"] = (0x4D, true),
            ["End"] = (0x4F, true),
            ["ArrowDown"] = (0x50, true),
            ["PageDown"] = (0x51, true),
            ["Insert"] = (0x52, true),
            ["Delete"] = (0x53, true),
            ["MetaLeft"] = (0x5B, true),
            ["OSLeft"] = (0x5B, true),
            ["MetaRight"] = (0x5C, true),
            ["OSRight"] = (0x5C, true),
            ["ContextMenu"] = (0x5D, true)
        };
        return map;
    }
}
