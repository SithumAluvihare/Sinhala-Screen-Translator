using System.Windows.Input;

namespace SinhalaTranslator;

/// <summary>One of the shortcuts the user can pick in Settings.</summary>
public sealed record HotkeyChoice(string Name, ModifierKeys Modifiers, Key Key)
{
    /// <summary>The first entry is the default.</summary>
    public static readonly IReadOnlyList<HotkeyChoice> All = new[]
    {
        new HotkeyChoice("Ctrl+Shift+T", ModifierKeys.Control | ModifierKeys.Shift, Key.T),
        new HotkeyChoice("Alt+Q", ModifierKeys.Alt, Key.Q),
        new HotkeyChoice("Alt+T", ModifierKeys.Alt, Key.T),
        new HotkeyChoice("Ctrl+Shift+Space", ModifierKeys.Control | ModifierKeys.Shift, Key.Space),
        new HotkeyChoice("F8", ModifierKeys.None, Key.F8),
    };

    public static HotkeyChoice Default => All[0];

    public static HotkeyChoice Find(string? name) =>
        All.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) ?? Default;

    public override string ToString() => Name;
}
