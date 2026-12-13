using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace Warfynx;

record Preferences(string Nick,string Server,string Game,string Ini,bool Fa,bool Auto,bool Relay,string Port,bool Dedicated=false,bool Windowed=true,bool AutoUpdate=true);
record Player(int Slot,string Name,string IP,string Path,string Build,int Ping,int Jitter,int Loss);
record Snapshot(string State="",string Detail="",string Invite="",string IP="",int Slot=0,bool Locked=false,Player[]? Players=null,ulong Sent=0,ulong Received=0,ulong Dropped=0);

public partial class MainWindow:Window
{
    static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GENLINK");
    static readonly string LegacyFolder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WARFYNX LAN");
    static readonly string PrefFile=Path.Combine(Folder,"settings.json");

    static readonly Brush Orange=BrushOf(255,138,61);
    static readonly Brush GoldLight=BrushOf(255,183,107);
    static readonly Brush OrangeBg=BrushOf(40,28,20);
    static readonly Brush OrangeBorder=BrushOf(255,138,61);
    static readonly Brush Emerald=BrushOf(52,211,153);
    static readonly Brush EmeraldBg=BrushOf(16,42,36);
    static readonly Brush EmeraldBorder=BrushOf(30,82,69);
    static readonly Brush Amber=BrushOf(251,191,36);
    static readonly Brush AmberBg=BrushOf(44,32,20);
    static readonly Brush AmberBorder=BrushOf(92,64,32);
    static readonly Brush Sky=BrushOf(96,165,250);
    static readonly Brush SkyBg=BrushOf(20,35,56);
    static readonly Brush SkyBorder=BrushOf(38,66,104);
    static readonly Brush Teal=BrushOf(125,211,252);
    static readonly Brush TealBg=BrushOf(22,38,52);
    static readonly Brush Rose=BrushOf(248,113,113);
    static readonly Brush RoseBg=BrushOf(48,24,31);
    static readonly Brush RoseBorder=BrushOf(96,42,56);
    static readonly Brush TextMain=BrushOf(245,247,252);
    static readonly Brush Dim=BrushOf(151,164,190);
    static readonly Brush Muted=BrushOf(103,116,142);
    static readonly Brush BarOff=BrushOf(38,48,68);
    static readonly Brush RowBg=BrushOf(19,25,38);
    static readonly Brush RowBorder=BrushOf(33,43,62);
    static readonly Brush SlotBg=BrushOf(26,34,50);
    static readonly Brush SlotBorder=BrushOf(44,57,82);
    static readonly Brush StepIdleBg=BrushOf(20,26,39);
    static readonly Brush StepIdleBorder=BrushOf(40,51,74);
    static readonly Brush StepLineIdle=BrushOf(32,42,62);
    static readonly Brush StatusIdleBg=BrushOf(18,23,34);
    static readonly Brush StatusIdleBorder=BrushOf(36,46,67);
    static readonly FontFamily Mono=new("Cascadia Code, Consolas, Courier New");

    static SolidColorBrush BrushOf(byte r,byte g,byte b){var br=new SolidColorBrush(Color.FromRgb(r,g,b));br.Freeze();return br;}

    enum StageState{Pending,Active,Done,Warn,Failed}
    sealed class StageItem(string en,string fa){
        public string En=en,Fa=fa,DetailEn="",DetailFa="";
        public StageState State=StageState.Pending;
    }

    bool fa,creating=true,stopping,lastHome,scanned,preflightBusy,connectFailed;
    string server="",roomDomain="",invitation="",ipApplied="",notice="",gameNote="",vpnNote="",connectErr="",autoFixMode="";
    int connectPct;
    readonly StageItem[] stages=[
        new("Clean up leftover processes","پاکسازی پردازش‌ها و نشست‌های بازمانده"),
        new("Check GENLINK LAN adapter & IP subnet","بررسی کارت شبکه مجازی و تداخل IP"),
        new("Verify internet & tunnel components","بررسی اتصال اینترنت و اجزای تانل"),
        new("Open private tunnel & room","ساخت تانل امن و اتاق خصوصی"),
        new("Assign virtual IPv4 & LAN routes","دریافت آدرس مجازی و مسیر بازی"),
        new("Room online — ready for Zero Hour","اتصال کامل و آماده ورود به بازی")
    ];
    CancellationTokenSource? preflightCts,updateCts;
    ReleaseInfo? pendingUpdate;
    bool updateDownloading,updateChecking;
    Inspection inspection=new("","",false);
    Snapshot current=new();
    Process? engine;
    int revision;
    string L(string en,string persian)=>fa?persian:en;

