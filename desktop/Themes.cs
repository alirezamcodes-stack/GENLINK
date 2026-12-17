using System.Windows;
using System.Windows.Media;

namespace Warfynx;

record FactionTheme(
    string Id,
    string NameEn,
    string NameFa,
    string Tag,
    Color Primary,
    Color Light,
    Color Deep,
    Color SoftBg,
    Color PanelStart,
    Color PanelBorder,
    Color AccentFg,
    Color AccentBorder,
    string EmblemPath);

static class Themes
{
    public static readonly FactionTheme Ember = new(
        "ember", "Ember Tactical", "تاکتیکال اخگر", "GEN",
        Color.FromRgb(0xFF, 0x8A, 0x3D),
        Color.FromRgb(0xFF, 0xB7, 0x6B),
        Color.FromRgb(0xDC, 0x5A, 0x12),
        Color.FromRgb(0x26, 0x1B, 0x14),
        Color.FromRgb(0x20, 0x18, 0x13),
        Color.FromRgb(0x4E, 0x34, 0x22),
        Color.FromRgb(0x18, 0x0C, 0x04),
        Color.FromRgb(0xFF, 0xB8, 0x70),
        "M8,1.6 L13.4,4.8 L13.4,11.2 L8,14.4 L2.6,11.2 L2.6,4.8 Z");

    public static readonly FactionTheme Usa = new(
        "usa", "USA Cobalt", "آبی تاکتیکال USA", "USA",
        Color.FromRgb(0x3B, 0x82, 0xF6),
        Color.FromRgb(0x93, 0xC5, 0xFD),
        Color.FromRgb(0x1D, 0x4E, 0xD8),
        Color.FromRgb(0x14, 0x20, 0x38),
        Color.FromRgb(0x12, 0x1C, 0x2E),
        Color.FromRgb(0x28, 0x45, 0x74),
        Color.FromRgb(0xF8, 0xFA, 0xFC),
        Color.FromRgb(0x7D, 0xB4, 0xFF),
        "M8,1.8 L9.8,5.8 L14.2,6.2 L10.9,9.1 L11.9,13.5 L8,11.2 L4.1,13.5 L5.1,9.1 L1.8,6.2 L6.2,5.8 Z");

    public static readonly FactionTheme China = new(
        "china", "China Crimson", "قرمز تاکتیکال China", "CHN",
        Color.FromRgb(0xEF, 0x44, 0x44),
        Color.FromRgb(0xFC, 0xA5, 0xA5),
        Color.FromRgb(0xB9, 0x1C, 0x1C),
        Color.FromRgb(0x2E, 0x14, 0x1A),
        Color.FromRgb(0x25, 0x13, 0x18),
        Color.FromRgb(0x69, 0x28, 0x32),
        Color.FromRgb(0xFF, 0xF5, 0xF5),
        Color.FromRgb(0xF8, 0x71, 0x71),
        "M8,1.8 L9.8,5.8 L14.2,6.2 L10.9,9.1 L11.9,13.5 L8,11.2 L4.1,13.5 L5.1,9.1 L1.8,6.2 L6.2,5.8 Z");

    public static readonly FactionTheme Gla = new(
        "gla", "GLA Emerald", "سبز تاکتیکال GLA", "GLA",
        Color.FromRgb(0x10, 0xB9, 0x81),
        Color.FromRgb(0x6E, 0xE7, 0xB7),
        Color.FromRgb(0x04, 0x78, 0x57),
        Color.FromRgb(0x10, 0x2A, 0x22),
        Color.FromRgb(0x10, 0x22, 0x1C),
        Color.FromRgb(0x1F, 0x56, 0x44),
        Color.FromRgb(0x04, 0x1D, 0x14),
        Color.FromRgb(0x5E, 0xEA, 0xB5),
        "M8,1.8 L13.8,8 L8,14.2 L2.2,8 Z M8,5 L10.8,8 L8,11 L5.2,8 Z");

    public static readonly FactionTheme[] All = [Ember, Usa, China, Gla];

    public static string Normalize(string? id) => (id ?? "").Trim().ToLowerInvariant() switch
    {
        "usa" => "usa",
        "china" or "chn" => "china",
        "gla" => "gla",
        _ => "ember"
    };

    public static FactionTheme Get(string? id) => Normalize(id) switch
    {
        "usa" => Usa,
        "china" => China,
        "gla" => Gla,
        _ => Ember
    };

    static SolidColorBrush Brush(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public static void Apply(string? id, ResourceDictionary? target = null)
    {
        var t = Get(id);
        var res = target ?? Application.Current?.Resources;
        if (res == null) return;

        res["Orange"] = Brush(t.Primary);
        res["GoldLight"] = Brush(t.Light);
        res["OrangeSoft"] = Brush(t.SoftBg);
        res["AccentFg"] = Brush(t.AccentFg);
        res["AccentBorder"] = Brush(t.AccentBorder);
        res["EmberPanelBorder"] = Brush(t.PanelBorder);

        var accentGrad = new LinearGradientBrush(
            Color.FromRgb(
                (byte)Math.Min(255, t.Primary.R + 14),
                (byte)Math.Min(255, t.Primary.G + 14),
                (byte)Math.Min(255, t.Primary.B + 14)),
            t.Deep, 90);
        accentGrad.Freeze();
        res["AccentGrad"] = accentGrad;

        res["EmberPanelGrad"] = Brush(Color.FromRgb(0x14, 0x18, 0x22));

        var heroGlow = new RadialGradientBrush(
            Color.FromArgb(0x20, t.Primary.R, t.Primary.G, t.Primary.B),
            Color.FromArgb(0x00, t.Primary.R, t.Primary.G, t.Primary.B))
        {
            Center = new Point(0.5, 0.0),
            GradientOrigin = new Point(0.5, 0.0),
            RadiusX = 0.72,
            RadiusY = 0.62
        };
        heroGlow.Freeze();
        res["HeroGlowBrush"] = heroGlow;

        var topLine = new LinearGradientBrush();
        topLine.StartPoint = new Point(0, 0.5);
        topLine.EndPoint = new Point(1, 0.5);
        topLine.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, t.Primary.R, t.Primary.G, t.Primary.B), 0.0));
        topLine.GradientStops.Add(new GradientStop(Color.FromArgb(0x66, t.Primary.R, t.Primary.G, t.Primary.B), 0.5));
        topLine.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, t.Primary.R, t.Primary.G, t.Primary.B), 1.0));
        topLine.Freeze();
        res["TopHairlineBrush"] = topLine;
    }

    public static (string Tag, Brush Text, Brush Bg, Brush Border, Geometry Icon) BadgeFor(string? faction)
    {
        var t = Get(faction);
        var geo = Geometry.Parse(t.EmblemPath);
        geo.Freeze();
        return (t.Tag, Brush(t.Light), Brush(t.SoftBg), Brush(t.PanelBorder), geo);
    }
}
