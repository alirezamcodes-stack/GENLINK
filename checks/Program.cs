using Warfynx;
using System.Text;
var exe=Game.Detect();
var source=Game.Options();
Console.WriteLine($"Game detected = {File.Exists(exe)}, options detected = {File.Exists(source)}");
if(File.Exists(exe))Console.WriteLine(Game.Inspect(exe));
var root=Directory.CreateTempSubdirectory("WARFYNX-");
var real=File.Exists(source)?File.ReadAllBytes(source):null;
try{
    var i=0;
    foreach(var bytes in new[]{real,Encoding.Latin1.GetBytes("Foo = \u00ff\r\nIPAddress = 0.0.0.0\r\n"),
        Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("GameSpyIPAddress = 0.0.0.0\nPlayer = بازیکن\n")).ToArray(),
        Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("IPAddress = 0.0.0.0\nPlayer = بازیکن\n")).ToArray()}){
        if(bytes==null)continue;
        var path=Path.Combine(root.CreateSubdirectory((++i).ToString()).FullName,"Options.ini");
        File.WriteAllBytes(path,bytes);
        Game.Apply(path,"10.214.73.1");Game.Apply(path,"10.214.73.2");
        if(File.ReadAllText(path).Split("10.214.73.2").Length!=3 || !File.ReadAllBytes(Game.Backup(path)).SequenceEqual(bytes))throw new Exception("IP or backup");
        Game.Restore(path);
        if(!File.ReadAllBytes(path).SequenceEqual(bytes))throw new Exception("restore");
        Console.WriteLine($"Backup / edit / restore {i} passed");
    }
    var ov=Path.Combine(root.CreateSubdirectory("fw").FullName,"Options.ini");
    File.WriteAllText(ov,"IPAddress = 10.214.73.1\r\nFirewallPortOverride = 16001\r\n");
    if(Game.FirewallPort(ov)!=16001)throw new Exception("FirewallPortOverride parse");
    var freshDir=root.CreateSubdirectory("fresh").FullName;
    var freshIni=Game.EnsureOptions(Path.Combine(freshDir,"Options.ini"),"10.214.73.2",1920,1080);
    if(!File.Exists(freshIni)||!File.ReadAllText(freshIni).Contains("IPAddress = 10.214.73.2"))throw new Exception("EnsureOptions failed");
    var netIni=Path.Combine(freshDir,"Network.ini");
    File.WriteAllText(netIni,"corrupt");
    if(!Game.ClearNetworkCache(freshIni)||File.Exists(netIni)||!File.Exists(netIni+".genlink.bak"))throw new Exception("ClearNetworkCache failed");
    var s1=Game.GenerateSerial();var s2=Game.GenerateSerial();
    if(s1.Length!=20||s2.Length!=20||s1==s2||Game.HashSerial(s1).Length!=8)throw new Exception("Serial generation failed");
    if(!Updater.TryParseVersion("v0.5.0",out var v050)||v050!=new Version(0,5,0))throw new Exception("Updater version parse v0.5.0");
    if(!Updater.TryParseVersion("0.5.1-beta",out var v051)||!Updater.IsNewer(v051,v050)||Updater.IsNewer(v050,v051))throw new Exception("Updater version compare");
    if(!Updater.IsTrustedDownloadUrl("https://github.com/alirezamcodes-stack/GENLINK/releases/download/v0.5.0/GENLINK-Setup.exe"))throw new Exception("Updater trusted host rejected");
    if(Updater.IsTrustedDownloadUrl("http://github.com/a/b.exe")||Updater.IsTrustedDownloadUrl("https://evil-github.com/a/b.exe"))throw new Exception("Updater untrusted host accepted");
    var sampleSums="a7e8f174f798b096b678cc47d8b6636cc82df91c7db7016666fe5ac1ad6312b9  GENLINK-Setup.exe\n0000000000000000000000000000000000000000000000000000000000000000  other.zip\n";
    if(Updater.ParseSha256Sums(sampleSums,"GENLINK-Setup.exe")!="a7e8f174f798b096b678cc47d8b6636cc82df91c7db7016666fe5ac1ad6312b9")throw new Exception("Updater SHA256SUMS parse");
    if(!Updater.IsTrustedWebUrl("https://github.com/alirezamcodes-stack/GENLINK")||!Updater.IsTrustedWebUrl("https://alirezamcodes-stack.github.io/GENLINK/"))throw new Exception("Updater trusted web host rejected");
    if(Updater.IsTrustedWebUrl("http://github.com/a")||Updater.IsTrustedWebUrl("https://evil.example.com/a")||Updater.IsTrustedWebUrl("file:///C:/Windows/cmd.exe"))throw new Exception("Updater untrusted web url accepted");
    bool badIniRejected=false;
    try{Game.EnsureOptions(Path.Combine(freshDir,"NotOptions.ini"));}catch(IOException){badIniRejected=true;}
    if(!badIniRejected)throw new Exception("EnsureOptions accepted non-Options.ini filename");
    Game.SetOption(freshIni,"UseAlternateMouse","yes");
    if(Game.ReadOption(freshIni,"UseAlternateMouse")!="yes")throw new Exception("SetOption/ReadOption failed");
    Game.SetOption(freshIni,"TextureReduction","2");
    Game.ApplyQualityPreset(freshIni);
    if(Game.ReadOption(freshIni,"TextureReduction")!="0")throw new Exception("ApplyQualityPreset failed");
    Console.WriteLine("Updater, Security & Game option checks passed");
    if(real!=null&&!File.ReadAllBytes(source).SequenceEqual(real))throw new Exception("original changed");
}finally{root.Delete(true);}
