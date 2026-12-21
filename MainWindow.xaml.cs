using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using WinTweaker.Data;
using WinTweaker.Helpers;
using WinTweaker.Models;
using WinTweaker.Services;

namespace WinTweaker;

public partial class MainWindow : Window
{
    private Settings _settings;
    private Strings _s;

    // Risky/irreversible tweaks that ask for confirmation before enabling.
    private static readonly HashSet<string> DangerousTweaks = new()
    {
        "meltdown", "remove_edge", "remove_onedrive", "disable_recall", "disable_copilot", "wu_disable",
        "uac_off", "smartscreen_off",
    };
    // Tweak IDs that modify Explorer/taskbar settings and need a shell restart.
    private static readonly HashSet<string> ExplorerTweaks = new()
    {
        "launch_thispc", "taskbar_left", "compact_mode", "show_seconds", "end_task",
        "aero_shake_off", "no_recent_files", "no_frequent_folders", "verbose_status",
        "classic_menu", "hide_search", "hide_widgets",
    };
    private string _lang;
    private Dictionary<string, List<Tweak>> _data;
    private string _currentSec = "performance";
    private readonly Dictionary<string, RadioButton> _navButtons = new();

    private Button? _copyBtn;
    private Button? _uwpScanBtn;
    private StackPanel? _uwpList;
    private Button? _startupScanBtn;
    private StackPanel? _startupList;
    private Button? _svcScanBtn;
    private StackPanel? _svcList;
    private Button? _appsScanBtn;
    private StackPanel? _appsList;
    private TextBlock? _updateStatus;
    private Button? _updateDownloadBtn;

    // PC Info: pre-warmed at startup + cached so opening the tab feels instant.
    private Task<Dictionary<string, string>>? _pcInfoTask;
    private Dictionary<string, string>? _pcInfoCache;

    private bool _explorerDirty;   // true when explorer tweaks applied, restart pending

    public string CurrentSection => _currentSec;

    public MainWindow(string initialSec = "dashboard")
    {
        InitializeComponent();

        _settings = Settings.Load();
        _lang = _settings.Lang;
        _s = Strings.Get(_lang);
        _data = TweakData.Build(_lang, _settings);

        // Start gathering PC info right away so the tab opens instantly later.
        _pcInfoTask = SystemInfo.CollectAsync();

        ApplyTexts();
        BuildNav();
        ShowSection(initialSec);
        UpdateAdmin();
        _ = CheckUpdatesAsync();

        // Show the "What's new" changelog once, after the window is visible.
        Loaded += (_, _) => ShowWhatsNewIfNeeded();
        Closed += (_, _) =>
        {
            _dashTimer?.Stop();
            _explorerRestartTimer?.Stop();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        UpdateTitleBarTheme();
    }

    public void UpdateTitleBarTheme()
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        Native.SetDarkTitleBar(hwnd, _settings.Theme != "light");
    }

    // One-shot changelog: shown only when the app version differs from the last
    // version the user has seen. Marking it seen first guarantees show-once.
    private void ShowWhatsNewIfNeeded()
    {
        if (_settings.LastSeenVersion == AppInfo.Version) return;
        _settings.LastSeenVersion = AppInfo.Version;
        _settings.Save();
        try { BuildWhatsNewWindow().ShowDialog(); } catch { /* ignore */ }
    }

    private Window BuildWhatsNewWindow()
    {
        var win = new Window
        {
            Title = _s["whatsnew_title"],
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.Height,
            Width = 544,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ShowInTaskbar = false,
        };

        var root = new Border
        {
            Background = (Brush)FindResource("SurfaceContainerHighBrush"),
            CornerRadius = new CornerRadius(28),
            BorderBrush = (Brush)FindResource("OutlineVariantBrush"),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(24),
        };
        root.MouseLeftButtonDown += (_, me) => { if (me.ButtonState == MouseButtonState.Pressed) win.DragMove(); };

        var sp = new StackPanel { Margin = new Thickness(24) };

        sp.Children.Add(new TextBlock
        {
            Text = _s["whatsnew_title"],
            FontSize = 24, FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("OnSurfaceBrush"),
            TextWrapping = TextWrapping.Wrap,
        });

        sp.Children.Add(new TextBlock
        {
            Text = "WinTweaker v" + AppInfo.Version,
            FontSize = 14, FontWeight = FontWeights.Medium,
            Foreground = (Brush)FindResource("PrimaryBrush"),
            Margin = new Thickness(0, 4, 0, 16),
        });

        foreach (var line in _s["whatsnew_body"].Split('\n'))
        {
            var t = line.Trim();
            if (t.Length == 0) continue;
            sp.Children.Add(new TextBlock
            {
                Text = t, FontSize = 14,
                Foreground = (Brush)FindResource("OnSurfaceVariantBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12),
            });
        }

        var ok = ActionButton(_s["whatsnew_ok"], "FilledButton");
        ok.HorizontalAlignment = HorizontalAlignment.Stretch;
        ok.Margin = new Thickness(0, 8, 0, 0);
        ok.Click += (_, _) => win.Close();
        sp.Children.Add(ok);

        root.Child = sp;
        win.Content = root;
        return win;
    }

    private async Task CheckUpdatesAsync()
    {
        var info = await Updates.CheckAsync();
        if (info.IsNewer && info.LatestTag != null)
            Log(_s["update_available"] + info.LatestTag, null);
    }

    // ── Localized texts ──────────────────────────────────
    private void ApplyTexts()
    {
        ByLbl.Text = _s["by"];
        RebootBtn.Content = _s["reboot_btn"];
        RebootBtn.ToolTip = _s["reboot_tip"];
        LogLbl.Text = _s["log_lbl"];
        ClearBtn.Content = _s["log_clear"];
        LogToggleBtn.Content = _s["log_lbl"];
        LogToggleBtn.ToolTip = _s["log_tip"];
        LogCloseBtn.ToolTip = _s["log_close"];
        System.Windows.Automation.AutomationProperties.SetName(LogCloseBtn, _s["log_close"]);
        SearchClearBtn.ToolTip = _s["search_clear"];
        System.Windows.Automation.AutomationProperties.SetName(SearchClearBtn, _s["search_clear"]);
        RestartExpBtn.Content = _s["restart_explorer"];
        RestartExpBtn.ToolTip = _s["restart_exp_tip"];
        SettingsBtn.Content = _s["settings_about"];
        SettingsBtn.ToolTip = _s["settings_tip"];
        SearchHint.Text = _s["search_hint"];
    }

    // ── Sidebar navigation ───────────────────────────────
    private void BuildNav()
    {
        NavPanel.Children.Clear();
        _navButtons.Clear();
        foreach (var sec in Strings.NavOrder)
        {
            string glyph = Strings.Icons.TryGetValue(sec, out var ic) ? ic : "\uE700";
            string name = _s.Sections.TryGetValue(sec, out var n) ? n : sec;

            var row = new DockPanel { LastChildFill = true };
            var icon = new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 16,
                Width = 24,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            row.Children.Add(new TextBlock
            {
                Text = name,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,   // never clip mid-letter
            });

            var btn = new RadioButton
            {
                Content = row,
                Style = (Style)FindResource("NavButton"),
                GroupName = "nav",
                Margin = new Thickness(0, 0, 0, 4),
                Tag = sec,
                IsChecked = sec == _currentSec,
            };
            btn.Click += OnNav;
            System.Windows.Automation.AutomationProperties.SetName(btn, name);
            NavPanel.Children.Add(btn);
            _navButtons[sec] = btn;
        }
    }

    private void OnNav(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton b && b.Tag is string sec)
            ShowSection(sec);
    }

