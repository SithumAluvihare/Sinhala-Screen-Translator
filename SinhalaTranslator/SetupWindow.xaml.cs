using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SinhalaTranslator.Core;

namespace SinhalaTranslator;

/// <summary>
/// First-launch setup and Settings: get and test a Gemini API key, pick the model.
/// Changes are saved as soon as they are made.
/// </summary>
public partial class SetupWindow : Window
{
    private const string GetKeyUrl = "https://aistudio.google.com/apikey";

    private readonly AppSettings _settings;
    private readonly GeminiClient _gemini;
    private readonly Func<HotkeyChoice, bool> _changeHotkey;
    private HotkeyChoice _hotkey;
    private bool _loading = true;

    /// <summary>True if a key was tested successfully while this window was open.</summary>
    public bool KeyWasValidated { get; private set; }

    public SetupWindow(AppSettings settings, GeminiClient gemini, HotkeyChoice hotkey, Func<HotkeyChoice, bool> changeHotkey)
    {
        InitializeComponent();
        _settings = settings;
        _gemini = gemini;
        _hotkey = hotkey;
        _changeHotkey = changeHotkey;

        foreach (var choice in HotkeyChoice.All) HotkeyBox.Items.Add(choice);
        HotkeyBox.SelectedItem = hotkey;
        UpdateIntro();
        Icon = AppIcon.WindowIcon();

        var saved = settings.MaskedApiKey;
        if (saved is not null)
        {
            SavedKeyText.Text = $"Saved key: {saved}. Paste a new one only if you want to change it.";
            SavedKeyText.Visibility = Visibility.Visible;
            DoneButton.IsEnabled = true;
            DoneButton.Content = "Done";
            Title = "Sinhala Screen Translator · Settings";
        }

        foreach (var model in GeminiClient.PreferredModels) ModelBox.Items.Add(model);
        ModelBox.Text = string.IsNullOrWhiteSpace(settings.Model) ? GeminiClient.PreferredModels[0] : settings.Model;
        ShowEnglishBox.IsChecked = settings.ShowEnglishByDefault;

        Loaded += async (_, _) =>
        {
            _loading = false;
            KeyBox.Focus();
            StartupBox.IsChecked = await StartupManager.IsEnabledAsync();
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void OnGetKeyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(GetKeyUrl) { UseShellExecute = true });
        }
        catch (Exception)
        {
            Clipboard.SetText(GetKeyUrl);
            ShowStatus($"Couldn't open the browser. The address was copied: {GetKeyUrl}", success: false);
        }
    }

    private async void OnTestClick(object sender, RoutedEventArgs e)
    {
        var key = KeyBox.Password.Trim();
        if (key.Length == 0)
        {
            if (_settings.ApiKey is not null)
                key = _settings.ApiKey;   // re-test the saved key
            else
            {
                ShowStatus("Paste your key first.", success: false);
                return;
            }
        }

        TestButton.IsEnabled = false;
        TestButton.Content = "Checking…";
        ShowStatus("Checking your key with Google…", success: null);

        try
        {
            var available = await _gemini.ListModelsAsync(key);

            _settings.ApiKey = key;
            _settings.Model = GeminiClient.ChooseModel(available, CurrentModelText());
            SettingsStore.Save(_settings);
            KeyWasValidated = true;

            _loading = true;
            ModelBox.Items.Clear();
            foreach (var model in GeminiClient.SuggestedModels(available)) ModelBox.Items.Add(model);
            ModelBox.Text = _settings.Model;
            _loading = false;

            KeyBox.Clear();
            SavedKeyText.Text = $"Saved key: {_settings.MaskedApiKey}.";
            SavedKeyText.Visibility = Visibility.Visible;
            ShowStatus("✓  Key works. You're ready to translate.", success: true);
            DoneButton.IsEnabled = true;
            DoneButton.Focus();
        }
        catch (Exception ex)
        {
            var message = GeminiErrors.Describe(ex);
            ShowStatus(ex is GeminiException { Kind: GeminiErrorKind.InvalidKey }
                    ? "This key isn't valid. Check that you copied all of it."
                    : $"{message.Title}. {message.Detail}",
                success: false);
        }
        finally
        {
            TestButton.IsEnabled = true;
            TestButton.Content = "Test and save";
        }
    }

    private void OnModelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ModelBox.SelectedItem is not string model) return;
        SaveModel(model);
    }

    private void OnModelEdited(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_loading) return;
        SaveModel(CurrentModelText());
    }

    private void SaveModel(string? model)
    {
        if (string.IsNullOrWhiteSpace(model) || model == _settings.Model) return;
        _settings.Model = model.Trim();
        SettingsStore.Save(_settings);
    }

    private string? CurrentModelText() =>
        string.IsNullOrWhiteSpace(ModelBox.Text) ? _settings.Model : ModelBox.Text.Trim();

    private void OnShowEnglishChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.ShowEnglishByDefault = ShowEnglishBox.IsChecked == true;
        SettingsStore.Save(_settings);
    }

    private void OnHotkeyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || HotkeyBox.SelectedItem is not HotkeyChoice choice || choice == _hotkey) return;

        if (_changeHotkey(choice))
        {
            _hotkey = choice;
            OptionStatus.Visibility = Visibility.Collapsed;
            UpdateIntro();
        }
        else
        {
            OptionStatus.Text = $"Another app is already using {choice.Name}, so the shortcut is still {_hotkey.Name}.";
            OptionStatus.Visibility = Visibility.Visible;
            _loading = true;
            HotkeyBox.SelectedItem = _hotkey;
            _loading = false;
        }
    }

    private void UpdateIntro() =>
        IntroText.Text = $"Press {_hotkey.Name}, drag a box, and the translation appears. First, connect a free Gemini key.";

    private async void OnStartupClick(object sender, RoutedEventArgs e)
    {
        var wanted = StartupBox.IsChecked == true;
        StartupBox.IsEnabled = false;
        var actual = await StartupManager.SetEnabledAsync(wanted);
        StartupBox.IsChecked = actual;
        StartupBox.IsEnabled = true;

        if (wanted && !actual)
        {
            OptionStatus.Text = "Windows has this switched off. Turn it on in Windows Settings > Apps > Startup.";
            OptionStatus.Visibility = Visibility.Visible;
        }
    }

    private void OnDoneClick(object sender, RoutedEventArgs e)
    {
        SaveModel(CurrentModelText());
        Close();
    }

    private void ShowStatus(string text, bool? success)
    {
        KeyStatus.Text = text;
        KeyStatus.Foreground = (System.Windows.Media.Brush)FindResource(success switch
        {
            true => "SuccessBrush",
            false => "WarningBrush",
            null => "QuietInkBrush",
        });
        KeyStatus.Visibility = Visibility.Visible;
    }
}
