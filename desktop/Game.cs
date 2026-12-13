using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Warfynx;

record Inspection(string Build, string Version, bool Mods, string SerialHash = "", bool HasGenTool = false);
static class Game
{
    static readonly string[] SerialKeyPaths = [
        @"SOFTWARE\WOW6432Node\Electronic Arts\EA Games\Command and Conquer Generals Zero Hour\ergc",
        @"SOFTWARE\Electronic Arts\EA Games\Command and Conquer Generals Zero Hour\ergc"
    ];
    public static bool Running => Process.GetProcessesByName("generals").Length > 0 ||
        Process.GetProcessesByName("game.dat").Length > 0 || Process.GetProcessesByName("game").Length > 0;
    public static string DefaultOptionsPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Command and Conquer Generals Zero Hour Data", "Options.ini");
    public static string Options()
    {
        foreach (var root in new[]{Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Documents"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"OneDrive","Documents")})
        {
            if (!Directory.Exists(root)) continue;
            try {
                foreach(var dir in Directory.EnumerateDirectories(root,"*Generals*Zero*Hour*").OrderBy(x=>x.Length))
                {
                    var path = Path.Combine(dir,"Options.ini");
                    if(File.Exists(path))return path;
                }
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {}
        }
        return "";
    }
    public static string ReadSerial()
    {
        foreach (var sub in SerialKeyPaths)
        {
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(sub);
                if (k?.GetValue("") is string s && !string.IsNullOrWhiteSpace(s)) return s.Trim();
            }
            catch { }
        }
        return "";
    }
    public static string HashSerial(string serial)
    {
        if (string.IsNullOrWhiteSpace(serial)) return "";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes("wfx-ergc:" + serial.Trim().ToUpperInvariant()));
        return Convert.ToHexString(bytes)[..8];
    }
    public static string GenerateSerial()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var outChars = new char[20];
        var rnd = RandomNumberGenerator.GetBytes(20);
        for (int i = 0; i < 20; i++) outChars[i] = chars[rnd[i] % chars.Length];
        return new string(outChars);
    }
    public static string EnsureOptions(string path, string ip = "0.0.0.0", int width = 1920, int height = 1080)
    {
        var target = string.IsNullOrWhiteSpace(path) ? DefaultOptionsPath() : path;
        if (!Path.GetFileName(target).Equals("Options.ini", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Target file must be named Options.ini.");
        if (File.Exists(target))
        {
            if (File.GetAttributes(target).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Refusing to modify a symlinked Options.ini.");
            try
            {
                var raw = File.ReadAllBytes(target);
                if (raw.Length > 0 && raw.Length <= 1024 * 1024)
                {
                    var enc = DetectEncoding(raw);
                    var prefix = enc.GetPreamble();
                    var text = enc.GetString(raw, prefix.Length, raw.Length - prefix.Length);
                    if (text.Contains('=')) return target;
                }
            }
            catch { }
            // Back up broken/empty Options.ini before recreating.
            try { File.Copy(target, target + ".genlink.corrupt-" + Guid.NewGuid().ToString("N"), true); } catch { }
        }
        var dir = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(dir);
        if (width < 800 || height < 600) { width = 1920; height = 1080; }
        var content =
            "AntiAliasing = 2\r\n" +
            "BuildingOcclusion = yes\r\n" +
            "DynamicLOD = yes\r\n" +
            "ExtraAnimations = yes\r\n" +
            $"GameSpyIPAddress = {ip}\r\n" +
            "Gamma = 50\r\n" +
            "HeatEffects = yes\r\n" +
            $"IPAddress = {ip}\r\n" +
            "IdealStaticGameLOD = High\r\n" +
            "LanguageFilter = false\r\n" +
            "MaxParticleCount = 5000\r\n" +
            "MusicVolume = 55\r\n" +
            $"Resolution = {width} {height}\r\n" +
            "Retaliation = yes\r\n" +
            "SFX3DVolume = 79\r\n" +
            "SFXVolume = 71\r\n" +
            "ScrollFactor = 50\r\n" +
            "SendDelay = no\r\n" +
            "ShowSoftWaterEdge = yes\r\n" +
            "ShowTrees = yes\r\n" +
            "StaticGameLOD = High\r\n" +
            "TextureReduction = 0\r\n" +
            "UseAlternateMouse = no\r\n" +
            "UseCloudMap = yes\r\n" +
            "UseDoubleClickAttackMove = no\r\n" +
            "UseLightMap = yes\r\n" +
            "UseShadowDecals = yes\r\n" +
            "UseShadowVolumes = yes\r\n" +
            "VoiceVolume = 70\r\n";
        File.WriteAllText(target, content, Encoding.Latin1);
        return target;
    }
    public static bool ClearNetworkCache(string optionsPath)
    {
        var dir = string.IsNullOrWhiteSpace(optionsPath)
            ? Path.GetDirectoryName(DefaultOptionsPath())!
            : Path.GetDirectoryName(optionsPath)!;
        var netIni = Path.Combine(dir, "Network.ini");
        if (!File.Exists(netIni)) return false;
        if (File.GetAttributes(netIni).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Refusing to remove a symlinked Network.ini.");
        try { File.Copy(netIni, netIni + ".genlink.bak", true); } catch { }
        File.Delete(netIni);
        return true;
    }
    static bool IsZH(string path) => File.Exists(path) &&
        (File.Exists(Path.Combine(Path.GetDirectoryName(path)!,"INIZH.big")) ||
         File.Exists(Path.Combine(Path.GetDirectoryName(path)!,"MapsZH.big")));
    public static string Detect()
    {
        foreach(var desktop in new[]{Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory})
        {
            try {
                dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
                foreach(var lnk in Directory.EnumerateFiles(Environment.GetFolderPath(desktop),"*.lnk")
                    .Where(x=>Regex.IsMatch(x,"general|zero.?hour",RegexOptions.IgnoreCase)))
                {
                    string target=shell.CreateShortcut(lnk).TargetPath;
                    var path=Path.Combine(Path.GetDirectoryName(target)!,"generals.exe");
                    if(IsZH(path))return path;
                }
            } catch { /* Continue with registry and filesystem lookup. */ }
        }
        var roots=new List<string>();
        foreach(var key in new[]{@"SOFTWARE\WOW6432Node\Electronic Arts\EA Games\Command and Conquer Generals Zero Hour",
            @"SOFTWARE\WOW6432Node\Electronic Arts\EA Games\Generals Zero Hour",
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 2732960",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 2732960"})
        {
            using var k=Registry.LocalMachine.OpenSubKey(key);
            foreach(var field in new[]{"InstallPath","Install Dir","InstallLocation"})
                if(k?.GetValue(field) is string s && s.Length>2)roots.Add(s);
        }
        foreach(var d in DriveInfo.GetDrives().Where(d=>d.DriveType==DriveType.Fixed && d.IsReady))
            foreach(var root in new[]{"Games","SteamLibrary\\steamapps\\common","Program Files (x86)\\Steam\\steamapps\\common",
              "Program Files\\EA Games","Program Files (x86)\\EA Games","Program Files (x86)\\Origin Games","Program Files (x86)"})
                roots.Add(Path.Combine(d.Name,root));
        foreach(var root in roots.Where(Directory.Exists)){
            try{
                if(IsZH(Path.Combine(root,"generals.exe")))return Path.Combine(root,"generals.exe");
                foreach(var dir in Directory.EnumerateDirectories(root).Where(d=>Regex.IsMatch(Path.GetFileName(d),"command|generals|zero.?hour|cnc|EA Games",RegexOptions.IgnoreCase)))
                foreach(var path in Directory.EnumerateFiles(dir,"generals.exe",new EnumerationOptions{RecurseSubdirectories=true,MaxRecursionDepth=3,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint}))
                    if(IsZH(path))return path;
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        }
        return "";
    }
    public static Inspection Inspect(string exe)
    {
        if(!File.Exists(exe))return new("","",false,HashSerial(ReadSerial()),false);
        var dir=Path.GetDirectoryName(exe)!;
        var dat=Path.Combine(dir,"game.dat");
        var ver=FileVersionInfo.GetVersionInfo(File.Exists(dat)?dat:exe).FileVersion;
        if(string.IsNullOrEmpty(ver))ver=FileVersionInfo.GetVersionInfo(exe).FileVersion;
        var files=new List<string>{File.Exists(dat)?dat:exe};
        bool mod=false;
        foreach(var big in Directory.EnumerateFiles(dir,"*.big")){
            var f=Path.GetFileName(big);
            if(!Regex.IsMatch(f,@"^(audio\w*|speech\w*|english|german|french|italian|spanish|korean|chinese|russian|brazilian|gensec|ini|maps|music|patch|shaders|terrain|textures|w3d\w*|window)(zh)?\.big$",RegexOptions.IgnoreCase))mod=true;
            if(!Regex.IsMatch(f,@"^(audio|music|speech|textures|w3d|terrain|english|german|french|italian|spanish)",RegexOptions.IgnoreCase))files.Add(big);
        }
        var ini=Path.Combine(dir,"Data","INI");
        if(Directory.Exists(ini)){
            var loose=Directory.EnumerateFiles(ini,"*.ini",new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint}).ToList();
            if(loose.Count!=0)mod=true;
            files.AddRange(loose);
        }
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer=new byte[131072];
        foreach(var f in files.OrderBy(s=>s,StringComparer.OrdinalIgnoreCase)){
            hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(dir,f).ToLowerInvariant()));
            using var file=File.OpenRead(f);
            int n;while((n=file.Read(buffer))>0)hash.AppendData(buffer,0,n);
        }
        return new(Convert.ToHexString(hash.GetHashAndReset())[..16],ver??"",mod,HashSerial(ReadSerial()),File.Exists(Path.Combine(dir,"d3d8.dll")));
    }

    static void Check(string path)
    {
        if(!Path.GetFileName(path).Equals("Options.ini",StringComparison.OrdinalIgnoreCase) || !File.Exists(path)
          || new FileInfo(path).Length>1024*1024 || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Select the game's existing Options.ini.");
    }
    static readonly Regex Key=new(@"(?im)^([ \t]*(?:GameSpyIPAddress|IPAddress)[ \t]*=[ \t]*)[^\r\n]*");
    static readonly Regex OverridePort=new(@"(?im)^[ \t]*FirewallPortOverride[ \t]*=[ \t]*(\d+)");
    static Encoding DetectEncoding(byte[] bytes) =>
        bytes.AsSpan().StartsWith(Encoding.Unicode.GetPreamble())?Encoding.Unicode:
        bytes.AsSpan().StartsWith(Encoding.BigEndianUnicode.GetPreamble())?Encoding.BigEndianUnicode:
        bytes.AsSpan().StartsWith(Encoding.UTF8.GetPreamble())?Encoding.UTF8:Encoding.Latin1;
    public static int FirewallPort(string path)
    {
        try{
            if(!File.Exists(path)||new FileInfo(path).Length>1024*1024)return 0;
            var bytes=File.ReadAllBytes(path);
            var enc=DetectEncoding(bytes);
            var prefix=enc.GetPreamble();
            var text=enc.GetString(bytes,prefix.Length,bytes.Length-prefix.Length);
            var m=OverridePort.Match(text);
            if(m.Success&&int.TryParse(m.Groups[1].Value,out int p)&&p>=1024&&p<=65535)return p;
        }catch{}
        return 0;
    }
    public static string ReadOption(string path, string key)
    {
        try{
            if(!File.Exists(path)||new FileInfo(path).Length>1024*1024)return "";
            var bytes=File.ReadAllBytes(path);
            var enc=DetectEncoding(bytes);
            var prefix=enc.GetPreamble();
            var text=enc.GetString(bytes,prefix.Length,bytes.Length-prefix.Length);
            var m=Regex.Match(text,$@"(?im)^[ \t]*{Regex.Escape(key)}[ \t]*=[ \t]*([^\r\n]+)");
            return m.Success?m.Groups[1].Value.Trim():"";
        }catch{}
        return "";
    }
    public static void SetOption(string path, string key, string value)
    {
        Check(path);
        var original=File.ReadAllBytes(path);
        var enc=DetectEncoding(original);
        var prefix=enc.GetPreamble();
        var text=enc.GetString(original,prefix.Length,original.Length-prefix.Length);
        if(!text.Contains('='))throw new IOException("Options.ini does not contain game settings.");
        var rx=new Regex($@"(?im)^([ \t]*{Regex.Escape(key)}[ \t]*=[ \t]*)[^\r\n]*");
        var edited=rx.IsMatch(text)?rx.Replace(text,m=>m.Groups[1].Value+value):text.TrimEnd()+"\r\n"+key+" = "+value+"\r\n";
        var outBytes=prefix.Concat(enc.GetBytes(edited)).ToArray();
        if(original.SequenceEqual(outBytes))return;
        if(!File.Exists(Backup(path)))File.Copy(path,Backup(path));
        Replace(path,outBytes);
    }
    public static void ApplyQualityPreset(string path)
    {
        SetOption(path,"TextureReduction","0");
        SetOption(path,"MaxParticleCount","5000");
        SetOption(path,"IdealStaticGameLOD","High");
        SetOption(path,"StaticGameLOD","High");
        SetOption(path,"AntiAliasing","2");
    }
    static byte[] Edit(byte[] bytes,string ip)
    {
        Encoding enc=DetectEncoding(bytes);
        var prefix=enc.GetPreamble();
        var text=enc.GetString(bytes,prefix.Length,bytes.Length-prefix.Length);
        if(!text.Contains('='))throw new IOException("Options.ini does not contain game settings.");
        var edited=Key.Replace(text,m=>m.Groups[1].Value+ip);
        foreach(var field in new[]{"IPAddress","GameSpyIPAddress"})
            if(!Regex.IsMatch(edited,@"(?im)^[ \t]*"+field+@"[ \t]*="))edited+="\r\n"+field+" = "+ip+"\r\n";
        return prefix.Concat(enc.GetBytes(edited)).ToArray();
    }
    public static string Backup(string path)=>File.Exists(path+".warfynx.original")&&!File.Exists(path+".genlink.original")?path+".warfynx.original":path+".genlink.original";
    static void Replace(string path,byte[] content){
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(temp,content);File.Replace(temp,path,null);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public static void Apply(string path,string ip){
        Check(path);
        if(!IPAddress.TryParse(ip,out _)||!Regex.IsMatch(ip,@"^10\.214\.73\.[1-8]$"))throw new ArgumentException("Invalid virtual IP.");
        var original=File.ReadAllBytes(path);
        var edited=Edit(original,ip);
        if(original.SequenceEqual(edited))return;
        if(!File.Exists(Backup(path)))File.Copy(path,Backup(path));
        var last=path+".genlink.previous";
        if(File.Exists(last))Replace(last,original);else File.Copy(path,last);
        Replace(path,edited);
    }
    public static void Restore(string path){
        Check(path);
        var backup=Backup(path);
        if(!File.Exists(backup))throw new IOException("No original backup next to Options.ini.");
        File.Copy(path,path+".genlink.before-restore-"+Guid.NewGuid().ToString("N"));
        Replace(path,File.ReadAllBytes(backup));
    }
}