    public MainWindow(){
        InitializeComponent();
        Preferences? p=null;
        try{
            var src=File.Exists(PrefFile)?PrefFile:Path.Combine(LegacyFolder,"settings.json");
            if(File.Exists(src))p=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(src));
        }catch{}
        fa=p?.Fa??false;
        Nickname.Text=p?.Nick??Environment.UserName;
        server=p?.Server??"";
        Endpoint.Text=server;
        Auto.IsChecked=p?.Auto??true;
        AutoUpdateOpt.IsChecked=p?.AutoUpdate??true;
        Relay.IsChecked=p?.Relay??false;
        Dedicated.IsChecked=p?.Dedicated??false;
        var win=p?.Windowed??true;
        WindowedQuick.IsChecked=win;
        WindowedOpt.IsChecked=win;
        Port.Text=p?.Port??"";
        Exe.Text=p?.Game??"";Ini.Text=p?.Ini??"";
        HeaderVerText.Text=Updater.CurrentVersionText;
        AboutVerText.Text=Updater.CurrentVersionText;
        Translate();
        Loaded+=async (_,_)=>{
            if(!File.Exists(Exe.Text)||!File.Exists(Ini.Text))await Find(false);
            else await Scan();
            if(AutoUpdateOpt.IsChecked==true){
                await Task.Delay(2200);
                await RunUpdateCheckAsync(false);
            }
        };
    }

    void MinClick(object o,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void MaxClick(object o,RoutedEventArgs e)=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
    void CloseClick(object o,RoutedEventArgs e)=>Close();
    void WindowStateChanged(object? o,EventArgs e){
        var max=WindowState==WindowState.Maximized;
        RootFrame.Margin=max?new Thickness(7):new Thickness(0);
        RootFrame.BorderThickness=max?new Thickness(0):new Thickness(1);
        MaxIcon.Data=Geometry.Parse(max?"M2.5,0.5 L9.5,0.5 L9.5,7.5 M0.5,2.5 L7.5,2.5 L7.5,9.5 L0.5,9.5 Z":"M1,1 L9,1 L9,9 L1,9 Z");
    }

    void Save(){
        if(creating)server=Endpoint.Text.Trim();
        try{
            Directory.CreateDirectory(Folder);
            File.WriteAllText(PrefFile,JsonSerializer.Serialize(new Preferences(Nickname.Text,server,Exe.Text,Ini.Text,fa,Auto.IsChecked==true,Relay.IsChecked==true,Port.Text,Dedicated.IsChecked==true,WindowedOpt.IsChecked==true,AutoUpdateOpt.IsChecked==true)));
        }catch(Exception e){ShowNote(e.Message);}
    }

    void Translate(){
        FlowDirection=fa?FlowDirection.RightToLeft:FlowDirection.LeftToRight;
        LocaleText.Text=fa?"English":"فارسی";
        void Walk(DependencyObject d){
            if(d is FrameworkElement {Tag:string tag} f && tag.Contains('|')){
                var t=tag.Split('|')[fa?1:0];
                if(f is TextBlock b)b.Text=t;
                else if(f is ContentControl c)c.Content=t;
            }
            foreach(var child in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>().ToList())Walk(child);
        }
        Walk(this);UpdateMode();
        WindowedQuick.ToolTip=L("Launches Zero Hour with -win so Alt+Tab does not freeze the game or drop LAN matches. Press Home in GenTool for borderless fullscreen.",
            "بازی را با -win اجرا می‌کند تا هنگام Alt+Tab اتصال داخل بازی قطع نشود. در GenTool با کلید Home می‌توانید تمام‌صفحه بدون کادر (Borderless) تنظیم کنید.");
        Header.Children.Clear();Header.ColumnDefinitions.Clear();
        LayoutHeader(Header,new[]{L("Player","بازیکن"),L("Virtual IP","آدرس مجازی"),L("Path","مسیر"),L("Signal","پینگ"),L("Jitter","نوسان"),L("Loss","افت"),""});
        RenderConnectPane();
        RefreshUpdateLabels();
        Render(current);
    }

    void ToggleLanguage(object o,RoutedEventArgs e){fa=!fa;Translate();Save();}

    void Mode(object o,RoutedEventArgs e){
        if(creating==(o==Create))return;
        if(creating)server=Endpoint.Text.Trim();else invitation=Endpoint.Text.Trim();
        creating=o==Create;Endpoint.Text=creating?server:invitation;UpdateMode();ShowNote("");
    }

    void UpdateMode(){
        Create.Background=creating?OrangeBg:Brushes.Transparent;
        Join.Background=!creating?OrangeBg:Brushes.Transparent;
        CreateTabText.Foreground=creating?GoldLight:Dim;
        JoinTabText.Foreground=!creating?GoldLight:Dim;
        CreateIcon.Stroke=creating?Orange:Dim;
        JoinIcon.Stroke=!creating?Orange:Dim;

        bool home=creating&&Dedicated.IsChecked!=true;
        KeyPanel.Visibility=creating&&!home?Visibility.Visible:Visibility.Collapsed;
        EndpointLabel.Visibility=EndpointPanel.Visibility=home?Visibility.Collapsed:Visibility.Visible;
        PasteButton.Visibility=!creating?Visibility.Visible:Visibility.Collapsed;
        HostBanner.Visibility=home?Visibility.Visible:Visibility.Collapsed;
        EndpointLabel.Text=creating?L("Server domain","دامنهٔ سرور"):L("Invitation from host","دعوت‌نامهٔ میزبان");
        ConnectText.Text=creating?L("Create room","ساخت اتاق"):L("Join room","ورود به اتاق");
        ConnectIcon.Data=(Geometry)FindResource(creating?"IconRadar":"IconLink");
        Help.Text=home?L("After the room opens, copy the invitation and send it privately to friends.","بعد از ساخت اتاق، دعوت‌نامه را کپی کن و خصوصی برای دوستانت بفرست."):
            creating?L("Use the domain and host key from your VPS setup.","دامنه و کلید میزبان را از تنظیمات سرور اختصاصی وارد کن."):
            L("Paste the full GL2 / WF2 invitation from your host.","دعوت‌نامهٔ کامل GL2 یا WF2 را از میزبان جایگذاری کن.");
    }

    static readonly double[] Cols=[1.0,114,104,88,58,50,30];
    void AddCols(Grid g){
        foreach(var size in Cols)
            g.ColumnDefinitions.Add(new ColumnDefinition{Width=size==1?new GridLength(1,GridUnitType.Star):new GridLength(size)});
    }
    void LayoutHeader(Grid row,string[] fields){
        row.Height=20;
        AddCols(row);
        for(int i=0;i<fields.Length;i++){
            var b=new TextBlock{Text=fields[i],FontSize=11.5,FontWeight=FontWeights.SemiBold,Foreground=Muted,
                TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis};
            Grid.SetColumn(b,i);row.Children.Add(b);
        }
    }

    static StackPanel SignalBars(int ping){
        var panel=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,FlowDirection=FlowDirection.LeftToRight,Margin=new Thickness(0,0,7,0)};
        int lit=ping<0?0:ping<70?4:ping<130?3:ping<200?2:1;
        Brush col=ping<0?BarOff:ping<70?Emerald:ping<150?Amber:Rose;
        int[] heights=[4,7,10,13];
        for(int i=0;i<4;i++){
            panel.Children.Add(new Border{
                Width=3,Height=heights[i],CornerRadius=new CornerRadius(1.5),
                Background=i<lit?col:BarOff,VerticalAlignment=VerticalAlignment.Bottom,
                Margin=new Thickness(0,0,1.5,0)
            });
        }
        return panel;
    }

    Border BuildPlayerRow(Player p){
        var row=new Grid{Height=48};
        AddCols(row);

        // Column 0: Slot Badge + Player Name + Host Tag
        var namePanel=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        var slotBadge=new Border{
            Width=27,Height=27,CornerRadius=new CornerRadius(7),
            Background=p.Slot==1?OrangeBg:SlotBg,
            BorderBrush=p.Slot==1?OrangeBorder:SlotBorder,
            BorderThickness=new Thickness(1),Margin=new Thickness(0,0,9,0),
            Child=new TextBlock{
                Text=p.Slot.ToString("00"),FontFamily=Mono,FontSize=11,FontWeight=FontWeights.Bold,
                Foreground=p.Slot==1?GoldLight:Dim,HorizontalAlignment=HorizontalAlignment.Center,
                VerticalAlignment=VerticalAlignment.Center,FlowDirection=FlowDirection.LeftToRight
            }
        };
        namePanel.Children.Add(slotBadge);
        namePanel.Children.Add(new TextBlock{
            Text=p.Name,FontSize=13.5,FontWeight=FontWeights.SemiBold,Foreground=TextMain,
            TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=150,ToolTip=p.Name
        });
        if(p.Slot==1){
            namePanel.Children.Add(new Border{
                Background=OrangeBg,BorderBrush=BrushOf(94,60,34),BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(5),Padding=new Thickness(6,1,6,1),Margin=new Thickness(7,0,0,0),
                VerticalAlignment=VerticalAlignment.Center,
                Child=new TextBlock{Text=L("HOST","میزبان"),FontSize=9.5,FontWeight=FontWeights.Bold,Foreground=GoldLight}
            });
        }
        Grid.SetColumn(namePanel,0);row.Children.Add(namePanel);

        // Column 1: Virtual IP
        var ip=new TextBlock{
            Text=p.IP,FontSize=12,FontFamily=Mono,Foreground=Dim,FlowDirection=FlowDirection.LeftToRight,
            HorizontalAlignment=HorizontalAlignment.Left,
            TextWrapping=TextWrapping.NoWrap,ToolTip=p.IP
        };
        Grid.SetColumn(ip,1);row.Children.Add(ip);

        // Column 2: Path Pill with Dot
        var (label,fg,bg,bd)=p.Path switch{
            "Local"=>(L("You","شما"),Teal,TealBg,SkyBorder),
            "Direct"=>(L("Direct","مستقیم"),Emerald,EmeraldBg,EmeraldBorder),
            "Host relay"=>(L("Host relay","رله میزبان"),Amber,AmberBg,AmberBorder),
            "Relay"=>(L("Relay","رله"),Sky,SkyBg,SkyBorder),
            _=>(L("Connecting…","در حال اتصال…"),Dim,StepIdleBg,StepIdleBorder)
        };
        var pillStack=new StackPanel{Orientation=Orientation.Horizontal};
        pillStack.Children.Add(new Ellipse{Width=6,Height=6,Fill=fg,Margin=new Thickness(0,0,6,0)});
        pillStack.Children.Add(new TextBlock{Text=label,FontSize=11,FontWeight=FontWeights.SemiBold,Foreground=fg,TextWrapping=TextWrapping.NoWrap});
        var pill=new Border{
            Background=bg,BorderBrush=bd,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(7),
            Padding=new Thickness(8,3,8,3),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,
            Child=pillStack
        };
        Grid.SetColumn(pill,2);row.Children.Add(pill);

        // Column 3: Signal Bars + Ping ms
        string metric(int n,string unit="")=>n<0?"—":n+unit;
        var pingBrush=p.Ping<0?Muted:p.Ping<70?Emerald:p.Ping<150?Amber:Rose;
        var sigPanel=new StackPanel{Orientation=Orientation.Horizontal,FlowDirection=FlowDirection.LeftToRight,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};
        if(p.Path!="Local")sigPanel.Children.Add(SignalBars(p.Ping));
        sigPanel.Children.Add(new TextBlock{Text=metric(p.Ping," ms"),FontSize=12,FontFamily=Mono,FontWeight=p.Ping>=0?FontWeights.SemiBold:FontWeights.Normal,Foreground=pingBrush});
        Grid.SetColumn(sigPanel,3);row.Children.Add(sigPanel);

        // Column 4 & 5: Jitter & Loss
        var jitter=new TextBlock{Text=metric(p.Jitter," ms"),FontSize=11.5,FontFamily=Mono,Foreground=Dim,FlowDirection=FlowDirection.LeftToRight,HorizontalAlignment=HorizontalAlignment.Left};
        var loss=new TextBlock{Text=metric(p.Loss,"%"),FontSize=11.5,FontFamily=Mono,Foreground=p.Loss>5?Rose:Dim,FlowDirection=FlowDirection.LeftToRight,HorizontalAlignment=HorizontalAlignment.Left};
        Grid.SetColumn(jitter,4);row.Children.Add(jitter);
        Grid.SetColumn(loss,5);row.Children.Add(loss);

        // Column 6: Kick action (Host only)
        if(current.Slot==1 && p.Slot>1){
            Button kick=new(){
                Content="✕",Padding=new Thickness(0),Width=26,Height=26,FontSize=11.5,
                ToolTip=L("Remove player","حذف بازیکن"),Foreground=Rose,Background=RoseBg,BorderBrush=RoseBorder
            };
            kick.Click+=(_,_)=>{
                if(MessageBox.Show(this,L("Remove this player and lock the room to new invitations?","بازیکن حذف و اتاق برای ورود جدید قفل شود؟"),"GENLINK",MessageBoxButton.YesNo)==MessageBoxResult.Yes)
                    try{engine?.StandardInput.WriteLine(p.Slot);}catch(IOException ex){ShowNote(ex.Message);}
            };
            Grid.SetColumn(kick,6);row.Children.Add(kick);
        }

        return new Border{
            Background=RowBg,BorderBrush=RowBorder,BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(10),Padding=new Thickness(10,1,10,1),Margin=new Thickness(0,3,0,3),
            Child=row
        };
    }

    static NetworkInterface? FindVirtualAdapter(){
        var all=NetworkInterface.GetAllNetworkInterfaces();
        return all.FirstOrDefault(n=>n.Name=="GENLINK LAN") ?? all.FirstOrDefault(n=>n.Name=="WARFYNX LAN");
    }

    static List<string> CompetingVpns(){
        var found=new List<string>();
        var known=new (string Pat,string Label)[]{("radmin","Radmin VPN"),("hamachi","Hamachi"),("zerotier","ZeroTier"),("tailscale","Tailscale"),("minilan","MiniLAN")};
        try{
            foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()){
                if(nic.OperationalStatus!=OperationalStatus.Up||nic.Name=="GENLINK LAN"||nic.Name=="WARFYNX LAN")continue;
                var hasV4=nic.GetIPProperties().UnicastAddresses.Any(a=>a.Address.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork);
                if(!hasV4)continue;
                var combined=(nic.Name+" "+nic.Description).ToLowerInvariant();
                var matched=false;
                foreach(var (pat,label) in known){
                    if(combined.Contains(pat)){if(!found.Contains(label))found.Add(label);matched=true;}
                }
                if(!matched&&combined.Contains("tap-windows")){
                    if(!found.Contains(nic.Name))found.Add(nic.Name);
                }
            }
        }catch{}
        return found;
    }

    void RefreshVpnNote(){
        var vpns=CompetingVpns();
        vpnNote=vpns.Count==0?"":L($"Other VPN active ({string.Join(", ",vpns)}): disable it or click Fix LAN visibility if lobbies stay empty.",
            $"VPN فعال دیگر شناسایی شد ({string.Join("، ",vpns)}): اگر لابی دیده نمی‌شود آن را خاموش کن یا «تنظیم شبکه بازی» را بزن.");
    }

    string LocalizeDetail(string s)=>s switch{
        "Signaling interrupted — Direct peers stay online"=>L(s,"سیگنالینگ لحظه‌ای قطع شد — اتصال مستقیم دوستان همچنان برقرار است"),
        "Cloudflare tunnel closed — direct peers stay online"=>L(s,"تانل کلادفلر بسته شد — اتصال مستقیم دوستان فعلی همچنان برقرار است"),
        "Server has no TURN fallback"=>L(s,"این سرور TURN پشتیبان ندارد"),
        _=>s
    };

    void ShowNote(string s,bool isError=false){
        notice=LocalizeDetail(s);
        var parts=new[]{notice,gameNote,vpnNote}.Where(v=>v.Length>0).ToArray();
        NoteBanner.Visibility=parts.Length>0?Visibility.Visible:Visibility.Collapsed;
        Note.Text=string.Join("   •   ",parts);
        if(isError||notice.Contains("error",StringComparison.OrdinalIgnoreCase)||notice.Contains("failed",StringComparison.OrdinalIgnoreCase)||notice.Contains("denied",StringComparison.OrdinalIgnoreCase)){
            NoteBanner.Background=RoseBg;NoteBanner.BorderBrush=RoseBorder;Note.Foreground=Rose;
        }else{
            NoteBanner.Background=AmberBg;NoteBanner.BorderBrush=AmberBorder;Note.Foreground=BrushOf(255,212,162);
        }
    }

    void SetStep(Border badge,TextBlock num,TextBlock label,string number,bool done,bool active){
        if(done){
            badge.Background=EmeraldBg;badge.BorderBrush=EmeraldBorder;
            num.Text="✓";num.Foreground=Emerald;
            label.Foreground=Emerald;label.FontWeight=FontWeights.SemiBold;
        }else if(active){
            badge.Background=OrangeBg;badge.BorderBrush=OrangeBorder;
            num.Text=number;num.Foreground=Orange;
            label.Foreground=TextMain;label.FontWeight=FontWeights.SemiBold;
        }else{
            badge.Background=StepIdleBg;badge.BorderBrush=StepIdleBorder;
            num.Text=number;num.Foreground=Muted;
            label.Foreground=Dim;label.FontWeight=FontWeights.Medium;
        }
    }

    static (string FileHash,string SerialHash) SplitBuild(string? b){
        if(string.IsNullOrEmpty(b))return ("","");
        var idx=b.IndexOf(':');
        return idx<0?(b,""):(b[..idx],b[(idx+1)..]);
    }
    string BuildTag()=>inspection.Build==""?"":inspection.SerialHash==""?inspection.Build:inspection.Build+":"+inspection.SerialHash;

    void Render(Snapshot s){
        current=s;
        var active=preflightBusy || engine!=null || s.State=="Online";
        Form.Visibility=active?Visibility.Collapsed:Visibility.Visible;
        Session.Visibility=active?Visibility.Visible:Visibility.Collapsed;
        var online=active && s.State=="Online";

        StateText.Text=online?L("Room Online","متصل به اتاق"):!active?(connectFailed?L("Check failed","خطای اتصال"):L("Standby","آماده اتصال")):
            s.State switch{"Checking"=>L("Checking LAN…","بررسی شبکه…"),"Hosting"=>L("Opening tunnel…","ساخت تانل…"),"Configuring"=>L("Assigning IP…","دریافت آدرس…"),"Reconnecting"=>L("Reconnecting…","اتصال مجدد…"),_=>L("Connecting…","در حال اتصال…")};
        var stateBrush=online?Emerald:active?Orange:connectFailed?Rose:Muted;
        Light.Fill=stateBrush;
        LightHalo.Fill=stateBrush;
        LightHalo.Opacity=online?0.35:active||connectFailed?0.30:0.12;
        StatusPill.Background=online?EmeraldBg:active?OrangeBg:connectFailed?RoseBg:StatusIdleBg;
        StatusPill.BorderBrush=online?EmeraldBorder:active?OrangeBorder:connectFailed?RoseBorder:StatusIdleBorder;
        StateText.Foreground=online?Emerald:active?GoldLight:connectFailed?Rose:Dim;

        Address.Text=online?s.IP:"—";
        CopyIpButton.IsEnabled=online;
        SessionModeText.Text=lastHome?L("Home Tunnel","تانل محلی"):L("Dedicated VPS","سرور اختصاصی");

        var ticket=online?(s.Invite.StartsWith("GL2-")||s.Invite.StartsWith("WF2-")?s.Invite:"GL1-"+s.Invite+"@"+roomDomain):"";
        if(Share.Text!=ticket)Share.Text=ticket;
        Copy.IsEnabled=online&&!s.Locked;
        ShareHint.Text=!online?L("Running pre-flight checks and opening your private tunnel…","در حال اجرای بررسی‌های پیش‌نیاز و ساخت تانل خصوصی…"):
            s.Locked?L("Room locked to new players.","ورود بازیکن جدید بسته است."):
            L("Share privately with friends. Send any room password separately.","دعوت‌نامه را خصوصی بفرست و اگر رمز گذاشتی جدا ارسال کن.");

        var players=s.Players??[];
        Count.Text=players.Length+" / 8";
        var showConnect=preflightBusy || (engine!=null && !online) || connectFailed;
        HeaderBar.Visibility=showConnect?Visibility.Collapsed:Visibility.Visible;
        ConnectPane.Visibility=showConnect?Visibility.Visible:Visibility.Collapsed;
        Empty.Visibility=(players.Length==0 && !showConnect)?Visibility.Visible:Visibility.Collapsed;
        ResiliencePill.Visibility=online?Visibility.Visible:Visibility.Collapsed;
        Rows.Children.Clear();
        if(!showConnect)foreach(var p in players)Rows.Children.Add(BuildPlayerRow(p));
        if(showConnect)RenderConnectPane();

        TrafficPill.Visibility=online?Visibility.Visible:Visibility.Collapsed;
        Traffic.Text=online?$"TX {s.Sent}   ·   RX {s.Received}   ·   DROP {s.Dropped}":"";

        var peerReady=online && players.Any(p=>p.Slot!=s.Slot && p.Ping>=0);
        SetStep(Step1Badge,Step1Num,Step1Text,"1",online,!online);
        SetStep(Step2Badge,Step2Num,Step2Text,"2",peerReady,online&&!peerReady);
        SetStep(Step3Badge,Step3Num,Step3Text,"3",peerReady&&ipApplied!="",peerReady&&ipApplied=="");
        StepLine12.Background=online?EmeraldBorder:StepLineIdle;
        StepLine23.Background=peerReady?EmeraldBorder:StepLineIdle;

        Launch.IsEnabled=File.Exists(Exe.Text);
        LocateGameBtn.Visibility=Launch.IsEnabled?Visibility.Collapsed:Visibility.Visible;

        if(online&&ipApplied!=s.IP&&Auto.IsChecked==true&&(gameNote==""||!Game.Running)&&engine!=null)ConfigureIP(s.IP);

        var mismatch=players.Any(p=>{var (fh,_)=SplitBuild(p.Build);return fh!=""&&inspection.Build!=""&&fh!=inspection.Build;});
        var serialDupe=online && inspection.SerialHash!="" && players.Any(p=>{
            if(p.Slot==s.Slot)return false;
            var (_,sh)=SplitBuild(p.Build);
            return sh!=""&&sh==inspection.SerialHash;
        });
        var serialMissing=scanned && inspection.SerialHash=="";
        FixSerialBtn.Visibility=serialDupe||serialMissing?Visibility.Visible:Visibility.Collapsed;
        SerialStatusText.Text=serialDupe?L("Duplicate CD key detected in this room! Generate a unique key to avoid LAN join errors.","سریال‌کی تکراری در اتاق تشخیص داده شد! برای جلوگیری از ارور Serial in use یک کلید یکتا بساز."):
            serialMissing?L("Zero Hour CD key (ergc) not found in Registry. Click New CD key to create one.","سریال‌کی زیرو آور (ergc) در رجیستری پیدا نشد. برای ساخت، دکمه را بزن."):
            L($"Unique fingerprint: {inspection.SerialHash} (your raw key is never shared).",$"اثرانگشت کلید شما: {inspection.SerialHash} (سریال اصلی هرگز ارسال نمی‌شود).");
        SerialStatusText.Foreground=serialDupe||serialMissing?Amber:Dim;

        var version=inspection.Version==""?L("Verify patch 1.04 in game","نسخه ۱٫۰۴ را داخل بازی چک کن"):
            inspection.Version+(inspection.Version.StartsWith("1.04")?"":L(" · Check patch"," · بررسی نسخه"));
        var genToolTag=inspection.HasGenTool?"  ·  GenTool ✓":"";
        GameStatus.Text=!Launch.IsEnabled?L("Select generals.exe in Settings to launch directly.","فایل generals.exe را در تنظیمات انتخاب کن."):
            serialDupe?L("Duplicate CD key (ergc) with another player! Click New CD key to fix LAN join errors.","سریال‌کی (ergc) با بازیکن دیگر یکسان است! روی «سریال یکتا» بزن."):
            mismatch?L("Game files differ between players — check patch and mods.","فایل‌های بازی با دوستانت فرق دارد — نسخه و مودها را چک کن."):
            version+genToolTag+(inspection.Mods?L("  ·  Mod detected","  ·  مود تشخیص داده شد"):"")+
            (!File.Exists(Ini.Text)?L("  ·  Options.ini will be created automatically","  ·  فایل Options.ini خودکار ساخته می‌شود"):"");
        GameStatus.Foreground=serialDupe||mismatch||inspection.Mods?Amber:Dim;

        if(ipApplied!=""){
            IpChip.Visibility=Visibility.Visible;
            IpChip.Background=EmeraldBg;IpChip.BorderBrush=EmeraldBorder;
            IpChipText.Foreground=Emerald;
            IpChipText.Text=L($"LAN IP ready ({ipApplied}) ✓",$"آدرس بازی ذخیره شد ({ipApplied}) ✓");
        }else if(online&&gameNote!=""){
            IpChip.Visibility=Visibility.Visible;
            IpChip.Background=AmberBg;IpChip.BorderBrush=AmberBorder;
            IpChipText.Foreground=Amber;
            IpChipText.Text=L("Close game to save IP","بازی را ببندید");
        }else{
            IpChip.Visibility=Visibility.Collapsed;
        }

        RefreshVpnNote();
        ShowNote(notice);
    }

    void ConfigureIP(string ip){
        try{
            if(Game.Running)throw new IOException(L("Close the game before setting the LAN IP.","برای تنظیم آدرس شبکه، ابتدا بازی را ببند."));
            if(string.IsNullOrWhiteSpace(Ini.Text)||!File.Exists(Ini.Text)){
                Ini.Text=Game.EnsureOptions(Ini.Text,"0.0.0.0",(int)SystemParameters.PrimaryScreenWidth,(int)SystemParameters.PrimaryScreenHeight);
                Save();
            }
            Game.Apply(Ini.Text,ip);ipApplied=ip;gameNote="";
        }catch(Exception e){gameNote=e.Message;}
        ShowNote(notice);
    }

    static string Domain(string text){
        var s=text.Trim();
        if(s.IndexOfAny(['@','/','\\','?','#',' ','\r','\n'])>=0 || !Uri.TryCreate("wss://"+s+"/v1",UriKind.Absolute,out var url) || url.Host.Length==0)
            throw new FormatException("Enter a server domain, optionally followed by :port.");
        return url.Authority;
    }

    static string EnginePath(){
        var p=Path.Combine(AppContext.BaseDirectory,"Genlink.Engine.exe");
        return File.Exists(p)?p:Path.Combine(AppContext.BaseDirectory,"Warfynx.Engine.exe");
    }

    void ResetStages(bool isCreate,bool isHome){
        stages[3].En=isCreate?(isHome?"Open private Cloudflare tunnel & room":"Create room on VPS server"):(isHome?"Connect to host Cloudflare tunnel":"Connect to VPS signaling server");
        stages[3].Fa=isCreate?(isHome?"ساخت تانل امن Cloudflare و اتاق خصوصی":"ساخت اتاق روی سرور اختصاصی (VPS)"):(isHome?"اتصال به تانل میزبان و ورود به اتاق":"اتصال به سرور اختصاصی و ورود به اتاق");
        foreach(var st in stages){st.State=StageState.Pending;st.DetailEn="";st.DetailFa="";}
        connectFailed=false;connectErr="";autoFixMode="";connectPct=0;
    }

    void SetStage(int idx,StageState state,string detEn,string detFa,int pct){
        if(idx>=0&&idx<stages.Length){
            stages[idx].State=state;
            stages[idx].DetailEn=detEn;
            stages[idx].DetailFa=detFa;
        }
        if(pct>=0)connectPct=pct;
        RenderConnectPane();
    }

    void FailStage(int idx,string errEn,string errFa,string fixMode=""){
        if(idx>=0&&idx<stages.Length){
            stages[idx].State=StageState.Failed;
            stages[idx].DetailEn="Failed";
            stages[idx].DetailFa="خطا";
        }
        connectFailed=true;
        connectErr=L(errEn,errFa);
        autoFixMode=fixMode;
        RenderConnectPane();
    }

    void RenderConnectPane(){
        int failedIdx=-1,activeIdx=-1;
        for(int i=0;i<stages.Length;i++){
            if(stages[i].State==StageState.Failed)failedIdx=i;
            else if(stages[i].State==StageState.Active)activeIdx=i;
        }
        ConnectTitle.Text=connectFailed?
            L($"Connection stopped at step {failedIdx+1} of {stages.Length}",$"اتصال در مرحله {failedIdx+1} از {stages.Length} متوقف شد"):
            connectPct>=100?L("Room Online!","اتصال کامل شد!"):
            L("Pre-flight checks & connecting…","در حال بررسی شبکه و اتصال…");
        ConnectTitle.Foreground=connectFailed?Rose:connectPct>=100?Emerald:TextMain;
        ConnectSub.Text=connectFailed?
            L("See the highlighted step below to resolve the issue directly.","مرحله قرمز زیر دلیل دقیق مشکل را نشان می‌دهد؛ از دکمه‌های زیر می‌توانید رفعش کنید."):
            activeIdx>=0?L(stages[activeIdx].En,stages[activeIdx].Fa):
            L("Verifying processes, virtual LAN, and encrypted tunnel.","بررسی پردازش‌ها، کارت شبکه مجازی و تانل رمزنگاری‌شده.");
        ConnectPct.Text=connectPct+"%";
        ConnectPct.Foreground=connectFailed?Rose:connectPct>=100?Emerald:Orange;

        var p=Math.Clamp(connectPct,0,100);
        ConnectBarFillCol.Width=new GridLength(p,GridUnitType.Star);
        ConnectBarRestCol.Width=new GridLength(100-p,GridUnitType.Star);
        ConnectBarFill.Background=connectFailed?Rose:connectPct>=100?Emerald:Orange;

        ConnectSteps.Children.Clear();
        for(int i=0;i<stages.Length;i++){
            var st=stages[i];
            var (bg,bd,badgeBg,badgeBd,badgeFg,glyph,titleFg,detFg)=st.State switch{
                StageState.Done=>(BrushOf(14,27,25),BrushOf(27,66,56),EmeraldBg,EmeraldBorder,Emerald,"✓",TextMain,Emerald),
                StageState.Active=>(BrushOf(25,22,20),OrangeBorder,OrangeBg,OrangeBorder,Orange,"●",TextMain,GoldLight),
                StageState.Warn=>(BrushOf(28,23,17),AmberBorder,AmberBg,AmberBorder,Amber,"!",TextMain,Amber),
                StageState.Failed=>(BrushOf(36,18,24),RoseBorder,RoseBg,RoseBorder,Rose,"✕",Rose,Rose),
                _=>(BrushOf(15,20,32),BrushOf(28,37,54),StepIdleBg,StepIdleBorder,Muted,(i+1).ToString(),Dim,Muted)
            };
            var row=new DockPanel{LastChildFill=true};
            var badge=new Border{
                Width=21,Height=21,CornerRadius=new CornerRadius(10.5),
                Background=badgeBg,BorderBrush=badgeBd,BorderThickness=new Thickness(1.2),
                Margin=new Thickness(0,0,9,0),VerticalAlignment=VerticalAlignment.Center,
                Child=new TextBlock{Text=glyph,FontFamily=Mono,FontSize=10.5,FontWeight=FontWeights.Bold,Foreground=badgeFg,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}
            };
            DockPanel.SetDock(badge,Dock.Left);
            row.Children.Add(badge);

            var det=L(st.DetailEn,st.DetailFa);
            if(det!=""){
                var detBlock=new TextBlock{
                    Text=det,FontSize=11.5,FontWeight=FontWeights.Medium,Foreground=detFg,
                    VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,0,0),
                    TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=240,ToolTip=det
                };
                DockPanel.SetDock(detBlock,Dock.Right);
                row.Children.Add(detBlock);
            }

            row.Children.Add(new TextBlock{
                Text=L(st.En,st.Fa),FontSize=12,
                FontWeight=st.State==StageState.Active||st.State==StageState.Failed?FontWeights.SemiBold:FontWeights.Medium,
                Foreground=titleFg,VerticalAlignment=VerticalAlignment.Center,
                TextTrimming=TextTrimming.CharacterEllipsis
            });

            ConnectSteps.Children.Add(new Border{
                Background=bg,BorderBrush=bd,BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(8),Padding=new Thickness(10,5,11,5),
                Margin=new Thickness(0,0,0,4),Child=row
            });
        }

        ConnectErrBox.Visibility=connectFailed?Visibility.Visible:Visibility.Collapsed;
        ConnectErrText.Text=connectErr;
        ConnectAutoFixBtn.Visibility=connectFailed&&autoFixMode!=""?Visibility.Visible:Visibility.Collapsed;
        ConnectAutoFixText.Text=autoFixMode=="legacy-tap"?
            L("Remove legacy WARFYNX LAN & retry","حذف کارت شبکه قدیمی WARFYNX و تلاش مجدد"):
            L("Fix LAN adapter & retry","تعمیر کارت شبکه و تلاش مجدد");
    }

    static bool IsVirtualSubnet(System.Net.IPAddress addr){
        if(addr.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork)return false;
        var b=addr.GetAddressBytes();
        return b[0]==10&&b[1]==214&&b[2]==73&&b[3]<16;
    }

    static async Task<int> CleanupStaleProcessesAsync(CancellationToken ct){
        return await Task.Run(async ()=>{
            int killed=0;
            foreach(var name in new[]{"Genlink.Engine","Warfynx.Engine"}){
                foreach(var p in Process.GetProcessesByName(name)){
                    try{p.Kill(true);killed++;}catch{}
                    finally{p.Dispose();}
                }
            }
            foreach(var p in Process.GetProcessesByName("cloudflared")){
                try{
                    var exe=p.MainModule?.FileName??"";
                    if(exe.Contains("GENLINK",StringComparison.OrdinalIgnoreCase)||exe.Contains("WARFYNX",StringComparison.OrdinalIgnoreCase)){
                        p.Kill(true);killed++;
                    }
                }catch{}
                finally{p.Dispose();}
            }
            if(killed>0)await Task.Delay(350,ct);
            return killed;
        },ct);
    }

    (bool Ok,bool Warn,string DetEn,string DetFa,string ErrEn,string ErrFa,string Fix) CheckAdapterAndSubnet(){
        var all=NetworkInterface.GetAllNetworkInterfaces();
        var gen=all.FirstOrDefault(n=>n.Name=="GENLINK LAN");
        var legacy=all.FirstOrDefault(n=>n.Name=="WARFYNX LAN");
        var target=gen??legacy;
        if(target==null){
            return (false,false,"Missing","یافت نشد",
                "GENLINK LAN virtual adapter was not found. Re-run GENLINK-Setup.exe to install the signed TAP driver.",
                "کارت شبکه مجازی GENLINK LAN پیدا نشد. لطفاً نصاب GENLINK-Setup.exe را یک‌بار اجرا کنید.",
                "net-fix");
        }
        var adapterIdPath=Path.Combine(AppContext.BaseDirectory,"adapter.id");
        if(!File.Exists(adapterIdPath)){
            return (false,false,"adapter.id missing","فایل adapter.id نیست",
                "Missing adapter.id next to GENLINK.exe. Install GENLINK using GENLINK-Setup.exe.",
                "فایل adapter.id کنار GENLINK.exe پیدا نشد. برنامه را از طریق GENLINK-Setup.exe نصب کنید.",
                "");
        }
        if(gen!=null && legacy!=null){
            var legacyOverlap=legacy.GetIPProperties().UnicastAddresses.Any(a=>IsVirtualSubnet(a.Address));
            if(legacy.OperationalStatus==OperationalStatus.Up || legacyOverlap){
                return (false,false,"Conflict: WARFYNX LAN","تداخل: WARFYNX LAN",
                    "Legacy adapter \"WARFYNX LAN\" is still installed and overlaps subnet 10.214.73.0/28. Click the button below to remove the old adapter cleanly and continue.",
                    "کارت شبکه قدیمی «WARFYNX LAN» هنوز روی سیستم باقی مانده و با رنج 10.214.73.0/28 تداخل دارد. روی دکمه‌ی نارنجی زیر بزنید تا خودکار پاک شود و بلافاصله متصل شوید.",
                    "legacy-tap");
            }
        }
        foreach(var n in all){
            if(n.Id==target.Id)continue;
            if(n.OperationalStatus!=OperationalStatus.Up)continue;
            if(n.GetIPProperties().UnicastAddresses.Any(a=>IsVirtualSubnet(a.Address))){
                return (false,false,$"Overlap: {n.Name}",$"تداخل: {n.Name}",
                    $"Active network adapter \"{n.Name}\" uses 10.214.73.0/28 which overlaps GENLINK LAN. Disconnect or disable \"{n.Name}\" and retry.",
                    $"کارت شبکه فعال «{n.Name}» از رنج 10.214.73.0/28 استفاده می‌کند و با GENLINK تداخل دارد. آن را قطع کنید و دوباره تلاش کنید.",
                    n.Name=="WARFYNX LAN"?"legacy-tap":"");
            }
        }
        var vpns=CompetingVpns();
        if(vpns.Count>0){
            var list=string.Join(", ",vpns);
            return (true,true,$"{target.Name} (VPN: {list})",$"{target.Name} (هشدار VPN: {list})","","","");
        }
        return (true,false,$"{target.Name} ready ✓",$"کارت شبکه {target.Name} آماده ✓","","","");
    }

    async Task<(bool Ok,string DetEn,string DetFa,string ErrEn,string ErrFa)> CheckNetworkReadinessAsync(bool home,bool isCreate,string domain,CancellationToken ct){
        if(!File.Exists(EnginePath())){
            return (false,"Engine missing","فایل موتور نیست",
                "Genlink.Engine.exe was not found. Reinstall GENLINK.",
                "فایل Genlink.Engine.exe پیدا نشد. لطفاً GENLINK را مجدد نصب کنید.");
        }
        if(home && isCreate){
            var cf=Path.Combine(AppContext.BaseDirectory,"components","cloudflare","cloudflared.exe");
            if(!File.Exists(cf)){
                return (false,"cloudflared missing","cloudflared یافت نشد",
                    "Temporary tunnel component (cloudflared.exe) is missing. Reinstall GENLINK.",
                    "فایل تانل موقت (cloudflared.exe) پیدا نشد. لطفاً GENLINK را مجدد نصب کنید.");
            }
        }
        using var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(5)};
        var sw=Stopwatch.StartNew();
        if(!home){
            try{
                var res=await http.GetStringAsync("https://"+domain+"/health",ct);
                if(res.Trim()!="ok")return (false,"Bad server response","پاسخ نامعتبر سرور",
                    $"VPS server https://{domain}/health returned unexpected response.",
                    $"سرور اختصاصی {domain} پاسخ معتبر نداد.");
                return (true,$"VPS online ({sw.ElapsedMilliseconds} ms) ✓",$"سرور در دسترس ({sw.ElapsedMilliseconds} ms) ✓","","");
            }catch(Exception ex){
                return (false,"VPS unreachable","سرور در دسترس نیست",
                    $"Cannot reach VPS server https://{domain}: {ex.Message}",
                    $"اتصال به سرور اختصاصی {domain} برقرار نشد: {ex.Message}");
            }
        }
        // Quick internet & Cloudflare reachability check (non-blocking if trace blocked but DNS works)
        foreach(var url in new[]{"https://1.1.1.1/cdn-cgi/trace","https://cloudflare-dns.com/dns-query?name=trycloudflare.com&type=A"}){
            try{
                using var req=new HttpRequestMessage(HttpMethod.Get,url);
                req.Headers.TryAddWithoutValidation("Accept","application/dns-json");
                using var resp=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct);
                return (true,$"Internet & Cloudflare OK ({sw.ElapsedMilliseconds} ms) ✓",$"اینترنت و Cloudflare برقرار ({sw.ElapsedMilliseconds} ms) ✓","","");
            }catch(OperationCanceledException){throw;}
            catch{}
        }
        if(!NetworkInterface.GetIsNetworkAvailable()){
            return (false,"No internet","اینترنت قطع است",
                "No active internet connection detected. Connect to Wi-Fi or Ethernet and try again.",
                "هیچ اتصال اینترنت فعالی تشخیص داده نشد. ابتدا به اینترنت وصل شوید و دوباره تلاش کنید.");
        }
        return (true,"Proceeding (Cloudflare probe timed out)","ادامه اتصال (پاسخ مستقیم کلادفلر کند بود)","","");
    }

    (int StageIdx,string ErrEn,string ErrFa,string Fix) ClassifyEngineError(string raw,int activeStage){
        var low=raw.ToLowerInvariant();
        if(low.Contains("overlaps")&&low.Contains("warfynx"))
            return (1,raw,$"تداخل کارت شبکه قدیمی WARFYNX LAN روی رنج 10.214.73.0/28 ({raw})","legacy-tap");
        if(low.Contains("overlaps"))
            return (1,raw,$"تداخل آدرس 10.214.73.0/28 با کارت شبکه دیگر ({raw})","");
        if(low.Contains("open dedicated tap")||low.Contains("adapter not found")||low.Contains("create its tap"))
            return (1,raw,$"مشکل در باز کردن کارت شبکه مجازی ({raw})","net-fix");
        if(low.Contains("no dhcp address"))
            return (4,raw,"ویندوز آدرس IPv4 خودکار به کارت شبکه GENLINK LAN اختصاص نداد. مطمئن شوید IPv4 کارت شبکه روی Automatic (DHCP) است.","net-fix");
        if(low.Contains("cloudflare")||low.Contains("tunnel")||low.Contains("unreachable"))
            return (3,raw,$"خطا در ساخت یا برقراری ارتباط با تانل Cloudflare ({raw})","");
        if(low.Contains("password")||low.Contains("expired")||low.Contains("invitation")||low.Contains("room full")||low.Contains("locked")||low.Contains("host closed")||low.Contains("removed by host"))
            return (3,raw,$"اتصال توسط اتاق رد شد: {raw}","");
        return (activeStage,raw,raw,"");
    }

    async void AutoFixConnectError(object o,RoutedEventArgs e){
        if(preflightBusy||engine!=null)return;
        var mode=autoFixMode;
        try{
            var sb=new StringBuilder();
            sb.AppendLine("$ErrorActionPreference='SilentlyContinue'");
            sb.AppendLine("taskkill /F /IM Genlink.Engine.exe /IM Warfynx.Engine.exe /IM WARFYNX.exe 2>$null | Out-Null");
            if(mode=="legacy-tap"){
                var tapctl=Path.Combine(AppContext.BaseDirectory,"components","driver","tapctl.exe");
                if(File.Exists(tapctl)){
                    var qTap="'"+tapctl.Replace("'","''")+"'";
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
            var encoded=Convert.ToBase64String(Encoding.Unicode.GetBytes(sb.ToString()));
            var proc=Process.Start(new ProcessStartInfo("powershell.exe",$"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}"){
                UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden});
            if(proc!=null)await proc.WaitForExitAsync();
            await Task.Delay(900);
            RefreshVpnNote();
            Start(this,new RoutedEventArgs());
        }catch(Win32Exception){
            ShowNote(L("Administrator approval was cancelled.","مجوز مدیر سیستم لغو شد."));
        }catch(Exception ex){
            ShowNote(ex.Message,true);
        }
    }

    void RetryConnect(object o,RoutedEventArgs e)=>Start(this,new RoutedEventArgs());
    void DismissConnectError(object o,RoutedEventArgs e){
        connectFailed=false;connectErr="";autoFixMode="";ShowNote("");Render(new());
    }

    async void Start(object o,RoutedEventArgs e){
        if(engine!=null||preflightBusy)return;
        Save();
        int curStage=0;
        try{
            var input=Endpoint.Text.Trim();string code="";
            bool home=creating?Dedicated.IsChecked!=true:(input.StartsWith("GL2-")||input.StartsWith("WF2-"));
            lastHome=home;
            if(home){code=creating?"":input;roomDomain="";}
            else if(!creating){
                var parts=input.Split('@');
                if(parts.Length!=2||!(parts[0].StartsWith("GL1-")||parts[0].StartsWith("WF1-"))||parts[0].Length!=30)
                    throw new FormatException(L("Paste the full invitation.","دعوت‌نامهٔ کامل را وارد کن."));
                code=parts[0][4..];roomDomain=Domain(parts[1]);
            }else roomDomain=Domain(input);
            if(string.IsNullOrWhiteSpace(Nickname.Text))throw new FormatException(L("Enter a player name.","نام بازیکن را وارد کن."));
            if(creating&&!home&&Key.Password.Length==0)throw new FormatException(L("Enter your server host key.","کلید میزبان سرور را وارد کن."));
            var extraPort=Extra();

            // Start 6-Stage Pre-Flight & Live Connection Checklist
            preflightBusy=true;stopping=false;ipApplied="";gameNote="";ShowNote("");
            preflightCts=new CancellationTokenSource();
            var ct=preflightCts.Token;
            ResetStages(creating,home);
            Render(new("Checking"));

            // Stage 1: Clean up stale processes
            curStage=0;
            SetStage(0,StageState.Active,"Scanning processes…","در حال بررسی پردازش‌ها…",12);
            var killed=await CleanupStaleProcessesAsync(ct);
            SetStage(0,StageState.Done,
                killed>0?$"Closed {killed} stale process(es) ✓":"No stale processes ✓",
                killed>0?$"تعداد {killed} پردازش بازمانده بسته شد ✓":"پردازش بازمانده‌ای نبود ✓",20);

            // Stage 2: Check virtual adapter & subnet overlap BEFORE touching Cloudflare!
            curStage=1;
            SetStage(1,StageState.Active,"Checking GENLINK LAN…","بررسی کارت شبکه و IP…",30);
            var ad=await Task.Run(CheckAdapterAndSubnet,ct);
            if(!ad.Ok){
                FailStage(1,ad.ErrEn,ad.ErrFa,ad.Fix);
                return;
            }
            SetStage(1,ad.Warn?StageState.Warn:StageState.Done,ad.DetEn,ad.DetFa,38);

            // Stage 3: Verify internet & components
            curStage=2;
            SetStage(2,StageState.Active,"Testing network…","بررسی دسترسی شبکه…",46);
            var net=await CheckNetworkReadinessAsync(home,creating,roomDomain,ct);
            if(!net.Ok){
                FailStage(2,net.ErrEn,net.ErrFa,"");
                return;
            }
            SetStage(2,StageState.Done,net.DetEn,net.DetFa,54);

            // Stage 4: Launch engine & open tunnel / connect
            curStage=3;
            SetStage(3,StageState.Active,
                creating&&home?"Starting Cloudflare tunnel…":"Connecting to room…",
                creating&&home?"در حال ساخت تانل Cloudflare…":"در حال اتصال به اتاق…",60);
            var cfg=new {Home=home,Server=home?"":"wss://"+roomDomain+"/v1",Name=Nickname.Text.Trim(),Create=creating,Invite=code,Password=Password.Password,HostKey=creating&&!home?Key.Password:"",Build=BuildTag(),RelayOnly=Relay.IsChecked==true,ExtraPort=extraPort};
            var proc=new Process{StartInfo=new ProcessStartInfo(EnginePath()){
                CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,
                StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8}};
            proc.Start();engine=proc;preflightBusy=false;
            proc.StandardInput.WriteLine(JsonSerializer.Serialize(cfg));

            bool sawError=false;
            while(await proc.StandardOutput.ReadLineAsync() is string line){
                var s=JsonSerializer.Deserialize<Snapshot>(line);
                if(s==null||stopping)continue;
                if(s.State=="Error"){
                    sawError=true;
                    var (fIdx,eEn,eFa,fix)=ClassifyEngineError(s.Detail??"Engine error",curStage);
                    FailStage(fIdx,eEn,eFa,fix);
                    ShowNote(eFa!=""&&fa?eFa:eEn,true);
                    continue;
                }
                if(s.State=="Checking"){
                    SetStage(3,StageState.Active,"Opening TAP device…","باز کردن کارت شبکه…",58);
                }else if(s.State=="Hosting"){
                    curStage=3;
                    var verifying=(s.Detail??"").Contains("Verifying",StringComparison.OrdinalIgnoreCase);
                    SetStage(3,StageState.Active,
                        verifying?"Verifying public tunnel…":"Starting Cloudflare tunnel…",
                        verifying?"تست دسترسی عمومی تانل…":"ساخت لینک خصوصی Cloudflare…",
                        verifying?74:64);
                }else if(s.State=="Connecting"){
                    curStage=3;
                    SetStage(3,StageState.Active,"Authenticating room…","احراز هویت و ورود به اتاق…",80);
                }else if(s.State=="Configuring"){
                    if(stages[3].State!=StageState.Done)SetStage(3,StageState.Done,"Tunnel & room ready ✓","تانل و اتاق آماده ✓",86);
                    curStage=4;
                    SetStage(4,StageState.Active,"Waiting for IPv4 & routes…","دریافت IPv4 و تنظیم مسیر بازی…",90);
                }else if(s.State=="Online"){
                    if(stages[3].State!=StageState.Done)SetStage(3,StageState.Done,"Connected ✓","متصل شد ✓",86);
                    if(stages[4].State!=StageState.Done)SetStage(4,StageState.Done,$"IP {s.IP} assigned ✓",$"آدرس {s.IP} ثبت شد ✓",96);
                    SetStage(5,StageState.Done,"Online ✓","آنلاین ✓",100);
                    curStage=5;
                    connectFailed=false;
                }
                if(s.State=="Online"||s.State=="Reconnecting")ShowNote(s.Detail??"",false);
                Render(s);
            }
            await proc.WaitForExitAsync();
            if(!stopping&&!sawError&&current.State!="Online"){
                FailStage(curStage,"The network engine stopped unexpectedly.","موتور شبکه به‌طور غیرمنتظره متوقف شد.","");
                ShowNote(L("The network engine stopped.","موتور شبکه متوقف شد."),true);
            }
        }catch(OperationCanceledException){
            stopping=true;
        }catch(FormatException fx){
            ShowNote(fx.Message,true);
        }catch(Exception ex){
            if(!stopping){
                FailStage(curStage,ex.Message,ex.Message,"");
                ShowNote(ex.Message,true);
            }
        }finally{
            preflightBusy=false;
            preflightCts?.Dispose();preflightCts=null;
            if(engine!=null){
                if(!engine.HasExited)engine.Kill();
                engine.Dispose();engine=null;
            }
            if(stopping){connectFailed=false;ShowNote("");}
            Render(new());
        }
    }

    int Extra(){
        if(Port.Text.Trim()=="")return Game.FirewallPort(Ini.Text);
        if(int.TryParse(Port.Text,out int p)&&p>=1024&&p<=65535)return p;
        throw new FormatException(L("Choose a port from 1024 to 65535.","عدد پورت باید بین ۱۰۲۴ تا ۶۵۵۳۵ باشد."));
    }

    void Stop(object? o,RoutedEventArgs? e){
        stopping=true;
        try{preflightCts?.Cancel();}catch{}
        try{engine?.StandardInput.Close();}catch(IOException){}
    }
    void ClosingApp(object? o,CancelEventArgs e){Save();Stop(null,null);if(engine!=null&&!engine.WaitForExit(1600))engine.Kill();}

    void PasteInvite(object o,RoutedEventArgs e){
        try{
            if(Clipboard.ContainsText()){
                var clean=Clipboard.GetText().Trim().Replace("\r","").Replace("\n","");
                Endpoint.Text=clean;
                invitation=clean;
            }
        }catch(Exception ex){ShowNote(ex.Message);}
    }

    async void CopyInvite(object o,RoutedEventArgs e){
        try{
            Clipboard.SetText(Share.Text);
            ShareHint.Text=L("Copied! Send it privately to your friends.","کپی شد! خصوصی برای دوستانت بفرست.");
            CopyText.Text=L("Copied ✓","کپی شد ✓");
            await Task.Delay(1800);
            CopyText.Text=L("Copy invitation","کپی دعوت‌نامه");
        }catch(Exception ex){ShowNote(ex.Message);}
    }

    async void CopyIP(object o,RoutedEventArgs e){
        try{
            if(string.IsNullOrWhiteSpace(current.IP))return;
            Clipboard.SetText(current.IP);
            CopyIpText.Text=L("Copied ✓","کپی شد ✓");
            await Task.Delay(1500);
            CopyIpText.Text=L("Copy IP","کپی IP");
        }catch(Exception ex){ShowNote(ex.Message);}
    }

    async Task Find(bool overwrite){
        try{
            var files=await Task.Run(()=>(Game.Detect(),Game.Options()));
            if(overwrite||!File.Exists(Exe.Text))Exe.Text=files.Item1;
            if(overwrite||!File.Exists(Ini.Text))Ini.Text=files.Item2;
            await Scan();
        }catch(Exception ex){ShowNote(ex.Message);}
    }

    async Task Scan(){
        var v=++revision;string path=Exe.Text;Connect.IsEnabled=false;
        try{var data=await Task.Run(()=>Game.Inspect(path));if(revision==v){inspection=data;scanned=true;}}
        catch(Exception ex){inspection=new("","",false);ShowNote(ex.Message);}
        finally{if(v==revision){Connect.IsEnabled=true;Render(current);}}
    }

    void WindowKeyDown(object o,KeyEventArgs e){
        if(e.Key==System.Windows.Input.Key.Escape){
            if(UpdatePane.Visibility==Visibility.Visible&&!updateDownloading)UpdatePane.Visibility=Visibility.Collapsed;
            else if(DiagPane.Visibility==Visibility.Visible)DiagPane.Visibility=Visibility.Collapsed;
            else if(AboutPane.Visibility==Visibility.Visible)AboutPane.Visibility=Visibility.Collapsed;
            else if(SettingsPane.Visibility==Visibility.Visible)SettingsPane.Visibility=Visibility.Collapsed;
        }
    }
    void SettingsClick(object o,RoutedEventArgs e){SettingsPane.Visibility=Visibility.Visible;}
    void CloseSettings(object o,RoutedEventArgs e){SettingsPane.Visibility=Visibility.Collapsed;}
    void AboutClick(object o,RoutedEventArgs e){AboutPane.Visibility=Visibility.Visible;}
    void CloseAbout(object o,RoutedEventArgs e){AboutPane.Visibility=Visibility.Collapsed;}
    void OpenGitHub(object o,RoutedEventArgs e){
        try{Process.Start(new ProcessStartInfo(Updater.RepoUrl){UseShellExecute=true});}catch{}
    }
    void RefreshUpdateLabels(){
        if(pendingUpdate==null){
            UpdatePillBtn.Visibility=Visibility.Collapsed;
            return;
        }
        UpdatePillBtn.Visibility=Visibility.Visible;
        UpdatePillText.Text=L($"Update {pendingUpdate.Tag}",$"آپدیت {pendingUpdate.Tag}");
        UpdateVersionLine.Text=$"{Updater.CurrentVersionText}  →  {pendingUpdate.Tag}";
        var inv=System.Globalization.CultureInfo.InvariantCulture;
        var sizeEn=pendingUpdate.InstallerSize>0?string.Format(inv,"  ·  {0:0.0} MB",pendingUpdate.InstallerSize/(1024.0*1024.0)):"";
        var sizeFa=pendingUpdate.InstallerSize>0?string.Format(inv,"  ·  {0:0.0} مگابایت",pendingUpdate.InstallerSize/(1024.0*1024.0)):"";
        var dateTxt=pendingUpdate.PublishedAt.HasValue?$"  ·  {pendingUpdate.PublishedAt.Value.LocalDateTime:yyyy-MM-dd}":"";
        UpdateMetaLine.Text=L($"Official release from GitHub{sizeEn}{dateTxt}",$"نسخه‌ی رسمی از گیت‌هاب{sizeFa}{dateTxt}");
        UpdateNotesBox.Text=string.IsNullOrWhiteSpace(pendingUpdate.Notes)?
            L("Includes stability, network, and UI improvements.","شامل بهبودهای پایداری، شبکه و رابط کاربری."):
            pendingUpdate.Notes.Trim();
        UpdateSecondaryText.Text=updateDownloading?L("Cancel download","لغو دانلود"):L("Open on GitHub","مشاهده در گیت‌هاب");
        UpdateInstallText.Text=updateDownloading?L("Downloading…","در حال دانلود…"):L("Download & install","دانلود و نصب خودکار");
    }
    async Task RunUpdateCheckAsync(bool manual){
        if(updateChecking)return;
        updateChecking=true;
        if(manual){
            CheckUpdateBtn.IsEnabled=false;
            AboutUpdateStatus.Visibility=Visibility.Visible;
            AboutUpdateStatus.Foreground=Dim;
            AboutUpdateStatus.Text=L("Checking GitHub for updates…","در حال بررسی نسخه‌ی جدید از گیت‌هاب…");
        }
        try{
            var res=await Updater.CheckAsync();
            if(res.UpdateAvailable && res.Release!=null){
                pendingUpdate=res.Release;
                RefreshUpdateLabels();
                if(manual){
                    AboutUpdateStatus.Foreground=Emerald;
                    AboutUpdateStatus.Text=L($"New version {res.Release.Tag} available!","نسخه‌ی جدید "+res.Release.Tag+" آماده دانلود است!");
                    AboutPane.Visibility=Visibility.Collapsed;
                    OpenUpdateModal(this,new RoutedEventArgs());
                }
            }else if(manual){
                AboutUpdateStatus.Visibility=Visibility.Visible;
                if(res.Error!=null){
                    AboutUpdateStatus.Foreground=Amber;
                    AboutUpdateStatus.Text=L($"Could not check updates: {res.Error}",$"خطا در بررسی آپدیت: {res.Error}");
                }else{
                    AboutUpdateStatus.Foreground=Emerald;
                    AboutUpdateStatus.Text=L($"You are on the latest version ({Updater.CurrentVersionText}) ✓",$"شما روی آخرین نسخه هستید ({Updater.CurrentVersionText}) ✓");
                }
            }
        }finally{
            updateChecking=false;
            if(manual)CheckUpdateBtn.IsEnabled=true;
        }
    }
    async void CheckUpdateManual(object o,RoutedEventArgs e)=>await RunUpdateCheckAsync(true);
    void OpenUpdateModal(object o,RoutedEventArgs e){
        if(pendingUpdate==null)return;
        UpdateErrText.Visibility=Visibility.Collapsed;
        UpdateProgressArea.Visibility=updateDownloading?Visibility.Visible:Visibility.Collapsed;
        RefreshUpdateLabels();
        UpdatePane.Visibility=Visibility.Visible;
    }
    void CloseUpdateModal(object o,RoutedEventArgs e){
        if(updateDownloading)return;
        UpdatePane.Visibility=Visibility.Collapsed;
    }
    void UpdateSecondaryClick(object o,RoutedEventArgs e){
        if(updateDownloading){
            try{updateCts?.Cancel();}catch{}
            return;
        }
        var url=pendingUpdate?.PageUrl??Updater.RepoUrl;
        try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch{}
    }
    async void InstallUpdateClick(object o,RoutedEventArgs e){
        if(pendingUpdate==null||updateDownloading)return;
        if(Game.Running){
            UpdateErrText.Text=L("Close Zero Hour before installing an update.","قبل از نصب آپدیت، ابتدا بازی زیرو آور را ببندید.");
            UpdateErrText.Visibility=Visibility.Visible;
            return;
        }
        updateDownloading=true;
        updateCts=new CancellationTokenSource();
        UpdateErrText.Visibility=Visibility.Collapsed;
        UpdateProgressArea.Visibility=Visibility.Visible;
        UpdateInstallBtn.IsEnabled=false;
        UpdateCloseX.IsEnabled=false;
        RefreshUpdateLabels();
        try{
            var progress=new Progress<DownloadProgress>(p=>{
                UpdatePctText.Text=p.Percent+"%";
                UpdateStageText.Text=L(p.StageEn,p.StageFa);
                UpdateBarFillCol.Width=new GridLength(Math.Clamp(p.Percent,0,100),GridUnitType.Star);
                UpdateBarRestCol.Width=new GridLength(100-Math.Clamp(p.Percent,0,100),GridUnitType.Star);
                UpdateBarFill.Background=p.Percent>=100?Emerald:Orange;
            });
            var localSetup=await Updater.DownloadAndVerifyAsync(pendingUpdate,progress,updateCts.Token);
            // Stop active room cleanly before handing off to silent self-updater
            Stop(null,null);
            if(engine!=null&&!engine.WaitForExit(1500))try{engine.Kill();}catch{}
            Save();
            Updater.LaunchInstaller(localSetup);
            Application.Current.Shutdown();
        }catch(OperationCanceledException){
            UpdateErrText.Text=L("Download cancelled.","دانلود لغو شد.");
            UpdateErrText.Visibility=Visibility.Visible;
        }catch(Win32Exception){
            UpdateErrText.Text=L("Administrator approval was cancelled. Click Download & install to retry.","مجوز مدیر سیستم لغو شد. برای ادامه دوباره روی دانلود و نصب بزنید.");
            UpdateErrText.Visibility=Visibility.Visible;
        }catch(Exception ex){
            UpdateErrText.Text=L($"Update failed: {ex.Message}",$"خطا در دریافت آپدیت: {ex.Message}");
            UpdateErrText.Visibility=Visibility.Visible;
        }finally{
            updateDownloading=false;
            updateCts?.Dispose();updateCts=null;
            UpdateInstallBtn.IsEnabled=true;
            UpdateCloseX.IsEnabled=true;
            RefreshUpdateLabels();
        }
    }
    void OpenPatchNotes(object o,RoutedEventArgs e){
        var p=Path.Combine(AppContext.BaseDirectory,"docs","PATCHNOTES.md");
        if(!File.Exists(p))p=Path.Combine(AppContext.BaseDirectory,"..","..","docs","PATCHNOTES.md");
        if(File.Exists(p))try{Process.Start(new ProcessStartInfo(p){UseShellExecute=true});return;}catch{}
        ShowNote(L("Patch notes file not found.","فایل یادداشت تغییرات پیدا نشد."));
    }
    void OpenLicenses(object o,RoutedEventArgs e){
        var p=Path.Combine(AppContext.BaseDirectory,"licenses");
        if(Directory.Exists(p))try{Process.Start(new ProcessStartInfo(p){UseShellExecute=true});return;}catch{}
        ShowNote(L("Licenses folder not found.","پوشه لایسنس‌ها پیدا نشد."));
    }
    void UninstallApp(object o,RoutedEventArgs e){
        try{
            var unins=Path.Combine(AppContext.BaseDirectory,"unins000.exe");
            if(!File.Exists(unins)){
                Process.Start(new ProcessStartInfo("ms-settings:appsfeatures"){UseShellExecute=true});
                return;
            }
            if(MessageBox.Show(this,L("Uninstall GENLINK, its virtual TAP adapter, and its firewall rules?","برنامه GENLINK، کارت شبکه مجازی و رول‌های فایروال به‌طور کامل حذف شوند؟"),"GENLINK",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            if(File.Exists(Ini.Text)&&File.Exists(Game.Backup(Ini.Text))&&!Game.Running){
                if(MessageBox.Show(this,L("Restore your original Zero Hour Options.ini before uninstalling?","قبل از حذف، فایل Options.ini اولیه‌ی بازی هم به حالت قبل برگردد؟"),"GENLINK",MessageBoxButton.YesNo)==MessageBoxResult.Yes){
                    try{Game.Restore(Ini.Text);ipApplied="";}catch{}
                }
            }
            Stop(null,null);
            if(engine!=null&&!engine.WaitForExit(1500))try{engine.Kill();}catch{}
            Process.Start(new ProcessStartInfo(unins){WorkingDirectory=AppContext.BaseDirectory,UseShellExecute=true});
            Application.Current.Shutdown();
        }catch(Exception ex){ShowNote(ex.Message,true);}
    }
    async void SaveSettings(object o,RoutedEventArgs e){
        try{
            Extra();SettingsPane.Visibility=Visibility.Collapsed;Save();UpdateMode();ipApplied="";gameNote="";await Scan();
        }catch(Exception ex){MessageBox.Show(this,ex.Message,"GENLINK");}
    }
    async void Detect(object o,RoutedEventArgs e)=>await Find(true);
    void Browse(TextBox box,string file){
        var picker=new OpenFileDialog{Filter=file+"|"+file,CheckFileExists=true};
        if(picker.ShowDialog(this)==true)box.Text=picker.FileName;
    }
    void BrowseExe(object o,RoutedEventArgs e)=>Browse(Exe,"generals.exe");
    void BrowseIni(object o,RoutedEventArgs e)=>Browse(Ini,"Options.ini");
    void Restore(object o,RoutedEventArgs e){
        try{
            if(engine!=null||Game.Running)throw new IOException(L("Disconnect and close the game first.","ابتدا اتصال را قطع کن و بازی را ببند."));
            if(MessageBox.Show(this,L("Restore the first saved Options.ini? A copy of current settings will be kept.","تنظیمات اولیه بازیابی شود؟ از تنظیمات فعلی نسخهٔ پشتیبان نگه داشته می‌شود."),"GENLINK",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            Game.Restore(Ini.Text);ipApplied="";gameNote="";MessageBox.Show(this,L("Original settings restored.","تنظیمات اولیه بازیابی شد."),"GENLINK");
        }catch(Exception ex){MessageBox.Show(this,ex.Message,"GENLINK");}
    }
    void ToggleWindowed(object o,RoutedEventArgs e){
        var v=(o as CheckBox)?.IsChecked==true;
        WindowedQuick.IsChecked=v;
        WindowedOpt.IsChecked=v;
        Save();
    }
    void RepairIni(object o,RoutedEventArgs e){
        try{
            if(Game.Running)throw new IOException(L("Close Zero Hour before repairing Options.ini / Network.ini.","قبل از تعمیر فایل‌های تنظیمات، بازی را ببند."));
            var targetIp=current.State=="Online"&&current.IP!=""?current.IP:"0.0.0.0";
            var path=Game.EnsureOptions(Ini.Text,targetIp,(int)SystemParameters.PrimaryScreenWidth,(int)SystemParameters.PrimaryScreenHeight);
            Ini.Text=path;
            if(current.State=="Online"&&current.IP!=""){Game.Apply(path,current.IP);ipApplied=current.IP;gameNote="";}
            var cleared=Game.ClearNetworkCache(path);
            Save();Render(current);
            MessageBox.Show(this,cleared?
                L($"Options.ini verified/created at:\n{path}\n\nStale Network.ini cache was backed up and cleared.",$"فایل Options.ini بررسی/ساخته شد:\n{path}\n\nفایل کش Network.ini هم بکاپ گرفته و پاکسازی شد."):
                L($"Options.ini verified/created at:\n{path}",$"فایل Options.ini بررسی/ساخته شد:\n{path}"),"GENLINK");
        }catch(Exception ex){MessageBox.Show(this,ex.Message,"GENLINK");}
    }
    async void GenerateCdKey(object o,RoutedEventArgs e){
        try{
            if(Game.Running)throw new IOException(L("Close Zero Hour before changing its LAN serial key.","قبل از تغییر سریال‌کی بازی، ابتدا بازی را ببند."));
            if(MessageBox.Show(this,L("Generate a unique 20-character LAN serial key in Registry (ergc) to prevent \"Serial already in use\" errors?\n\nYour previous key will be backed up in LocalAppData.",
                "یک سریال‌کی یکتای ۲۰ کاراکتری در رجیستری (ergc) ساخته شود تا خطای «سریال تکراری» در شبکه لن رفع شود؟\n\nاز کلید قبلی شما در LocalAppData بکاپ گرفته می‌شود."),"GENLINK",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            var oldKey=Game.ReadSerial();
            Directory.CreateDirectory(Folder);
            var backupFile=Path.Combine(Folder,"ergc.backup.txt");
            if(oldKey!=""&&!File.Exists(backupFile))File.WriteAllText(backupFile,oldKey);
            var newKey=Game.GenerateSerial();
            var sb=new StringBuilder();
            sb.AppendLine("$ErrorActionPreference='Stop'");
            sb.AppendLine("$p='HKLM:\\SOFTWARE\\WOW6432Node\\Electronic Arts\\EA Games\\Command and Conquer Generals Zero Hour\\ergc'");
            sb.AppendLine("New-Item -Path $p -Force | Out-Null");
            sb.AppendLine($"Set-ItemProperty -Path $p -Name '(default)' -Value '{newKey}'");
            var encoded=Convert.ToBase64String(Encoding.Unicode.GetBytes(sb.ToString()));
            var proc=Process.Start(new ProcessStartInfo("powershell.exe",$"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}"){
                UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden});
            if(proc!=null)await proc.WaitForExitAsync();
            if(proc==null||proc.ExitCode!=0)throw new IOException(L("Registry update failed or was denied.","به‌روزرسانی رجیستری انجام نشد."));
            await Scan();
            ShowNote(L("Unique Zero Hour CD key saved ✓ Reconnect if you are already in a room.",
                "سریال‌کی یکتای زیرو آور ذخیره شد ✓ اگر هم‌اکنون در اتاق هستید، یک‌بار قطع و وصل شوید."));
        }catch(Win32Exception){
            ShowNote(L("Administrator approval was cancelled.","مجوز مدیر سیستم لغو شد."));
        }catch(Exception ex){
            ShowNote(ex.Message,true);
        }
    }
    void LaunchGame(object o,RoutedEventArgs e){
        try{
            if(Game.Running)throw new IOException(L("The game appears to be running.","بازی هم‌اکنون در حال اجرا است."));
            var path=Path.GetFullPath(Exe.Text);
            if(!Path.GetFileName(path).Equals("generals.exe",StringComparison.OrdinalIgnoreCase)||!File.Exists(path))throw new IOException(L("Select generals.exe in Settings.","فایل generals.exe را در تنظیمات انتخاب کن."));
            if(current.State=="Online" && Auto.IsChecked==true){
                ConfigureIP(current.IP);if(gameNote!="")return;
            }
            var psi=new ProcessStartInfo(path){WorkingDirectory=Path.GetDirectoryName(path)!,UseShellExecute=true};
            if(WindowedOpt.IsChecked==true)psi.Arguments="-win";
            Process.Start(psi);
        }catch(Exception ex){ShowNote(ex.Message,true);}
    }

    async void FixNetwork(object o,RoutedEventArgs e){
        try{
            var nic=FindVirtualAdapter();
            var nicName=nic?.Name??"GENLINK LAN";
            var engineExe=EnginePath();
            var gameExe=File.Exists(Exe.Text)?Path.GetFullPath(Exe.Text):"";
            var gameDat=gameExe!=""?Path.Combine(Path.GetDirectoryName(gameExe)!,"game.dat"):"";
            if(!File.Exists(gameDat))gameDat="";
            static string PsQuote(string s)=>"'"+s.Replace("'","''")+"'";
            var sb=new StringBuilder();
            sb.AppendLine("$ErrorActionPreference='SilentlyContinue'");
            sb.AppendLine($"Set-NetIPInterface -InterfaceAlias {PsQuote(nicName)} -AddressFamily IPv4 -InterfaceMetric 1");
            sb.AppendLine($"foreach ($p in '255.255.255.255/32','224.0.0.0/4') {{ Set-NetRoute -InterfaceAlias {PsQuote(nicName)} -DestinationPrefix $p -RouteMetric 0 -PolicyStore ActiveStore }}");
            sb.AppendLine($"Set-NetConnectionProfile -InterfaceAlias {PsQuote(nicName)} -NetworkCategory Private");
            sb.AppendLine("Remove-NetFirewallRule -DisplayName 'GENLINK LAN Engine','GENLINK LAN Game UDP','GENLINK LAN Game ICMP','GENLINK LAN Generals','GENLINK LAN GameDat','WARFYNX LAN Engine','WARFYNX LAN Game UDP','WARFYNX LAN Game ICMP','WARFYNX LAN Generals','WARFYNX LAN GameDat'");
            sb.AppendLine($"New-NetFirewallRule -DisplayName 'GENLINK LAN Engine' -Direction Inbound -Action Allow -Program {PsQuote(engineExe)} -Profile Any -Enabled True | Out-Null");
            sb.AppendLine("New-NetFirewallRule -DisplayName 'GENLINK LAN Game UDP' -Direction Inbound -Action Allow -Protocol UDP -LocalPort 8086-8094 -RemoteAddress 10.214.73.0/28 -Profile Any -Enabled True | Out-Null");
            sb.AppendLine("New-NetFirewallRule -DisplayName 'GENLINK LAN Game ICMP' -Direction Inbound -Action Allow -Protocol ICMPv4 -IcmpType 8 -RemoteAddress 10.214.73.0/28 -Profile Any -Enabled True | Out-Null");
            if(gameExe!=""){
                sb.AppendLine($"New-NetFirewallRule -DisplayName 'GENLINK LAN Generals' -Direction Inbound -Action Allow -Program {PsQuote(gameExe)} -Profile Any -Enabled True | Out-Null");
            }
            if(gameDat!=""){
                sb.AppendLine($"New-NetFirewallRule -DisplayName 'GENLINK LAN GameDat' -Direction Inbound -Action Allow -Program {PsQuote(gameDat)} -Profile Any -Enabled True | Out-Null");
            }
            var encoded=Convert.ToBase64String(Encoding.Unicode.GetBytes(sb.ToString()));
            var proc=Process.Start(new ProcessStartInfo("powershell.exe",$"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}"){
                UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden});
            if(proc!=null)await proc.WaitForExitAsync();
            RefreshVpnNote();
            ShowNote(L($"Applied LAN broadcast priority on {nicName} (metric 1, broadcast route 0), Private profile, and Windows Firewall rules ✓",
                $"اولویت Broadcast بازی روی {nicName} (metric 1 و route 0)، پروفایل Private و قوانین فایروال ویندوز با موفقیت اعمال شد ✓"));
        }catch(Win32Exception){
            ShowNote(L("Administrator approval was cancelled.","مجوز مدیر سیستم لغو شد."));
        }catch(Exception ex){
            ShowNote(ex.Message,true);
        }
    }

    async void Diagnostics(object o,RoutedEventArgs e){
        DiagOutput.Text=L("Running diagnostics…","در حال بررسی شبکه…");
        DiagPane.Visibility=Visibility.Visible;
        var text=new StringBuilder();
        try{
            var nic=FindVirtualAdapter();
            text.AppendLine("TAP Adapter   : "+(nic!=null?$"{nic.Name} ({nic.OperationalStatus})":"Missing (Run GENLINK Setup)"));
            if(nic!=null){
                var prop=nic.GetIPProperties();
                var v4=string.Join(", ",prop.UnicastAddresses.Where(a=>a.Address.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork).Select(a=>a.Address));
                text.AppendLine("IPv4          : "+(v4==""?"(waiting for room)":v4));
                text.AppendLine("Gateways      : "+prop.GatewayAddresses.Count);
            }
            var vpns=CompetingVpns();
            text.AppendLine("Other VPNs    : "+(vpns.Count==0?"None":string.Join(", ",vpns)));
            var fwPort=Game.FirewallPort(Ini.Text);
            text.AppendLine("Allowed Ports : UDP 8086-8094, ICMP"+(fwPort>0?$", Override {fwPort}":""));
            if(Traffic.Text!="")text.AppendLine("Traffic       : "+Traffic.Text);
            text.AppendLine("Zero Hour     : "+(inspection.Build==""?"Not detected":inspection.Build+(inspection.Mods?" (Mods)":"")+(inspection.HasGenTool?" [GenTool]":"")));
            text.AppendLine("Serial (ergc) : "+(inspection.SerialHash==""?"Missing":inspection.SerialHash));
            text.AppendLine("Alt+Tab Safe  : "+(WindowedOpt.IsChecked==true?"Enabled (-win)":"Fullscreen"));
            text.AppendLine("Options.ini   : "+(File.Exists(Ini.Text)?Ini.Text:"Will auto-create"));
            if((current.Players??[]).Length>0){
                text.AppendLine();
                text.AppendLine("Players:");
                foreach(var p in current.Players!)text.AppendLine($"  #{p.Slot}  {p.IP,-14}  {p.Path,-11}  {(p.Ping>=0?p.Ping+" ms":"—"),-8}  {p.Build}");
            }
            text.AppendLine();
            var domain=creating?Endpoint.Text:Endpoint.Text.Split('@').Last();
            if(creating&&Dedicated.IsChecked!=true||!creating&&(Endpoint.Text.StartsWith("GL2-")||Endpoint.Text.StartsWith("WF2-"))){
                text.AppendLine("Mode          : Home hosting (Cloudflare Quick Tunnel)");
                text.AppendLine("Status        : "+StateText.Text);
            }else if(domain!=""){
                using var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(5)};
                var watch=Stopwatch.StartNew();
                var result=await http.GetStringAsync("https://"+Domain(domain)+"/health");
                text.AppendLine("VPS HTTPS     : "+(result.Trim()=="ok"?watch.ElapsedMilliseconds+" ms":"Unexpected response"));
            }else text.AppendLine("Mode          : VPS (enter domain to test HTTPS)");
        }catch(Exception ex){text.AppendLine("Error         : "+ex.Message);}
        DiagOutput.Text=text.ToString().TrimEnd();
    }
    void CloseDiag(object o,RoutedEventArgs e){DiagPane.Visibility=Visibility.Collapsed;}
    async void CopyDiag(object o,RoutedEventArgs e){
        try{
            Clipboard.SetText(DiagOutput.Text);
            CopyDiagText.Text=L("Copied ✓","کپی شد ✓");
            await Task.Delay(1500);
            CopyDiagText.Text=L("Copy report","کپی گزارش");
        }catch{}
    }
}
