using System.Text;
using System.Windows.Forms;
using VeilWindow.Native;

namespace VeilWindow.Services;

public enum HotkeyRegisterResult
{
    Ok,
    InvalidFormat,
    ConflictWithOtherBinding,
    AlreadyUsedBySystem
}

/// <summary>
/// Registers an arbitrary number of *named* global hotkeys.
/// Names are stable strings (e.g. "hotkey", "proc:chrome")
/// while the underlying Win32 ids are allocated dynamically.
/// </summary>
public sealed class HotkeyManager : NativeWindow, IDisposable
{
    public event Action<string>? HotkeyPressed;

    private readonly Dictionary<string, int> _idByName = new(StringComparer.Ordinal);
    private readonly Dictionary<int, string> _nameById = new();
    private readonly Dictionary<string, string> _shortcuts = new(StringComparer.Ordinal);
    private int _nextId = 1;
    private bool _disposed;

    public HotkeyManager()
    {
        CreateHandle(new CreateParams
        {
            Caption = "VeilWindowHotkeySink",
            Parent = new IntPtr(-3) // HWND_MESSAGE
        });
    }

    public static string ProcessBindingId(string processName) => "proc:" + processName;

    public HotkeyRegisterResult Register(string id, string shortcut)
    {
        if (string.IsNullOrWhiteSpace(id)) return HotkeyRegisterResult.InvalidFormat;
        if (!TryParseKey(shortcut, out var signature)) return HotkeyRegisterResult.InvalidFormat;

        // The same physical combination cannot be bound to two different actions.
        foreach (var (otherName, otherShortcut) in _shortcuts)
        {
            if (string.Equals(otherName, id, StringComparison.Ordinal)) continue;
            if (TryParseKey(otherShortcut, out var otherSig) && otherSig == signature)
                return HotkeyRegisterResult.ConflictWithOtherBinding;
        }

        var winId = _idByName.TryGetValue(id, out var existing) ? existing : _nextId++;
        if (_idByName.ContainsKey(id))
            Win32.UnregisterHotKey(Handle, winId);

        var (modifiers, key) = signature;
        // MOD_NOREPEAT prevents holding a key from toggling visibility rapidly.
        if (!Win32.RegisterHotKey(Handle, winId, modifiers | Win32.MOD_NOREPEAT, key))
        {
            _idByName.Remove(id);
            _nameById.Remove(winId);
            _shortcuts.Remove(id);
            return HotkeyRegisterResult.AlreadyUsedBySystem;
        }

        _idByName[id] = winId;
        _nameById[winId] = id;
        _shortcuts[id] = shortcut;
        return HotkeyRegisterResult.Ok;
    }

