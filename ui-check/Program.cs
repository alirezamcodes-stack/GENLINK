using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Reflection;
using System.IO;
using Warfynx;
class UiTest
{
    [STAThread] static void Main(){
        var app=new App();app.InitializeComponent();
        var w=new MainWindow();
        var grid=(Grid)w.Content;
        static void InvalidateAll(DependencyObject d){
            if(d is UIElement u){u.InvalidateMeasure();u.InvalidateArrange();}
            int n=VisualTreeHelper.GetChildrenCount(d);
            for(int i=0;i<n;i++)InvalidateAll(VisualTreeHelper.GetChild(d,i));
        }
        var size=new Size(1160,820);
        void Save(string file){
            InvalidateAll(grid);
            grid.Measure(size);
            grid.Arrange(new Rect(size));
            grid.UpdateLayout();
            var bmp=new RenderTargetBitmap((int)size.Width,(int)size.Height,96,96,PixelFormats.Pbgra32);
            bmp.Render(grid);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
            using var stream=File.Create(file);enc.Save(stream);
        }
        var t=typeof(MainWindow);
        var fFa=t.GetField("fa",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var mTr=t.GetMethod("Translate",BindingFlags.NonPublic|BindingFlags.Instance)!;
        fFa.SetValue(w,false);
        mTr.Invoke(w,null);
        Save("ui-en.png");
        fFa.SetValue(w,true);
        mTr.Invoke(w,null);
        ((Button)w.FindName("Join")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Save("ui-fa.png");

        var audit=Environment.GetEnvironmentVariable("UI_AUDIT_DIR");
        if(!string.IsNullOrEmpty(audit)){
            Directory.CreateDirectory(audit);
            // Render Online Active Squad view (FA & EN) with realistic players
            var mRender=t.GetMethod("Render",BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.DeclaredOnly)!;
            var fHome=t.GetField("lastHome",BindingFlags.NonPublic|BindingFlags.Instance)!;
            var fIp=t.GetField("ipApplied",BindingFlags.NonPublic|BindingFlags.Instance)!;
            fHome.SetValue(w,true);
            fIp.SetValue(w,"10.214.73.1");
            var snapType=t.Assembly.GetType("Warfynx.Snapshot")!;
            var plType=t.Assembly.GetType("Warfynx.Player")!;
            var players=Array.CreateInstance(plType,4);
            players.SetValue(Activator.CreateInstance(plType,1,"Alireza","10.214.73.1","Local","1.04",-1,-1,-1),0);
            players.SetValue(Activator.CreateInstance(plType,2,"Parsa_ZH","10.214.73.2","Direct","1.04",42,3,0),1);
            players.SetValue(Activator.CreateInstance(plType,3,"Kian_GLA","10.214.73.3","Host relay","1.04",118,9,2),2);
            players.SetValue(Activator.CreateInstance(plType,4,"Reza_USA","10.214.73.4","Direct","1.04",186,14,10),3);
            var snap=Activator.CreateInstance(snapType,"Online","","GL2-ABCDEFGH23456789ABCDEFGH23@tactical-lan-room.ExamplePinnedSha256KeyHashHere0123456789AB","10.214.73.1",1,false,players,(ulong)14820,(ulong)14792,(ulong)3);
            mRender.Invoke(w,[snap]);
            Save(Path.Combine(audit,"ui-online-fa.png"));
            fFa.SetValue(w,false);
            mTr.Invoke(w,null);
            Save(Path.Combine(audit,"ui-online-en.png"));

            // Settings, About & Update modals in FA
            fFa.SetValue(w,true);
            mTr.Invoke(w,null);
            ((Border)w.FindName("SettingsPane")).Visibility=Visibility.Visible;
            Save(Path.Combine(audit,"ui-settings-fa.png"));
            ((Border)w.FindName("SettingsPane")).Visibility=Visibility.Collapsed;
            ((Border)w.FindName("AboutPane")).Visibility=Visibility.Visible;
            Save(Path.Combine(audit,"ui-about-fa.png"));
            ((Border)w.FindName("AboutPane")).Visibility=Visibility.Collapsed;

            // Update modal (FA & EN) with realistic release + progress bar
            var relType=t.Assembly.GetType("Warfynx.ReleaseInfo")!;
            var sampleRel=Activator.CreateInstance(relType,
                "v0.6.0", new Version(0,6,0), "GENLINK v0.6.0",
                "• Auto-Updater with SHA-256 verification and silent relaunch\n• Improved Iran-ISP anti-jitter pacing & faster Direct recovery\n• Live 6-stage network pre-flight checklist",
                "https://github.com/alirezamcodes-stack/GENLINK/releases/tag/v0.6.0",
                "https://github.com/alirezamcodes-stack/GENLINK/releases/download/v0.6.0/GENLINK-Setup.exe",
                (long)(72.4*1024*1024),
                "https://github.com/alirezamcodes-stack/GENLINK/releases/download/v0.6.0/SHA256SUMS.txt",
                (DateTimeOffset?)new DateTimeOffset(2026,12,15,12,0,0,TimeSpan.Zero));
            var fAvail=t.GetField("pendingUpdate",BindingFlags.NonPublic|BindingFlags.Instance)!;
            var mPopulate=t.GetMethod("RefreshUpdateLabels",BindingFlags.NonPublic|BindingFlags.Instance)!;
            fAvail.SetValue(w,sampleRel);
            mPopulate.Invoke(w,null);
            ((StackPanel)w.FindName("UpdateProgressArea")).Visibility=Visibility.Visible;
            ((TextBlock)w.FindName("UpdateStageText")).Text="در حال دانلود آپدیت… 49.2 از 72.4 مگابایت";
            ((TextBlock)w.FindName("UpdatePctText")).Text="68%";
            ((ColumnDefinition)w.FindName("UpdateBarFillCol")).Width=new GridLength(68,GridUnitType.Star);
            ((ColumnDefinition)w.FindName("UpdateBarRestCol")).Width=new GridLength(32,GridUnitType.Star);
            ((Border)w.FindName("UpdatePane")).Visibility=Visibility.Visible;
            Save(Path.Combine(audit,"ui-update-fa.png"));
            fFa.SetValue(w,false);
            mTr.Invoke(w,null);
            mPopulate.Invoke(w,null);
            ((TextBlock)w.FindName("UpdateStageText")).Text="Downloading update… 49.2 / 72.4 MB";
            Save(Path.Combine(audit,"ui-update-en.png"));
            ((Border)w.FindName("UpdatePane")).Visibility=Visibility.Collapsed;

            // Live 6-stage loading screen (FA) & Error + Auto-fix screen (FA)
            var mReset=t.GetMethod("ResetStages",BindingFlags.NonPublic|BindingFlags.Instance)!;
            var mSet=t.GetMethod("SetStage",BindingFlags.NonPublic|BindingFlags.Instance)!;
            var mFail=t.GetMethod("FailStage",BindingFlags.NonPublic|BindingFlags.Instance)!;
            var fBusy=t.GetField("preflightBusy",BindingFlags.NonPublic|BindingFlags.Instance)!;
            var stageEnum=t.GetNestedType("StageState",BindingFlags.NonPublic)!;
            var stDone=Enum.Parse(stageEnum,"Done");
            var stActive=Enum.Parse(stageEnum,"Active");

            fFa.SetValue(w,true);
            mReset.Invoke(w,[true,true]);
            fBusy.SetValue(w,true);
            mSet.Invoke(w,[0,stDone,"No stale processes ✓","پردازش بازمانده‌ای نبود ✓",20]);
            mSet.Invoke(w,[1,stDone,"GENLINK LAN ready ✓","کارت شبکه GENLINK LAN آماده ✓",38]);
            mSet.Invoke(w,[2,stDone,"Internet & Cloudflare OK (44 ms) ✓","اینترنت و Cloudflare برقرار (44 ms) ✓",54]);
            mSet.Invoke(w,[3,stActive,"Verifying public tunnel…","تست دسترسی عمومی تانل…",74]);
            mRender.Invoke(w,[Activator.CreateInstance(snapType,"Hosting","Verifying public tunnel reachability","","",0,false,null,(ulong)0,(ulong)0,(ulong)0)]);
            Save(Path.Combine(audit,"ui-loading-fa.png"));

            fBusy.SetValue(w,false);
            mReset.Invoke(w,[true,true]);
            mSet.Invoke(w,[0,stDone,"Closed 1 stale process ✓","تعداد 1 پردازش بازمانده بسته شد ✓",20]);
            mFail.Invoke(w,[1,"Legacy adapter \"WARFYNX LAN\" conflicts with 10.214.73.0/28.","کارت شبکه قدیمی «WARFYNX LAN» هنوز روی سیستم باقی مانده و با رنج 10.214.73.0/28 تداخل دارد. روی دکمه‌ی نارنجی زیر بزنید تا خودکار پاک شود و بلافاصله متصل شوید.","legacy-tap"]);
            mRender.Invoke(w,[Activator.CreateInstance(snapType,"","","","",0,false,null,(ulong)0,(ulong)0,(ulong)0)]);
            Save(Path.Combine(audit,"ui-error-autofix-fa.png"));
        }
        Console.WriteLine("WPF dashboard rendered in both languages.");
    }
}
