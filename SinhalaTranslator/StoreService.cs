using System.Globalization;
using System.Windows;
using System.Windows.Interop;
using Windows.Services.Store;

namespace SinhalaTranslator;

/// <summary>One tip a student can give, set up as an add-on in Partner Center.</summary>
public sealed record Tip(string StoreId, string Title, string Price, string Kind, decimal SortPrice);

public enum TipResult { Thanks, Cancelled, Failed }

/// <summary>
/// Talks to the Microsoft Store: checks for app updates and sells tips. Works only in the Store
/// (packaged) version; elsewhere every call reports "nothing available".
/// </summary>
public static class StoreService
{
    private static readonly string[] TipKinds = { "Consumable", "UnmanagedConsumable" };

    public static bool IsAvailable => StartupManager.IsPackaged;

    /// <summary>True when the Store has a newer version of the app waiting.</summary>
    public static async Task<bool> IsUpdateAvailableAsync()
    {
        if (!IsAvailable) return false;
        try
        {
            var updates = await StoreContext.GetDefault().GetAppAndOptionalStorePackageUpdatesAsync();
            return updates.Count > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Downloads and installs the update (Windows restarts the app), or opens the Store page.</summary>
    public static async Task InstallUpdateAsync(Window owner)
    {
        try
        {
            var context = ContextFor(owner);
            var updates = await context.GetAppAndOptionalStorePackageUpdatesAsync();
            if (updates.Count > 0)
            {
                await context.RequestDownloadAndInstallStorePackageUpdatesAsync(updates);
                return;
            }
        }
        catch (Exception)
        {
            // Fall back to the Store page below.
        }
        await OpenStorePageAsync();
    }

    /// <summary>The tips set up in Partner Center, cheapest first. Empty outside the Store version.</summary>
    public static async Task<IReadOnlyList<Tip>> GetTipsAsync()
    {
        if (!IsAvailable) return Array.Empty<Tip>();
        try
        {
            var result = await StoreContext.GetDefault().GetAssociatedStoreProductsAsync(TipKinds);
            if (result.ExtendedError is not null) return Array.Empty<Tip>();
            return result.Products.Values
                .Select(p => new Tip(p.StoreId, p.Title, p.Price.FormattedPrice, p.ProductKind, ParsePrice(p.Price.FormattedBasePrice)))
                .OrderBy(t => t.SortPrice)
                .ThenBy(t => t.Title, StringComparer.CurrentCulture)
                .ToList();
        }
        catch (Exception)
        {
            return Array.Empty<Tip>();
        }
    }

    public static async Task<TipResult> BuyAsync(Tip tip, Window owner)
    {
        try
        {
            var context = ContextFor(owner);
            var result = await context.RequestPurchaseAsync(tip.StoreId);
            if (result.Status == StorePurchaseStatus.AlreadyPurchased)
            {
                // An earlier tip of this kind was never marked used (the app closed too soon). Do that, then try again.
                await FulfillAsync(context, tip);
                result = await context.RequestPurchaseAsync(tip.StoreId);
            }
            switch (result.Status)
            {
                case StorePurchaseStatus.Succeeded:
                    // A tip unlocks nothing; mark it used so the same tip can be given again later.
                    await FulfillAsync(context, tip);
                    return TipResult.Thanks;
                case StorePurchaseStatus.NotPurchased:
                    return TipResult.Cancelled;
                default:
                    return TipResult.Failed;
            }
        }
        catch (Exception)
        {
            return TipResult.Failed;
        }
    }

    public static Task OpenStorePageAsync() => LaunchAsync(AppInfo.StorePage);

    public static Task OpenReviewPageAsync() =>
        LaunchAsync(new Uri($"ms-windows-store://review/?ProductId={AppInfo.StoreProductId}"));

    private static async Task FulfillAsync(StoreContext context, Tip tip)
    {
        try
        {
            // Works for both kinds of consumable add-on; developer-managed ones must report a quantity of 1.
            await context.ReportConsumableFulfillmentAsync(tip.StoreId, 1, Guid.NewGuid());
        }
        catch (Exception)
        {
            // The next purchase of the same tip reports "already purchased" and fulfils it then.
        }
    }

    private static StoreContext ContextFor(Window owner)
    {
        var context = StoreContext.GetDefault();
        // Desktop apps must say which window the Store's purchase and update dialogs belong to.
        WinRT.Interop.InitializeWithWindow.Initialize(context, new WindowInteropHelper(owner).EnsureHandle());
        return context;
    }

    private static async Task LaunchAsync(Uri uri)
    {
        try
        {
            await Windows.System.Launcher.LaunchUriAsync(uri);
        }
        catch (Exception)
        {
            // No Store on this PC (rare): nothing more to do.
        }
    }

    private static decimal ParsePrice(string formatted)
    {
        var digits = new string(formatted.Where(c => char.IsDigit(c) || c is '.' or ',').ToArray()).Replace(",", "");
        return decimal.TryParse(digits, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : decimal.MaxValue;
    }
}
