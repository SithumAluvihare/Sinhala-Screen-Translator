using WinForms = System.Windows.Forms;

namespace SinhalaTranslator;

/// <summary>The icon in the Windows system tray, with its right-click menu.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly WinForms.NotifyIcon _icon;
    private readonly WinForms.ToolStripItem _translateItem;

    public event EventHandler? TranslateRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? ExitRequested;

    public TrayIcon()
    {
        var menu = new WinForms.ContextMenuStrip();
        _translateItem = menu.Items.Add("Translate a region", null, (_, _) => TranslateRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("Settings…", null, (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));

        _icon = new WinForms.NotifyIcon
        {
            Icon = AppIcon.TrayIcon,
            Text = "Sinhala Screen Translator",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left)
                TranslateRequested?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>Shows the current shortcut in the menu and the tooltip.</summary>
    public void SetHotkey(string? name)
    {
        _translateItem.Text = name is null ? "Translate a region" : $"Translate a region   {name}";
        _icon.Text = name is null ? "Sinhala Screen Translator" : $"Sinhala Screen Translator ({name})";
    }

    public void ShowNotification(string title, string text) =>
        _icon.ShowBalloonTip(4000, title, text, WinForms.ToolTipIcon.Info);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
    }
}
