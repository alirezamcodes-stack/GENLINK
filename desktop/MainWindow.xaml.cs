using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace Warfynx;

record Preferences(
    string Nick, string Server, string Game, string Ini,
    bool Fa, bool Auto, bool Relay, string Port,
    bool Dedicated = false, bool Windowed = false, bool AutoUpdate = true,
    string Theme = "ember", bool Quickstart = true, bool Sound = true, bool WizardDone = false, bool Snow = true);

record Player(int Slot, string Name, string IP, string Path, string Build, int Ping, int Jitter, int Loss, string Faction = "");
record Snapshot(string State = "", string Detail = "", string Invite = "", string IP = "", int Slot = 0, bool Locked = false, Player[]? Players = null, ulong Sent = 0, ulong Received = 0, ulong Dropped = 0);

public partial class MainWindow : Window
{
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GENLINK");
    static readonly string LegacyFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WARFYNX LAN");
    static readonly string PrefFile = Path.Combine(Folder, "settings.json");
    const string DefaultHubDomain = "genlink-hub.onrender.com";

    static readonly Brush Emerald = BrushOf(52, 211, 153);
    static readonly Brush EmeraldBg = BrushOf(16, 42, 36);
    static readonly Brush EmeraldBorder = BrushOf(30, 82, 69);
    static readonly Brush Amber = BrushOf(251, 191, 36);
    static readonly Brush AmberBg = BrushOf(44, 32, 20);
    static readonly Brush AmberBorder = BrushOf(92, 64, 32);
    static readonly Brush Sky = BrushOf(96, 165, 250);
    static readonly Brush SkyBg = BrushOf(20, 35, 56);
    static readonly Brush SkyBorder = BrushOf(38, 66, 104);
    static readonly Brush Teal = BrushOf(125, 211, 252);
    static readonly Brush TealBg = BrushOf(22, 38, 52);
    static readonly Brush Rose = BrushOf(248, 113, 113);
    static readonly Brush RoseBg = BrushOf(48, 24, 31);
    static readonly Brush RoseBorder = BrushOf(96, 42, 56);
    static readonly Brush TextMain = BrushOf(244, 247, 252);
    static readonly Brush Dim = BrushOf(150, 163, 189);
    static readonly Brush Muted = BrushOf(101, 115, 141);
    static readonly Brush BarOff = BrushOf(36, 46, 66);
    static readonly Brush RowBg = BrushOf(18, 24, 36);
    static readonly Brush RowBorder = BrushOf(30, 40, 58);
    static readonly Brush SlotBg = BrushOf(24, 32, 48);
    static readonly Brush SlotBorder = BrushOf(42, 54, 78);
    static readonly Brush StepIdleBg = BrushOf(18, 24, 36);
    static readonly Brush StepIdleBorder = BrushOf(36, 46, 68);
    static readonly Brush StatusIdleBg = BrushOf(17, 23, 36);
    static readonly Brush StatusIdleBorder = BrushOf(34, 44, 64);
    static readonly FontFamily Mono = new("Cascadia Code, Consolas, Courier New");

    static SolidColorBrush BrushOf(byte r, byte g, byte b) { var br = new SolidColorBrush(Color.FromRgb(r, g, b)); br.Freeze(); return br; }
    static SolidColorBrush BrushOf(Color c) { var br = new SolidColorBrush(c); br.Freeze(); return br; }

    FactionTheme ActiveTheme => Themes.Get(themeId);
    Brush AccentPrimary => BrushOf(ActiveTheme.Primary);
    Brush AccentLight => BrushOf(ActiveTheme.Light);
    Brush AccentSoftBg => BrushOf(ActiveTheme.SoftBg);
    Brush AccentPanelBorder => BrushOf(ActiveTheme.PanelBorder);

    enum StageState { Pending, Active, Done, Warn, Failed }
    sealed class StageItem(string en, string fa)
    {
        public string En = en, Fa = fa, DetailEn = "", DetailFa = "";
        public StageState State = StageState.Pending;
    }

    bool fa, creating = true, stopping, lastHome, scanned, preflightBusy, connectFailed, wizardDone, snowEnabled = true;
    readonly DispatcherTimer snowTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    sealed class Flake { public required Ellipse Dot; public double X, Y, Speed, Phase, Drift, Size; }
    readonly List<Flake> snowFlakes = [];
    double snowTick;
    bool wasActive, wasOnline, pulseActive, vpnNoteDismissed;
    int lastPlayerCount, settingsTab;
    string themeId = "ember";
    string server = "", roomDomain = "", invitation = "", ipApplied = "", notice = "", gameNote = "", vpnNote = "", connectErr = "", autoFixMode = "";
    int connectPct;
    DateTime? sessionStartUtc;
    readonly DispatcherTimer sessionTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    readonly StageItem[] stages = [
        new("Clean up leftover processes", "پاکسازی پردازش‌ها و نشست‌های بازمانده"),
        new("Check GENLINK LAN adapter & IP subnet", "بررسی کارت شبکه مجازی و تداخل IP"),
        new("Verify internet & tunnel components", "بررسی اتصال اینترنت و اجزای تانل"),
        new("Open private tunnel & room", "ساخت تانل امن و اتاق خصوصی"),
        new("Assign virtual IPv4 & LAN routes", "دریافت آدرس مجازی و مسیر بازی"),
        new("Room online — ready for Zero Hour", "اتصال کامل و آماده ورود به بازی")
    ];

    CancellationTokenSource? preflightCts, updateCts, lobbyCts;
    UdpClient? lobbyResponder;
    string lobbyBoundIp = "";
    bool lobbyTesting;
    ReleaseInfo? pendingUpdate;
    RepoInfo? cachedRepoInfo;
    bool updateDownloading, updateChecking, repoFetching;
    Inspection inspection = new("", "", false);
    Snapshot current = new();
    Process? engine;
    int revision;
    string L(string en, string persian) => fa ? persian : en;

    public MainWindow()
    {
        InitializeComponent();
        Preferences? p = null;
        try
        {
            var src = File.Exists(PrefFile) ? PrefFile : Path.Combine(LegacyFolder, "settings.json");
            if (File.Exists(src)) p = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(src));
        }
        catch { }

        fa = p?.Fa ?? false;
        snowEnabled = p?.Snow ?? true;
        themeId = Themes.Normalize(p?.Theme);
        wizardDone = p?.WizardDone ?? false;
        Nickname.Text = p?.Nick ?? Environment.UserName;
        server = p?.Server ?? "";
        Endpoint.Text = server;
        Auto.IsChecked = p?.Auto ?? true;
        AutoUpdateOpt.IsChecked = p?.AutoUpdate ?? true;
        SoundOpt.IsChecked = p?.Sound ?? true;
        QuickstartOpt.IsChecked = p?.Quickstart ?? true;
        Relay.IsChecked = p?.Relay ?? false;
        Dedicated.IsChecked = p?.Dedicated ?? false;
        var win = p?.Windowed ?? false;
        WindowedQuick.IsChecked = win;
        WindowedOpt.IsChecked = win;
        Port.Text = p?.Port ?? "";
        Exe.Text = p?.Game ?? "";
        Ini.Text = p?.Ini ?? "";
        HeaderVerText.Text = Updater.CurrentVersionText;
        AboutMetaLine.Text = $"{Updater.CurrentVersionText}  ·  MIT License";

        ApplyTheme(themeId, save: false);
        InitSnow();
        SelectSettingsTabIndex(0, animate: false);
        SyncAltMouseCheck();
        Translate();

        sessionTimer.Tick += (_, _) =>
        {
            if (sessionStartUtc.HasValue && current.State == "Online")
            {
                var elapsed = DateTime.UtcNow - sessionStartUtc.Value;
                SessionTimerText.Text = elapsed.TotalHours >= 1
                    ? elapsed.ToString(@"hh\:mm\:ss")
                    : elapsed.ToString(@"mm\:ss");
                SessionTimerText.Visibility = Visibility.Visible;
            }
            else
            {
                SessionTimerText.Visibility = Visibility.Collapsed;
            }
        };

