using System.Windows;
using System.Windows.Input;
using SinhalaTranslator.Core;

namespace SinhalaTranslator;

/// <summary>
/// Runs in the system tray. The shortcut (Ctrl+Shift+T unless changed, or a click on the tray icon) starts a translation:
/// freeze the screen, let the user drag a box, read the text with OCR, stream the Sinhala into a popup.
/// </summary>
public partial class App : Application
{
    private Mutex? _singleInstance;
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
            MessageBox.Show("Sinhala Screen Translator is already running. Look for its icon in the system tray.",
                "Sinhala Screen Translator", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show("Something went wrong:\n\n" + args.Exception.Message, "Sinhala Screen Translator",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };

        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        _gemini = new GeminiClient(_http);
        _settings = SettingsStore.Load();
        _ocr = new OcrService();

        _tray = new TrayIcon();
        _tray.TranslateRequested += async (_, _) => await StartTranslationAsync(fromTray: true);
        _tray.SettingsRequested += (_, _) => ShowSetup();
        _tray.ExitRequested += (_, _) => Shutdown();

        _hotkey = new HotkeyManager();
        _hotkey.Pressed += async (_, _) => await StartTranslationAsync(fromTray: false);
        _hotkeyChoice = HotkeyChoice.Find(_settings.Hotkey);
        _hotkeyOk = _hotkey.Register(_hotkeyChoice.Modifiers, _hotkeyChoice.Key);
        _tray.SetHotkey(_hotkeyOk ? _hotkeyChoice.Name : null);

        if (string.IsNullOrEmpty(_settings.ApiKey))
        {
            ShowSetup();
        }
        else if (_hotkeyOk)
        {
            _tray.ShowNotification("Sinhala Screen Translator is running", HowToStart);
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
            return true;
        }

        _hotkeyOk = _hotkey.Register(_hotkeyChoice.Modifiers, _hotkeyChoice.Key);
        _tray?.SetHotkey(_hotkeyOk ? _hotkeyChoice.Name : null);
        return false;
    }

    protected override void OnExit(ExitEventArgs e)
    {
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
        setup.Closed += (_, _) =>
        {
            _setup = null;
            if (setup.KeyWasValidated)
                _tray?.ShowNotification("Ready to translate", HowToStart);
        };
        _setup = setup;
        setup.Show();
        setup.Activate();
    }

    private async Task StartTranslationAsync(bool fromTray)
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

            // Let the tray menu fade out so it isn't in the frozen picture.
            if (fromTray) await Task.Delay(250);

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
            return;
        }

        try
        {
            await foreach (var piece in _gemini!.StreamAsync(_settings.ApiKey!, model, english, mode, panel.Cancellation))
                panel.AppendSinhala(piece);

            panel.MarkComplete();
            _cache.Add(cacheKey, panel.SinhalaText);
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
