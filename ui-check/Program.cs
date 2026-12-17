using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Reflection;
using System.IO;
using Warfynx;

class UiTest
{
    [STAThread] static void Main()
    {
        var app = new App(); app.InitializeComponent();
        var w = new MainWindow();
        var grid = (Grid)w.Content;
        static void InvalidateAll(DependencyObject d)
        {
            if (d is UIElement u) { u.InvalidateMeasure(); u.InvalidateArrange(); }
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++) InvalidateAll(VisualTreeHelper.GetChild(d, i));
        }
        var size = new Size(1120, 756);
        void Save(string file)
        {
            InvalidateAll(grid);
            grid.Measure(size);
            grid.Arrange(new Rect(size));
            grid.UpdateLayout();
            var bmp = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(grid);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
            using var stream = File.Create(file); enc.Save(stream);
        }

        var t = typeof(MainWindow);
        var fFa = t.GetField("fa", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var mTr = t.GetMethod("Translate", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var mApplyTheme = t.GetMethod("ApplyTheme", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var mTab = t.GetMethod("SelectSettingsTabIndex", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var mWizStep = t.GetMethod("SetWizardStep", BindingFlags.NonPublic | BindingFlags.Instance)!;

        // Default idle EN + FA
        mApplyTheme.Invoke(w, ["ember", false]);
        fFa.SetValue(w, false);
        mTr.Invoke(w, null);
        Save("ui-en.png");
        fFa.SetValue(w, true);
        mTr.Invoke(w, null);
        Save("ui-fa.png");

        var audit = Environment.GetEnvironmentVariable("UI_AUDIT_DIR");
        if (!string.IsNullOrEmpty(audit))
        {
            Directory.CreateDirectory(audit);
            Save(Path.Combine(audit, "ui-idle-fa.png"));

            // Also capture with Winter Snow explicitly ON so we visually verify snow & frost rim
            var fSnow = t.GetField("snowEnabled", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var mSnow = t.GetMethod("ApplySnowVisual", BindingFlags.NonPublic | BindingFlags.Instance)!;
            fSnow.SetValue(w, true);
            mSnow.Invoke(w, null);
            Save(Path.Combine(audit, "ui-idle-snow-fa.png"));

            // Online Active Squad view with all 4 Faction Crests (Ember, USA, China, GLA)
            var mRender = t.GetMethod("Render", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)!;
            var fHome = t.GetField("lastHome", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var fRoomDomain = t.GetField("roomDomain", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var fIp = t.GetField("ipApplied", BindingFlags.NonPublic | BindingFlags.Instance)!;
            fHome.SetValue(w, false);
            fRoomDomain.SetValue(w, "genlink-hub.onrender.com");
            fIp.SetValue(w, "10.214.73.1");
            var snapType = t.Assembly.GetType("Warfynx.Snapshot")!;
            var plType = t.Assembly.GetType("Warfynx.Player")!;
            var players = Array.CreateInstance(plType, 4);
            players.SetValue(Activator.CreateInstance(plType, 1, "Alireza", "10.214.73.1", "Local", "1.04", -1, -1, -1, "ember"), 0);
            players.SetValue(Activator.CreateInstance(plType, 2, "Omid", "10.214.73.2", "Direct", "1.04", 42, 3, 0, "usa"), 1);
            players.SetValue(Activator.CreateInstance(plType, 3, "Arash", "10.214.73.3", "Host relay", "1.04", 118, 9, 2, "china"), 2);
            players.SetValue(Activator.CreateInstance(plType, 4, "Reza_GLA", "10.214.73.4", "Direct", "1.04", 174, 12, 8, "gla"), 3);
            var snap = Activator.CreateInstance(snapType, "Online", "", "8K4M2P9Q", "10.214.73.1", 1, false, players, (ulong)14820, (ulong)14792, (ulong)3);

            // 1. Ember Tactical (FA + EN)
            fFa.SetValue(w, true);
            mTr.Invoke(w, null);
            mRender.Invoke(w, [snap]);
            Save(Path.Combine(audit, "ui-online-ember-fa.png"));

            // 2. USA Cobalt Theme
            mApplyTheme.Invoke(w, ["usa", false]);
            Save(Path.Combine(audit, "ui-theme-usa-fa.png"));

            // 3. China Crimson Theme
            mApplyTheme.Invoke(w, ["china", false]);
            Save(Path.Combine(audit, "ui-theme-china-fa.png"));

            // 4. GLA Emerald Theme
            mApplyTheme.Invoke(w, ["gla", false]);
            Save(Path.Combine(audit, "ui-theme-gla-fa.png"));

            // Reset to Ember for modal audits
            mApplyTheme.Invoke(w, ["ember", false]);

            // 3-Tab Settings Modal (Game + Network + Theme tabs) & About Modal
            ((Border)w.FindName("SettingsPane")).Visibility = Visibility.Visible;
            mTab.Invoke(w, [0, false]);
            Save(Path.Combine(audit, "ui-settings-game-fa.png"));
            mTab.Invoke(w, [1, false]);
            Save(Path.Combine(audit, "ui-settings-net-fa.png"));
            mTab.Invoke(w, [2, false]);
            Save(Path.Combine(audit, "ui-settings-theme-fa.png"));
            ((Border)w.FindName("SettingsPane")).Visibility = Visibility.Collapsed;

            var repoType = t.Assembly.GetType("Warfynx.RepoInfo")!;
            var sampleRepo = Activator.CreateInstance(repoType, "alirezamcodes-stack/GENLINK", "Zero Hour Virtual LAN", "MIT", "MIT License", 12, "https://alirezamcodes-stack.github.io/GENLINK/", (DateTimeOffset?)new DateTimeOffset(2026, 12, 13, 14, 0, 0, TimeSpan.Zero));
            var mRenderRepo = t.GetMethod("RenderRepoInfo", BindingFlags.NonPublic | BindingFlags.Instance)!;
            mRenderRepo.Invoke(w, [sampleRepo]);
            ((Border)w.FindName("AboutPane")).Visibility = Visibility.Visible;
            Save(Path.Combine(audit, "ui-about-fa.png"));
            ((Border)w.FindName("AboutPane")).Visibility = Visibility.Collapsed;

            // 2-Step First-Run Setup Wizard (Step 1 + Step 2)
            ((Border)w.FindName("WizardPane")).Visibility = Visibility.Visible;
            mWizStep.Invoke(w, [1, false]);
            Save(Path.Combine(audit, "ui-wizard-step1-fa.png"));
            mWizStep.Invoke(w, [2, false]);
            Save(Path.Combine(audit, "ui-wizard-step2-fa.png"));
            ((Border)w.FindName("WizardPane")).Visibility = Visibility.Collapsed;

            // Live 6-stage loading screen (FA)
            var mReset = t.GetMethod("ResetStages", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var mSet = t.GetMethod("SetStage", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var fBusy = t.GetField("preflightBusy", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var stageEnum = t.GetNestedType("StageState", BindingFlags.NonPublic)!;
            var stDone = Enum.Parse(stageEnum, "Done");
            var stActive = Enum.Parse(stageEnum, "Active");

            fFa.SetValue(w, true);
            mTr.Invoke(w, null);
            mReset.Invoke(w, [true, false]);
            fBusy.SetValue(w, true);
            mSet.Invoke(w, [0, stDone, "No stale processes ✓", "پردازش بازمانده‌ای نبود ✓", 20]);
            mSet.Invoke(w, [1, stDone, "GENLINK LAN ready ✓", "کارت شبکه GENLINK LAN آماده ✓", 38]);
            mSet.Invoke(w, [2, stDone, "Frankfurt Hub OK (44 ms) ✓", "سرور فرانکفورت برقرار (44 ms) ✓", 54]);
            mSet.Invoke(w, [3, stActive, "Creating private room…", "در حال ساخت اتاق خصوصی…", 74]);
            mRender.Invoke(w, [Activator.CreateInstance(snapType, "Connecting", "Creating room on Frankfurt Hub", "", "", 0, false, null, (ulong)0, (ulong)0, (ulong)0)]);
            Save(Path.Combine(audit, "ui-loading-fa.png"));
        }
        Console.WriteLine("WPF dashboard rendered in both languages.");
    }
}