    public void UnregisterAll()
    {
        foreach (var id in _nameById.Keys.ToArray())
            Win32.UnregisterHotKey(Handle, id);
        _idByName.Clear();
        _nameById.Clear();
        _shortcuts.Clear();
        // Ids are intentionally not reused so stale WM_HOTKEY messages cannot
        // accidentally match a newly created binding.
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Win32.WM_HOTKEY && _nameById.TryGetValue(m.WParam.ToInt32(), out var id))
        {
            HotkeyPressed?.Invoke(id);
            return;
        }
        base.WndProc(ref m);
    }

    // True when two shortcut strings describe the same physical key combination.
    public static bool SameSignature(string a, string b)
        => TryParseKey(a, out var sa) && TryParseKey(b, out var sb) && sa == sb;

    // Canonical modifier order: Ctrl, Alt, Shift, Win
    private static readonly (string Token, uint Flag)[] Modifiers =
    {
        ("Ctrl", Win32.MOD_CONTROL),
        ("Alt", Win32.MOD_ALT),
        ("Shift", Win32.MOD_SHIFT),
        ("Win", Win32.MOD_WIN)
    };

    private static readonly Dictionary<string, Keys> NamedKeys = BuildNamedKeys();

    private static Dictionary<string, Keys> BuildNamedKeys()
    {
        var map = new Dictionary<string, Keys>(StringComparer.OrdinalIgnoreCase);
        foreach (Keys key in Enum.GetValues(typeof(Keys)))
        {
            var name = key.ToString();
            if (string.IsNullOrEmpty(name)) continue;
            map.TryAdd(name, key);
        }
        map["Control"] = Keys.ControlKey;
        map["Ctrl"] = Keys.ControlKey;
        map["Escape"] = Keys.Escape;
        map["Esc"] = Keys.Escape;
        return map;
    }

    public readonly record struct KeySignature(uint Modifiers, uint Key);

    public static bool TryParseKey(string shortcut, out KeySignature signature)
    {
        signature = default;
        if (string.IsNullOrWhiteSpace(shortcut)) return false;

        var parts = shortcut.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;

        uint modifiers = 0;
        string? keyToken = null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var part in parts)
        {
            if (part.Length == 0) return false;
            if (seen.Contains(part)) return false; // duplicate modifier e.g. Ctrl+Ctrl
            seen.Add(part);

            var lower = part.ToLowerInvariant();
            if (lower is "ctrl" or "control")
            {
                if ((modifiers & Win32.MOD_CONTROL) != 0) return false;
                modifiers |= Win32.MOD_CONTROL;
                continue;
            }
            if (lower is "alt")
            {
                if ((modifiers & Win32.MOD_ALT) != 0) return false;
                modifiers |= Win32.MOD_ALT;
                continue;
            }
            if (lower is "shift")
            {
                if ((modifiers & Win32.MOD_SHIFT) != 0) return false;
                modifiers |= Win32.MOD_SHIFT;
                continue;
            }
            if (lower is "win" or "super" or "meta")
            {
                if ((modifiers & Win32.MOD_WIN) != 0) return false;
                modifiers |= Win32.MOD_WIN;
                continue;
            }

            if (keyToken is not null) return false; // more than one main key
            keyToken = part;
        }

        if (keyToken is null) return false;

        // Reject a bare modifier as the main key (Ctrl, Shift, Alt keys).
        if (keyToken.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
            keyToken.Equals("Alt", StringComparison.OrdinalIgnoreCase) ||
            keyToken.Equals("Shift", StringComparison.OrdinalIgnoreCase) ||
            keyToken.Equals("Win", StringComparison.OrdinalIgnoreCase) ||
            keyToken.Equals("Control", StringComparison.OrdinalIgnoreCase)) return false;

        // Numeric keys: D0-D9 -> "0"-"9", and NumPad0-NumPad9 -> "Num0"-"Num9"
        if (keyToken.Length == 1 && char.IsDigit(keyToken[0]))
        {
            signature = new KeySignature(modifiers, (uint)(Keys.D0 + (keyToken[0] - '0')));
            return true;
        }
        if (keyToken.Length == 4 && keyToken.StartsWith("Num", StringComparison.OrdinalIgnoreCase) &&
            char.IsDigit(keyToken[3]))
        {
            signature = new KeySignature(modifiers, (uint)(Keys.NumPad0 + (keyToken[3] - '0')));
            return true;
        }

        if (!NamedKeys.TryGetValue(keyToken, out var key)) return false;

        // Map side-specific modifiers to the generic virtual key so registration is predictable.
        key = key switch
        {
            Keys.LControlKey or Keys.RControlKey => Keys.ControlKey,
            Keys.LShiftKey or Keys.RShiftKey => Keys.ShiftKey,
            Keys.LMenu or Keys.RMenu => Keys.Menu,
            Keys.LWin or Keys.RWin => Keys.LWin,
            _ => key
        };

        signature = new KeySignature(modifiers, (uint)key);
        return true;
    }

    public static string Format(string shortcut)
        => TryParseKey(shortcut, out var signature) ? Format(signature) : shortcut;

    public static string Format(KeySignature signature)
    {
        var sb = new StringBuilder();
        foreach (var (token, flag) in Modifiers)
        {
            if ((signature.Modifiers & flag) != 0)
            {
                if (sb.Length > 0) sb.Append('+');
                sb.Append(token);
            }
        }

        var key = (Keys)signature.Key;
        string keyName;
        if (key >= Keys.D0 && key <= Keys.D9) keyName = ((int)(key - Keys.D0)).ToString();
        else if (key >= Keys.NumPad0 && key <= Keys.NumPad9) keyName = "Num" + (int)(key - Keys.NumPad0);
        else keyName = key.ToString();

        if (sb.Length > 0) sb.Append('+');
        sb.Append(keyName);
        return sb.ToString();
    }

    // Converts a KeyEventArgs into a canonical shortcut string.
    public static string FromKeyEventArgs(KeyEventArgs e)
    {
        var parts = new List<string>();
        if (e.Control) parts.Add("Ctrl");
        if (e.Alt) parts.Add("Alt");
        if (e.Shift) parts.Add("Shift");

        var code = e.KeyCode;
        if (code is Keys.Control or Keys.ControlKey or Keys.Shift or Keys.ShiftKey or
            Keys.Menu or Keys.Alt or Keys.LWin or Keys.RWin)
            return string.Empty;

        if (code >= Keys.D0 && code <= Keys.D9) parts.Add(((int)(code - Keys.D0)).ToString());
        else if (code >= Keys.NumPad0 && code <= Keys.NumPad9) parts.Add("Num" + (int)(code - Keys.NumPad0));
        else parts.Add(code.ToString());

        var combo = string.Join("+", parts);
        return TryParseKey(combo, out var sig) ? Format(sig) : string.Empty;
    }

    public void Dispose()
    {
        if (_disposed) return;
        UnregisterAll();
        DestroyHandle();
        _disposed = true;
    }
}
