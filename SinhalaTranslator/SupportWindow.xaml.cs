using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SinhalaTranslator;

/// <summary>Optional tips through the Microsoft Store, and a link to rate the app.</summary>
public partial class SupportWindow : Window
{
    public SupportWindow()
    {
        InitializeComponent();
        Icon = AppIcon.WindowIcon();
        Loaded += async (_, _) => await LoadTipsAsync();
    }

    private async Task LoadTipsAsync()
    {
        if (!StoreService.IsAvailable)
        {
            StatusText.Text = "Tips work in the Microsoft Store version of Sinhala Studio.";
            return;
        }

        var tips = await StoreService.GetTipsAsync();
        if (tips.Count == 0)
        {
            StatusText.Text = "Tips aren't available right now. Thank you for thinking of it!";
            return;
        }

        StatusText.Visibility = Visibility.Collapsed;
        foreach (var tip in tips)
        {
            var button = new Button
            {
                Style = (Style)FindResource("SecondaryButton"),
                Height = 46,
                Margin = new Thickness(0, 0, 0, 8),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(16, 0, 16, 0),
            };
            var row = new DockPanel { LastChildFill = true, Width = 360 };
            var price = new TextBlock { Text = tip.Price, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(price, Dock.Right);
            row.Children.Add(price);
            row.Children.Add(new TextBlock { Text = tip.Title, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            button.Content = row;
            button.Click += async (_, _) => await BuyAsync(tip);
            TipList.Children.Add(button);
        }
    }

    private async Task BuyAsync(Tip tip)
    {
        TipList.IsEnabled = false;
        try
        {
            var result = await StoreService.BuyAsync(tip, this);
            StatusText.Visibility = result == TipResult.Cancelled ? Visibility.Collapsed : Visibility.Visible;
            StatusText.Foreground = (Brush)FindResource(result == TipResult.Thanks ? "SuccessBrush" : "WarningBrush");
            StatusText.Text = result switch
            {
                TipResult.Thanks => "Thank you so much! Your support keeps Sinhala Studio free for every student.",
                TipResult.Failed => "The Store couldn't complete the tip. Try again later.",
                _ => "",
            };
        }
        finally
        {
            TipList.IsEnabled = true;
        }
    }

    private async void OnRateClick(object sender, RoutedEventArgs e) => await StoreService.OpenReviewPageAsync();

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
