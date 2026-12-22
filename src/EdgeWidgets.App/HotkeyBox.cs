using System.Runtime.InteropServices;
using EdgeWidgets.Core.Config;

namespace EdgeWidgets.App;

/// <summary>
/// A box that records a keyboard shortcut: click it and press the keys. Raises
/// <see cref="Recorded"/> with text such as "Ctrl+Alt+W" ("" for no shortcut).
/// The app's own shortcut is paused while the box has focus, so pressing it records it.
/// </summary>
internal sealed class HotkeyBox : TextBox
{
    private readonly Action<bool> _suspend;
    private string _value;

    public event Action<string>? Recorded;
    public event Action<string>? Hint;

    public HotkeyBox(string current, Action<bool> suspendAppHotkey)
    {
        _suspend = suspendAppHotkey;
        _value = Hotkey.TryParse(current, out var hk, out _) ? hk.ToString() : "";
        ReadOnly = true;
        Width = 220;
        ShowValue();
        AccessibleName = "Shortcut. Press the new keys.";
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Value
    {
        get => _value;
        set { _value = value; ShowValue(); }
    }

    private void ShowValue() => Text = _value.Length == 0 ? "(none)" : _value;

    protected override void OnEnter(EventArgs e)
    {
        base.OnEnter(e);
        _suspend(true);
        Hint?.Invoke("Press the new shortcut now, for example Ctrl+Alt+W. Esc cancels, Backspace clears.");
    }

    protected override void OnLeave(EventArgs e)
    {
        base.OnLeave(e);
        _suspend(false);
        ShowValue();
    }

    protected override bool IsInputKey(Keys keyData) => true; // F-keys, Space and arrows reach OnKeyDown

    [DllImport("user32.dll")] private static extern short GetKeyState(int vKey);
    private static bool WinDown => (GetKeyState(0x5B) & 0x8000) != 0 || (GetKeyState(0x5C) & 0x8000) != 0;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        e.SuppressKeyPress = true;
        e.Handled = true;
        var key = e.KeyCode;
        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return; // wait for the real key
        if (key == Keys.Tab) { Parent?.SelectNextControl(this, !e.Shift, true, true, true); return; }
        if (key == Keys.Escape) { ShowValue(); Hint?.Invoke(""); return; }
        if (key is Keys.Back or Keys.Delete && e.Modifiers == Keys.None) { Commit(""); return; }

        uint mods = 0;
        if (e.Control) mods |= Hotkey.MOD_CONTROL;
        if (e.Alt) mods |= Hotkey.MOD_ALT;
        if (e.Shift) mods |= Hotkey.MOD_SHIFT;
        if (WinDown) mods |= Hotkey.MOD_WIN;

        uint vk = key switch
        {
            >= Keys.A and <= Keys.Z => (uint)key,
            >= Keys.D0 and <= Keys.D9 => (uint)key,
            >= Keys.F1 and <= Keys.F24 => (uint)key,
            Keys.Space => 0x20,
            _ => 0,
        };
        if (vk == 0) { Hint?.Invoke("Use a letter, a number, an F-key or Space, with Ctrl, Alt, Shift or Win."); return; }
        if (mods == 0) { Hint?.Invoke("Hold Ctrl, Alt, Shift or Win too, so normal typing isn't taken over."); return; }
        Commit(new Hotkey(mods, vk).ToString());
    }

    private void Commit(string value)
    {
        _value = value;
        ShowValue();
        Recorded?.Invoke(value);
    }
}
