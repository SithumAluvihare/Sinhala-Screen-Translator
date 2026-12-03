using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SinhalaTranslator.Core;
using SinhalaTranslator.Core.Voice;
using SinhalaTranslator.Voice;

namespace SinhalaTranslator;

/// <summary>
/// The window that opens with the app: switch between translating screen text and Sinhala voice.
/// Closing it only hides it; the tray icon and the shortcut keep working.
/// </summary>
public partial class DashboardWindow : Window
{
    private const int MaxRecent = 20;

    private readonly AppSettings _settings;
    private readonly VoiceController _voice;
    private readonly Dictionary<TranscriptTurn, (TextBlock English, TextBlock Sinhala)> _turnViews = new();
    private bool _loading = true;

    /// <summary>Set by the app when it is really exiting, so closing isn't turned into hiding.</summary>
    public bool AllowClose { get; set; }

    public event EventHandler? TranslateRequested;
    public event EventHandler? SettingsRequested;

    /// <summary>The Store has a newer version (the tray shows a notice when the window is hidden).</summary>
    public event EventHandler? UpdateAvailable;

    private enum BannerKind { None, Update, WhatsNew }
    private BannerKind _banner;
    private readonly System.Windows.Threading.DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromHours(6) };

    /// <summary>Sinhala voice started or stopped (the tray menu follows it).</summary>
    public event EventHandler<bool>? VoiceRunningChanged;

    public DashboardWindow(AppSettings settings, VoiceController voice)
    {
        InitializeComponent();
        _settings = settings;
        _voice = voice;
        Icon = AppIcon.WindowIcon();

        if (_settings.LastMode == "voice") VoiceTab.IsChecked = true;
        else TranslateTab.IsChecked = true;

        if (_settings.VoiceSource == "microphone") MicSourceButton.IsChecked = true;
        else ComputerSourceButton.IsChecked = true;
        SpeakBox.IsChecked = !_settings.VoiceMuted;
        VolumeSlider.Value = _settings.VoiceVolume ?? 1.0;
        _voice.SpeakSinhala = !_settings.VoiceMuted;
        _voice.Volume = (float)VolumeSlider.Value;
        DuckSlider.Value = _settings.VoiceDuckLevel ?? VoiceController.DefaultDuckLevel;
        _voice.DuckLevel = (float)DuckSlider.Value;
        ShowDuckValue();
        UpdateSourceTip();

        _voice.StatusChanged += OnVoiceStatus;
        _voice.TranscriptChanged += OnTranscriptChanged;
        _voice.LevelChanged += level =>
        {
            var scale = 0.82 + 0.3 * level;
            LevelScale.ScaleX = LevelScale.ScaleY = scale;
        };
        _voice.LagChanged += RenderLag;

        RefreshStats();
        RefreshKeyStatus();
        ShowWhatsNewIfUpdated();
        _updateTimer.Tick += async (_, _) => await CheckForUpdateAsync();
        _updateTimer.Start();
        _ = CheckForUpdateSoonAsync();
        _loading = false;
    }

    // ---------------------------------------------------------------- update and what's new banner

    /// <summary>Once after the app is updated: tell students what's new. New installs skip it.</summary>
    private void ShowWhatsNewIfUpdated()
    {
        if (_settings.LastSeenVersion == AppInfo.Version) return;
        var upgraded = _settings.ApiKey is not null;   // a saved key means they used an earlier version
        if (!upgraded)
        {
            MarkVersionSeen();
            return;
        }
        ShowBanner(BannerKind.WhatsNew,
            $"New in {AppInfo.Name} {AppInfo.Version}: Sinhala voice",
            "Hear YouTube, Zoom, Teams and recorded lectures in Sinhala as they play, with a live transcript.",
            "Try it");
    }

    private async Task CheckForUpdateSoonAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(8));   // let the app finish starting first
        await CheckForUpdateAsync();
    }

    private async Task CheckForUpdateAsync()
    {
        if (_banner == BannerKind.Update || !await StoreService.IsUpdateAvailableAsync()) return;
        ShowBanner(BannerKind.Update,
            $"A new version of {AppInfo.Name} is ready",
            "Update now to get the latest features and fixes. The app restarts when it's done.",
            "Update now");
        UpdateAvailable?.Invoke(this, EventArgs.Empty);
    }

    private void ShowBanner(BannerKind kind, string title, string text, string action)
    {
        _banner = kind;
        BannerTitle.Text = title;
        BannerText.Text = text;
        BannerAction.Content = action;
        Banner.Visibility = Visibility.Visible;
    }

    private async void OnBannerActionClick(object sender, RoutedEventArgs e)
    {
        var kind = _banner;
        HideBanner();
        if (kind == BannerKind.Update) await StoreService.InstallUpdateAsync(this);
        else if (kind == BannerKind.WhatsNew) VoiceTab.IsChecked = true;
    }

    private void OnBannerCloseClick(object sender, RoutedEventArgs e) => HideBanner();

    private void HideBanner()
    {
        if (_banner == BannerKind.WhatsNew) MarkVersionSeen();
        _banner = BannerKind.None;
        Banner.Visibility = Visibility.Collapsed;
    }

    private void MarkVersionSeen()
    {
        _settings.LastSeenVersion = AppInfo.Version;
        try { SettingsStore.Save(_settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* shown again next time */ }
    }

    private void OnSupportClick(object sender, RoutedEventArgs e) =>
        new SupportWindow { Owner = this }.ShowDialog();

    // ---------------------------------------------------------------- called by the app

    public void ShowAndActivate()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    public void ShowVoice()
    {
        VoiceTab.IsChecked = true;
        ShowAndActivate();
    }

    public void SetHotkey(string? name)
    {
        ShortcutText.Text = name ?? "Use the tray icon";
        ShortcutCap.ToolTip = name is null ? "Another app is using the shortcut. Pick a different one in Settings." : null;
    }

    public void RefreshStats()
    {
        _settings.RolloverStats(DateTime.Now);
        TranslatedTodayText.Text = _settings.TranslatedToday.ToString();
        LookedUpTodayText.Text = _settings.LookedUpToday.ToString();
    }

    public void RefreshKeyStatus()
    {
        var masked = _settings.MaskedApiKey;
        KeyDot.Fill = (Brush)FindResource(masked is null ? "WarningBrush" : "SuccessBrush");
        KeyStatusText.Text = masked is null
            ? "Add your free Gemini key to start translating"
            : $"Your Gemini key ••••{masked[^4..]} is connected";
        ChangeKeyButton.Content = masked is null ? "Add key" : "Change key";
    }

    /// <summary>Adds a finished translation to the Recent list (kept in memory only).</summary>
    public void AddRecent(TranslationMode mode, string english, string sinhala)
    {
        RecentEmpty.Visibility = Visibility.Collapsed;
        RecentList.Children.Insert(0, BuildRecentRow(mode, english, sinhala, DateTime.Now));
        while (RecentList.Children.Count > MaxRecent) RecentList.Children.RemoveAt(RecentList.Children.Count - 1);
    }

    /// <summary>Starts or stops Sinhala voice (tray menu, or the big button).</summary>
    public async Task ToggleVoiceAsync()
    {
        if (_voice.IsRunning)
        {
            _voice.Stop();
            SetVoiceUi(running: false);
            VoiceStatusText.Text = "Stopped. Press the button to start again.";
            VoiceStatusText.Foreground = (Brush)FindResource("QuietInkBrush");
            return;
        }

        var key = _settings.KeyForVoice;
        if (string.IsNullOrEmpty(key))
        {
            SettingsRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        var source = MicSourceButton.IsChecked == true ? VoiceSource.Microphone : VoiceSource.ComputerSound;
        SetVoiceUi(running: true);
        VoiceButton.IsEnabled = false;
        VoiceStatusText.Text = source == VoiceSource.Microphone ? "Starting the microphone…" : "Starting…";
        VoiceStatusText.Foreground = (Brush)FindResource("QuietInkBrush");
        try
        {
            await _voice.StartAsync(key, _settings.VoiceModel, source);
        }
        finally
        {
            VoiceButton.IsEnabled = true;
        }
        if (!_voice.IsRunning) SetVoiceUi(running: false);
        else if (source == VoiceSource.ComputerSound && !_voice.ExcludesOwnVoice)
            SourceTip.Text = "On this version of Windows the app also hears its own Sinhala voice. It still works; Windows 11 gives cleaner results.";
    }

    // ---------------------------------------------------------------- window

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Hide();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    private void OnModeChanged(object sender, RoutedEventArgs e)
    {
        var voice = VoiceTab.IsChecked == true;
        TranslatePanel.Visibility = voice ? Visibility.Collapsed : Visibility.Visible;
        VoicePanel.Visibility = voice ? Visibility.Visible : Visibility.Collapsed;
        if (_loading) return;
        _settings.LastMode = voice ? "voice" : "translate";
        SettingsStore.Save(_settings);
    }

    private void OnStartSelectingClick(object sender, RoutedEventArgs e) => TranslateRequested?.Invoke(this, EventArgs.Empty);

    private void OnSettingsClick(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke(this, EventArgs.Empty);

    // ---------------------------------------------------------------- recent translations

    private UIElement BuildRecentRow(TranslationMode mode, string english, string sinhala, DateTime when)
    {
        var chipText = mode switch
        {
            TranslationMode.WordLookup => "Word",
            TranslationMode.Explain => "Explain",
            _ => "Translate",
        };
        var oneLine = string.Join(' ', english.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        var header = new DockPanel { LastChildFill = true };
        var chip = new Border { Style = (Style)FindResource("Chip"), Margin = new Thickness(0, 0, 10, 0), Width = 66 };
        chip.Child = new TextBlock { Text = chipText, FontSize = 11.5, Foreground = (Brush)FindResource("QuietInkBrush"), HorizontalAlignment = HorizontalAlignment.Center };
        DockPanel.SetDock(chip, Dock.Left);
        var time = new TextBlock { Text = when.ToString("t"), FontSize = 12, Foreground = (Brush)FindResource("FaintInkBrush"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(time, Dock.Right);
        var text = new TextBlock { Text = oneLine, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(chip);
        header.Children.Add(time);
        header.Children.Add(text);

        var detail = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(76, 8, 0, 4) };
        detail.Children.Add(new TextBox
        {
            Text = sinhala,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
            FontFamily = (FontFamily)FindResource("SinhalaFont"),
            FontSize = 15,
            Foreground = (Brush)FindResource("InkBrush"),
        });
        var copy = new Button { Style = (Style)FindResource("LinkButton"), Content = "Copy", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-4, 6, 0, 0) };
        copy.Click += async (_, _) =>
        {
            copy.Content = await TryCopyAsync(sinhala) ? "Copied" : "Copy failed";
            await Task.Delay(1500);
            copy.Content = "Copy";
        };
        detail.Children.Add(copy);

        var body = new StackPanel();
        body.Children.Add(header);
        body.Children.Add(detail);

        var row = new Border
        {
            BorderBrush = (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(2, 10, 2, 10),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Child = body,
            ToolTip = "Show the Sinhala",
            Focusable = true,
        };
        AutomationPropertiesHelper.SetName(row, $"{chipText}: {oneLine}");
        void Toggle()
        {
            var open = detail.Visibility != Visibility.Visible;
            detail.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            row.ToolTip = open ? null : "Show the Sinhala";
        }
        header.MouseLeftButtonUp += (_, _) => Toggle();
        row.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { Toggle(); e.Handled = true; } };
        return row;
    }

    // ---------------------------------------------------------------- voice

    private async void OnVoiceButtonClick(object sender, RoutedEventArgs e) => await ToggleVoiceAsync();

    private void OnSourceChanged(object sender, RoutedEventArgs e)
    {
        UpdateSourceTip();
        if (_loading) return;
        _settings.VoiceSource = MicSourceButton.IsChecked == true ? "microphone" : "computer";
        SettingsStore.Save(_settings);
    }

    private void UpdateSourceTip()
    {
        if (SourceTip is null) return;
        if (DuckRow is not null)
            DuckRow.Visibility = MicSourceButton.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
        SourceTip.Text = MicSourceButton.IsChecked == true
            ? "Translates what's said near your PC. Use headphones so the Sinhala voice isn't picked up again."
            : "Translates anything playing on your PC: YouTube, Zoom, Teams or a recorded lecture.";
    }

    private void OnSpeakChanged(object sender, RoutedEventArgs e)
    {
        var speak = SpeakBox.IsChecked == true;
        _voice.SpeakSinhala = speak;
        _settings.VoiceMuted = !speak;
        SettingsStore.Save(_settings);
    }

    private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_voice is null) return;
        _voice.Volume = (float)VolumeSlider.Value;
        if (_loading) return;
        _settings.VoiceVolume = Math.Round(VolumeSlider.Value, 2);
        SettingsStore.Save(_settings);
    }

    private void OnDuckChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_voice is null) return;
        _voice.DuckLevel = (float)DuckSlider.Value;
        ShowDuckValue();
        if (_loading) return;
        _settings.VoiceDuckLevel = Math.Round(DuckSlider.Value, 2);
        SettingsStore.Save(_settings);
    }

    private void ShowDuckValue()
    {
        if (DuckValueText is null) return;
        DuckValueText.Text = DuckSlider.Value >= 0.995 ? "Not lowered" : $"{Math.Round(DuckSlider.Value * 100)}%";
    }

    private void SetVoiceUi(bool running)
    {
        VoiceGlyph.Data = (Geometry)FindResource(running ? "StopGlyph" : "PlayGlyph");
        VoiceGlyph.Width = running ? 22 : 24;
        VoiceGlyph.Height = running ? 22 : 28;
        VoiceGlyph.Margin = new Thickness(running ? 0 : 5, 0, 0, 0);
        System.Windows.Automation.AutomationProperties.SetName(VoiceButton, running ? "Stop translating speech" : "Start translating speech");
        VoiceButton.ToolTip = running ? "Stop" : "Start";
        ComputerSourceButton.IsEnabled = MicSourceButton.IsEnabled = !running;
        VoiceLiveDot.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        if (!running) LagRow.Visibility = Visibility.Collapsed;
        VoiceRunningChanged?.Invoke(this, running);
    }

    private void OnVoiceStatus(VoiceStatus status, string message)
    {
        var running = status is VoiceStatus.Connecting or VoiceStatus.Live or VoiceStatus.Reconnecting;
        SetVoiceUi(running);

        VoiceStatusText.Foreground = (Brush)FindResource(status == VoiceStatus.Error ? "WarningBrush" : "QuietInkBrush");
        VoiceStatusText.Text = status switch
        {
            VoiceStatus.Connecting => "Connecting to Gemini…",
            VoiceStatus.Live => _voice.Source == VoiceSource.Microphone
                ? "Listening. Speak in English."
                : "Translating your computer's sound. Play your video or join your class.",
            VoiceStatus.Reconnecting => message.Length > 0 ? message : "Reconnecting…",
            VoiceStatus.Error => message.Length > 0 ? message : "Sinhala voice stopped.",
            _ => "Stopped. Press the button to start again.",
        };
        if (status == VoiceStatus.Error && !IsVisible) ShowVoice();
    }

    private void RenderLag()
    {
        if (_voice.Status != VoiceStatus.Live || !_voice.IsRunning)
        {
            LagRow.Visibility = Visibility.Collapsed;
            return;
        }
        LagRow.Visibility = Visibility.Visible;
        var (brush, text) = _voice.Lag.State switch
        {
            LagState.Ok => ("SuccessBrush", "Translation is keeping up"),
            LagState.Behind => ("BehindBrush", $"Translation is {_voice.Lag.RoundedSeconds} s behind"),
            _ => ("WarningBrush", _voice.Source == VoiceSource.Microphone
                ? $"Translation is {_voice.Lag.RoundedSeconds} s behind. Pause between sentences to let it catch up."
                : $"Translation is {_voice.Lag.RoundedSeconds} s behind. Slow the video to 0.75× or pause it to let it catch up."),
        };
        var b = (Brush)FindResource(brush);
        LagDot.Fill = b;
        LagText.Foreground = b;
        LagText.Text = text;
    }

    private void OnTranscriptChanged(TranscriptTurn? turn)
    {
        var stick = TranscriptScroll.ScrollableHeight - TranscriptScroll.VerticalOffset < 60;

        var turns = _voice.Transcript.Turns;
        if (turn is null || _turnViews.Keys.Any(t => !turns.Contains(t)))
        {
            TranscriptPanel.Children.Clear();
            _turnViews.Clear();
        }
        foreach (var t in turns)
        {
            if (!_turnViews.TryGetValue(t, out var view))
            {
                view = AddTurnView();
                _turnViews[t] = view;
            }
            if (ReferenceEquals(t, turn) || turn is null) UpdateTurnView(t, view);
        }
        TranscriptEmpty.Visibility = turns.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (stick) TranscriptScroll.ScrollToEnd();
    }

    private (TextBlock English, TextBlock Sinhala) AddTurnView()
    {
        var english = new TextBlock { FontSize = 12.5, Foreground = (Brush)FindResource("QuietInkBrush"), TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
        var sinhala = new TextBlock
        {
            FontFamily = (FontFamily)FindResource("SinhalaFont"),
            FontSize = 16,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 26,
            Margin = new Thickness(0, 3, 0, 0),
        };
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        panel.Children.Add(english);
        panel.Children.Add(sinhala);
        TranscriptPanel.Children.Add(panel);
        return (english, sinhala);
    }

    private void UpdateTurnView(TranscriptTurn turn, (TextBlock English, TextBlock Sinhala) view)
    {
        view.English.Text = turn.English.Trim();
        view.Sinhala.Text = turn.Sinhala.Trim();
        view.English.Visibility = view.English.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        view.Sinhala.Foreground = (Brush)FindResource(turn.IsLive ? "QuietInkBrush" : "InkBrush");
    }

    private async void OnCopyTranscriptClick(object sender, RoutedEventArgs e)
    {
        var text = _voice.Transcript.ToText();
        if (text.Length == 0) return;
        CopyTranscriptButton.Content = await TryCopyAsync(text) ? "Copied" : "Copy failed";
        await Task.Delay(1500);
        CopyTranscriptButton.Content = "Copy";
    }

    private void OnSaveTranscriptClick(object sender, RoutedEventArgs e)
    {
        var text = _voice.Transcript.ToText();
        if (text.Length == 0)
        {
            MessageBox.Show(this, "There's nothing in the transcript yet.", "Save transcript", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"Sinhala transcript {DateTime.Now:yyyy-MM-dd HH.mm}",
            DefaultExt = ".txt",
            Filter = "Text file (*.txt)|*.txt",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, text, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Couldn't save the file: " + ex.Message, "Save transcript", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnClearTranscriptClick(object sender, RoutedEventArgs e) => _voice.ClearTranscript();

    private static async Task<bool> TryCopyAsync(string text)
    {
        // The clipboard is sometimes briefly locked by another app; retry a few times.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch (COMException)
            {
                await Task.Delay(60);
            }
        }
        return false;
    }
}

internal static class AutomationPropertiesHelper
{
    public static void SetName(DependencyObject element, string name) =>
        System.Windows.Automation.AutomationProperties.SetName(element, name);
}
