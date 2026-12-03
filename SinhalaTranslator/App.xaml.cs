using System.Windows;
using System.Windows.Input;
using SinhalaTranslator.Core;
using SinhalaTranslator.Voice;

namespace SinhalaTranslator;

/// <summary>
/// Opens the dashboard and stays in the system tray. Two features:
/// screen translation (the shortcut freezes the screen, the student drags a box, OCR reads the text and the
/// Sinhala streams into a popup) and Sinhala voice (computer sound or the microphone, translated live).
/// </summary>
public partial class App : Application
{
    private const string ShowSignalName = @"Local\SinhalaScreenTranslator.Show";

    private Mutex? _singleInstance;
    private EventWaitHandle? _showSignal;
    private DashboardWindow? _dashboard;
    private VoiceController? _voice;
    private HttpClient? _http;
    private GeminiClient? _gemini;
    private AppSettings _settings = new();
    private OcrService? _ocr;
    private TrayIcon? _tray;
    private HotkeyManager? _hotkey;
    private HotkeyChoice _hotkeyChoice = HotkeyChoice.Default;
    private bool _hotkeyOk;
    private readonly TranslationCache _cache = new(40);

    private TranslationPanel? _panel;
    private SetupWindow? _setup;
    private bool _selecting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(true, @"Local\SinhalaScreenTranslator", out var isFirstInstance);
        if (!isFirstInstance)
        {
            // Already running: bring its dashboard to the front instead of starting twice.
            try
            {
                using var signal = EventWaitHandle.OpenExisting(ShowSignalName);
                signal.Set();
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                MessageBox.Show($"{AppInfo.Name} is already running. Look for its icon in the system tray.",
                    AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Information);
            }
            Shutdown();
            return;
        }
        ListenForShowSignal();

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show("Something went wrong:\n\n" + args.Exception.Message, AppInfo.Name,
                MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };

        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        _gemini = new GeminiClient(_http);
        _settings = SettingsStore.Load();
        _ocr = new OcrService();

        // If the app closed unexpectedly while YouTube or Zoom were turned down, turn them back up.
        SoundDucker.RestoreLeftovers();
        _voice = new VoiceController(Dispatcher);
        _dashboard = new DashboardWindow(_settings, _voice);
        _dashboard.TranslateRequested += async (_, _) => await StartTranslationAsync(fromDashboard: true);
        _dashboard.SettingsRequested += (_, _) => ShowSetup();
        _dashboard.VoiceRunningChanged += (_, running) => _tray?.SetVoiceRunning(running);
        _dashboard.UpdateAvailable += (_, _) =>
        {
            if (_dashboard is not { IsVisible: true })
                _tray?.ShowNotification($"{AppInfo.Name} update available", "Click to open the app and update.");
        };

        _tray = new TrayIcon();
        _tray.OpenRequested += (_, _) => _dashboard.ShowAndActivate();
        _tray.TranslateRequested += async (_, _) => await StartTranslationAsync(fromTray: true);
        _tray.VoiceToggleRequested += async (_, _) =>
        {
            if (!_voice.IsRunning) _dashboard.ShowVoice();
            await _dashboard.ToggleVoiceAsync();
        };
        _tray.SettingsRequested += (_, _) => ShowSetup();
        _tray.ExitRequested += (_, _) => Shutdown();

        _hotkey = new HotkeyManager();
        _hotkey.Pressed += async (_, _) => await StartTranslationAsync(fromTray: false);
        _hotkeyChoice = HotkeyChoice.Find(_settings.Hotkey);
        _hotkeyOk = _hotkey.Register(_hotkeyChoice.Modifiers, _hotkeyChoice.Key);
        _tray.SetHotkey(_hotkeyOk ? _hotkeyChoice.Name : null);
        _dashboard.SetHotkey(_hotkeyOk ? _hotkeyChoice.Name : null);

