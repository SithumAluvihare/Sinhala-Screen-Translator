namespace SinhalaTranslator;

/// <summary>
/// The app's public name and Store details. Internal names (settings folder, key encryption, startup entries)
/// still say SinhalaTranslator on purpose: changing them would lose existing students' saved keys and settings.
/// </summary>
public static class AppInfo
{
    public const string Name = "Sinhala Studio";

    /// <summary>The full name reserved in the Microsoft Store.</summary>
    public const string StoreName = "Sinhala Studio - Text and voice translator";

    public const string StoreProductId = "9NN5N1CMMW77";

    public static readonly Uri StorePage = new($"ms-windows-store://pdp/?productid={StoreProductId}");

    /// <summary>Major.minor of this build, for example "2.0".</summary>
    public static string Version
    {
        get
        {
            var v = typeof(AppInfo).Assembly.GetName().Version;
            return v is null ? "" : $"{v.Major}.{v.Minor}";
        }
    }
}