    private bool _navigating;   // true while ShowSection clears the search box (suppress OnSearch rebuild)
    private bool _searchActive; // true while global search results are shown (suppress stale async scans)

    private void ShowSection(string sec)
    {
        _currentSec = sec;
        SecTitle.Text = SectionTitle(sec);
        if (SearchBox.Text.Length > 0)               // reset search on navigation
        {
            _navigating = true;
            SearchBox.Text = "";
            _navigating = false;
            if (SearchHint != null) SearchHint.Visibility = Visibility.Visible;
            if (SearchClearBtn != null) SearchClearBtn.Visibility = Visibility.Collapsed;
        }

        foreach (var (key, btn) in _navButtons)
            btn.IsChecked = key == sec;

        RenderSectionContent(sec);
    }

    // Builds just the content of a section (no nav/search side effects) so the
    // search box can restore it cleanly when cleared.
    private void RenderSectionContent(string sec)
    {
        _searchActive = false;
        _dashTimer?.Stop();                 // stop live dashboard updates when leaving
        ContentHost.Children.Clear();
        ContentScroll.ScrollToTop();

        switch (sec)
        {
            case "dashboard": BuildDashboard(); break;
            case "benchmark": BuildBenchmark(); break;
            case "pcinfo": BuildPcInfo(); break;
            case "about": BuildAbout(); break;
            case "uwp": BuildUwp(); break;
            case "startup": BuildStartup(); break;
            case "services": BuildServices(); break;
            case "apps": BuildApps(); break;
            default: BuildTweaks(sec); break;
        }
    }

    // ── Tweak section ────────────────────────────────────
    private void BuildTweaks(string sec)
    {
        var list = _data.TryGetValue(sec, out var l) ? l : new List<Tweak>();
        ContentHost.Children.Add(new ItemsControl
        {
            ItemTemplate = (DataTemplate)Resources["TweakCardTemplate"],
            ItemsSource = list,
        });
    }

    private void OnSearch(object sender, TextChangedEventArgs e)
    {
        if (_navigating) return;   // text cleared by navigation, not a user search

        string q = SearchBox.Text.Trim();
        if (SearchHint != null)
            SearchHint.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (SearchClearBtn != null)
            SearchClearBtn.Visibility = q.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        if (q.Length == 0)
        {
            // Restore the section we were on — works for the dashboard and other
            // special pages too, not just tweak lists.
            SecTitle.Text = SectionTitle(_currentSec);
            RenderSectionContent(_currentSec);
            return;
        }

        SecTitle.Text = _s["search_results"];
        RenderSearchResults(q);
    }

    private void OnClearSearch(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = "";
        SearchBox.Focus();
    }

