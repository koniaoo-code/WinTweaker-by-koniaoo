using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using WinTweaker.Services;

namespace WinTweaker;

public partial class App : Application
{
    private static ResourceDictionary? _lightDict;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // If this exe is named *Setup* (or launched with --install), act as an
        // installer instead of the main app. Lets a plain copy of the exe work
        // as a self-contained installer with no external tools (no Inno/IExpress).
        string exe = Environment.ProcessPath ?? "";
        string fileName = Path.GetFileName(exe);
        bool setupMode =
            fileName.Contains("Setup", StringComparison.OrdinalIgnoreCase) ||
            (e.Args.Length > 0 && e.Args[0].Equals("--install", StringComparison.OrdinalIgnoreCase));

        if (setupMode)
        {
            Installer.Run(exe);
            Shutdown();
            return;
        }

        FirstRunDotNetCheck();
        ApplyTheme(Settings.Load().Theme);
        new MainWindow().Show();
    }

    // Light / dark theme
    public static void ApplyTheme(string theme)
    {
        var dicts = Current.Resources.MergedDictionaries;
        if (_lightDict != null) { dicts.Remove(_lightDict); _lightDict = null; }
        if (theme == "light")
        {
            _lightDict = BuildLight();
            dicts.Add(_lightDict);   // added last -> overrides dark brushes
        }
    }

    public static void ToggleTheme()
    {
        var s = Settings.Load();
        s.Theme = s.Theme == "light" ? "dark" : "light";
        s.Save();
        ApplyTheme(s.Theme);
        var old = Current.MainWindow as MainWindow;
        string curSec = old?.CurrentSection ?? "dashboard";
        var w = new MainWindow(curSec);
        Current.MainWindow = w;
        w.Show();
        old?.Close();
    }

    // Mirrors every color key from Theme.xaml so light mode never falls back to dark tokens.
    private static ResourceDictionary BuildLight()
    {
        var d = new ResourceDictionary();
        void B(string key, byte r, byte g, byte b) =>
            d[key] = new SolidColorBrush(Color.FromRgb(r, g, b));

        B("PrimaryBrush",                0x0B, 0x57, 0xD0);
        B("OnPrimaryBrush",              0xFF, 0xFF, 0xFF);
        B("SecondaryContainerBrush",     0xD3, 0xE3, 0xFD);
        B("OnSecondaryContainerBrush",   0x04, 0x1E, 0x49);

        B("SurfaceBrush",                0xF4, 0xF7, 0xFC);
        B("SurfaceContainerLowestBrush", 0xFF, 0xFF, 0xFF);
        B("SurfaceContainerLowBrush",    0xEE, 0xF2, 0xF8);
        B("SurfaceContainerBrush",       0xFF, 0xFF, 0xFF);
        B("SurfaceContainerHighBrush",   0xE9, 0xEE, 0xF6);
        B("SurfaceContainerHighestBrush",0xDF, 0xE6, 0xF0);

        B("OnSurfaceBrush",              0x19, 0x1C, 0x20);
        B("OnSurfaceVariantBrush",       0x43, 0x47, 0x4E);
        B("OutlineVariantBrush",         0xD4, 0xDA, 0xE4);

        B("ErrorBrush",                  0xBA, 0x1A, 0x1A);
        B("OnErrorBrush",                0xFF, 0xFF, 0xFF);
        B("SuccessBrush",                0x14, 0x6C, 0x38);
        B("OnSuccessBrush",              0xFF, 0xFF, 0xFF);

        B("InverseSurfaceBrush",         0x2D, 0x30, 0x36);
        B("InverseOnSurfaceBrush",       0xF1, 0xF4, 0xFA);

        B("SwitchTrackOffBrush",         0xE2, 0xE6, 0xEE);
        B("SwitchOutlineBrush",          0x74, 0x77, 0x7F);
        B("SwitchThumbOffBrush",         0x74, 0x77, 0x7F);
        B("ScrollThumbBrush",            0xC0, 0xC6, 0xD4);
        return d;
    }

    // On first launch, verify .NET 10 is present. (Self-contained builds bundle
    // it, so this normally passes; it's a safety net + helpful link otherwise.)
    private static void FirstRunDotNetCheck()
    {
        const string DownloadUrl = "https://dotnet.microsoft.com/download/dotnet/10.0";
        try
        {
            var settings = Settings.Load();
            if (settings.FirstRunDone) return;

            settings.FirstRunDone = true;
            // Fresh install: the welcome dialog already greets the user, so mark
            // this version as seen and don't also pop the "What's new" changelog.
            settings.LastSeenVersion = WinTweaker.Data.AppInfo.Version;
            settings.Save();

            var s = WinTweaker.Data.Strings.Get(settings.Lang);
            if (Environment.Version.Major < 10)
            {
                var r = MessageBox.Show(
                    s["dotnet_msg"], s["dotnet_title"],
                    MessageBoxButton.OKCancel, MessageBoxImage.Warning);
                if (r == MessageBoxResult.OK)
                    Process.Start(new ProcessStartInfo(DownloadUrl) { UseShellExecute = true });
            }

            MessageBox.Show(s["welcome_msg"], s["welcome_title"],
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch { /* ignore */ }
    }
}
