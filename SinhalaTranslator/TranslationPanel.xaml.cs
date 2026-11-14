using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using SinhalaTranslator.Core;

namespace SinhalaTranslator;

/// <summary>
/// The popup beside the selection. Shows progress, streams the Sinhala text in,
/// and offers Copy / Show English. Esc or clicking elsewhere closes it.
/// </summary>
public partial class TranslationPanel : Window
{
    private const int GapPx = 4;            // the 16 px shadow margin already adds visual space
    private const double ChromeHeight = 150; // header + footer + margins, in WPF units

    private readonly PixelRect _selection;
    private readonly CancellationTokenSource _cancellation = new();
    private bool _englishVisible;
    private TranslationMode _mode = TranslationMode.Translate;

    public event EventHandler? SelectAgainRequested;
    public event EventHandler? SettingsRequested;

    /// <summary>The user asked to see the same text another way (explanation or plain translation).</summary>
    public event EventHandler<TranslationMode>? ModeRequested;

    public bool IsClosing { get; private set; }
    public CancellationToken Cancellation => _cancellation.Token;
    public string SinhalaText => SinhalaTextBox.Text;
    public string English => EnglishText.Text;

    public TranslationPanel(PixelRect selectionOnScreen, bool showEnglishByDefault)
    {
        InitializeComponent();
        _selection = selectionOnScreen;
        _englishVisible = showEnglishByDefault;
        Icon = AppIcon.WindowIcon();

        SourceInitialized += OnSourceInitialized;
        Deactivated += (_, _) => CloseIfOpen();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) CloseIfOpen(); };
        Header.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Closing += (_, _) =>
        {
            IsClosing = true;
            _cancellation.Cancel();
        };
    }

    // ---------------------------------------------------------------- called by App

    public void SetStatus(string text) => StatusText.Text = text;

    public void SetEnglish(string english)
    {
        EnglishText.Text = english;
        EnglishToggle.IsEnabled = true;
        ApplyEnglishVisibility();
    }

    /// <summary>Clears the popup for a new answer in the given mode.</summary>
    public void BeginResult(TranslationMode mode)
    {
        if (IsClosing) return;
        _mode = mode;
        SinhalaTextBox.Clear();
        WaitingText.Visibility = Visibility.Visible;
        CopyButton.IsEnabled = false;
        ExplainButton.IsEnabled = false;

        // A dictionary entry already explains the word, so it has no Explain button.
        ExplainButton.Visibility = mode == TranslationMode.WordLookup ? Visibility.Collapsed : Visibility.Visible;
        ExplainButton.Content = mode == TranslationMode.Explain ? "Translation" : "Explain";
        ExplainButton.ToolTip = mode == TranslationMode.Explain
            ? "Show the plain Sinhala translation"
            : "Explain this text in simple Sinhala";

        TitleText.Inlines.Clear();
        var sinhalaFont = (System.Windows.Media.FontFamily)FindResource("SinhalaFont");
        TitleText.Inlines.Add(new System.Windows.Documents.Run(mode switch
        {
            TranslationMode.WordLookup => "Word meaning · ",
            TranslationMode.Explain => "Explained in ",
            _ => "English → ",
        }));
        TitleText.Inlines.Add(new System.Windows.Documents.Run("සිංහල") { FontFamily = sinhalaFont });

        StatusText.Text = mode switch
        {
            TranslationMode.WordLookup => "Looking up…",
            TranslationMode.Explain => "Explaining…",
            _ => "Translating…",
        };
    }

    public void AppendSinhala(string piece)
    {
        if (IsClosing) return;
        WaitingText.Visibility = Visibility.Collapsed;
        SinhalaTextBox.AppendText(piece);
        BodyScroll.ScrollToEnd();
    }

    public void MarkComplete()
    {
        if (IsClosing) return;
        WaitingText.Visibility = Visibility.Collapsed;
        StatusText.Text = _mode switch
        {
            TranslationMode.WordLookup => "Dictionary entry",
            TranslationMode.Explain => "Simple explanation",
            _ => "From your selection",
        };
        CopyButton.IsEnabled = SinhalaTextBox.Text.Length > 0;
        ExplainButton.IsEnabled = true;
        if (_mode != TranslationMode.Translate) BodyScroll.ScrollToTop();
        CopyButton.Focus();
    }

    public void ShowNoText()
    {
        ShowError("No text found", "Try a larger box, or zoom in on the page so the text is bigger.", offerSettings: false);
    }

    public void ShowError(string title, string detail, bool offerSettings)
    {
        if (IsClosing) return;
        AccentBar.Background = (System.Windows.Media.Brush)FindResource("WarningBrush");
        StatusText.Text = "Couldn't translate";
        WaitingText.Visibility = Visibility.Collapsed;
        ErrorTitle.Text = title;
        ErrorDetail.Text = detail;
        ErrorBox.Visibility = Visibility.Visible;
        if (SinhalaTextBox.Text.Length == 0) SinhalaTextBox.Visibility = Visibility.Collapsed;

        CopyButton.Visibility = SinhalaTextBox.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        CopyButton.IsEnabled = SinhalaTextBox.Text.Length > 0;
        EnglishToggle.Visibility = EnglishText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SelectAgainButton.Visibility = CopyButton.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        SettingsButton.Visibility = offerSettings ? Visibility.Visible : Visibility.Collapsed;
        ExplainButton.Visibility = Visibility.Collapsed;
        if (SelectAgainButton.Visibility == Visibility.Visible) SelectAgainButton.Focus();
    }

    // ---------------------------------------------------------------- placement

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;

        // Keep the popup out of screenshots, including our own next capture.
        // Starting the app with --allow-capture leaves it visible, for taking Store screenshots.
        if (!Environment.GetCommandLineArgs().Contains("--allow-capture"))
            Native.SetWindowDisplayAffinity(hwnd, Native.WDA_EXCLUDEFROMCAPTURE);

        var screen = System.Windows.Forms.Screen.FromRectangle(
            new System.Drawing.Rectangle(_selection.X, _selection.Y, _selection.Width, _selection.Height));
        var work = screen.WorkingArea;
        var workArea = new PixelRect(work.X, work.Y, work.Width, work.Height);
        var scale = Native.ScaleForRect(_selection.X, _selection.Y, _selection.Width, _selection.Height);

        // Tallest the popup may grow: 70% of the monitor, at most 640 units.
        var maxHeightPx = (int)Math.Min(work.Height * 0.7, 640 * scale);
        BodyScroll.MaxHeight = Math.Max(120, maxHeightPx / scale - ChromeHeight);

        var widthPx = (int)Math.Ceiling(Width * scale);
        var (x, y) = PanelPlacement.Place(_selection, workArea, widthPx, maxHeightPx, GapPx);
        Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    // ---------------------------------------------------------------- buttons

    private void OnCloseClick(object sender, RoutedEventArgs e) => CloseIfOpen();

    private async void OnCopyClick(object sender, RoutedEventArgs e)
    {
        var text = SinhalaTextBox.SelectionLength > 0 ? SinhalaTextBox.SelectedText : SinhalaTextBox.Text;
        if (text.Length == 0) return;

        // The clipboard is sometimes briefly locked by another app; retry a few times.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetText(text);
                CopyLabel.Text = "Copied";
                await Task.Delay(1500);
                if (!IsClosing) CopyLabel.Text = "Copy";
                return;
            }
            catch (COMException)
            {
                await Task.Delay(60);
            }
        }
        CopyLabel.Text = "Copy failed";
    }

    private void OnToggleEnglishClick(object sender, RoutedEventArgs e)
    {
        _englishVisible = !_englishVisible;
        ApplyEnglishVisibility();
    }

    private void ApplyEnglishVisibility()
    {
        var show = _englishVisible && EnglishText.Text.Length > 0;
        EnglishBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        EnglishToggle.Content = show ? "Hide English" : "Show English";
        EnglishToggle.Background = show
            ? (System.Windows.Media.Brush)FindResource("BrandTintBrush")
            : System.Windows.Media.Brushes.White;
    }

    private void OnExplainClick(object sender, RoutedEventArgs e)
    {
        var next = _mode == TranslationMode.Explain ? TranslationMode.Translate : TranslationMode.Explain;
        ModeRequested?.Invoke(this, next);
    }

    private void OnSelectAgainClick(object sender, RoutedEventArgs e)
    {
        CloseIfOpen();
        Dispatcher.InvokeAsync(() => SelectAgainRequested?.Invoke(this, EventArgs.Empty), DispatcherPriority.Background);
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        CloseIfOpen();
        SettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void CloseIfOpen()
    {
        if (!IsClosing) Close();
    }
}