        Loaded += async (_, _) =>
        {
            UiFx.StartBreathing(EmptyGlowRing, 0.14, 0.32, 3.6);
            if (!File.Exists(Exe.Text) || !File.Exists(Ini.Text)) await Find(false);
            else await Scan();

            // Show short 2-step first-run wizard ONLY when game or Options.ini is missing on first launch
            if (!wizardDone && (!File.Exists(Exe.Text) || !File.Exists(Ini.Text)))
            {
                OpenWizard(1);
            }
            else if (!wizardDone)
            {
                wizardDone = true;
                Save();
            }

            if (AutoUpdateOpt.IsChecked == true)
            {
                await Task.Delay(2200);
                await RunUpdateCheckAsync(false);
            }
        };
    }

    void MinClick(object o, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void MaxClick(object o, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void CloseClick(object o, RoutedEventArgs e) => Close();
    void WindowStateChanged(object? o, EventArgs e)
    {
        var max = WindowState == WindowState.Maximized;
        RootFrame.Margin = max ? new Thickness(7) : new Thickness(0);
        RootFrame.BorderThickness = max ? new Thickness(0) : new Thickness(1);
        MaxIcon.Data = Geometry.Parse(max ? "M2.5,0.5 L9.5,0.5 L9.5,7.5 M0.5,2.5 L7.5,2.5 L7.5,9.5 L0.5,9.5 Z" : "M1,1 L9,1 L9,9 L1,9 Z");
    }

    void Save()
    {
        if (creating) server = Endpoint.Text.Trim();
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(PrefFile, JsonSerializer.Serialize(new Preferences(
                Nickname.Text, server, Exe.Text, Ini.Text,
                fa, Auto.IsChecked == true, Relay.IsChecked == true, Port.Text,
                Dedicated.IsChecked == true, WindowedOpt.IsChecked == true, AutoUpdateOpt.IsChecked == true,
                themeId, QuickstartOpt.IsChecked == true, SoundOpt.IsChecked == true, wizardDone, snowEnabled)));
        }
        catch (Exception e) { ShowNote(e.Message); }
    }

    void ApplyTheme(string? id, bool save = true)
    {
        themeId = Themes.Normalize(id);
        Themes.Apply(themeId);
        var t = ActiveTheme;
        ThemeQuickText.Text = t.Tag;
        HighlightThemeCards();
        UpdateMode();
        SelectSettingsTabIndex(settingsTab, animate: false);
        Render(current);
        if (save) Save();
    }

    void HighlightThemeCards()
    {
        var cards = new (Button Btn, string Id)[]
        {
            (ThemeCardEmber, "ember"), (ThemeCardUsa, "usa"), (ThemeCardChina, "china"), (ThemeCardGla, "gla"),
            (WizThemeEmber, "ember"), (WizThemeUsa, "usa"), (WizThemeChina, "china"), (WizThemeGla, "gla")
        };
        foreach (var (btn, id) in cards)
        {
            if (btn == null) continue;
            var th = Themes.Get(id);
            var sel = id == themeId;
            btn.Background = sel ? BrushOf(th.SoftBg) : BrushOf(17, 23, 36);
            btn.BorderBrush = sel ? BrushOf(th.Primary) : BrushOf(34, 45, 67);
            btn.BorderThickness = new Thickness(sel ? 1.5 : 1);
        }
    }

    void PickTheme(object o, RoutedEventArgs e)
    {
        if (o is FrameworkElement { Tag: string id }) ApplyTheme(id, save: true);
    }

    void OpenThemeSettings(object o, RoutedEventArgs e)
    {
        SelectSettingsTabIndex(2, animate: false);
        UiFx.ShowModal(SettingsPane, SettingsCard);
    }

    void SelectSettingsTab(object o, RoutedEventArgs e)
    {
        int idx = o == TabNetBtn ? 1 : o == TabThemeBtn ? 2 : 0;
        SelectSettingsTabIndex(idx, animate: true);
    }

    void SelectSettingsTabIndex(int idx, bool animate)
    {
        settingsTab = idx;
        var tabs = new (Button Btn, TextBlock Txt, StackPanel Panel)[]
        {
            (TabGameBtn, TabGameTxt, SettingsTabGame),
            (TabNetBtn, TabNetTxt, SettingsTabNet),
            (TabThemeBtn, TabThemeTxt, SettingsTabTheme)
        };
        for (int i = 0; i < tabs.Length; i++)
        {
            bool active = i == idx;
            tabs[i].Btn.Background = active ? AccentSoftBg : Brushes.Transparent;
            tabs[i].Txt.Foreground = active ? AccentLight : Dim;
            if (active)
            {
                if (animate) UiFx.Reveal(tabs[i].Panel, 6, 175);
                else tabs[i].Panel.Visibility = Visibility.Visible;
            }
            else tabs[i].Panel.Visibility = Visibility.Collapsed;
        }
        HighlightThemeCards();
    }

    void SyncAltMouseCheck()
    {
        try
        {
            var v = Game.ReadOption(Ini.Text, "UseAlternateMouse");
            AltMouseOpt.IsChecked = v.Equals("yes", StringComparison.OrdinalIgnoreCase) || v == "1";
        }
        catch { AltMouseOpt.IsChecked = false; }
    }

    void Translate()
    {
        FlowDirection = fa ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        LocaleText.Text = fa ? "English" : "فارسی";
        void Walk(DependencyObject d)
        {
            if (d is FrameworkElement { Tag: string tag } f && tag.Contains('|'))
            {
                var t = tag.Split('|')[fa ? 1 : 0];
                if (f is TextBlock b) b.Text = t;
                else if (f is ContentControl c) c.Content = t;
            }
            foreach (var child in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>().ToList()) Walk(child);
        }
        Walk(this);
        UpdateMode();
        WindowedQuick.ToolTip = L(
            "Launches Zero Hour with -win so Alt+Tab does not freeze the game or drop LAN matches. Press Insert in GenTool → Window Position: FULL for borderless fullscreen.",
            "بازی را با -win اجرا می‌کند تا هنگام Alt+Tab اتصال داخل بازی قطع نشود. در GenTool با کلید Insert و گزینه‌ی Window Position: FULL می‌توانید تمام‌صفحه‌ی بدون کادر بگیرید.");
        Header.Children.Clear(); Header.ColumnDefinitions.Clear();
        LayoutHeader(Header, [L("Player", "بازیکن"), L("Virtual IP", "آدرس مجازی"), L("Path", "مسیر"), L("Signal", "پینگ"), L("Jitter", "نوسان"), L("Loss", "افت"), ""]);
        RenderConnectPane();
        RefreshUpdateLabels();
        RefreshWizardStatus();
        Render(current);
    }

    void ToggleLanguage(object o, RoutedEventArgs e) { fa = !fa; Translate(); Save(); }

    void InitSnow()
    {
        if (SnowCanvas == null) return;
        snowFlakes.Clear();
        SnowCanvas.Children.Clear();
        var rng = new Random(20261225);
        var snowBrush = BrushOf(226, 240, 255);
        for (int i = 0; i < 22; i++)
        {
            var sz = 2.0 + rng.NextDouble() * 2.6;
            var dot = new Ellipse
            {
                Width = sz, Height = sz, Fill = snowBrush,
                Opacity = 0.14 + rng.NextDouble() * 0.24,
                IsHitTestVisible = false
            };
            var f = new Flake
            {
                Dot = dot,
                X = rng.NextDouble() * 1120,
                Y = rng.NextDouble() * 720,
                Speed = 0.45 + rng.NextDouble() * 0.85,
                Phase = rng.NextDouble() * Math.PI * 2,
                Drift = 0.22 + rng.NextDouble() * 0.45,
                Size = sz
            };
            Canvas.SetLeft(dot, f.X);
            Canvas.SetTop(dot, f.Y);
            SnowCanvas.Children.Add(dot);
            snowFlakes.Add(f);
        }
        snowTimer.Tick += (_, _) =>
        {
            if (!snowEnabled || WindowState == WindowState.Minimized || !IsVisible) return;
            double w = SnowCanvas.ActualWidth > 100 ? SnowCanvas.ActualWidth : 1080;
            double h = SnowCanvas.ActualHeight > 100 ? SnowCanvas.ActualHeight : 690;
            snowTick += 0.035;
            foreach (var f in snowFlakes)
            {
                f.Y += f.Speed;
                f.X += Math.Sin(snowTick + f.Phase) * f.Drift;
                if (f.Y > h + 6) { f.Y = -6; f.X = (f.X + w * 0.37) % w; }
                if (f.X < -6) f.X = w + 4;
                else if (f.X > w + 6) f.X = -4;
                Canvas.SetLeft(f.Dot, f.X);
                Canvas.SetTop(f.Dot, f.Y);
            }
        };
        ApplySnowVisual();
    }

    void ApplySnowVisual()
    {
        if (SnowCanvas != null) SnowCanvas.Visibility = snowEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (SnowIcon != null) SnowIcon.Foreground = snowEnabled ? BrushOf(147, 197, 253) : Muted;
        if (SnowToggleBtn != null) SnowToggleBtn.ToolTip = L(snowEnabled ? "Winter snow: ON" : "Winter snow: OFF", snowEnabled ? "برف زمستانی: روشن" : "برف زمستانی: خاموش");
        if (snowEnabled) snowTimer.Start(); else snowTimer.Stop();
    }

    void ToggleSnow(object o, RoutedEventArgs e) { snowEnabled = !snowEnabled; ApplySnowVisual(); Save(); }

    void Mode(object o, RoutedEventArgs e)
    {
        if (creating == (o == Create)) return;
        if (creating) server = Endpoint.Text.Trim(); else invitation = Endpoint.Text.Trim();
        creating = o == Create;
        Endpoint.Text = creating ? server : invitation;
        UpdateMode();
        UiFx.Reveal(creating ? (UIElement)HostBanner : EndpointPanel, 6, 170);
        ShowNote("");
    }

    void UpdateMode()
    {
        Create.Background = creating ? AccentSoftBg : Brushes.Transparent;
        Join.Background = !creating ? AccentSoftBg : Brushes.Transparent;
        CreateTabText.Foreground = creating ? AccentLight : Dim;
        JoinTabText.Foreground = !creating ? AccentLight : Dim;
        CreateIcon.Stroke = creating ? AccentPrimary : Dim;
        JoinIcon.Stroke = !creating ? AccentPrimary : Dim;

        bool home = creating && Dedicated.IsChecked != true;
        KeyPanel.Visibility = creating && !home ? Visibility.Visible : Visibility.Collapsed;
        EndpointLabel.Visibility = EndpointPanel.Visibility = home ? Visibility.Collapsed : Visibility.Visible;
        PasteButton.Visibility = !creating ? Visibility.Visible : Visibility.Collapsed;
        HostBanner.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
        EndpointLabel.Text = creating ? L("Server domain", "دامنهٔ سرور") : L("Invitation from host", "دعوت‌نامهٔ میزبان");
        ConnectText.Text = creating ? L("Create room", "ساخت اتاق") : L("Join room", "ورود به اتاق");
        ConnectIcon.Data = (Geometry)FindResource(creating ? "IconRadar" : "IconLink");
        Help.Text = home ? L("After the room opens, copy the short GL-XXXX-XXXX code and share it with friends.", "بعد از ساخت اتاق، کد کوتاه GL-XXXX-XXXX را کپی کن و برای دوستانت بفرست.") :
            creating ? L("Use the domain and host key from your VPS setup.", "دامنه و کلید میزبان را از تنظیمات سرور اختصاصی وارد کن.") :
            L("Paste the short GL-XXXX-XXXX code (or full GL1 / GL2 invite) from your host.", "کد کوتاه GL-XXXX-XXXX (یا دعوت‌نامه‌ی کامل GL1 / GL2) را از میزبان جایگذاری کن.");
    }

    static readonly double[] Cols = [1.0, 110, 102, 86, 56, 48, 28];
    void AddCols(Grid g)
    {
        foreach (var size in Cols)
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = size == 1 ? new GridLength(1, GridUnitType.Star) : new GridLength(size) });
    }
    void LayoutHeader(Grid row, string[] fields)
    {
        row.Height = 20;
        AddCols(row);
        for (int i = 0; i < fields.Length; i++)
        {
            var b = new TextBlock
            {
                Text = fields[i], FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Muted,
                TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(b, i); row.Children.Add(b);
        }
    }

    static StackPanel SignalBars(int ping)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 0, 7, 0) };
        int lit = ping < 0 ? 0 : ping < 70 ? 4 : ping < 130 ? 3 : ping < 200 ? 2 : 1;
        Brush col = ping < 0 ? BarOff : ping < 70 ? Emerald : ping < 150 ? Amber : Rose;
        int[] heights = [4, 7, 10, 13];
        for (int i = 0; i < 4; i++)
        {
            panel.Children.Add(new Border
            {
                Width = 3, Height = heights[i], CornerRadius = new CornerRadius(1.5),
                Background = i < lit ? col : BarOff, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 1.5, 0)
            });
        }
        return panel;
    }

    Border BuildPlayerRow(Player p)
    {
        var row = new Grid { Height = 48 };
        AddCols(row);

        // Column 0: Slot Badge + Player Name + Faction Crest + Host Tag
        var namePanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var slotBadge = new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(7),
            Background = p.Slot == 1 ? AccentSoftBg : SlotBg,
            BorderBrush = p.Slot == 1 ? AccentPrimary : SlotBorder,
            BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 9, 0),
            Child = new TextBlock
            {
                Text = p.Slot.ToString("00"), FontFamily = Mono, FontSize = 11, FontWeight = FontWeights.Bold,
                Foreground = p.Slot == 1 ? AccentLight : Dim, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight
            }
        };
        namePanel.Children.Add(slotBadge);
        namePanel.Children.Add(new TextBlock
        {
            Text = p.Name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = TextMain,
            TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 128, ToolTip = p.Name
        });

        // Faction Crest Badge (local slot always reflects active theme live; remote peers show their reported faction)
        var fId = p.Path == "Local" ? themeId : p.Faction;
        if (!string.IsNullOrWhiteSpace(fId))
        {
            var (tag, fText, fBg, fBd, fIcon) = Themes.BadgeFor(fId);
            var crestStack = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight, VerticalAlignment = VerticalAlignment.Center };
            crestStack.Children.Add(new System.Windows.Shapes.Path
            {
                Data = fIcon, Fill = fText, Width = 9, Height = 9, Stretch = Stretch.Uniform,
                Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center
            });
            crestStack.Children.Add(new TextBlock { Text = tag, FontFamily = Mono, FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = fText });
            namePanel.Children.Add(new Border
            {
                Background = fBg, BorderBrush = fBd, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5), Padding = new Thickness(5.5, 1.5, 5.5, 1.5),
                Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = crestStack
            });
        }

        if (p.Slot == 1)
        {
            namePanel.Children.Add(new Border
            {
                Background = AccentSoftBg, BorderBrush = AccentPanelBorder, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5), Padding = new Thickness(5.5, 1.5, 5.5, 1.5), Margin = new Thickness(5, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = L("HOST", "میزبان"), FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = AccentLight }
            });
        }
        Grid.SetColumn(namePanel, 0); row.Children.Add(namePanel);

        // Column 1: Virtual IP
        var ip = new TextBlock
        {
            Text = p.IP, FontSize = 12, FontFamily = Mono, Foreground = Dim, FlowDirection = FlowDirection.LeftToRight,
            HorizontalAlignment = HorizontalAlignment.Left, TextWrapping = TextWrapping.NoWrap, ToolTip = p.IP
        };
        Grid.SetColumn(ip, 1); row.Children.Add(ip);

        // Column 2: Path Pill
        var (label, fg, bg, bd) = p.Path switch
        {
            "Local" => (L("You", "شما"), Teal, TealBg, SkyBorder),
            "Direct" => (L("Direct", "مستقیم"), Emerald, EmeraldBg, EmeraldBorder),
            "Host relay" => (L("Host relay", "رله میزبان"), Amber, AmberBg, AmberBorder),
            "Relay" => (L("Relay", "رله"), Sky, SkyBg, SkyBorder),
            _ => (L("Connecting…", "در حال اتصال…"), Dim, StepIdleBg, StepIdleBorder)
        };
        var pillStack = new StackPanel { Orientation = Orientation.Horizontal };
        pillStack.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = fg, Margin = new Thickness(0, 0, 6, 0) });
        pillStack.Children.Add(new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = fg, TextWrapping = TextWrapping.NoWrap });
        var pill = new Border
        {
            Background = bg, BorderBrush = bd, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
            Padding = new Thickness(8, 3, 8, 3), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Child = pillStack
        };
        Grid.SetColumn(pill, 2); row.Children.Add(pill);

        // Column 3: Signal Bars + Ping
        string metric(int n, string unit = "") => n < 0 ? "—" : n + unit;
        var pingBrush = p.Ping < 0 ? Muted : p.Ping < 70 ? Emerald : p.Ping < 150 ? Amber : Rose;
        var sigPanel = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        if (p.Path != "Local") sigPanel.Children.Add(SignalBars(p.Ping));
        sigPanel.Children.Add(new TextBlock { Text = metric(p.Ping, " ms"), FontSize = 12, FontFamily = Mono, FontWeight = p.Ping >= 0 ? FontWeights.SemiBold : FontWeights.Normal, Foreground = pingBrush });
        Grid.SetColumn(sigPanel, 3); row.Children.Add(sigPanel);

        // Column 4 & 5: Jitter & Loss
        var jitter = new TextBlock { Text = metric(p.Jitter, " ms"), FontSize = 11.5, FontFamily = Mono, Foreground = Dim, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left };
        var loss = new TextBlock { Text = metric(p.Loss, "%"), FontSize = 11.5, FontFamily = Mono, Foreground = p.Loss > 5 ? Rose : Dim, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left };
        Grid.SetColumn(jitter, 4); row.Children.Add(jitter);
        Grid.SetColumn(loss, 5); row.Children.Add(loss);

        // Column 6: Kick action (Host only)
        if (current.Slot == 1 && p.Slot > 1)
        {
            Button kick = new()
            {
                Content = "✕", Padding = new Thickness(0), Width = 26, Height = 26, FontSize = 11.5,
                ToolTip = L("Remove player", "حذف بازیکن"), Foreground = Rose, Background = RoseBg, BorderBrush = RoseBorder
            };
            kick.Click += (_, _) =>
            {
                if (MessageBox.Show(this, L("Remove this player and lock the room to new invitations?", "بازیکن حذف و اتاق برای ورود جدید قفل شود؟"), "GENLINK", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                    try { engine?.StandardInput.WriteLine(p.Slot); } catch (IOException ex) { ShowNote(ex.Message); }
            };
            Grid.SetColumn(kick, 6); row.Children.Add(kick);
        }

        return new Border
        {
            Background = RowBg, BorderBrush = RowBorder, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11), Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(0, 3, 0, 3),
            Child = row
        };
    }

    static NetworkInterface? FindVirtualAdapter()
    {
        var all = NetworkInterface.GetAllNetworkInterfaces();
        return all.FirstOrDefault(n => n.Name == "GENLINK LAN") ?? all.FirstOrDefault(n => n.Name == "WARFYNX LAN");
    }

    static List<string> CompetingVpns()
    {
        var found = new List<string>();
        var known = new (string Pat, string Label)[] { ("radmin", "Radmin VPN"), ("hamachi", "Hamachi"), ("zerotier", "ZeroTier"), ("tailscale", "Tailscale"), ("minilan", "MiniLAN") };
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.Name == "GENLINK LAN" || nic.Name == "WARFYNX LAN") continue;
                var hasV4 = nic.GetIPProperties().UnicastAddresses.Any(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
                if (!hasV4) continue;
                var combined = (nic.Name + " " + nic.Description).ToLowerInvariant();
                var matched = false;
                foreach (var (pat, label) in known)
                {
                    if (combined.Contains(pat)) { if (!found.Contains(label)) found.Add(label); matched = true; }
                }
                if (!matched && combined.Contains("tap-windows"))
                {
                    if (!found.Contains(nic.Name)) found.Add(nic.Name);
                }
            }
        }
        catch { }
        return found;
    }

    void RefreshVpnNote()
    {
        if (vpnNoteDismissed) { vpnNote = ""; return; }
        var vpns = CompetingVpns();
        vpnNote = vpns.Count == 0 ? "" : L($"Other VPN active ({string.Join(", ", vpns)}): disable it or click Fix LAN visibility if lobbies stay empty.",
            $"VPN فعال دیگر شناسایی شد ({string.Join("، ", vpns)}): اگر لابی دیده نمی‌شود آن را خاموش کن یا «تنظیم شبکه بازی» را بزن.");
    }

    string LocalizeDetail(string s) => s switch
    {
        "Signaling interrupted — Direct peers stay online" => L(s, "سیگنالینگ لحظه‌ای قطع شد — اتصال مستقیم دوستان همچنان برقرار است"),
        "Cloudflare tunnel closed — direct peers stay online" => L(s, "تانل کلادفلر بسته شد — اتصال مستقیم دوستان فعلی همچنان برقرار است"),
        "Server has no TURN fallback" => L(s, "این سرور TURN پشتیبان ندارد"),
        _ => s
    };

    void ShowNote(string s, bool isError = false)
    {
        notice = LocalizeDetail(s);
        var parts = new[] { notice, gameNote, vpnNote }.Where(v => v.Length > 0).ToArray();
        var show = parts.Length > 0;
        var wasVisible = NoteBanner.Visibility == Visibility.Visible;
        Note.Text = string.Join("   •   ", parts);
        if (isError || notice.Contains("error", StringComparison.OrdinalIgnoreCase) || notice.Contains("failed", StringComparison.OrdinalIgnoreCase) || notice.Contains("denied", StringComparison.OrdinalIgnoreCase))
        {
            NoteBanner.Background = RoseBg; NoteBanner.BorderBrush = RoseBorder; Note.Foreground = Rose;
        }
        else
        {
            NoteBanner.Background = AmberBg; NoteBanner.BorderBrush = AmberBorder; Note.Foreground = BrushOf(255, 212, 162);
        }
        if (show && !wasVisible) UiFx.Reveal(NoteBanner, 6, 180);
        else if (!show) NoteBanner.Visibility = Visibility.Collapsed;
    }

    void DismissNote(object o, RoutedEventArgs e)
    {
        if (vpnNote != "") vpnNoteDismissed = true;
        notice = ""; gameNote = ""; vpnNote = "";
        NoteBanner.Visibility = Visibility.Collapsed;
    }

    static (string FileHash, string SerialHash) SplitBuild(string? b)
    {
        if (string.IsNullOrEmpty(b)) return ("", "");
        var idx = b.IndexOf(':');
        return idx < 0 ? (b, "") : (b[..idx], b[(idx + 1)..]);
    }
    string BuildTag() => inspection.Build == "" ? "" : inspection.SerialHash == "" ? inspection.Build : inspection.Build + ":" + inspection.SerialHash;

    void Render(Snapshot s)
    {
        current = s;
        var active = preflightBusy || engine != null || s.State == "Online";
        var online = active && s.State == "Online";

        if (active != wasActive)
        {
            wasActive = active;
            Form.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
            Session.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            UiFx.Reveal(active ? (UIElement)Session : Form, 8, 210);
        }
        else
        {
            Form.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
            Session.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        }

        // Session uptime timer & chime cues
        var players = s.Players ?? [];
        if (online && !wasOnline)
        {
            sessionStartUtc = DateTime.UtcNow;
            SessionTimerText.Text = "00:00";
            SessionTimerText.Visibility = Visibility.Visible;
            sessionTimer.Start();
            if (SoundOpt.IsChecked == true && engine != null) UiFx.PlayChime(true);
            lastPlayerCount = players.Length;
        }
        else if (!online && wasOnline)
        {
            sessionTimer.Stop();
            sessionStartUtc = null;
            SessionTimerText.Visibility = Visibility.Collapsed;
            lastPlayerCount = 0;
        }
        else if (online && players.Length > lastPlayerCount && lastPlayerCount > 0)
        {
            if (SoundOpt.IsChecked == true && engine != null) UiFx.PlayChime(false);
            lastPlayerCount = players.Length;
        }
        else if (online)
        {
            lastPlayerCount = players.Length;
        }
        wasOnline = online;

        StateText.Text = online ? L("Room Online", "متصل به اتاق") : !active ? (connectFailed ? L("Check failed", "خطای اتصال") : L("Standby", "آماده اتصال")) :
            s.State switch { "Checking" => L("Checking LAN…", "بررسی شبکه…"), "Hosting" => L("Opening tunnel…", "ساخت تانل…"), "Configuring" => L("Assigning IP…", "دریافت آدرس…"), "Reconnecting" => L("Reconnecting…", "اتصال مجدد…"), _ => L("Connecting…", "در حال اتصال…") };
        var stateBrush = online ? Emerald : active ? AccentPrimary : connectFailed ? Rose : Muted;
        Light.Fill = stateBrush;
        LightHalo.Fill = stateBrush;
        StatusPill.Background = online ? EmeraldBg : active ? AccentSoftBg : connectFailed ? RoseBg : StatusIdleBg;
        StatusPill.BorderBrush = online ? EmeraldBorder : active ? AccentPrimary : connectFailed ? RoseBorder : StatusIdleBorder;
        StateText.Foreground = online ? Emerald : active ? AccentLight : connectFailed ? Rose : Dim;

        // Breathing pulse animation on status light when online or connecting
        bool shouldPulse = online || active;
        if (shouldPulse && !pulseActive)
        {
            pulseActive = true;
            UiFx.StartPulse(LightHalo, LightHaloScale, online ? 2.2 : 1.3, 1.9);
        }
        else if (!shouldPulse && pulseActive)
        {
            pulseActive = false;
            UiFx.StopPulse(LightHalo, LightHaloScale, connectFailed ? 0.30 : 0.14);
        }

        Address.Text = online ? s.IP : "—";
        CopyIpButton.IsEnabled = online;
        SessionModeText.Text = lastHome ? L("Home Tunnel", "تانل محلی") :
            string.Equals(roomDomain, DefaultHubDomain, StringComparison.OrdinalIgnoreCase) ? L("Frankfurt Hub", "سرور فرانکفورت") :
            L("Dedicated VPS", "سرور اختصاصی");

        if (online && s.IP != "") StartLobbyResponder(s.IP);
        else if (!online) StopLobbyResponder();
        LobbyTestBtn.Visibility = (online && players.Length >= 2) ? Visibility.Visible : Visibility.Collapsed;

        var ticket = !online || string.IsNullOrEmpty(s.Invite) ? "" : FormatInviteTicket(s.Invite, lastHome, roomDomain);
        bool isShort = ticket.StartsWith("GL-", StringComparison.Ordinal) && ticket.Length <= 14;
        Share.FontSize = isShort ? 19 : 11.5;
        Share.Height = isShort ? 48 : 96;
        Share.HorizontalContentAlignment = isShort ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        Share.VerticalContentAlignment = isShort ? VerticalAlignment.Center : VerticalAlignment.Top;
        if (Share.Text != ticket) Share.Text = ticket;
        Copy.IsEnabled = online && !s.Locked;
        ShareHint.Text = !online ? L("Running pre-flight checks and opening your private tunnel…", "در حال اجرای بررسی‌های پیش‌نیاز و ساخت تانل خصوصی…") :
            s.Locked ? L("Room locked to new players.", "ورود بازیکن جدید بسته است.") :
            L("Share privately with friends. Send any room password separately.", "دعوت‌نامه را خصوصی بفرست و اگر رمز گذاشتی جدا ارسال کن.");

        Count.Text = players.Length + " / 8";
        var showConnect = preflightBusy || (engine != null && !online) || connectFailed;
        HeaderBar.Visibility = (!showConnect && players.Length > 0) ? Visibility.Visible : Visibility.Collapsed;
        ConnectPane.Visibility = showConnect ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = (players.Length == 0 && !showConnect) ? Visibility.Visible : Visibility.Collapsed;
        ResiliencePill.Visibility = online ? Visibility.Visible : Visibility.Collapsed;
        Rows.Children.Clear();
        if (!showConnect) foreach (var p in players) Rows.Children.Add(BuildPlayerRow(p));
        if (showConnect) RenderConnectPane();

        TrafficPill.Visibility = online ? Visibility.Visible : Visibility.Collapsed;
        Traffic.Text = online ? $"TX {s.Sent}   ·   RX {s.Received}   ·   DROP {s.Dropped}" : "";

        Launch.IsEnabled = File.Exists(Exe.Text);
        LocateGameBtn.Visibility = Launch.IsEnabled ? Visibility.Collapsed : Visibility.Visible;

        if (online && ipApplied != s.IP && Auto.IsChecked == true && (gameNote == "" || !Game.Running) && engine != null) ConfigureIP(s.IP);

        var mismatch = players.Any(p => { var (fh, _) = SplitBuild(p.Build); return fh != "" && inspection.Build != "" && fh != inspection.Build; });
        var serialDupe = online && inspection.SerialHash != "" && players.Any(p =>
        {
            if (p.Slot == s.Slot) return false;
            var (_, sh) = SplitBuild(p.Build);
            return sh != "" && sh == inspection.SerialHash;
        });
        var serialMissing = scanned && inspection.SerialHash == "";
        FixSerialBtn.Visibility = serialDupe || serialMissing ? Visibility.Visible : Visibility.Collapsed;
        SerialStatusText.Text = serialDupe ? L("Duplicate CD key in room! Click New CD key.", "سریال‌کی تکراری در اتاق! روی «سریال یکتا» بزن.") :
            serialMissing ? L("Zero Hour CD key (ergc) not found. Click New CD key.", "سریال‌کی (ergc) پیدا نشد. روی «سریال یکتا» بزن.") :
            L($"Key hash: {inspection.SerialHash}" + (inspection.HasGenTool ? "  ·  GenTool ✓ (Insert in-game)" : ""),
              $"اثرانگشت سریال: {inspection.SerialHash}" + (inspection.HasGenTool ? "  ·  GenTool ✓ (کلید Insert)" : ""));
        SerialStatusText.Foreground = serialDupe || serialMissing ? Amber : Dim;

        var version = inspection.Version == "" ? L("Patch 1.04", "نسخه ۱٫۰۴") :
            inspection.Version + (inspection.Version.StartsWith("1.04") ? "" : L(" · Check patch", " · بررسی نسخه"));
        var genToolTag = inspection.HasGenTool ? "  ·  GenTool ✓" : "";
        GameStatus.Text = !Launch.IsEnabled ? L("Select generals.exe to launch Zero Hour directly.", "برای اجرا، مسیر generals.exe را انتخاب کن.") :
            serialDupe ? L("Duplicate CD key (ergc) with another player! Click New CD key.", "سریال‌کی (ergc) تکراری است! روی «سریال یکتا» بزن.") :
            mismatch ? L("Game files differ between players — check patch and mods.", "فایل‌های بازی با دوستانت فرق دارد — نسخه و مودها را چک کن.") :
            version + genToolTag + (inspection.Mods ? L("  ·  Mod detected", "  ·  مود تشخیص داده شد") : "") +
            (!File.Exists(Ini.Text) ? L("  ·  Options.ini auto-created on connect", "  ·  Options.ini خودکار ساخته می‌شود") : "");
        GameStatus.Foreground = serialDupe || mismatch || inspection.Mods ? Amber : Dim;

        if (ipApplied != "")
        {
            IpChip.Visibility = Visibility.Visible;
            IpChip.Background = EmeraldBg; IpChip.BorderBrush = EmeraldBorder;
            IpChipText.Foreground = Emerald;
            IpChipText.Text = L($"LAN IP {ipApplied} ✓", $"آدرس بازی {ipApplied} ✓");
        }
        else if (online && gameNote != "")
        {
            IpChip.Visibility = Visibility.Visible;
            IpChip.Background = AmberBg; IpChip.BorderBrush = AmberBorder;
            IpChipText.Foreground = Amber;
            IpChipText.Text = L("Close game to save IP", "بازی را ببندید");
        }
        else
        {
            IpChip.Visibility = Visibility.Collapsed;
        }

        RefreshVpnNote();
        ShowNote(notice);
    }

    (int Width, int Height) PhysicalScreenSize()
    {
        double sx = 1.0, sy = 1.0;
        var m = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice;
        if (m.HasValue) { sx = m.Value.M11; sy = m.Value.M22; }
        int w = (int)Math.Round(SystemParameters.PrimaryScreenWidth * sx);
        int h = (int)Math.Round(SystemParameters.PrimaryScreenHeight * sy);
        return (w >= 800 ? w : 1920, h >= 600 ? h : 1080);
    }

    void ConfigureIP(string ip)
    {
        try
        {
            if (Game.Running) throw new IOException(L("Close the game before setting the LAN IP.", "برای تنظیم آدرس شبکه، ابتدا بازی را ببند."));
            if (string.IsNullOrWhiteSpace(Ini.Text) || !File.Exists(Ini.Text))
            {
                var (sw, sh) = PhysicalScreenSize();
                Ini.Text = Game.EnsureOptions(Ini.Text, "0.0.0.0", sw, sh);
                Save();
            }
            Game.Apply(Ini.Text, ip); ipApplied = ip; gameNote = "";
        }
        catch (Exception e) { gameNote = e.Message; }
        ShowNote(notice);
    }

    static string FormatInviteTicket(string raw, bool home, string domain)
    {
        if (raw.StartsWith("GL2-") || raw.StartsWith("WF2-")) return raw;
        if (raw.Length == 8 && string.Equals(domain, DefaultHubDomain, StringComparison.OrdinalIgnoreCase))
            return $"GL-{raw[..4]}-{raw[4..]}";
        return "GL1-" + raw + "@" + domain;
    }

    static bool TryParseShortInvite(string input, out string code)
    {
        code = "";
        var up = input.Trim().ToUpperInvariant().Replace(" ", "");
        if (!up.StartsWith("GL-", StringComparison.Ordinal) && !(up.StartsWith("GL", StringComparison.Ordinal) && up.Length == 10))
            return false;
        var body = up.StartsWith("GL-", StringComparison.Ordinal) ? up[3..].Replace("-", "") : up[2..];
        if (body.Length != 8) return false;
        foreach (var ch in body)
            if (!((ch >= 'A' && ch <= 'H') || (ch >= 'J' && ch <= 'N') || (ch >= 'P' && ch <= 'Z') || (ch >= '2' && ch <= '9')))
                return false;
        code = body;
        return true;
    }

    void StartLobbyResponder(string ip)
    {
        if (lobbyBoundIp == ip && lobbyResponder != null) return;
        StopLobbyResponder();
        try
        {
            var udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.EnableBroadcast = true;
            udp.Client.Bind(new IPEndPoint(IPAddress.Parse(ip), 8087));
            var cts = new CancellationTokenSource();
            lobbyResponder = udp;
            lobbyCts = cts;
            lobbyBoundIp = ip;
            _ = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    try
                    {
                        var res = await udp.ReceiveAsync(cts.Token);
                        var txt = Encoding.ASCII.GetString(res.Buffer);
                        if (txt.StartsWith("GL8087Q:", StringComparison.Ordinal) && txt.Length <= 40)
                        {
                            var nonce = txt[8..];
                            var reply = Encoding.ASCII.GetBytes($"GL8087A:{nonce}:{current.Slot}");
                            await udp.SendAsync(reply, res.RemoteEndPoint, cts.Token);
                        }
                    }
                    catch (OperationCanceledException) { break; }
                    catch (ObjectDisposedException) { break; }
                    catch { await Task.Delay(120, cts.Token); }
                }
            }, cts.Token);
        }
        catch { StopLobbyResponder(); }
    }

    void StopLobbyResponder()
    {
        lobbyBoundIp = "";
        try { lobbyCts?.Cancel(); } catch { }
        try { lobbyResponder?.Close(); } catch { }
        try { lobbyResponder?.Dispose(); } catch { }
        try { lobbyCts?.Dispose(); } catch { }
        lobbyResponder = null;
        lobbyCts = null;
    }

    async void TestLobbyClick(object o, RoutedEventArgs e)
    {
        if (lobbyTesting || current.State != "Online" || string.IsNullOrEmpty(current.IP)) return;
        var remotes = (current.Players ?? []).Where(p => p.Slot != current.Slot && !string.IsNullOrEmpty(p.IP)).ToArray();
        if (remotes.Length == 0)
        {
            ShowNote(L("Wait for at least one friend to join the room first.", "ابتدا منتظر بمانید حداقل یک دوست وارد اتاق شود."));
            return;
        }
        lobbyTesting = true;
        LobbyTestBtn.IsEnabled = false;
        LobbyTestText.Text = L("Testing…", "در حال تست…");
        try
        {
            var result = await RunLobbyProbeAsync(current.IP, remotes);
            ShowNote(result.Msg, result.IsErr);
        }
        finally
        {
            lobbyTesting = false;
            LobbyTestBtn.IsEnabled = true;
            LobbyTestText.Text = L("Test lobby", "تست لابی");
        }
    }

    async Task<(string Msg, bool IsErr)> RunLobbyProbeAsync(string localIp, Player[] remotes)
    {
        UdpClient? probe = null;
        foreach (int port in new[] { 8089, 8090, 8091, 8092 })
        {
            try
            {
                var u = new UdpClient();
                u.EnableBroadcast = true;
                u.Client.Bind(new IPEndPoint(IPAddress.Parse(localIp), port));
                probe = u;
                break;
            }
            catch { }
        }
        if (probe == null)
            return (L("Could not open local game test port (8089-8092) on " + localIp, "پورت تست محلی (8089-8092) روی " + localIp + " باز نشد."), true);

        using (probe)
        {
            var nonce = Guid.NewGuid().ToString("N")[..10];
            var payload = Encoding.ASCII.GetBytes("GL8087Q:" + nonce);
            var bcastHits = new Dictionary<int, long>();
            var uniHits = new Dictionary<int, long>();
            var sw = Stopwatch.StartNew();

            // Phase 1: Broadcast probe (exact Zero Hour LAN discovery path)
            try { await probe.SendAsync(payload, new IPEndPoint(IPAddress.Broadcast, 8087)); } catch { }
            try { await probe.SendAsync(payload, new IPEndPoint(IPAddress.Parse("10.214.73.15"), 8087)); } catch { }

            using (var cts = new CancellationTokenSource(1600))
            {
                while (!cts.IsCancellationRequested && bcastHits.Count < remotes.Length)
                {
                    try
                    {
                        var r = await probe.ReceiveAsync(cts.Token);
                        var txt = Encoding.ASCII.GetString(r.Buffer);
                        if (txt.StartsWith($"GL8087A:{nonce}:", StringComparison.Ordinal) && int.TryParse(txt[(9 + nonce.Length)..], out int slot))
                            bcastHits.TryAdd(slot, sw.ElapsedMilliseconds);
                    }
                    catch { break; }
                }
            }

            // Phase 2: Unicast fallback probe for any peer that missed Broadcast
            var missedBcast = remotes.Where(p => !bcastHits.ContainsKey(p.Slot)).ToArray();
            if (missedBcast.Length > 0)
            {
                var sw2 = Stopwatch.StartNew();
                foreach (var peer in missedBcast)
                {
                    try { await probe.SendAsync(payload, new IPEndPoint(IPAddress.Parse(peer.IP), 8087)); } catch { }
                }
                using var cts2 = new CancellationTokenSource(1400);
                while (!cts2.IsCancellationRequested && uniHits.Count < missedBcast.Length)
                {
                    try
                    {
                        var r = await probe.ReceiveAsync(cts2.Token);
                        var txt = Encoding.ASCII.GetString(r.Buffer);
                        if (txt.StartsWith($"GL8087A:{nonce}:", StringComparison.Ordinal) && int.TryParse(txt[(9 + nonce.Length)..], out int slot))
                            uniHits.TryAdd(slot, sw2.ElapsedMilliseconds);
                    }
                    catch { break; }
                }
            }

            var noReply = remotes.Where(p => !bcastHits.ContainsKey(p.Slot) && !uniHits.ContainsKey(p.Slot)).Select(p => p.Name).ToArray();
            if (noReply.Length == 0 && uniHits.Count == 0)
            {
                var summary = string.Join(" · ", remotes.Select(p => $"{p.Name} ({bcastHits[p.Slot]}ms)"));
                return (L($"Zero Hour LAN Broadcast OK ✓ {summary} — ready for Multiplayer → Network!",
                          $"تست لابی بازی موفق ✓ {summary} — همه‌چیز برای Multiplayer → Network آماده است!"), false);
            }
            if (noReply.Length == 0)
            {
                return (L("Unicast game port OK, but LAN Broadcast was missed — click «Fix LAN visibility» on both PCs.",
                          "پورت بازی باز است ولی Broadcast رد نشد — روی هر دو سیستم دکمه‌ی «تنظیم شبکه بازی» را بزنید."), true);
            }
            var names = string.Join("، ", noReply);
            return (L($"Game port (UDP 8086-8094) did not reply from: {names}. Click «Fix LAN visibility» on their PC and ensure GENLINK v0.9.5+.",
                      $"پورت بازی (UDP 8086-8094) از سمت {names} پاسخ نداد — روی سیستم او «تنظیم شبکه بازی» را بزنید (و مطمئن شوید روی نسخه v0.9.5+ است)."), true);
        }
    }

    static string Domain(string text)
    {
        var s = text.Trim();
        if (s.IndexOfAny(['@', '/', '\\', '?', '#', ' ', '\r', '\n']) >= 0 || !Uri.TryCreate("wss://" + s + "/v1", UriKind.Absolute, out var url) || url.Host.Length == 0)
            throw new FormatException("Enter a server domain, optionally followed by :port.");
        return url.Authority;
    }

    static string EnginePath()
    {
        var p = Path.Combine(AppContext.BaseDirectory, "Genlink.Engine.exe");
        return File.Exists(p) ? p : Path.Combine(AppContext.BaseDirectory, "Warfynx.Engine.exe");
    }

    void ResetStages(bool isCreate, bool isHome)
    {
        bool cloudHub = !isHome && string.Equals(roomDomain, DefaultHubDomain, StringComparison.OrdinalIgnoreCase);
        stages[3].En = isCreate
            ? (isHome ? "Open private Cloudflare tunnel & room" : cloudHub ? "Create room on GENLINK Frankfurt Hub" : "Create room on VPS server")
            : (isHome ? "Connect to host Cloudflare tunnel" : cloudHub ? "Connect to GENLINK Frankfurt Hub" : "Connect to VPS signaling server");
        stages[3].Fa = isCreate
            ? (isHome ? "ساخت تانل امن Cloudflare و اتاق خصوصی" : cloudHub ? "ساخت اتاق روی سرور فرانکفورت GENLINK" : "ساخت اتاق روی سرور اختصاصی (VPS)")
            : (isHome ? "اتصال به تانل میزبان و ورود به اتاق" : cloudHub ? "اتصال به سرور فرانکفورت و ورود به اتاق" : "اتصال به سرور اختصاصی و ورود به اتاق");
        foreach (var st in stages) { st.State = StageState.Pending; st.DetailEn = ""; st.DetailFa = ""; }
        connectFailed = false; connectErr = ""; autoFixMode = ""; connectPct = 0;
    }

    void SetStage(int idx, StageState state, string detEn, string detFa, int pct)
    {
        if (idx >= 0 && idx < stages.Length)
        {
            stages[idx].State = state;
            stages[idx].DetailEn = detEn;
            stages[idx].DetailFa = detFa;
        }
        if (pct >= 0) connectPct = pct;
        RenderConnectPane();
    }

    void FailStage(int idx, string errEn, string errFa, string fixMode = "")
    {
        if (idx >= 0 && idx < stages.Length)
        {
            stages[idx].State = StageState.Failed;
            stages[idx].DetailEn = "Failed";
            stages[idx].DetailFa = "خطا";
        }
        connectFailed = true;
        connectErr = L(errEn, errFa);
        autoFixMode = fixMode;
        RenderConnectPane();
    }

    void RenderConnectPane()
    {
        int failedIdx = -1, activeIdx = -1;
        for (int i = 0; i < stages.Length; i++)
        {
            if (stages[i].State == StageState.Failed) failedIdx = i;
            else if (stages[i].State == StageState.Active) activeIdx = i;
        }
        ConnectTitle.Text = connectFailed ?
            L($"Connection stopped at step {failedIdx + 1} of {stages.Length}", $"اتصال در مرحله {failedIdx + 1} از {stages.Length} متوقف شد") :
            connectPct >= 100 ? L("Room Online!", "اتصال کامل شد!") :
            L("Pre-flight checks & connecting…", "در حال بررسی شبکه و اتصال…");
        ConnectTitle.Foreground = connectFailed ? Rose : connectPct >= 100 ? Emerald : TextMain;
        ConnectSub.Text = connectFailed ?
            L("See the highlighted step below to resolve the issue directly.", "مرحله قرمز زیر دلیل دقیق مشکل را نشان می‌دهد؛ از دکمه‌های زیر می‌توانید رفعش کنید.") :
            activeIdx >= 0 ? L(stages[activeIdx].En, stages[activeIdx].Fa) :
            L("Verifying processes, virtual LAN, and encrypted tunnel.", "بررسی پردازش‌ها، کارت شبکه مجازی و تانل رمزنگاری‌شده.");
        ConnectPct.Text = connectPct + "%";
        ConnectPct.Foreground = connectFailed ? Rose : connectPct >= 100 ? Emerald : AccentPrimary;

        var p = Math.Clamp(connectPct, 0, 100);
        ConnectBarFillCol.Width = new GridLength(p, GridUnitType.Star);
        ConnectBarRestCol.Width = new GridLength(100 - p, GridUnitType.Star);
        ConnectBarFill.Background = connectFailed ? Rose : connectPct >= 100 ? Emerald : AccentPrimary;

        ConnectSteps.Children.Clear();
        for (int i = 0; i < stages.Length; i++)
        {
            var st = stages[i];
            var (bg, bd, badgeBg, badgeBd, badgeFg, glyph, titleFg, detFg) = st.State switch
            {
                StageState.Done => (BrushOf(14, 27, 25), BrushOf(27, 66, 56), EmeraldBg, EmeraldBorder, Emerald, "✓", TextMain, Emerald),
                StageState.Active => (AccentSoftBg, AccentPrimary, AccentSoftBg, AccentPrimary, AccentPrimary, "●", TextMain, AccentLight),
                StageState.Warn => (BrushOf(28, 23, 17), AmberBorder, AmberBg, AmberBorder, Amber, "!", TextMain, Amber),
                StageState.Failed => (BrushOf(36, 18, 24), RoseBorder, RoseBg, RoseBorder, Rose, "✕", Rose, Rose),
                _ => (BrushOf(15, 20, 32), BrushOf(26, 35, 52), StepIdleBg, StepIdleBorder, Muted, (i + 1).ToString(), Dim, Muted)
            };
            var row = new DockPanel { LastChildFill = true };

            UIElement badgeContent;
            if (st.State == StageState.Active)
            {
                // Living pulsing dot on the active loading stage!
                var pulseGrid = new Grid { Width = 14, Height = 14 };
                var sc = new ScaleTransform(1, 1);
                var halo = new Ellipse { Width = 9, Height = 9, Fill = AccentPrimary, Opacity = 0.35, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = sc, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var core = new Ellipse { Width = 6, Height = 6, Fill = AccentPrimary, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                pulseGrid.Children.Add(halo);
                pulseGrid.Children.Add(core);
                UiFx.StartPulse(halo, sc, 1.2, 1.85);
                badgeContent = pulseGrid;
            }
            else
            {
                badgeContent = new TextBlock { Text = glyph, FontFamily = Mono, FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = badgeFg, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            }

            var badge = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11),
                Background = badgeBg, BorderBrush = badgeBd, BorderThickness = new Thickness(1.2),
                Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = badgeContent
            };
            DockPanel.SetDock(badge, Dock.Left);
            row.Children.Add(badge);

            var det = L(st.DetailEn, st.DetailFa);
            if (det != "")
            {
                var detBlock = new TextBlock
                {
                    Text = det, FontSize = 11.5, FontWeight = FontWeights.Medium, Foreground = detFg,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 240, ToolTip = det
                };
                DockPanel.SetDock(detBlock, Dock.Right);
                row.Children.Add(detBlock);
            }

            row.Children.Add(new TextBlock
            {
                Text = L(st.En, st.Fa), FontSize = 12,
                FontWeight = st.State == StageState.Active || st.State == StageState.Failed ? FontWeights.SemiBold : FontWeights.Medium,
                Foreground = titleFg, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            ConnectSteps.Children.Add(new Border
            {
                Background = bg, BorderBrush = bd, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 6, 11, 6),
                Margin = new Thickness(0, 0, 0, 5), Child = row
            });
        }

        ConnectErrBox.Visibility = connectFailed ? Visibility.Visible : Visibility.Collapsed;
        ConnectErrText.Text = connectErr;
        ConnectAutoFixBtn.Visibility = connectFailed && autoFixMode != "" ? Visibility.Visible : Visibility.Collapsed;
        ConnectAutoFixText.Text = autoFixMode == "legacy-tap" ?
            L("Remove legacy WARFYNX LAN & retry", "حذف کارت شبکه قدیمی WARFYNX و تلاش مجدد") :
            L("Fix LAN adapter & retry", "تعمیر کارت شبکه و تلاش مجدد");
    }

    static bool IsVirtualSubnet(System.Net.IPAddress addr)
    {
        if (addr.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
        var b = addr.GetAddressBytes();
        return b[0] == 10 && b[1] == 214 && b[2] == 73 && b[3] < 16;
    }

    static async Task<int> CleanupStaleProcessesAsync(CancellationToken ct)
    {
        return await Task.Run(async () =>
        {
            int killed = 0;
            foreach (var name in new[] { "Genlink.Engine", "Warfynx.Engine" })
            {
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try { p.Kill(true); killed++; } catch { }
                    finally { p.Dispose(); }
                }
            }
            foreach (var p in Process.GetProcessesByName("cloudflared"))
            {
                try
                {
                    var exe = p.MainModule?.FileName ?? "";
                    if (exe.Contains("GENLINK", StringComparison.OrdinalIgnoreCase) || exe.Contains("WARFYNX", StringComparison.OrdinalIgnoreCase))
                    {
                        p.Kill(true); killed++;
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
            if (killed > 0) await Task.Delay(350, ct);
            return killed;
        }, ct);
    }

    (bool Ok, bool Warn, string DetEn, string DetFa, string ErrEn, string ErrFa, string Fix) CheckAdapterAndSubnet()
    {
        var all = NetworkInterface.GetAllNetworkInterfaces();
        var gen = all.FirstOrDefault(n => n.Name == "GENLINK LAN");
        var legacy = all.FirstOrDefault(n => n.Name == "WARFYNX LAN");
        var target = gen ?? legacy;
        if (target == null)
        {
            return (false, false, "Missing", "یافت نشد",
                "GENLINK LAN virtual adapter was not found. Re-run GENLINK-Setup.exe to install the signed TAP driver.",
                "کارت شبکه مجازی GENLINK LAN پیدا نشد. لطفاً نصاب GENLINK-Setup.exe را یک‌بار اجرا کنید.",
                "net-fix");
        }
        var adapterIdPath = Path.Combine(AppContext.BaseDirectory, "adapter.id");
        if (!File.Exists(adapterIdPath))
        {
            return (false, false, "adapter.id missing", "فایل adapter.id نیست",
                "Missing adapter.id next to GENLINK.exe. Install GENLINK using GENLINK-Setup.exe.",
                "فایل adapter.id کنار GENLINK.exe پیدا نشد. برنامه را از طریق GENLINK-Setup.exe نصب کنید.",
                "");
        }
        if (gen != null && legacy != null)
        {
            var legacyOverlap = legacy.GetIPProperties().UnicastAddresses.Any(a => IsVirtualSubnet(a.Address));
            if (legacy.OperationalStatus == OperationalStatus.Up || legacyOverlap)
            {
                return (false, false, "Conflict: WARFYNX LAN", "تداخل: WARFYNX LAN",
                    "Legacy adapter \"WARFYNX LAN\" is still installed and overlaps subnet 10.214.73.0/28. Click the button below to remove the old adapter cleanly and continue.",
                    "کارت شبکه قدیمی «WARFYNX LAN» هنوز روی سیستم باقی مانده و با رنج 10.214.73.0/28 تداخل دارد. روی دکمه‌ی زیر بزنید تا خودکار پاک شود و بلافاصله متصل شوید.",
                    "legacy-tap");
            }
        }
        foreach (var n in all)
        {
            if (n.Id == target.Id) continue;
            if (n.OperationalStatus != OperationalStatus.Up) continue;
            if (n.GetIPProperties().UnicastAddresses.Any(a => IsVirtualSubnet(a.Address)))
            {
                return (false, false, $"Overlap: {n.Name}", $"تداخل: {n.Name}",
                    $"Active network adapter \"{n.Name}\" uses 10.214.73.0/28 which overlaps GENLINK LAN. Disconnect or disable \"{n.Name}\" and retry.",
                    $"کارت شبکه فعال «{n.Name}» از رنج 10.214.73.0/28 استفاده می‌کند و با GENLINK تداخل دارد. آن را قطع کنید و دوباره تلاش کنید.",
                    n.Name == "WARFYNX LAN" ? "legacy-tap" : "");
            }
        }
        var vpns = CompetingVpns();
        if (vpns.Count > 0)
        {
            var list = string.Join(", ", vpns);
            return (true, true, $"{target.Name} (VPN: {list})", $"{target.Name} (هشدار VPN: {list})", "", "", "");
        }
        return (true, false, $"{target.Name} ready ✓", $"کارت شبکه {target.Name} آماده ✓", "", "", "");
    }

    async Task<(bool Ok, string DetEn, string DetFa, string ErrEn, string ErrFa)> CheckNetworkReadinessAsync(bool home, bool isCreate, string domain, CancellationToken ct)
    {
        if (!File.Exists(EnginePath()))
        {
            return (false, "Engine missing", "فایل موتور نیست",
                "Genlink.Engine.exe was not found. Reinstall GENLINK.",
                "فایل Genlink.Engine.exe پیدا نشد. لطفاً GENLINK را مجدد نصب کنید.");
        }
        if (home && isCreate)
        {
            var cf = Path.Combine(AppContext.BaseDirectory, "components", "cloudflare", "cloudflared.exe");
            if (!File.Exists(cf))
            {
                return (false, "cloudflared missing", "cloudflared یافت نشد",
                    "Temporary tunnel component (cloudflared.exe) is missing. Reinstall GENLINK.",
                    "فایل تانل موقت (cloudflared.exe) پیدا نشد. لطفاً GENLINK را مجدد نصب کنید.");
            }
        }
        bool cloudHub = !home && string.Equals(domain, DefaultHubDomain, StringComparison.OrdinalIgnoreCase);
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(cloudHub ? 40 : 8) };
        var sw = Stopwatch.StartNew();
        if (!home)
        {
            try
            {
                var res = await http.GetStringAsync("https://" + domain + "/health", ct);
                if (res.Trim() != "ok") return (false, "Bad server response", "پاسخ نامعتبر سرور",
                    $"Server https://{domain}/health returned unexpected response.",
                    $"سرور {domain} پاسخ معتبر نداد.");
                return (true,
                    cloudHub ? $"Frankfurt Hub online ({sw.ElapsedMilliseconds} ms) ✓" : $"VPS online ({sw.ElapsedMilliseconds} ms) ✓",
                    cloudHub ? $"سرور فرانکفورت آماده ({sw.ElapsedMilliseconds} ms) ✓" : $"سرور در دسترس ({sw.ElapsedMilliseconds} ms) ✓", "", "");
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return (false, cloudHub ? "Hub timed out" : "Server timed out", "پاسخ سرور دیر شد",
                    cloudHub
                        ? $"GENLINK Frankfurt Hub ({domain}) took too long to wake up or respond. Wait 10 seconds and click Retry."
                        : $"Server https://{domain} timed out. Check your internet connection and retry.",
                    cloudHub
                        ? "سرور فرانکفورت GENLINK دیر پاسخ داد (ممکن است در حال بیدار شدن باشد یا اینترنت شما اختلال داشته باشد). ۱۰ ثانیه صبر کنید و «تلاش مجدد» بزنید."
                        : $"سرور {domain} در زمان مقرر پاسخ نداد. اینترنت خود را بررسی کرده و دوباره تلاش کنید.");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                return (false, cloudHub ? "Hub unreachable" : "VPS unreachable", "سرور در دسترس نیست",
                    $"Cannot reach https://{domain} ({ex.Message}). Check internet, DNS (1.1.1.1), or VPN.",
                    $"اتصال به سرور {domain} برقرار نشد ({ex.Message}). اینترنت، DNS (1.1.1.1) یا وضعیت VPN را بررسی کنید.");
            }
        }
        foreach (var url in new[] { "https://1.1.1.1/cdn-cgi/trace", "https://cloudflare-dns.com/dns-query?name=trycloudflare.com&type=A" })
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.TryAddWithoutValidation("Accept", "application/dns-json");
                using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                return (true, $"Internet & Cloudflare OK ({sw.ElapsedMilliseconds} ms) ✓", $"اینترنت و Cloudflare برقرار ({sw.ElapsedMilliseconds} ms) ✓", "", "");
            }
            catch (OperationCanceledException) { throw; }
            catch { }
        }
        if (!NetworkInterface.GetIsNetworkAvailable())
        {
            return (false, "No internet", "اینترنت قطع است",
                "No active internet connection detected. Connect to Wi-Fi or Ethernet and try again.",
                "هیچ اتصال اینترنت فعالی تشخیص داده نشد. ابتدا به اینترنت وصل شوید و دوباره تلاش کنید.");
        }
        return (true, "Proceeding (Cloudflare probe timed out)", "ادامه اتصال (پاسخ مستقیم کلادفلر کند بود)", "", "");
    }

    (int StageIdx, string ErrEn, string ErrFa, string Fix) ClassifyEngineError(string raw, int activeStage)
    {
        var low = raw.ToLowerInvariant();
        if (low.Contains("overlaps") && low.Contains("warfynx"))
            return (1, raw, $"تداخل کارت شبکه قدیمی WARFYNX LAN روی رنج 10.214.73.0/28 ({raw})", "legacy-tap");
        if (low.Contains("overlaps"))
            return (1, raw, $"تداخل آدرس 10.214.73.0/28 با کارت شبکه دیگر ({raw})", "");
        if (low.Contains("open dedicated tap") || low.Contains("adapter not found") || low.Contains("create its tap"))
            return (1, raw, $"کارت شبکه‌ی مجازی GENLINK LAN باز نشد یا غیرفعال است ({raw}). روی «رفع خودکار» بزنید.", "net-fix");
        if (low.Contains("no dhcp address"))
            return (4, raw, "ویندوز آدرس IPv4 خودکار به کارت شبکه GENLINK LAN اختصاص نداد. مطمئن شوید IPv4 کارت شبکه روی Automatic (DHCP) است.", "net-fix");
        if (low.Contains("host closed"))
            return (3, "Host closed the room. Ask the host for a new invitation.", "اتاق توسط میزبان بسته شد — برای بازی مجدد کد دعوت‌نامه‌ی جدید بگیرید.", "");
        if (low.Contains("removed by host"))
            return (3, "You were removed from the room by the host.", "شما توسط میزبان از اتاق حذف شدید.", "");
        if (low.Contains("locked"))
            return (3, "Room is locked after a player removal. The host needs to create a new room.", "اتاق بعد از حذف بازیکن قفل شده است — میزبان باید اتاق جدید بسازد.", "");
        if (low.Contains("room full"))
            return (3, "Room is full (8/8 players) or the reconnect window expired.", "ظرفیت اتاق پر است (حداکثر ۸ بازیکن) یا زمان اتصال مجدد تمام شده.", "");
        if (low.Contains("ethernet address already in room"))
            return (3, "This PC is already registered in the room. Wait 5 seconds and click Retry.", "این سیستم همین الان در اتاق ثبت شده است — ۵ ثانیه صبر کنید و «تلاش مجدد» بزنید.", "");
        if (low.Contains("expired") || low.Contains("incorrect invitation") || low.Contains("password"))
            return (3, "Room expired, invalid invite code, or wrong room password. Request a fresh invite from the host.", "اتاق منقضی شده، کد دعوت‌نامه اشتباه است یا رمز اتاق همخوانی ندارد — کد جدید از میزبان بگیرید.", "");
        if (low.Contains("invalid home invitation") || low.Contains("26-character"))
            return (3, "Incomplete or invalid invite code. Copy and paste the full GL1-... code.", "کد دعوت‌نامه ناقص یا اشتباه است — کل کد (GL1-...) را کامل کپی و جایگذاری کنید.", "");
        if (low.Contains("creation denied"))
            return (3, "Room creation was rejected by the server. Check your Host Key or server capacity.", "ساخت اتاق توسط سرور رد شد — کلید میزبان (Host Key) یا ظرفیت سرور را بررسی کنید.", "");
        if (low.Contains("no such host") || low.Contains("lookup"))
            return (3, $"DNS lookup failed ({raw}). Try setting DNS to 1.1.1.1 or 8.8.8.8 and retry.", $"خطای DNS: آدرس سرور پیدا نشد ({raw}). DNS سیستم را روی 1.1.1.1 یا 8.8.8.8 بگذارید و دوباره تلاش کنید.", "");
        if (low.Contains("cloudflare") || low.Contains("tunnel"))
            return (3, $"Legacy Cloudflare tunnel failed ({raw}). Update both host and guests to the latest GENLINK version.", $"خطا در تانل قدیمی Cloudflare ({raw}) — میزبان و مهمان هر دو به آخرین نسخه آپدیت کنند تا از سرور فرانکفورت استفاده شود.", "");
        if (low.Contains("timeout") || low.Contains("deadline exceeded") || low.Contains("eof") || low.Contains("connection reset") || low.Contains("refused") || low.Contains("unreachable"))
            return (3, $"Connection to the server was interrupted or blocked ({raw}). Wait a few seconds and click Retry.", $"اتصال به سرور در میانه‌ی مسیر قطع یا مسدود شد ({raw}) — چند ثانیه صبر کرده و «تلاش مجدد» بزنید.", "");
        return (activeStage, raw, $"خطای اتصال: {raw}", "");
    }

    async void AutoFixConnectError(object o, RoutedEventArgs e)
    {
        if (preflightBusy || engine != null) return;
        var mode = autoFixMode;
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("$ErrorActionPreference='SilentlyContinue'");
            sb.AppendLine("taskkill /F /IM Genlink.Engine.exe /IM Warfynx.Engine.exe /IM WARFYNX.exe 2>$null | Out-Null");
            if (mode == "legacy-tap")
            {
                var tapctl = Path.Combine(AppContext.BaseDirectory, "components", "driver", "tapctl.exe");
                if (File.Exists(tapctl))
                {
                    var qTap = "'" + tapctl.Replace("'", "''") + "'";
                    sb.AppendLine($"$list = & {qTap} list --hwid root\\tap0901");
                    sb.AppendLine("foreach ($line in $list) { if ($line -match 'WARFYNX LAN' -and $line -match '(\\{[0-9A-Fa-f-]+\\})') { & " + qTap + " delete $Matches[1] | Out-Null } }");
                }
                sb.AppendLine("Disable-NetAdapter -Name 'WARFYNX LAN' -Confirm:$false");
                sb.AppendLine("Remove-NetFirewallRule -DisplayName 'WARFYNX LAN Engine','WARFYNX LAN Game UDP','WARFYNX LAN Game ICMP','WARFYNX LAN Generals','WARFYNX LAN GameDat'");
            }
            sb.AppendLine("Enable-NetAdapter -Name 'GENLINK LAN' -Confirm:$false");
            sb.AppendLine("Set-NetIPInterface -InterfaceAlias 'GENLINK LAN' -AddressFamily IPv4 -Dhcp Enabled -InterfaceMetric 1");
            sb.AppendLine("foreach ($p in '255.255.255.255/32','224.0.0.0/4') { Set-NetRoute -InterfaceAlias 'GENLINK LAN' -DestinationPrefix $p -RouteMetric 0 -PolicyStore ActiveStore }");
            sb.AppendLine("Set-NetConnectionProfile -InterfaceAlias 'GENLINK LAN' -NetworkCategory Private");
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(sb.ToString()));
            var proc = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}")
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
            });
            if (proc != null) await proc.WaitForExitAsync();
            await Task.Delay(900);
            RefreshVpnNote();
            Start(this, new RoutedEventArgs());
        }
        catch (Win32Exception)
        {
            ShowNote(L("Administrator approval was cancelled.", "مجوز مدیر سیستم لغو شد."));
        }
        catch (Exception ex)
        {
            ShowNote(ex.Message, true);
        }
    }

    void RetryConnect(object o, RoutedEventArgs e) => Start(this, new RoutedEventArgs());
    void DismissConnectError(object o, RoutedEventArgs e)
    {
        connectFailed = false; connectErr = ""; autoFixMode = ""; ShowNote(""); Render(new());
    }

    async void Start(object o, RoutedEventArgs e)
    {
        if (engine != null || preflightBusy) return;
        Save();
        int curStage = 0;
        try
        {
            var input = Endpoint.Text.Trim(); string code = "";
            bool customVps = Dedicated.IsChecked == true;
            bool home = !creating && (input.StartsWith("GL2-") || input.StartsWith("WF2-"));
            lastHome = home;
            if (creating && !customVps) { code = ""; roomDomain = DefaultHubDomain; }
            else if (home) { code = input; roomDomain = ""; }
            else if (!creating && TryParseShortInvite(input, out var shortCode)) { code = shortCode; roomDomain = DefaultHubDomain; }
            else if (!creating)
            {
                var parts = input.Split('@');
                if (parts.Length != 2 || !(parts[0].StartsWith("GL1-") || parts[0].StartsWith("WF1-")) || (parts[0].Length != 30 && parts[0].Length != 12))
                    throw new FormatException(L("Paste the short GL-XXXX-XXXX code or full invitation.", "کد کوتاه GL-XXXX-XXXX یا دعوت‌نامهٔ کامل را وارد کن."));
                code = parts[0][4..]; roomDomain = Domain(parts[1]);
            }
            else roomDomain = Domain(input);
            if (string.IsNullOrWhiteSpace(Nickname.Text)) throw new FormatException(L("Enter a player name.", "نام بازیکن را وارد کن."));
            if (creating && customVps && Key.Password.Length == 0) throw new FormatException(L("Enter your server host key.", "کلید میزبان سرور را وارد کن."));
            var extraPort = Extra();

            preflightBusy = true; stopping = false; ipApplied = ""; gameNote = ""; vpnNoteDismissed = false; ShowNote("");
            preflightCts = new CancellationTokenSource();
            var ct = preflightCts.Token;
            ResetStages(creating, home);
            Render(new("Checking"));
            UiFx.Reveal(ConnectPane, 8, 200);

            // Stage 1: Clean up stale processes
            curStage = 0;
            SetStage(0, StageState.Active, "Scanning processes…", "در حال بررسی پردازش‌ها…", 12);
            var killed = await CleanupStaleProcessesAsync(ct);
            SetStage(0, StageState.Done,
                killed > 0 ? $"Closed {killed} stale process(es) ✓" : "No stale processes ✓",
                killed > 0 ? $"تعداد {killed} پردازش بازمانده بسته شد ✓" : "پردازش بازمانده‌ای نبود ✓", 20);

            // Stage 2: Check virtual adapter & subnet overlap
            curStage = 1;
            SetStage(1, StageState.Active, "Checking GENLINK LAN…", "بررسی کارت شبکه و IP…", 30);
            var ad = await Task.Run(CheckAdapterAndSubnet, ct);
            if (!ad.Ok)
            {
                FailStage(1, ad.ErrEn, ad.ErrFa, ad.Fix);
                return;
            }
            SetStage(1, ad.Warn ? StageState.Warn : StageState.Done, ad.DetEn, ad.DetFa, 38);

            // Stage 3: Verify internet & components
            curStage = 2;
            bool wakingHub = !home && string.Equals(roomDomain, DefaultHubDomain, StringComparison.OrdinalIgnoreCase);
            SetStage(2, StageState.Active,
                wakingHub ? "Connecting to Frankfurt Hub…" : "Testing network…",
                wakingHub ? "اتصال به سرور فرانکفورت GENLINK…" : "بررسی دسترسی شبکه…", 46);
            var net = await CheckNetworkReadinessAsync(home, creating, roomDomain, ct);
            if (!net.Ok)
            {
                FailStage(2, net.ErrEn, net.ErrFa, "");
                return;
            }
            SetStage(2, StageState.Done, net.DetEn, net.DetFa, 54);

            // Stage 4: Launch engine & open tunnel / connect
            curStage = 3;
            SetStage(3, StageState.Active,
                creating && home ? "Starting Cloudflare tunnel…" : "Connecting to room…",
                creating && home ? "در حال ساخت تانل Cloudflare…" : "در حال اتصال به اتاق…", 60);
            var cfg = new
            {
                Home = home,
                Server = home ? "" : "wss://" + roomDomain + "/v1",
                Name = Nickname.Text.Trim(),
                Create = creating,
                Invite = code,
                Password = Password.Password,
                HostKey = creating && customVps ? Key.Password : "",
                Build = BuildTag(),
                Faction = themeId,
                RelayOnly = Relay.IsChecked == true,
                ShortInvite = creating && !customVps,
                ExtraPort = extraPort
            };
            var proc = new Process
            {
                StartInfo = new ProcessStartInfo(EnginePath())
                {
                    CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
                    StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
                }
            };
            proc.Start(); engine = proc; preflightBusy = false;
            proc.StandardInput.WriteLine(JsonSerializer.Serialize(cfg));

            bool sawError = false;
            while (await proc.StandardOutput.ReadLineAsync() is string line)
            {
                var s = JsonSerializer.Deserialize<Snapshot>(line);
                if (s == null || stopping) continue;
                if (s.State == "Error")
                {
                    sawError = true;
                    var (fIdx, eEn, eFa, fix) = ClassifyEngineError(s.Detail ?? "Engine error", curStage);
                    FailStage(fIdx, eEn, eFa, fix);
                    ShowNote(eFa != "" && fa ? eFa : eEn, true);
                    continue;
                }
                if (s.State == "Checking")
                {
                    SetStage(3, StageState.Active, "Opening TAP device…", "باز کردن کارت شبکه…", 58);
                }
                else if (s.State == "Hosting")
                {
                    curStage = 3;
                    var verifying = (s.Detail ?? "").Contains("Verifying", StringComparison.OrdinalIgnoreCase);
                    SetStage(3, StageState.Active,
                        verifying ? "Verifying public tunnel…" : "Starting Cloudflare tunnel…",
                        verifying ? "تست دسترسی عمومی تانل…" : "ساخت لینک خصوصی Cloudflare…",
                        verifying ? 74 : 64);
                }
                else if (s.State == "Connecting")
                {
                    curStage = 3;
                    SetStage(3, StageState.Active, "Authenticating room…", "احراز هویت و ورود به اتاق…", 80);
                }
                else if (s.State == "Configuring")
                {
                    if (stages[3].State != StageState.Done) SetStage(3, StageState.Done, "Tunnel & room ready ✓", "تانل و اتاق آماده ✓", 86);
                    curStage = 4;
                    SetStage(4, StageState.Active, "Waiting for IPv4 & routes…", "دریافت IPv4 و تنظیم مسیر بازی…", 90);
                }
                else if (s.State == "Online")
                {
                    if (stages[3].State != StageState.Done) SetStage(3, StageState.Done, "Connected ✓", "متصل شد ✓", 86);
                    if (stages[4].State != StageState.Done) SetStage(4, StageState.Done, $"IP {s.IP} assigned ✓", $"آدرس {s.IP} ثبت شد ✓", 96);
                    SetStage(5, StageState.Done, "Online ✓", "آنلاین ✓", 100);
                    curStage = 5;
                    connectFailed = false;
                }
                if (s.State == "Online" || s.State == "Reconnecting") ShowNote(s.Detail ?? "", false);
                Render(s);
            }
            await proc.WaitForExitAsync();
            if (!stopping && !sawError && current.State != "Online")
            {
                FailStage(curStage, "The network engine stopped unexpectedly.", "موتور شبکه به‌طور غیرمنتظره متوقف شد.", "");
                ShowNote(L("The network engine stopped.", "موتور شبکه متوقف شد."), true);
            }
        }
        catch (OperationCanceledException)
        {
            stopping = true;
        }
        catch (FormatException fx)
        {
            ShowNote(fx.Message, true);
        }
        catch (Exception ex)
        {
            if (!stopping)
            {
                FailStage(curStage, ex.Message, ex.Message, "");
                ShowNote(ex.Message, true);
            }
        }
        finally
        {
            preflightBusy = false;
            preflightCts?.Dispose(); preflightCts = null;
            if (engine != null)
            {
                if (!engine.HasExited) engine.Kill();
                engine.Dispose(); engine = null;
            }
            if (stopping) { connectFailed = false; ShowNote(""); }
            Render(new());
        }
    }

    int Extra()
    {
        if (Port.Text.Trim() == "") return Game.FirewallPort(Ini.Text);
        if (int.TryParse(Port.Text, out int p) && p >= 1024 && p <= 65535) return p;
        throw new FormatException(L("Choose a port from 1024 to 65535.", "عدد پورت باید بین ۱۰۲۴ تا ۶۵۵۳۵ باشد."));
    }

    void Stop(object? o, RoutedEventArgs? e)
    {
        stopping = true;
        StopLobbyResponder();
        try { preflightCts?.Cancel(); } catch { }
        try { engine?.StandardInput.Close(); } catch (IOException) { }
    }
    void ClosingApp(object? o, CancelEventArgs e) { Save(); Stop(null, null); if (engine != null && !engine.WaitForExit(1600)) engine.Kill(); }

    void PasteInvite(object o, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard.ContainsText())
            {
                var clean = Clipboard.GetText().Trim().Replace("\r", "").Replace("\n", "");
                Endpoint.Text = clean;
                invitation = clean;
            }
        }
        catch (Exception ex) { ShowNote(ex.Message); }
    }

    async void CopyInvite(object o, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(Share.Text);
            ShareHint.Text = L("Copied! Send it privately to your friends.", "کپی شد! خصوصی برای دوستانت بفرست.");
            CopyText.Text = L("Copied ✓", "کپی شد ✓");
            await Task.Delay(1800);
            CopyText.Text = L("Copy invitation", "کپی دعوت‌نامه");
        }
        catch (Exception ex) { ShowNote(ex.Message); }
    }

    async void CopyIP(object o, RoutedEventArgs e)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(current.IP)) return;
            Clipboard.SetText(current.IP);
            CopyIpText.Text = L("Copied ✓", "کپی شد ✓");
            await Task.Delay(1500);
            CopyIpText.Text = L("Copy IP", "کپی IP");
        }
        catch (Exception ex) { ShowNote(ex.Message); }
    }

    async Task Find(bool overwrite)
    {
        try
        {
            var files = await Task.Run(() => (Game.Detect(), Game.Options()));
            if (overwrite || !File.Exists(Exe.Text)) Exe.Text = files.Item1;
            if (overwrite || !File.Exists(Ini.Text)) Ini.Text = files.Item2;
            SyncAltMouseCheck();
            RefreshWizardStatus();
            await Scan();
        }
        catch (Exception ex) { ShowNote(ex.Message); }
    }

    async Task Scan()
    {
        var v = ++revision; string path = Exe.Text; Connect.IsEnabled = false;
        try { var data = await Task.Run(() => Game.Inspect(path)); if (revision == v) { inspection = data; scanned = true; } }
        catch (Exception ex) { inspection = new("", "", false); ShowNote(ex.Message); }
        finally { if (v == revision) { Connect.IsEnabled = true; Render(current); } }
    }

    void WindowKeyDown(object o, KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            if (UpdatePane.Visibility == Visibility.Visible && !updateDownloading) UiFx.HideModal(UpdatePane, UpdateCard);
            else if (WizardPane.Visibility == Visibility.Visible) CloseWizard(this, new RoutedEventArgs());
            else if (DiagPane.Visibility == Visibility.Visible) UiFx.HideModal(DiagPane, DiagCard);
            else if (AboutPane.Visibility == Visibility.Visible) UiFx.HideModal(AboutPane, AboutCard);
            else if (SettingsPane.Visibility == Visibility.Visible) UiFx.HideModal(SettingsPane, SettingsCard);
        }
        else if (e.Key == System.Windows.Input.Key.Enter &&
                 Form.Visibility == Visibility.Visible && Connect.IsEnabled &&
                 SettingsPane.Visibility != Visibility.Visible && AboutPane.Visibility != Visibility.Visible &&
                 UpdatePane.Visibility != Visibility.Visible && DiagPane.Visibility != Visibility.Visible &&
                 WizardPane.Visibility != Visibility.Visible &&
                 (Nickname.IsKeyboardFocused || Endpoint.IsKeyboardFocused || Password.IsKeyboardFocused || Key.IsKeyboardFocused))
        {
            Start(this, new RoutedEventArgs());
        }
    }

    void SettingsClick(object o, RoutedEventArgs e) { SyncAltMouseCheck(); UiFx.ShowModal(SettingsPane, SettingsCard); }
    void CloseSettings(object o, RoutedEventArgs e) => UiFx.HideModal(SettingsPane, SettingsCard);
    void AboutClick(object o, RoutedEventArgs e) { UiFx.ShowModal(AboutPane, AboutCard); _ = RefreshGitHubInfoAsync(); }
    void CloseAbout(object o, RoutedEventArgs e) => UiFx.HideModal(AboutPane, AboutCard);

    async Task RefreshGitHubInfoAsync()
    {
        if (cachedRepoInfo != null) { RenderRepoInfo(cachedRepoInfo); return; }
        if (repoFetching) return;
        repoFetching = true;
        try
        {
            var info = await Updater.FetchRepoInfoAsync();
            if (info != null)
            {
                cachedRepoInfo = info;
                RenderRepoInfo(info);
            }
        }
        finally { repoFetching = false; }
    }

    void RenderRepoInfo(RepoInfo info)
    {
        var stars = info.Stars > 0 ? $"  ·  ★ {info.Stars}" : "";
        var updated = info.UpdatedAt.HasValue ? $"  ·  {info.UpdatedAt.Value.LocalDateTime:yyyy-MM-dd}" : "";
        AboutMetaLine.Text = $"{Updater.CurrentVersionText}  ·  {info.LicenseName}{stars}{updated}";
    }

    // 2-Step First-Run Setup Wizard
    void OpenWizard(int step = 1)
    {
        WizNick.Text = Nickname.Text;
        RefreshWizardStatus();
        SetWizardStep(step, animate: false);
        UiFx.ShowModal(WizardPane, WizardCard);
    }
    void OpenWizardFromBtn(object o, RoutedEventArgs e) => OpenWizard(1);
    void OpenWizardFromSettings(object o, RoutedEventArgs e)
    {
        SettingsPane.Visibility = Visibility.Collapsed;
        OpenWizard(1);
    }
    void SetWizardStep(int step, bool animate)
    {
        WizardStepBadge.Text = $"{step} / 2";
        if (step == 1)
        {
            WizardStep2.Visibility = Visibility.Collapsed;
            if (animate) UiFx.Reveal(WizardStep1, 6, 180);
            else WizardStep1.Visibility = Visibility.Visible;
        }
        else
        {
            WizardStep1.Visibility = Visibility.Collapsed;
            HighlightThemeCards();
            if (animate) UiFx.Reveal(WizardStep2, 6, 180);
            else WizardStep2.Visibility = Visibility.Visible;
        }
    }
    void RefreshWizardStatus()
    {
        if (WizExeStatus == null || WizIniStatus == null) return;
        bool hasExe = File.Exists(Exe.Text);
        WizExeStatus.Text = hasExe ? L($"Found: {Exe.Text}", $"پیدا شد: {Exe.Text}") : L("Not detected yet — click Detect or Browse", "هنوز پیدا نشده — روی جستجو یا انتخاب بزنید");
        WizExeStatus.Foreground = hasExe ? Emerald : Amber;

        bool hasIni = File.Exists(Ini.Text);
        WizIniStatus.Text = hasIni ? L($"Ready: {Ini.Text}", $"آماده: {Ini.Text}") : L("Not found — click Auto-create to generate", "پیدا نشد — روی ساخت خودکار بزنید");
        WizIniStatus.Foreground = hasIni ? Emerald : Amber;
    }
    async void WizardDetectGame(object o, RoutedEventArgs e) => await Find(true);
    async void WizardBrowseExe(object o, RoutedEventArgs e) { Browse(Exe, "generals.exe"); RefreshWizardStatus(); await Scan(); }
    void WizardCreateIni(object o, RoutedEventArgs e)
    {
        try
        {
            var (sw, sh) = PhysicalScreenSize();
            var path = Game.EnsureOptions(Ini.Text, "0.0.0.0", sw, sh);
            Ini.Text = path;
            SyncAltMouseCheck();
            RefreshWizardStatus();
            Save();
        }
        catch (Exception ex) { ShowNote(ex.Message, true); }
    }
    void WizardNext(object o, RoutedEventArgs e) => SetWizardStep(2, animate: true);
    void WizardBack(object o, RoutedEventArgs e) => SetWizardStep(1, animate: true);
    void WizardFinish(object o, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(WizNick.Text)) Nickname.Text = WizNick.Text.Trim();
        wizardDone = true;
        Save();
        UiFx.HideModal(WizardPane, WizardCard);
        Render(current);
    }
    void CloseWizard(object o, RoutedEventArgs e)
    {
        wizardDone = true;
        Save();
        UiFx.HideModal(WizardPane, WizardCard);
    }

    static void OpenSafeUrl(string? url, string fallback)
    {
        var target = Updater.IsTrustedWebUrl(url) ? url! : fallback;
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
    }
    void OpenGitHub(object o, RoutedEventArgs e) => OpenSafeUrl(Updater.RepoUrl, Updater.RepoUrl);
    void OpenWebsite(object o, RoutedEventArgs e) => OpenSafeUrl(cachedRepoInfo?.Homepage, Updater.WebsiteUrl);
    void OpenIssues(object o, RoutedEventArgs e) => OpenSafeUrl(Updater.IssuesUrl, Updater.IssuesUrl);
    void OpenLicenseWeb(object o, RoutedEventArgs e) => OpenSafeUrl(Updater.LicenseUrl, Updater.LicenseUrl);
    void RefreshUpdateLabels()
    {
        if (pendingUpdate == null)
        {
            UpdatePillBtn.Visibility = Visibility.Collapsed;
            return;
        }
        UpdatePillBtn.Visibility = Visibility.Visible;
        UpdatePillText.Text = L($"Update {pendingUpdate.Tag}", $"آپدیت {pendingUpdate.Tag}");
        UpdateVersionLine.Text = $"{Updater.CurrentVersionText}  →  {pendingUpdate.Tag}";
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var sizeEn = pendingUpdate.InstallerSize > 0 ? string.Format(inv, "  ·  {0:0.0} MB", pendingUpdate.InstallerSize / (1024.0 * 1024.0)) : "";
        var sizeFa = pendingUpdate.InstallerSize > 0 ? string.Format(inv, "  ·  {0:0.0} مگابایت", pendingUpdate.InstallerSize / (1024.0 * 1024.0)) : "";
        var dateTxt = pendingUpdate.PublishedAt.HasValue ? $"  ·  {pendingUpdate.PublishedAt.Value.LocalDateTime:yyyy-MM-dd}" : "";
        UpdateMetaLine.Text = L($"Official release from GitHub{sizeEn}{dateTxt}", $"نسخه‌ی رسمی از گیت‌هاب{sizeFa}{dateTxt}");
        UpdateNotesBox.Text = string.IsNullOrWhiteSpace(pendingUpdate.Notes) ?
            L("Includes stability, network, and UI improvements.", "شامل بهبودهای پایداری، شبکه و رابط کاربری.") :
            pendingUpdate.Notes.Trim();
        UpdateSecondaryText.Text = updateDownloading ? L("Cancel download", "لغو دانلود") : L("Open on GitHub", "مشاهده در گیت‌هاب");
        UpdateInstallText.Text = updateDownloading ? L("Downloading…", "در حال دانلود…") : L("Download & install", "دانلود و نصب خودکار");
    }
    async Task RunUpdateCheckAsync(bool manual)
    {
        if (updateChecking) return;
        updateChecking = true;
        if (manual)
        {
            CheckUpdateBtn.IsEnabled = false;
            AboutUpdateStatus.Visibility = Visibility.Visible;
            AboutUpdateStatus.Foreground = Dim;
            AboutUpdateStatus.Text = L("Checking GitHub for updates…", "در حال بررسی نسخه‌ی جدید از گیت‌هاب…");
        }
        try
        {
            var res = await Updater.CheckAsync();
            if (res.UpdateAvailable && res.Release != null)
            {
                pendingUpdate = res.Release;
                RefreshUpdateLabels();
                if (manual)
                {
                    AboutUpdateStatus.Foreground = Emerald;
                    AboutUpdateStatus.Text = L($"New version {res.Release.Tag} available!", "نسخه‌ی جدید " + res.Release.Tag + " آماده دانلود است!");
                    AboutPane.Visibility = Visibility.Collapsed;
                    OpenUpdateModal(this, new RoutedEventArgs());
                }
            }
            else if (manual)
            {
                AboutUpdateStatus.Visibility = Visibility.Visible;
                if (res.Error != null)
                {
                    AboutUpdateStatus.Foreground = Amber;
                    AboutUpdateStatus.Text = L($"Could not check updates: {res.Error}", $"خطا در بررسی آپدیت: {res.Error}");
                }
                else
                {
                    AboutUpdateStatus.Foreground = Emerald;
                    AboutUpdateStatus.Text = L($"You are on the latest version ({Updater.CurrentVersionText}) ✓", $"شما روی آخرین نسخه هستید ({Updater.CurrentVersionText}) ✓");
                }
            }
        }
        finally
        {
            updateChecking = false;
            if (manual) CheckUpdateBtn.IsEnabled = true;
        }
    }
    async void CheckUpdateManual(object o, RoutedEventArgs e) => await RunUpdateCheckAsync(true);
    void OpenUpdateModal(object o, RoutedEventArgs e)
    {
        if (pendingUpdate == null) return;
        UpdateErrText.Visibility = Visibility.Collapsed;
        UpdateProgressArea.Visibility = updateDownloading ? Visibility.Visible : Visibility.Collapsed;
        RefreshUpdateLabels();
        UiFx.ShowModal(UpdatePane, UpdateCard);
    }
    void CloseUpdateModal(object o, RoutedEventArgs e)
    {
        if (updateDownloading) return;
        UiFx.HideModal(UpdatePane, UpdateCard);
    }
    void UpdateSecondaryClick(object o, RoutedEventArgs e)
    {
        if (updateDownloading)
        {
            try { updateCts?.Cancel(); } catch { }
            return;
        }
        OpenSafeUrl(pendingUpdate?.PageUrl, Updater.RepoUrl);
    }
    async void InstallUpdateClick(object o, RoutedEventArgs e)
    {
        if (pendingUpdate == null || updateDownloading) return;
        if (Game.Running)
        {
            UpdateErrText.Text = L("Close Zero Hour before installing an update.", "قبل از نصب آپدیت، ابتدا بازی زیرو آور را ببندید.");
            UpdateErrText.Visibility = Visibility.Visible;
            return;
        }
        updateDownloading = true;
        updateCts = new CancellationTokenSource();
        UpdateErrText.Visibility = Visibility.Collapsed;
        UpdateProgressArea.Visibility = Visibility.Visible;
        UpdateInstallBtn.IsEnabled = false;
        UpdateCloseX.IsEnabled = false;
        RefreshUpdateLabels();
        try
        {
            var progress = new Progress<DownloadProgress>(p =>
            {
                UpdatePctText.Text = p.Percent + "%";
                UpdateStageText.Text = L(p.StageEn, p.StageFa);
                UpdateBarFillCol.Width = new GridLength(Math.Clamp(p.Percent, 0, 100), GridUnitType.Star);
                UpdateBarRestCol.Width = new GridLength(100 - Math.Clamp(p.Percent, 0, 100), GridUnitType.Star);
                UpdateBarFill.Background = p.Percent >= 100 ? Emerald : AccentPrimary;
            });
            var localSetup = await Updater.DownloadAndVerifyAsync(pendingUpdate, progress, updateCts.Token);
            Stop(null, null);
            if (engine != null && !engine.WaitForExit(1500)) try { engine.Kill(); } catch { }
            Save();
            Updater.LaunchInstaller(localSetup);
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException)
        {
            UpdateErrText.Text = L("Download cancelled.", "دانلود لغو شد.");
            UpdateErrText.Visibility = Visibility.Visible;
        }
        catch (Win32Exception)
        {
            UpdateErrText.Text = L("Administrator approval was cancelled. Click Download & install to retry.", "مجوز مدیر سیستم لغو شد. برای ادامه دوباره روی دانلود و نصب بزنید.");
            UpdateErrText.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            UpdateErrText.Text = L($"Update failed: {ex.Message}", $"خطا در دریافت آپدیت: {ex.Message}");
            UpdateErrText.Visibility = Visibility.Visible;
        }
        finally
        {
            updateDownloading = false;
            updateCts?.Dispose(); updateCts = null;
            UpdateInstallBtn.IsEnabled = true;
            UpdateCloseX.IsEnabled = true;
            RefreshUpdateLabels();
        }
    }
    void OpenPatchNotes(object o, RoutedEventArgs e)
    {
        var p = Path.Combine(AppContext.BaseDirectory, "docs", "PATCHNOTES.md");
        if (!File.Exists(p)) p = Path.Combine(AppContext.BaseDirectory, "..", "..", "docs", "PATCHNOTES.md");
        if (File.Exists(p)) try { Process.Start(new ProcessStartInfo(p) { UseShellExecute = true }); return; } catch { }
        ShowNote(L("Patch notes file not found.", "فایل یادداشت تغییرات پیدا نشد."));
    }
    void OpenLicenses(object o, RoutedEventArgs e)
    {
        var p = Path.Combine(AppContext.BaseDirectory, "licenses");
        if (Directory.Exists(p)) try { Process.Start(new ProcessStartInfo(p) { UseShellExecute = true }); return; } catch { }
        ShowNote(L("Licenses folder not found.", "پوشه لایسنس‌ها پیدا نشد."));
    }
    void UninstallApp(object o, RoutedEventArgs e)
    {
        try
        {
            var unins = Path.Combine(AppContext.BaseDirectory, "unins000.exe");
            if (!File.Exists(unins))
            {
                Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true });
                return;
            }
            if (MessageBox.Show(this, L("Uninstall GENLINK, its virtual TAP adapter, and its firewall rules?", "برنامه GENLINK، کارت شبکه مجازی و رول‌های فایروال به‌طور کامل حذف شوند؟"), "GENLINK", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            if (File.Exists(Ini.Text) && File.Exists(Game.Backup(Ini.Text)) && !Game.Running)
            {
                if (MessageBox.Show(this, L("Restore your original Zero Hour Options.ini before uninstalling?", "قبل از حذف، فایل Options.ini اولیه‌ی بازی هم به حالت قبل برگردد؟"), "GENLINK", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                {
                    try { Game.Restore(Ini.Text); ipApplied = ""; } catch { }
                }
            }
            Stop(null, null);
            if (engine != null && !engine.WaitForExit(1500)) try { engine.Kill(); } catch { }
            Process.Start(new ProcessStartInfo(unins) { WorkingDirectory = AppContext.BaseDirectory, UseShellExecute = true });
            Application.Current.Shutdown();
        }
        catch (Exception ex) { ShowNote(ex.Message, true); }
    }
    async void SaveSettings(object o, RoutedEventArgs e)
    {
        try
        {
            Extra(); UiFx.HideModal(SettingsPane, SettingsCard); Save(); UpdateMode(); ipApplied = ""; gameNote = ""; await Scan();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "GENLINK"); }
    }
    async void Detect(object o, RoutedEventArgs e) => await Find(true);
    void Browse(TextBox box, string file)
    {
        var picker = new OpenFileDialog { Filter = file + "|" + file, CheckFileExists = true };
        if (picker.ShowDialog(this) == true) box.Text = picker.FileName;
    }
    void BrowseExe(object o, RoutedEventArgs e) => Browse(Exe, "generals.exe");
    void BrowseIni(object o, RoutedEventArgs e) { Browse(Ini, "Options.ini"); SyncAltMouseCheck(); }
    void Restore(object o, RoutedEventArgs e)
    {
        try
        {
            if (engine != null || Game.Running) throw new IOException(L("Disconnect and close the game first.", "ابتدا اتصال را قطع کن و بازی را ببند."));
            if (MessageBox.Show(this, L("Restore the first saved Options.ini? A copy of current settings will be kept.", "تنظیمات اولیه بازیابی شود؟ از تنظیمات فعلی نسخهٔ پشتیبان نگه داشته می‌شود."), "GENLINK", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            Game.Restore(Ini.Text); ipApplied = ""; gameNote = ""; SyncAltMouseCheck();
            MessageBox.Show(this, L("Original settings restored.", "تنظیمات اولیه بازیابی شد."), "GENLINK");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "GENLINK"); }
    }
    void ToggleWindowed(object o, RoutedEventArgs e)
    {
        var v = (o as CheckBox)?.IsChecked == true;
        WindowedQuick.IsChecked = v;
        WindowedOpt.IsChecked = v;
        Save();
    }
    void ToggleAltMouse(object o, RoutedEventArgs e)
    {
        try
        {
            if (Game.Running) throw new IOException(L("Close Zero Hour before changing Options.ini.", "قبل از تغییر Options.ini ابتدا بازی را ببند."));
            if (!File.Exists(Ini.Text))
            {
                var (sw, sh) = PhysicalScreenSize();
                Ini.Text = Game.EnsureOptions(Ini.Text, "0.0.0.0", sw, sh);
                Save();
            }
            var on = AltMouseOpt.IsChecked == true;
            Game.SetOption(Ini.Text, "UseAlternateMouse", on ? "yes" : "no");
            ShowNote(on ? L("Modern right-click movement enabled in Options.ini ✓", "کنترل مدرن با کلیک راست در Options.ini فعال شد ✓")
                        : L("Classic left-click movement restored in Options.ini ✓", "کنترل کلاسیک کلیک چپ در Options.ini فعال شد ✓"));
        }
        catch (Exception ex)
        {
            SyncAltMouseCheck();
            MessageBox.Show(this, ex.Message, "GENLINK");
        }
    }
    void BoostGraphics(object o, RoutedEventArgs e)
    {
        try
        {
            if (Game.Running) throw new IOException(L("Close Zero Hour before updating graphics settings.", "قبل از اعمال تنظیمات گرافیکی ابتدا بازی را ببند."));
            if (!File.Exists(Ini.Text))
            {
                var (sw, sh) = PhysicalScreenSize();
                Ini.Text = Game.EnsureOptions(Ini.Text, "0.0.0.0", sw, sh);
                Save();
            }
            Game.ApplyQualityPreset(Ini.Text);
            ShowNote(L("Sharp texture preset applied (TextureReduction=0, High LOD, AA=2) ✓", "کیفیت حداکثری تکسچر در Options.ini اعمال شد (TextureReduction=0 و LOD=High) ✓"));
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "GENLINK"); }
    }
    void RepairIni(object o, RoutedEventArgs e)
    {
        try
        {
            if (Game.Running) throw new IOException(L("Close Zero Hour before repairing Options.ini / Network.ini.", "قبل از تعمیر فایل‌های تنظیمات، بازی را ببند."));
            var targetIp = current.State == "Online" && current.IP != "" ? current.IP : "0.0.0.0";
            var (sw, sh) = PhysicalScreenSize();
            var path = Game.EnsureOptions(Ini.Text, targetIp, sw, sh);
            Ini.Text = path;
            if (current.State == "Online" && current.IP != "") { Game.Apply(path, current.IP); ipApplied = current.IP; gameNote = ""; }
            var cleared = Game.ClearNetworkCache(path);
            SyncAltMouseCheck(); Save(); Render(current);
            MessageBox.Show(this, cleared ?
                L($"Options.ini verified/created at:\n{path}\n\nStale Network.ini cache was backed up and cleared.", $"فایل Options.ini بررسی/ساخته شد:\n{path}\n\nفایل کش Network.ini هم بکاپ گرفته و پاکسازی شد.") :
                L($"Options.ini verified/created at:\n{path}", $"فایل Options.ini بررسی/ساخته شد:\n{path}"), "GENLINK");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "GENLINK"); }
    }
    async void GenerateCdKey(object o, RoutedEventArgs e)
    {
        try
        {
            if (Game.Running) throw new IOException(L("Close Zero Hour before changing its LAN serial key.", "قبل از تغییر سریال‌کی بازی، ابتدا بازی را ببند."));
            if (MessageBox.Show(this, L("Generate a unique 20-character LAN serial key in Registry (ergc) to prevent \"Serial already in use\" errors?\n\nYour previous key will be backed up in LocalAppData.",
                "یک سریال‌کی یکتای ۲۰ کاراکتری در رجیستری (ergc) ساخته شود تا خطای «سریال تکراری» در شبکه لن رفع شود؟\n\nاز کلید قبلی شما در LocalAppData بکاپ گرفته می‌شود."), "GENLINK", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            var oldKey = Game.ReadSerial();
            Directory.CreateDirectory(Folder);
            var backupFile = Path.Combine(Folder, "ergc.backup.txt");
            if (oldKey != "" && !File.Exists(backupFile)) File.WriteAllText(backupFile, oldKey);
            var newKey = Game.GenerateSerial();
            if (!System.Text.RegularExpressions.Regex.IsMatch(newKey, "^[A-Z0-9]{20}$"))
                throw new InvalidOperationException("Invalid generated serial format.");
            var sb = new StringBuilder();
            sb.AppendLine("$ErrorActionPreference='Stop'");
            sb.AppendLine("$p='HKLM:\\SOFTWARE\\WOW6432Node\\Electronic Arts\\EA Games\\Command and Conquer Generals Zero Hour\\ergc'");
            sb.AppendLine("New-Item -Path $p -Force | Out-Null");
            sb.AppendLine($"Set-ItemProperty -Path $p -Name '(default)' -Value '{newKey}'");
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(sb.ToString()));
            var proc = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}")
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
            });
            if (proc != null) await proc.WaitForExitAsync();
            if (proc == null || proc.ExitCode != 0) throw new IOException(L("Registry update failed or was denied.", "به‌روزرسانی رجیستری انجام نشد."));
            await Scan();
            ShowNote(L("Unique Zero Hour CD key saved ✓ Reconnect if you are already in a room.",
                "سریال‌کی یکتای زیرو آور ذخیره شد ✓ اگر هم‌اکنون در اتاق هستید، یک‌بار قطع و وصل شوید."));
        }
        catch (Win32Exception)
        {
            ShowNote(L("Administrator approval was cancelled.", "مجوز مدیر سیستم لغو شد."));
        }
        catch (Exception ex)
        {
            ShowNote(ex.Message, true);
        }
    }
    void LaunchGame(object o, RoutedEventArgs e)
    {
        try
        {
            if (Game.Running) throw new IOException(L("The game appears to be running.", "بازی هم‌اکنون در حال اجرا است."));
            var path = Path.GetFullPath(Exe.Text);
            if (!Path.GetFileName(path).Equals("generals.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) throw new IOException(L("Select generals.exe in Settings.", "فایل generals.exe را در تنظیمات انتخاب کن."));
            if (current.State == "Online" && Auto.IsChecked == true)
            {
                ConfigureIP(current.IP); if (gameNote != "") return;
            }
            var args = new List<string>();
            if (WindowedOpt.IsChecked == true) args.Add("-win");
            if (QuickstartOpt.IsChecked == true) args.Add("-quickstart");
            var psi = new ProcessStartInfo(path)
            {
                WorkingDirectory = Path.GetDirectoryName(path)!,
                UseShellExecute = true,
                Arguments = string.Join(" ", args)
            };
            Process.Start(psi);
        }
        catch (Exception ex) { ShowNote(ex.Message, true); }
    }

    async void FixNetwork(object o, RoutedEventArgs e)
    {
        try
        {
            var nic = FindVirtualAdapter();
            var nicName = nic?.Name ?? "GENLINK LAN";
            var engineExe = EnginePath();
            var gameExe = File.Exists(Exe.Text) ? Path.GetFullPath(Exe.Text) : "";
            var gameDat = gameExe != "" ? Path.Combine(Path.GetDirectoryName(gameExe)!, "game.dat") : "";
            if (!File.Exists(gameDat)) gameDat = "";
            static string PsQuote(string s) => "'" + s.Replace("'", "''") + "'";
            var sb = new StringBuilder();
            sb.AppendLine("$ErrorActionPreference='SilentlyContinue'");
            sb.AppendLine($"Set-NetIPInterface -InterfaceAlias {PsQuote(nicName)} -AddressFamily IPv4 -InterfaceMetric 1");
            sb.AppendLine($"foreach ($p in '255.255.255.255/32','224.0.0.0/4') {{ Set-NetRoute -InterfaceAlias {PsQuote(nicName)} -DestinationPrefix $p -RouteMetric 0 -PolicyStore ActiveStore }}");
            sb.AppendLine($"Set-NetConnectionProfile -InterfaceAlias {PsQuote(nicName)} -NetworkCategory Private");
            sb.AppendLine("Remove-NetFirewallRule -DisplayName 'GENLINK LAN Engine','GENLINK LAN Game UDP','GENLINK LAN Game ICMP','GENLINK LAN Generals','GENLINK LAN GameDat','WARFYNX LAN Engine','WARFYNX LAN Game UDP','WARFYNX LAN Game ICMP','WARFYNX LAN Generals','WARFYNX LAN GameDat'");
            sb.AppendLine($"New-NetFirewallRule -DisplayName 'GENLINK LAN Engine' -Direction Inbound -Action Allow -Program {PsQuote(engineExe)} -Profile Any -Enabled True | Out-Null");
            sb.AppendLine("New-NetFirewallRule -DisplayName 'GENLINK LAN Game UDP' -Direction Inbound -Action Allow -Protocol UDP -LocalPort 8086-8094 -RemoteAddress 10.214.73.0/28 -Profile Any -Enabled True | Out-Null");
            sb.AppendLine("New-NetFirewallRule -DisplayName 'GENLINK LAN Game ICMP' -Direction Inbound -Action Allow -Protocol ICMPv4 -IcmpType 8 -RemoteAddress 10.214.73.0/28 -Profile Any -Enabled True | Out-Null");
            if (gameExe != "")
            {
                sb.AppendLine($"Get-NetFirewallApplicationFilter | Where-Object {{ $_.Program -eq {PsQuote(gameExe)} }} | Get-NetFirewallRule | Where-Object {{ $_.Action -eq 'Block' }} | Remove-NetFirewallRule");
                sb.AppendLine($"New-NetFirewallRule -DisplayName 'GENLINK LAN Generals' -Direction Inbound -Action Allow -Program {PsQuote(gameExe)} -Profile Any -Enabled True | Out-Null");
            }
            if (gameDat != "")
            {
                sb.AppendLine($"Get-NetFirewallApplicationFilter | Where-Object {{ $_.Program -eq {PsQuote(gameDat)} }} | Get-NetFirewallRule | Where-Object {{ $_.Action -eq 'Block' }} | Remove-NetFirewallRule");
                sb.AppendLine($"New-NetFirewallRule -DisplayName 'GENLINK LAN GameDat' -Direction Inbound -Action Allow -Program {PsQuote(gameDat)} -Profile Any -Enabled True | Out-Null");
            }
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(sb.ToString()));
            var proc = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}")
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
            });
            if (proc != null) await proc.WaitForExitAsync();
            vpnNoteDismissed = false;
            RefreshVpnNote();
            ShowNote(L($"Applied LAN broadcast priority on {nicName} (metric 1, broadcast route 0), Private profile, and Windows Firewall rules ✓",
                $"اولویت Broadcast بازی روی {nicName} (metric 1 و route 0)، پروفایل Private و قوانین فایروال ویندوز با موفقیت اعمال شد ✓"));
        }
        catch (Win32Exception)
        {
            ShowNote(L("Administrator approval was cancelled.", "مجوز مدیر سیستم لغو شد."));
        }
        catch (Exception ex)
        {
            ShowNote(ex.Message, true);
        }
    }

    async void Diagnostics(object o, RoutedEventArgs e)
    {
        DiagOutput.Text = L("Running diagnostics…", "در حال بررسی شبکه…");
        UiFx.ShowModal(DiagPane, DiagCard);
        var text = new StringBuilder();
        try
        {
            text.AppendLine("Version       : GENLINK " + Updater.CurrentVersionText + $" ({ActiveTheme.NameEn})");
            var nic = FindVirtualAdapter();
            text.AppendLine("TAP Adapter   : " + (nic != null ? $"{nic.Name} ({nic.OperationalStatus})" : "Missing (Run GENLINK Setup)"));
            if (nic != null)
            {
                var prop = nic.GetIPProperties();
                var v4 = string.Join(", ", prop.UnicastAddresses.Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Select(a => a.Address));
                text.AppendLine("IPv4          : " + (v4 == "" ? "(waiting for room)" : v4));
                text.AppendLine("Gateways      : " + prop.GatewayAddresses.Count);
            }
            var vpns = CompetingVpns();
            text.AppendLine("Other VPNs    : " + (vpns.Count == 0 ? "None" : string.Join(", ", vpns)));
            var fwPort = Game.FirewallPort(Ini.Text);
            text.AppendLine("Allowed Ports : UDP 8086-8094, ICMP" + (fwPort > 0 ? $", Override {fwPort}" : ""));
            if (Traffic.Text != "") text.AppendLine("Traffic       : " + Traffic.Text);
            text.AppendLine("Zero Hour     : " + (inspection.Build == "" ? "Not detected" : inspection.Build + (inspection.Mods ? " (Mods)" : "") + (inspection.HasGenTool ? " [GenTool]" : "")));
            text.AppendLine("Serial (ergc) : " + (inspection.SerialHash == "" ? "Missing" : inspection.SerialHash));
            text.AppendLine("Launch Flags  : " + ((WindowedOpt.IsChecked == true ? "-win " : "") + (QuickstartOpt.IsChecked == true ? "-quickstart" : "")).Trim());
            text.AppendLine("Options.ini   : " + (File.Exists(Ini.Text) ? Ini.Text : "Will auto-create"));
            if ((current.Players ?? []).Length > 0)
            {
                text.AppendLine();
                text.AppendLine("Players:");
                foreach (var p in current.Players!) text.AppendLine($"  #{p.Slot}  {p.IP,-14}  {p.Path,-11}  {(p.Ping >= 0 ? p.Ping + " ms" : "—"),-8}  {p.Faction,-5}  {p.Build}");
            }
            text.AppendLine();
            var domain = creating ? (Dedicated.IsChecked == true ? Endpoint.Text : DefaultHubDomain) : Endpoint.Text.Split('@').Last();
            if (!creating && (Endpoint.Text.StartsWith("GL2-") || Endpoint.Text.StartsWith("WF2-")))
            {
                text.AppendLine("Mode          : Home hosting (Cloudflare Quick Tunnel)");
                text.AppendLine("Status        : " + StateText.Text);
            }
            else if (domain != "")
            {
                using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
                var watch = Stopwatch.StartNew();
                var result = await http.GetStringAsync("https://" + Domain(domain) + "/health");
                text.AppendLine((string.Equals(domain, DefaultHubDomain, StringComparison.OrdinalIgnoreCase) ? "Frankfurt Hub : " : "VPS HTTPS     : ") + (result.Trim() == "ok" ? watch.ElapsedMilliseconds + " ms" : "Unexpected response"));
            }
            else text.AppendLine("Mode          : VPS (enter domain to test HTTPS)");
        }
        catch (Exception ex) { text.AppendLine("Error         : " + ex.Message); }
        DiagOutput.Text = text.ToString().TrimEnd();
    }
    void CloseDiag(object o, RoutedEventArgs e) => UiFx.HideModal(DiagPane, DiagCard);
    async void CopyDiag(object o, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(DiagOutput.Text);
            CopyDiagText.Text = L("Copied ✓", "کپی شد ✓");
            await Task.Delay(1500);
            CopyDiagText.Text = L("Copy report", "کپی گزارش");
        }
        catch { }
    }
}