    // GLOBAL search across every section. Builds a fresh results list, so it
    // works from ANY page (dashboard, benchmark, etc.), not only tweak sections.
    private void RenderSearchResults(string q)
    {
        _searchActive = true;
        _dashTimer?.Stop();
        ContentHost.Children.Clear();
        ContentScroll.ScrollToTop();

        var matches = _data.Values.SelectMany(x => x)
            .Where(t => t.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                     || t.Desc.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (matches.Count == 0)
        {
            ContentHost.Children.Add(new TextBlock
            {
                Text = _s["search_none"],
                Foreground = (Brush)FindResource("OnSurfaceVariantBrush"),
                FontSize = 14,
                Margin = new Thickness(0, 24, 0, 0),
            });
        }
        else
        {
            ContentHost.Children.Add(new ItemsControl
            {
                ItemTemplate = (DataTemplate)Resources["TweakCardTemplate"],
                ItemsSource = matches,
            });
        }
    }

    private string SectionTitle(string sec)
        => _s.Sections.TryGetValue(sec, out var n) ? n : sec;

    private async void OnToggleClick(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton tb || tb.DataContext is not Tweak t) return;

        bool state = t.IsEnabled;
        if (state && DangerousTweaks.Contains(t.Id))
        {
            var ans = MessageBox.Show(this, t.Name + "\n\n" + _s["confirm_danger"],
                _s["confirm_title"], MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (ans != MessageBoxResult.Yes)
            {
                t.IsEnabled = false;                 // revert the toggle
                _settings.SetTweak(t.Id, false);
                _settings.Save();
                return;
            }
        }

        _settings.SetTweak(t.Id, state);
        _settings.Save();

        Log($"{(state ? _s["enable"] : _s["disable"])}: {t.Name}...", null);
        string cmd = state ? t.Enable : t.Disable;
        var (ok, outp) = await Task.Run(() => CommandRunner.Run(cmd));
        Log($"  {ShortOut(outp)}", ok);
        if (ExplorerTweaks.Contains(t.Id)) ScheduleExplorerRestart();
        ShowRebootButton();          // tweak applied -> reveal reboot button
    }

    // ── Bulk apply (always ENABLES + flips toggles) ──────
    private async void OnApplyAll(object sender, RoutedEventArgs e)
    {
        var rp = MessageBox.Show(this, _s["rp_before_all"], _s["restore_point"],
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (rp == MessageBoxResult.Cancel) return;
        if (rp == MessageBoxResult.Yes)
        {
            Log(_s["restore_creating"], null);
            bool ok = await SystemRestore.CreateAsync();
            Log(ok ? _s["restore_done"] : _s["restore_fail"], ok);
        }
        await ApplyBulk(_data.Values.SelectMany(x => x), _s["applied_all"]);
    }

    private async Task ApplyBulk(IEnumerable<Tweak> tweaks, string doneMsg)
    {
        _explorerRestartTimer?.Stop();
        int skipped = 0;
        foreach (var t in tweaks.ToList())
        {
            // Risky/irreversible tweaks are never applied in bulk — they must be
            // enabled individually so the confirmation prompt is shown first.
            if (DangerousTweaks.Contains(t.Id)) { skipped++; continue; }
            t.IsEnabled = true;                 // flips the visible switch ON (animated)
            _settings.SetTweak(t.Id, true);
            Log($"{t.Name}...", null);
            var (ok, outp) = await Task.Run(() => CommandRunner.Run(t.Enable));
            Log($"  {ShortOut(outp)}", ok);
            if (ExplorerTweaks.Contains(t.Id)) _explorerDirty = true;
        }
        _settings.Save();
        if (skipped > 0) Log(_s["bulk_skipped"] + skipped, null);
        Log(doneMsg, true);
        ShowRebootButton();          // tweaks applied -> reveal reboot button
        await RestartExplorerIfDirty();
        PromptReboot();
    }

    private DispatcherTimer? _explorerRestartTimer;

    private void ScheduleExplorerRestart()
    {
        _explorerDirty = true;
        if (_explorerRestartTimer == null)
        {
            _explorerRestartTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            _explorerRestartTimer.Tick += async (_, _) =>
            {
                _explorerRestartTimer.Stop();
                await RestartExplorerIfDirty();
            };
        }
        _explorerRestartTimer.Stop();
        _explorerRestartTimer.Start();
    }

    private async Task RestartExplorerIfDirty()
    {
        if (!_explorerDirty) return;
        _explorerDirty = false;
        _explorerRestartTimer?.Stop();
        Log(_s["restart_explorer"], null);
        await Task.Run(() => CommandRunner.Run("taskkill /f /im explorer.exe & start explorer.exe"));
        Log(_s["restart_explorer_done"], true);
    }

    // Reboot button is hidden until tweaks are actually applied.
    private void ShowRebootButton()
    {
        if (RebootBtn.Visibility == Visibility.Visible) return;
        RebootBtn.Visibility = Visibility.Visible;
        RebootBtn.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240))
            { EasingFunction = new MaterialEasing() });
    }

    private void PromptReboot()
    {
        var res = MessageBox.Show(this, _s["reboot_msg"], _s["reboot_title"],
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (res == MessageBoxResult.Yes)
            CommandRunner.Reboot();
    }

    // ── Presets (one-click profiles) ─────────────────────
    private async void OnPreset(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string key && Presets.Sets.TryGetValue(key, out var ids))
        {
            var tweaks = _data.Values.SelectMany(x => x).Where(t => ids.Contains(t.Id)).ToList();
            await ApplyBulk(tweaks, _s["preset_applied"]);
        }
    }

    // ── Revert all enabled tweaks ────────────────────────
    private async void OnRevertAll(object sender, RoutedEventArgs e)
    {
        _explorerRestartTimer?.Stop();
        var enabled = _data.Values.SelectMany(x => x).Where(t => t.IsEnabled).ToList();
        if (enabled.Count == 0) { Log(_s["reverted"], true); return; }

        foreach (var t in enabled)
        {
            t.IsEnabled = false;                 // flip toggle OFF
            _settings.SetTweak(t.Id, false);
            Log($"{t.Name}...", null);
            var (ok, outp) = await Task.Run(() => CommandRunner.Run(t.Disable));
            Log($"  {ShortOut(outp)}", ok);
            if (ExplorerTweaks.Contains(t.Id)) _explorerDirty = true;
        }
        _settings.Save();
        Log(_s["reverted"], true);
        ShowRebootButton();
        await RestartExplorerIfDirty();
        PromptReboot();
    }

    // ── Create a System Restore point ────────────────────
    private async void OnRestorePoint(object sender, RoutedEventArgs e)
    {
        var btn = sender as Button;
        if (btn != null) btn.IsEnabled = false;
        Log(_s["restore_creating"], null);
        bool ok = await SystemRestore.CreateAsync();
        Log(ok ? _s["restore_done"] : _s["restore_fail"], ok);
        if (btn != null) btn.IsEnabled = true;
    }

    // ── PC Info (pre-warmed + cached for instant open) ───
    private async void BuildPcInfo()
    {
        if (_pcInfoCache != null)          // already gathered -> render instantly
        {
            RenderPcInfo(_pcInfoCache);
            return;
        }

        ContentHost.Children.Add(new TextBlock
        {
            Text = _s["loading"],
            Foreground = (Brush)FindResource("OnSurfaceVariantBrush"),
            FontSize = 14,
            Margin = new Thickness(0, 24, 0, 0),
        });

        _pcInfoTask ??= SystemInfo.CollectAsync();
        var info = await _pcInfoTask;
        _pcInfoCache = info;
        if (_currentSec != "pcinfo" || _searchActive) return;     // navigated away or searching
        RenderPcInfo(info);
    }

    private void RenderPcInfo(Dictionary<string, string> info)
    {
        ContentHost.Children.Clear();

        var refresh = ActionButton(_s["refresh"], "OutlinedButton");
        refresh.HorizontalAlignment = HorizontalAlignment.Right;
        refresh.Margin = new Thickness(0, 0, 0, 16);
        refresh.Click += (_, _) =>
        {
            _pcInfoCache = null;
            _pcInfoTask = SystemInfo.CollectAsync();
            ContentHost.Children.Clear();
            BuildPcInfo();
        };
        ContentHost.Children.Add(refresh);

        AddPcGroup(_s["pc_system"], (_s["l_os"], info["os"]), (_s["l_host"], info["host"]), (_s["l_uptime"], info["uptime"]));
        AddPcGroup(_s["pc_cpu"], (_s["l_cpu"], info["cpu"]), (_s["l_cores"], info["cores"]), (_s["l_threads"], info["threads"]), (_s["l_mhz"], info["mhz"]));
        AddPcGroup(_s["pc_mem"], (_s["l_ram"], info["ram"]), (_s["l_ramfree"], info["ramfree"]));
        AddPcGroup(_s["pc_gpu"], (_s["l_gpu"], info["gpu"]), (_s["l_vram"], info["vram"]));
        AddPcGroup(_s["pc_disk"], (_s["l_disk"], info["disk"]));
        AddPcGroup(_s["pc_net"], (_s["l_ip"], info["ip"]));
        AddPcGroup(_s["pc_mobo"], (_s["l_mfr"], info["mobo_mfr"]), (_s["l_board"], info["mobo"]), (_s["l_bios"], info["bios"]));
    }

    private void AddPcGroup(string title, params (string k, string v)[] rows)
    {
        ContentHost.Children.Add(SectionHeader(title, 8));

        var card = InfoCard();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (int i = 0; i < rows.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var kl = new TextBlock
            {
                Text = rows[i].k, FontSize = 12,
                Foreground = (Brush)FindResource("OnSurfaceVariantBrush"),
                Margin = new Thickness(16, 8, 8, 8),
            };
            Grid.SetRow(kl, i); Grid.SetColumn(kl, 0); grid.Children.Add(kl);

            var vl = new TextBlock
            {
                Text = rows[i].v, FontSize = 13, FontWeight = FontWeights.Medium,
                Foreground = (Brush)FindResource("OnSurfaceBrush"),
                Margin = new Thickness(8, 8, 16, 8), TextWrapping = TextWrapping.Wrap,
            };
            Grid.SetRow(vl, i); Grid.SetColumn(vl, 1); grid.Children.Add(vl);
        }
        card.Child = grid;
        ContentHost.Children.Add(card);
    }

    // ── About ────────────────────────────────────────────
    private void BuildAbout()
    {
        var logo = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 4) };
        logo.Children.Add(new TextBlock { Text = "Win", FontFamily = new FontFamily("Segoe UI"), FontWeight = FontWeights.SemiBold, FontSize = 32, Foreground = (Brush)FindResource("OnSurfaceBrush") });
        logo.Children.Add(new TextBlock { Text = "Tweaker", FontFamily = new FontFamily("Segoe UI"), FontWeight = FontWeights.SemiBold, FontSize = 32, Foreground = (Brush)FindResource("PrimaryBrush") });
        ContentHost.Children.Add(logo);

        ContentHost.Children.Add(new TextBlock
        {
            Text = "v" + AppInfo.Version,
            FontSize = 14, FontWeight = FontWeights.Medium,
            Foreground = (Brush)FindResource("PrimaryBrush"),
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8),
        });
        ContentHost.Children.Add(new TextBlock
        {
            Text = _s["about_desc"], FontSize = 14,
            Foreground = (Brush)FindResource("OnSurfaceVariantBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 24),
        });

        // ── Quick actions ──
        ContentHost.Children.Add(SectionHeader(_s["dash_quick"]));

        var applyAll = ActionButton(_s["apply_all"], "FilledButton");
        applyAll.HorizontalAlignment = HorizontalAlignment.Stretch;
        applyAll.Margin = new Thickness(0, 0, 0, 4);
        applyAll.Click += OnApplyAll;
        ContentHost.Children.Add(applyAll);

        var qaRow = CenteredWrap();
        var rpBtn = ActionButton(_s["restore_point"], "TonalButton");
        rpBtn.MinWidth = 200;
        rpBtn.Margin = new Thickness(4);
        rpBtn.Click += OnRestorePoint;
        var revBtn = ActionButton(_s["revert_all"], "OutlinedButton");
        revBtn.MinWidth = 200;
        revBtn.Margin = new Thickness(4);
        revBtn.Click += OnRevertAll;
        qaRow.Children.Add(rpBtn);
        qaRow.Children.Add(revBtn);
        ContentHost.Children.Add(qaRow);

        // ── Presets ──
        ContentHost.Children.Add(SectionHeader(_s["presets"], 8));
        var presetRow = CenteredWrap();
        foreach (var (tag, key) in new[] { ("cs2_esports", "preset_cs2"), ("gaming", "preset_gaming"), ("privacy", "preset_privacy"), ("minimal", "preset_minimal") })
        {
            var pb = ActionButton(_s[key], "OutlinedButton");
            pb.Margin = new Thickness(4);
            pb.Tag = tag;
            pb.Click += OnPreset;
            presetRow.Children.Add(pb);
        }
        ContentHost.Children.Add(presetRow);

        var langBtn = ActionButton("RU / EN", "OutlinedButton");
        langBtn.HorizontalAlignment = HorizontalAlignment.Center;
        langBtn.Margin = new Thickness(0, 12, 0, 16);
        langBtn.Click += OnToggleLang;
        ContentHost.Children.Add(langBtn);

        AddAboutTile(_s["about_dev"], AppInfo.Developer);
        AddAboutTile(_s["about_ver"], "v" + AppInfo.Version);
        AddAboutTile(_s["about_dc"], AppInfo.Discord);
        AddAboutTile(_s["about_gh"], "WinTweaker-by-koniaoo");
        AddAboutTile(_s["about_site"], "koniaoo-code.netlify.app");

        // Reliable in-app install (copies the app + makes shortcuts; no separate Setup.exe needed)
        var install = ActionButton(_s["install_app"], "TonalButton");
        install.HorizontalAlignment = HorizontalAlignment.Stretch;
        install.Margin = new Thickness(0, 16, 0, 0);
        install.Click += (_, _) => Installer.Run(Environment.ProcessPath ?? "");
        ContentHost.Children.Add(install);

        var bf = CenteredWrap();
        bf.Margin = new Thickness(0, 12, 0, 0);
        var gh = ActionButton(_s["open_gh"], "OutlinedButton");
        gh.Margin = new Thickness(4);
        gh.Click += (_, _) => OpenUrl(AppInfo.GitHub);
        bf.Children.Add(gh);

        var site = ActionButton(_s["open_site"], "OutlinedButton");
        site.Margin = new Thickness(4);
        site.Click += (_, _) => OpenUrl(AppInfo.Website);
        bf.Children.Add(site);

        _copyBtn = ActionButton(_s["copy_dc"], "OutlinedButton");
        _copyBtn.MinWidth = 184;
        _copyBtn.Margin = new Thickness(4);
        _copyBtn.Click += OnCopyDiscord;
        bf.Children.Add(_copyBtn);
        ContentHost.Children.Add(bf);

        // ── Profile export / import ──
        var pf = CenteredWrap();
        pf.Margin = new Thickness(0, 8, 0, 0);
        var exp = ActionButton(_s["export_profile"], "OutlinedButton");
        exp.Margin = new Thickness(4);
        exp.Click += OnExportProfile;
        var imp = ActionButton(_s["import_profile"], "OutlinedButton");
        imp.Margin = new Thickness(4);
        imp.Click += OnImportProfile;
        var thm = ActionButton(_s["theme_toggle"], "OutlinedButton");
        thm.Margin = new Thickness(4);
        thm.Click += (_, _) => App.ToggleTheme();
        pf.Children.Add(exp);
        pf.Children.Add(imp);
        pf.Children.Add(thm);
        ContentHost.Children.Add(pf);

        // ── Update checker ──
        var upRow = CenteredWrap();
        upRow.Margin = new Thickness(0, 8, 0, 0);
        _updateStatus = new TextBlock
        {
            FontSize = 12, Foreground = (Brush)FindResource("OnSurfaceVariantBrush"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 4, 12, 4),
        };
        var checkBtn = ActionButton(_s["check_updates"], "OutlinedButton");
        checkBtn.Margin = new Thickness(4);
        checkBtn.Click += async (_, _) => await DoUpdateCheck();
        _updateDownloadBtn = ActionButton(_s["update_download"], "FilledButton");
        _updateDownloadBtn.Margin = new Thickness(4);
        _updateDownloadBtn.Visibility = Visibility.Collapsed;
        _updateDownloadBtn.Click += (_, _) => OpenUrl(Updates.ReleasesPage);
        upRow.Children.Add(_updateStatus);
        upRow.Children.Add(checkBtn);
        upRow.Children.Add(_updateDownloadBtn);
        ContentHost.Children.Add(upRow);

        _ = DoUpdateCheck();
    }

    private async Task DoUpdateCheck()
    {
        if (_updateStatus == null) return;
        _updateStatus.Text = _s["checking_updates"];
        _updateStatus.Foreground = (Brush)FindResource("OnSurfaceVariantBrush");
        if (_updateDownloadBtn != null) _updateDownloadBtn.Visibility = Visibility.Collapsed;

        var info = await Updates.CheckAsync();
        if (_currentSec != "about" || _updateStatus == null) return;   // navigated away

        if (info.LatestTag == null)
        {
            _updateStatus.Text = _s["update_offline"];
            _updateStatus.Foreground = (Brush)FindResource("OnSurfaceVariantBrush");
        }
        else if (info.IsNewer)
        {
            _updateStatus.Text = _s["update_available"] + info.LatestTag;
            _updateStatus.Foreground = (Brush)FindResource("PrimaryBrush");
            if (_updateDownloadBtn != null) _updateDownloadBtn.Visibility = Visibility.Visible;
        }
        else
        {
            _updateStatus.Text = _s["update_latest"];
            _updateStatus.Foreground = (Brush)FindResource("SuccessBrush");
        }
    }

    private void AddAboutTile(string label, string value)
    {
        var card = InfoCard();
        var sp = new StackPanel { Margin = new Thickness(16, 12, 16, 12) };
        sp.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = (Brush)FindResource("OnSurfaceVariantBrush") });
        sp.Children.Add(new TextBlock { Text = value, FontSize = 14, FontWeight = FontWeights.Medium, Foreground = (Brush)FindResource("OnSurfaceBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        card.Child = sp;
        ContentHost.Children.Add(card);
    }

    private void OnCopyDiscord(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(AppInfo.Discord);
            if (_copyBtn != null) _copyBtn.Content = _s["copied"];
        }
        catch { /* ignore */ }
    }

    // ── Profile export / import ──────────────────────────
    private void OnExportProfile(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { FileName = "wintweaker_profile.json", Filter = "JSON|*.json", DefaultExt = ".json" };
        if (dlg.ShowDialog() == true)
        {
            try { Settings.ExportTo(dlg.FileName); Log(_s["profile_exported"], true); }
            catch (Exception ex) { Log(ex.Message, false); }
        }
    }

    private void OnImportProfile(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "JSON|*.json" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            Settings.ImportFrom(dlg.FileName);
            _settings = Settings.Load();
            _lang = _settings.Lang;
            _s = Strings.Get(_lang);
            _data = TweakData.Build(_lang, _settings);
            ApplyTexts();
            BuildNav();
            ShowSection(_currentSec);
            UpdateAdmin();
            Log(_s["profile_imported"], true);
        }
        catch (Exception ex) { Log(ex.Message, false); }
    }

    // ── UWP removal ──────────────────────────────────────
    private void BuildUwp()
    {
        ContentHost.Children.Add(new TextBlock
        {
            Text = _s["uwp_warn"],
            FontSize = 13, Foreground = (Brush)FindResource("ErrorBrush"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 16),
        });

        _uwpScanBtn = ActionButton(_s["uwp_scan"], "FilledButton");
        _uwpScanBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        _uwpScanBtn.Margin = new Thickness(0, 0, 0, 16);
        _uwpScanBtn.Click += OnUwpScan;
        ContentHost.Children.Add(_uwpScanBtn);

        _uwpList = new StackPanel();
        ContentHost.Children.Add(_uwpList);
    }

    private async void OnUwpScan(object sender, RoutedEventArgs e)
    {
        if (_uwpScanBtn == null || _uwpList == null) return;
        _uwpScanBtn.Content = _s["uwp_scanning"];
        _uwpScanBtn.IsEnabled = false;
        _uwpList.Children.Clear();

        var apps = await UwpApps.ScanAsync();

        _uwpScanBtn.Content = _s["uwp_scan"];
        _uwpScanBtn.IsEnabled = true;
        if (_currentSec != "uwp" || _searchActive) return;

        if (apps.Count == 0)
        {
            _uwpList.Children.Add(NoteLabel(_s["uwp_none"]));
            return;
        }

        _uwpList.Children.Add(FoundLabel(_s["uwp_found"] + apps.Count));
        foreach (var app in apps)
            _uwpList.Children.Add(MakeUwpCard(app));
    }

    private Border MakeUwpCard(UwpApp app)
    {
        var card = InfoCard();

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var sp = new StackPanel { Margin = new Thickness(16, 12, 8, 12) };
        sp.Children.Add(new TextBlock { Text = app.Display, FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = (Brush)FindResource("OnSurfaceBrush"), TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(new TextBlock { Text = app.Name, FontSize = 12, Foreground = (Brush)FindResource("OnSurfaceVariantBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        Grid.SetColumn(sp, 0); grid.Children.Add(sp);

        var btn = ActionButton(_s["uwp_remove"], "DangerButton");
        btn.MinWidth = 112;
        btn.Margin = new Thickness(8, 12, 16, 12);
        btn.VerticalAlignment = VerticalAlignment.Center;
        btn.Click += async (_, _) => await RemoveUwp(app, btn);
        Grid.SetColumn(btn, 1); grid.Children.Add(btn);

        card.Child = grid;
        return card;
    }

    private async Task RemoveUwp(UwpApp app, Button btn)
    {
        btn.Content = "...";
        btn.IsEnabled = false;
        bool ok = await UwpApps.RemoveAsync(app);
        btn.Content = ok ? _s["uwp_removed"] : _s["uwp_err"];
        btn.Background = (Brush)FindResource(ok ? "SuccessBrush" : "ErrorBrush");
        btn.Foreground = (Brush)FindResource(ok ? "OnSuccessBrush" : "OnErrorBrush");
        Log($"{app.Display}: {(ok ? _s["uwp_removed"] : _s["uwp_err"])}", ok);
    }

    // ── Startup manager ──────────────────────────────────
    private void BuildStartup()
    {
        _startupScanBtn = ActionButton(_s["startup_scan"], "FilledButton");
        _startupScanBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        _startupScanBtn.Margin = new Thickness(0, 0, 0, 16);
        _startupScanBtn.Click += OnStartupScan;
        ContentHost.Children.Add(_startupScanBtn);
        _startupList = new StackPanel();
        ContentHost.Children.Add(_startupList);
    }

    private async void OnStartupScan(object sender, RoutedEventArgs e)
    {
        if (_startupScanBtn == null || _startupList == null) return;
        _startupScanBtn.Content = _s["uwp_scanning"]; _startupScanBtn.IsEnabled = false;
        _startupList.Children.Clear();
        var items = await StartupApps.ScanAsync();
        _startupScanBtn.Content = _s["startup_scan"]; _startupScanBtn.IsEnabled = true;
        if (_currentSec != "startup" || _searchActive) return;
        if (items.Count == 0) { _startupList.Children.Add(NoteLabel(_s["startup_none"])); return; }
        _startupList.Children.Add(FoundLabel(_s["found"] + items.Count));
        foreach (var it in items)
        {
            var card = TwoLineToggleCard(it.Name, it.Command, it.Enabled, async on =>
            {
                await StartupApps.SetEnabledAsync(it, on);
                Log((on ? _s["enable"] : _s["disable"]) + ": " + it.Name, true);
            });
            _startupList.Children.Add(card);
        }
    }

    // ── Services manager ─────────────────────────────────
    private void BuildServices()
    {
        _svcScanBtn = ActionButton(_s["svc_scan"], "FilledButton");
        _svcScanBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        _svcScanBtn.Margin = new Thickness(0, 0, 0, 16);
        _svcScanBtn.Click += OnServicesScan;
        ContentHost.Children.Add(_svcScanBtn);
        _svcList = new StackPanel();
        ContentHost.Children.Add(_svcList);
    }

    private async void OnServicesScan(object sender, RoutedEventArgs e)
    {
        if (_svcScanBtn == null || _svcList == null) return;
        _svcScanBtn.Content = _s["uwp_scanning"]; _svcScanBtn.IsEnabled = false;
        _svcList.Children.Clear();
        var items = await WinServices.ScanAsync(_lang);
        _svcScanBtn.Content = _s["svc_scan"]; _svcScanBtn.IsEnabled = true;
        if (_currentSec != "services" || _searchActive) return;
        _svcList.Children.Add(FoundLabel(_s["found"] + items.Count));
        foreach (var it in items)
        {
            var card = TwoLineToggleCard(it.Title, it.Desc, it.Running, async on =>
            {
                await WinServices.SetAsync(it.Name, on);
                Log((on ? _s["enable"] : _s["disable"]) + ": " + it.Title, true);
            });
            _svcList.Children.Add(card);
        }
    }

    // ── Uninstall programs ───────────────────────────────
    private void BuildApps()
    {
        _appsScanBtn = ActionButton(_s["apps_scan"], "FilledButton");
        _appsScanBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        _appsScanBtn.Margin = new Thickness(0, 0, 0, 16);
        _appsScanBtn.Click += OnAppsScan;
        ContentHost.Children.Add(_appsScanBtn);
        _appsList = new StackPanel();
        ContentHost.Children.Add(_appsList);
    }

    private async void OnAppsScan(object sender, RoutedEventArgs e)
    {
        if (_appsScanBtn == null || _appsList == null) return;
        _appsScanBtn.Content = _s["uwp_scanning"]; _appsScanBtn.IsEnabled = false;
        _appsList.Children.Clear();
        var items = await InstalledApps.ScanAsync();
        _appsScanBtn.Content = _s["apps_scan"]; _appsScanBtn.IsEnabled = true;
        if (_currentSec != "apps" || _searchActive) return;
        if (items.Count == 0) { _appsList.Children.Add(NoteLabel(_s["apps_none"])); return; }
        _appsList.Children.Add(FoundLabel(_s["found"] + items.Count));
        foreach (var app in items)
        {
            var card = InfoCard();
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var sp = new StackPanel { Margin = new Thickness(16, 12, 8, 12) };
            sp.Children.Add(new TextBlock { Text = app.Name, FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = (Brush)FindResource("OnSurfaceBrush"), TextWrapping = TextWrapping.Wrap });
            if (app.Publisher.Length > 0)
                sp.Children.Add(new TextBlock { Text = app.Publisher, FontSize = 12, Foreground = (Brush)FindResource("OnSurfaceVariantBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            Grid.SetColumn(sp, 0); grid.Children.Add(sp);
            var btn = ActionButton(_s["apps_uninstall"], "DangerButton");
            btn.MinWidth = 112;
            btn.Margin = new Thickness(8, 12, 16, 12);
            btn.VerticalAlignment = VerticalAlignment.Center;
            btn.Click += async (_, _) =>
            {
                btn.Content = "..."; btn.IsEnabled = false;
                bool ok = await InstalledApps.UninstallAsync(app);
                btn.Content = ok ? _s["uwp_removed"] : _s["uwp_err"];
                btn.Background = (Brush)FindResource(ok ? "SuccessBrush" : "ErrorBrush");
                btn.Foreground = (Brush)FindResource(ok ? "OnSuccessBrush" : "OnErrorBrush");
                Log($"{app.Name}: {(ok ? _s["uwp_removed"] : _s["uwp_err"])}", ok);
            };
            Grid.SetColumn(btn, 1); grid.Children.Add(btn);
            card.Child = grid;
            _appsList.Children.Add(card);
        }
    }

    // Card with title + subtitle + an on/off Switch toggle.
    private Border TwoLineToggleCard(string title, string subtitle, bool on, Func<bool, Task> onToggle)
    {
        var card = InfoCard();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var sp = new StackPanel { Margin = new Thickness(16, 12, 8, 12) };
        sp.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = (Brush)FindResource("OnSurfaceBrush"), TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrEmpty(subtitle))
            sp.Children.Add(new TextBlock { Text = subtitle, FontSize = 12, Foreground = (Brush)FindResource("OnSurfaceVariantBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        Grid.SetColumn(sp, 0); grid.Children.Add(sp);
        var tg = new ToggleButton { Style = (Style)FindResource("Switch"), IsChecked = on, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 16, 0) };
        tg.Click += async (_, _) => { try { await onToggle(tg.IsChecked == true); } catch { /* ignore */ } };
        Grid.SetColumn(tg, 1); grid.Children.Add(tg);
        card.Child = grid;
        return card;
    }

    private TextBlock NoteLabel(string text) => new()
    {
        Text = text, Foreground = (Brush)FindResource("OnSurfaceVariantBrush"),
        FontSize = 14, Margin = new Thickness(0, 16, 0, 0),
    };

    private TextBlock FoundLabel(string text) => new()
    {
        Text = text, Foreground = (Brush)FindResource("OnSurfaceVariantBrush"),
        FontSize = 12, Margin = new Thickness(0, 0, 0, 8),
    };

    // ── Dashboard (health score + live monitoring + quick actions) ──
    private DispatcherTimer? _dashTimer;
    private TextBlock? _dashRam, _dashProc, _dashScore, _dashStatusBadge;
    private ProgressBar? _dashHealthBar;

    private void BuildDashboard()
    {
        // 1. System health summary
        var hero = InfoCard();
        hero.Margin = new Thickness(0, 4, 0, 16);
        var heroGrid = new Grid { Margin = new Thickness(24, 20, 24, 20) };
        heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _dashScore = new TextBlock
        {
            Text = "—",
            FontSize = 40,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("SuccessBrush"),
            MinWidth = 88,
            Margin = new Thickness(0, 0, 20, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(_dashScore, 0);
        heroGrid.Children.Add(_dashScore);

        var heroSp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        titleRow.Children.Add(new TextBlock
        {
            Text = _s["dash_health"],
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("OnSurfaceBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        });

        _dashStatusBadge = new TextBlock
        {
            Text = _s["dash_status_great"],
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            Foreground = (Brush)FindResource("SuccessBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
        };
        titleRow.Children.Add(_dashStatusBadge);
        heroSp.Children.Add(titleRow);

        _dashHealthBar = new ProgressBar
        {
            Value = 100,
            Maximum = 100,
            Height = 8,
            Margin = new Thickness(0, 4, 0, 0),
        };
        heroSp.Children.Add(_dashHealthBar);

        Grid.SetColumn(heroSp, 1);
        heroGrid.Children.Add(heroSp);
        hero.Child = heroGrid;
        ContentHost.Children.Add(hero);

        // 2. Metrics
        ContentHost.Children.Add(SectionHeader(_s["dash_metrics"]));

        var metricsPanel = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -8, 0) };

        _dashRam = AddMetricTile(metricsPanel, _s["dash_ram"], "—");
        _dashProc = AddMetricTile(metricsPanel, _s["dash_proc"], "—");
        AddMetricTile(metricsPanel, _s["dash_disk"], DiskFreeText());
        AddMetricTile(metricsPanel, _s["dash_uptime"], UptimeText());
        AddMetricTile(metricsPanel, _s["dash_applied"], AppliedCount().ToString());
        string osName = Environment.OSVersion.Version.Major >= 10
            ? (Environment.OSVersion.Version.Build >= 22000 ? "Windows 11" : "Windows 10")
            : "Windows";
        AddMetricTile(metricsPanel, _s["pc_system"], $"{osName} x64");

        ContentHost.Children.Add(metricsPanel);

        // 3. Quick actions
        ContentHost.Children.Add(SectionHeader(_s["dash_quick"], 8));

        var qaCs2 = ActionButton(_s["qa_cs2"], "FilledButton");
        qaCs2.HorizontalAlignment = HorizontalAlignment.Stretch;
        qaCs2.Margin = new Thickness(0, 0, 0, 8);
        qaCs2.Click += async (_, _) =>
        {
            if (Presets.Sets.TryGetValue("cs2_esports", out var ids))
            {
                var tw = _data.Values.SelectMany(x => x).Where(t => ids.Contains(t.Id)).ToList();
                await ApplyBulk(tw, _s["preset_applied"]);
            }
        };
        ContentHost.Children.Add(qaCs2);

        var qaGrid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -8, 0) };

        var qaShaders = ActionButton(_s["qa_shaders"], "TonalButton");
        qaShaders.ToolTip = "DirectX, NVIDIA, AMD";
        qaShaders.Margin = new Thickness(0, 0, 8, 8);
        qaShaders.Click += async (_, _) =>
        {
            Log(_s["qa_shaders"], null);
            string cmd = @"cmd /c ""del /q /f /s %LocalAppData%\D3DSCache\* 2>nul & del /q /f /s %LocalAppData%\NVIDIA\DXCache\* 2>nul & del /q /f /s %LocalAppData%\NVIDIA\GLCache\* 2>nul & del /q /f /s %AppData%\NVIDIA\ComputeCache\* 2>nul & del /q /f /s %LocalAppData%\NV_Cache\* 2>nul & del /q /f /s %LocalAppData%\AMD\DxCache\* 2>nul & del /q /f /s %LocalAppData%\AMD\GLCache\* 2>nul & del /q /f /s %LocalAppData%\AMD\DxcCache\* 2>nul & echo OK""";
            var (ok, _) = await Task.Run(() => CommandRunner.Run(cmd));
            Log(_s["shaders_cleared"], ok);
        };
        qaGrid.Children.Add(qaShaders);

        var qa1 = ActionButton(_s["qa_minimal"], "TonalButton");
        qa1.Margin = new Thickness(0, 0, 8, 8);
        qa1.Click += async (_, _) =>
        {
            var tw = _data.Values.SelectMany(x => x).Where(t => Presets.Sets["minimal"].Contains(t.Id)).ToList();
            await ApplyBulk(tw, _s["preset_applied"]);
        };
        qaGrid.Children.Add(qa1);

        var qa2 = ActionButton(_s["qa_restore"], "TonalButton");
        qa2.Margin = new Thickness(0, 0, 8, 8);
        qa2.Click += async (_, _) =>
        {
            Log(_s["restore_creating"], null);
            bool ok = await SystemRestore.CreateAsync();
            Log(ok ? _s["restore_done"] : _s["restore_fail"], ok);
        };
        qaGrid.Children.Add(qa2);

        var qa3 = ActionButton(_s["qa_clean"], "TonalButton");
        qa3.Margin = new Thickness(0, 0, 8, 8);
        qa3.Click += async (_, _) =>
        {
            Log(_s["qa_clean"], null);
            var (ok, _) = await Task.Run(() => CommandRunner.Run(@"cmd /c ""del /q /f /s %TEMP%\* 2>nul"""));
            Log(_s["qa_clean"], ok);
        };
        qaGrid.Children.Add(qa3);

        var qa4 = ActionButton(_s["qa_dns"], "TonalButton");
        qa4.Margin = new Thickness(0, 0, 8, 8);
        qa4.Click += async (_, _) =>
        {
            Log(_s["qa_dns"], null);
            var (ok, _) = await Task.Run(() => CommandRunner.Run("ipconfig /flushdns"));
            Log(_s["qa_dns"], ok);
        };
        qaGrid.Children.Add(qa4);

        var qa5 = ActionButton(_s["qa_recycle"], "TonalButton");
        qa5.Margin = new Thickness(0, 0, 8, 8);
        qa5.Click += async (_, _) =>
        {
            Log(_s["qa_recycle"], null);
            var (ok, _) = await Task.Run(() => CommandRunner.Run(@"PowerShell -Command ""Clear-RecycleBin -Force -EA SilentlyContinue"""));
            Log(_s["qa_recycle"], ok);
        };
        qaGrid.Children.Add(qa5);

        ContentHost.Children.Add(qaGrid);

        UpdateDashLive();
        _dashTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _dashTimer.Tick += (_, _) => UpdateDashLive();
        _dashTimer.Start();
    }

    private TextBlock AddMetricTile(Panel parent, string title, string initialVal)
    {
        var card = new Border { Style = (Style)FindResource("MetricCardBorder") };
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title, FontSize = 12, Foreground = (Brush)FindResource("OnSurfaceVariantBrush") });

        var valTb = new TextBlock
        {
            Text = initialVal,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("OnSurfaceBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 4, 0, 0),
        };
        sp.Children.Add(valTb);
        card.Child = sp;
        parent.Children.Add(card);
        return valTb;
    }

    private void UpdateDashLive()
    {
        var (load, _, _) = Native.Memory();
        int proc = Process.GetProcesses().Length;
        int disk = DiskFreePercent();
        if (_dashRam != null) _dashRam.Text = load + " %";
        if (_dashProc != null) _dashProc.Text = proc.ToString();
        if (_dashScore != null)
        {
            int score = ComputeScore(load, disk, proc);
            var col = score >= 75 ? (Brush)FindResource("SuccessBrush")
                : score >= 50 ? (Brush)FindResource("PrimaryBrush") : (Brush)FindResource("ErrorBrush");
            _dashScore.Text = score.ToString();
            _dashScore.Foreground = col;
            if (_dashHealthBar != null)
            {
                _dashHealthBar.Value = score;
                _dashHealthBar.Foreground = col;
            }
            if (_dashStatusBadge != null)
            {
                _dashStatusBadge.Text = score >= 75 ? _s["dash_status_great"]
                    : score >= 50 ? _s["dash_status_good"] : _s["dash_status_warn"];
                _dashStatusBadge.Foreground = col;
            }
        }
    }

    private static int ComputeScore(int ramLoad, int diskFree, int proc)
    {
        int s = 100;
        if (ramLoad > 85) s -= 15; else if (ramLoad > 70) s -= 8;
        if (diskFree < 10) s -= 15; else if (diskFree < 20) s -= 8;
        if (proc > 250) s -= 10; else if (proc > 180) s -= 5;
        return Math.Clamp(s, 0, 100);
    }

    private static int DiskFreePercent()
    {
        try { var d = new DriveInfo("C"); return (int)(d.AvailableFreeSpace * 100.0 / d.TotalSize); }
        catch { return 100; }
    }

    private string DiskFreeText()
    {
        try
        {
            var d = new DriveInfo("C");
            string unit = _lang == "en" ? "GB" : "ГБ";
            return $"{DiskFreePercent()}% ({d.AvailableFreeSpace / 1073741824.0:0.0} {unit})";
        }
        catch { return "—"; }
    }

    private static string UptimeText()
    {
        var u = TimeSpan.FromMilliseconds(Environment.TickCount64);
        return $"{u.Days}d {u.Hours}h {u.Minutes}m";
    }

    private int AppliedCount() => _settings.Tweaks.Count(kv => kv.Value);

    // ── CPU Benchmark ────────────────────────────────────
    private Button? _benchBtn;
    private StackPanel? _benchResult;

    private void BuildBenchmark()
    {
        ContentHost.Children.Add(new TextBlock
        {
            Text = _s["bench_desc"], FontSize = 14, Foreground = (Brush)FindResource("OnSurfaceVariantBrush"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 16),
        });
        _benchBtn = ActionButton(_s["bench_run"], "FilledButton");
        _benchBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        _benchBtn.Margin = new Thickness(0, 0, 0, 16);
        _benchBtn.Click += OnRunBenchmark;
        ContentHost.Children.Add(_benchBtn);
        _benchResult = new StackPanel();
        ContentHost.Children.Add(_benchResult);
    }

    private async void OnRunBenchmark(object sender, RoutedEventArgs e)
    {
        if (_benchBtn == null || _benchResult == null) return;
        _benchBtn.Content = _s["bench_running"]; _benchBtn.IsEnabled = false;
        _benchResult.Children.Clear();
        var (single, multi) = await Benchmark.RunAsync();
        _benchBtn.Content = _s["bench_run"]; _benchBtn.IsEnabled = true;
        if (_currentSec != "benchmark") return;
        _benchResult.Children.Add(BenchCard(_s["bench_single"], single));
        _benchResult.Children.Add(BenchCard(_s["bench_multi"], multi));
    }

    private Border BenchCard(string label, long score)
    {
        var card = InfoCard();
        var sp = new StackPanel { Margin = new Thickness(16, 16, 16, 16), HorizontalAlignment = HorizontalAlignment.Center };
        sp.Children.Add(new TextBlock { Text = score.ToString(), FontSize = 36, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("PrimaryBrush"), HorizontalAlignment = HorizontalAlignment.Center });
        sp.Children.Add(new TextBlock { Text = label + " · " + _s["bench_score"], FontSize = 12, Foreground = (Brush)FindResource("OnSurfaceVariantBrush"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
        card.Child = sp;
        return card;
    }

    // ── Shared UI factories ──────────────────────────────
    private Border InfoCard() => new()
    {
        Style = (Style)FindResource("CardBorder"),
        Margin = new Thickness(0, 0, 0, 8),
    };

    private TextBlock SectionHeader(string text, double topMargin = 0) => new()
    {
        Text = text,
        FontWeight = FontWeights.SemiBold,
        FontSize = 14,
        Foreground = (Brush)FindResource("OnSurfaceBrush"),
        Margin = new Thickness(0, topMargin, 0, 8),
    };

    private static WrapPanel CenteredWrap() => new()
    {
        Orientation = Orientation.Horizontal,
        HorizontalAlignment = HorizontalAlignment.Center,
    };

    private Button ActionButton(string text, string styleKey = "FilledButton")
        => new()
        {
            Content = text,
            Style = (Style)FindResource(styleKey),
        };

    // ── Admin state ──────────────────────────────────────
    private void UpdateAdmin()
    {
        bool admin = Settings.IsAdministrator();
        AdminDot.Text = admin ? _s["admin_ok"] : _s["admin_no"];
        AdminDot.Foreground = admin ? (Brush)FindResource("SuccessBrush") : (Brush)FindResource("ErrorBrush");

        if (!admin) Log(_s["no_admin"], false);
    }

    // ── Reboot recommendation button ─────────────────────
    private void OnRebootClick(object sender, RoutedEventArgs e) => PromptReboot();

    private DispatcherTimer? _toastTimer;

    private void ShowToast(string msg)
    {
        if (ToastNotification == null || ToastText == null) return;
        ToastText.Text = msg;

        var slideIn = new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(200))
        {
            EasingFunction = new MaterialEasing(),
        };
        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new MaterialEasing(),
        };
        ToastTranslate.BeginAnimation(TranslateTransform.YProperty, slideIn);
        ToastNotification.BeginAnimation(OpacityProperty, fadeIn);

        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2400) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(200))
            {
                EasingFunction = new MaterialEasing(),
            };
            var slideOut = new DoubleAnimation(0, 8, TimeSpan.FromMilliseconds(200))
            {
                EasingFunction = new MaterialEasing(),
            };
            ToastNotification.BeginAnimation(OpacityProperty, fadeOut);
            ToastTranslate.BeginAnimation(TranslateTransform.YProperty, slideOut);
        };
        _toastTimer.Start();
    }

    // ── Log panel ────────────────────────────────────────
    private void Log(string msg, bool? ok)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => Log(msg, ok));
            return;
        }
        string ts = DateTime.Now.ToString("HH:mm:ss");
        string line = ok == true ? $"[{ts}] [OK] {msg}"
            : ok == false ? $"[{ts}] [ERROR] {msg}"
            : $"[{ts}] {msg}";
        LogBox.AppendText(line + "\n");
        LogBox.ScrollToEnd();
        if (ok != null) ShowToast(msg);
    }

    private static string ShortOut(string outp)
    {
        outp = outp.Replace("\r", " ").Replace("\n", " ").Trim();
        return outp.Length > 80 ? outp[..80] : outp;
    }

    private void OnClearLog(object sender, RoutedEventArgs e) => LogBox.Clear();

    private void OnCloseLog(object sender, RoutedEventArgs e)
        => LogPanel.Visibility = Visibility.Collapsed;

    private void OnToggleLog(object sender, RoutedEventArgs e)
        => LogPanel.Visibility = LogPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed : Visibility.Visible;

    // Bottom bar: restart Explorer so Explorer/taskbar tweaks take effect immediately.
    private async void OnRestartExplorer(object sender, RoutedEventArgs e)
    {
        _explorerDirty = true;
        await RestartExplorerIfDirty();
    }

    private void OnOpenAbout(object sender, RoutedEventArgs e) => ShowSection("about");

    // ── Language switch ──────────────────────────────────
    private void OnToggleLang(object sender, RoutedEventArgs e)
    {
        _lang = _lang == "ru" ? "en" : "ru";
        _settings.Lang = _lang;
        _settings.Save();

        _s = Strings.Get(_lang);
        _data = TweakData.Build(_lang, _settings);
        ApplyTexts();
        BuildNav();
        ShowSection(_currentSec);
        UpdateAdmin();
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* ignore */ }
    }
}