        // Started with Windows: stay in the tray. Opened by the student: show the dashboard.
        var background = StartupManager.WasStartedAtSignIn(e.Args);
        if (!background || string.IsNullOrEmpty(_settings.ApiKey)) _dashboard.ShowAndActivate();

        if (string.IsNullOrEmpty(_settings.ApiKey))
        {
            ShowSetup();
        }
        else if (background && _hotkeyOk)
        {
            _tray.ShowNotification($"{AppInfo.Name} is running", HowToStart);
        }

        if (!_hotkeyOk)
        {
            MessageBox.Show($"Another app is already using {_hotkeyChoice.Name}.\n\n" +
                            "You can still translate by clicking the green icon in the system tray, " +
                            "or pick a different shortcut in Settings.",
                "Shortcut not available", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private string HowToStart => _hotkeyOk
        ? $"Press {_hotkeyChoice.Name} and drag a box around English text."
        : "Click the green tray icon and drag a box around English text.";

    /// <summary>Switches to another shortcut. Keeps the old one and returns false if another app owns the new one.</summary>
    private bool TryChangeHotkey(HotkeyChoice choice)
    {
        if (_hotkey is null) return false;
        if (_hotkey.Register(choice.Modifiers, choice.Key))
        {
            _hotkeyChoice = choice;
            _hotkeyOk = true;
            _settings.Hotkey = choice.Name;
            SettingsStore.Save(_settings);
            _tray?.SetHotkey(choice.Name);
            _dashboard?.SetHotkey(choice.Name);
            return true;
        }

        _hotkeyOk = _hotkey.Register(_hotkeyChoice.Modifiers, _hotkeyChoice.Key);
        _tray?.SetHotkey(_hotkeyOk ? _hotkeyChoice.Name : null);
        _dashboard?.SetHotkey(_hotkeyOk ? _hotkeyChoice.Name : null);
        return false;
    }

    /// <summary>A second copy of the app was started: show this one's dashboard.</summary>
    private void ListenForShowSignal()
    {
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
        var thread = new Thread(() =>
        {
            while (true)
            {
                try { _showSignal.WaitOne(); }
                catch (ObjectDisposedException) { return; }
                Dispatcher.BeginInvoke(() => _dashboard?.ShowAndActivate());
            }
        }) { IsBackground = true, Name = "Show dashboard signal" };
        thread.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _voice?.Dispose();
        if (_dashboard is not null)
        {
            _dashboard.AllowClose = true;
            _dashboard.Close();
        }
        _showSignal?.Dispose();
        _panel?.Close();
        _hotkey?.Dispose();
        _tray?.Dispose();
        _http?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private void ShowSetup()
    {
        if (_setup is not null)
        {
            _setup.Activate();
            return;
        }

        var setup = new SetupWindow(_settings, _gemini!, _hotkeyChoice, TryChangeHotkey);
        if (_dashboard is { IsVisible: true }) setup.Owner = _dashboard;
        setup.Closed += (_, _) =>
        {
            _setup = null;
            _dashboard?.RefreshKeyStatus();
            if (setup.KeyWasValidated && _dashboard is not { IsVisible: true })
                _tray?.ShowNotification("Ready to translate", HowToStart);
        };
        _setup = setup;
        setup.Show();
        setup.Activate();
    }

    private async Task StartTranslationAsync(bool fromTray = false, bool fromDashboard = false)
    {
        if (_selecting) return;
        _selecting = true;

        try
        {
            _panel?.Close();
            _panel = null;

            if (string.IsNullOrEmpty(_settings.ApiKey))
            {
                ShowSetup();
                return;
            }
            if (_ocr is null || !_ocr.IsAvailable)
            {
                MessageBox.Show(
                    "Windows' English text recognition isn't installed.\n\n" +
                    "Open Settings > Time & language > Language & region, add English (United States) " +
                    "or open its options and install \"Optical character recognition\", then try again.",
                    "English OCR needed", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Let the tray menu fade out, or the dashboard minimize, so it isn't in the frozen picture.
            if (fromDashboard && _dashboard is not null)
            {
                _dashboard.WindowState = WindowState.Minimized;
                await Task.Delay(300);
            }
            else if (fromTray)
            {
                await Task.Delay(250);
            }

            string english;
            TranslationPanel panel;
            using (var snapshot = ScreenSnapshot.CaptureAllMonitors())
            {
                var overlay = new SelectionOverlay(snapshot);
                overlay.Show();
                var region = await overlay.Result;
                if (region is null) return;

                var r = region.Value;
                var onScreen = new PixelRect(snapshot.Bounds.X + r.X, snapshot.Bounds.Y + r.Y, r.Width, r.Height);

                panel = new TranslationPanel(onScreen, _settings.ShowEnglishByDefault);
                panel.SelectAgainRequested += async (_, _) => await StartTranslationAsync(fromTray: false);
                panel.SettingsRequested += (_, _) => ShowSetup();
                panel.Closed += (_, _) => { if (ReferenceEquals(_panel, panel)) _panel = null; };
                _panel = panel;
                panel.Show();

                using var crop = snapshot.Crop(r);
                english = await _ocr.RecognizeAsync(crop);
            }

            _selecting = false;   // a new shortcut press may start another selection from here on
            await TranslateIntoPanelAsync(panel, english);
        }
        catch (Exception ex)
        {
            var message = GeminiErrors.Describe(ex);
            if (_panel is { IsClosing: false } open)
                open.ShowError(message.Title, message.Detail, message.OfferSettings);
            else
                MessageBox.Show(message.Detail, message.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _selecting = false;
        }
    }

    private async Task TranslateIntoPanelAsync(TranslationPanel panel, string english)
    {
        if (panel.IsClosing) return;

        if (string.IsNullOrWhiteSpace(english))
        {
            panel.ShowNoText();
            return;
        }

        panel.SetEnglish(english);
        panel.ModeRequested += async (_, mode) => await ShowResultAsync(panel, mode);

        // A single word gets a dictionary entry; anything longer is translated.
        await ShowResultAsync(panel, Prompts.ModeFor(english));
    }

    /// <summary>Counts a finished result for today and adds it to the dashboard's Recent list.</summary>
    private void RecordResult(TranslationMode mode, string english, string sinhala)
    {
        _settings.RecordResult(mode, DateTime.Now);
        try { SettingsStore.Save(_settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* counts are a nicety */ }
        _dashboard?.RefreshStats();
        _dashboard?.AddRecent(mode, english, sinhala);
    }

    /// <summary>Streams the answer for one mode into the popup. Never throws.</summary>
    private async Task ShowResultAsync(TranslationPanel panel, TranslationMode mode)
    {
        if (panel.IsClosing) return;

        var english = panel.English;
        panel.BeginResult(mode);

        var model = string.IsNullOrWhiteSpace(_settings.Model) ? GeminiClient.PreferredModels[0] : _settings.Model!;
        var cacheKey = TranslationCache.MakeKey($"{model}/{mode}", english);
        if (_cache.TryGet(cacheKey, out var cached))
        {
            panel.AppendSinhala(cached);
            panel.MarkComplete();
            RecordResult(mode, english, cached);
            return;
        }

        try
        {
            await foreach (var piece in _gemini!.StreamAsync(_settings.ApiKey!, model, english, mode, panel.Cancellation))
                panel.AppendSinhala(piece);

            panel.MarkComplete();
            _cache.Add(cacheKey, panel.SinhalaText);
            RecordResult(mode, english, panel.SinhalaText);
        }
        catch (OperationCanceledException) when (panel.Cancellation.IsCancellationRequested)
        {
            // The popup was closed while Gemini was still writing.
        }
        catch (Exception ex)
        {
            if (panel.IsClosing) return;
            var message = GeminiErrors.Describe(ex);
            panel.ShowError(message.Title, message.Detail, message.OfferSettings);
        }
    }
}
