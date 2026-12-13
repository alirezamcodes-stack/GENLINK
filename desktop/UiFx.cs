using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Warfynx;

static class UiFx
{
    static readonly CubicEase EaseOut = new() { EasingMode = EasingMode.EaseOut };
    static readonly CubicEase EaseInOut = new() { EasingMode = EasingMode.EaseInOut };
    static readonly SineEase Sine = new() { EasingMode = EasingMode.EaseInOut };

    static UiFx()
    {
        EaseOut.Freeze();
        EaseInOut.Freeze();
        Sine.Freeze();
    }

    public static void Reveal(UIElement el, double offsetY = 8, int ms = 210)
    {
        if (el == null) return;
        el.Visibility = Visibility.Visible;
        var tt = el.RenderTransform as TranslateTransform;
        if (tt == null)
        {
            tt = new TranslateTransform(0, 0);
            el.RenderTransform = tt;
        }
        el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)) { EasingFunction = EaseOut });
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(offsetY, 0, TimeSpan.FromMilliseconds(ms)) { EasingFunction = EaseOut });
    }

    public static void ShowModal(Border backdrop, FrameworkElement card)
    {
        backdrop.Visibility = Visibility.Visible;
        backdrop.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = EaseOut });

        card.RenderTransformOrigin = new Point(0.5, 0.5);
        var group = new TransformGroup();
        var sc = new ScaleTransform(0.965, 0.965);
        var tr = new TranslateTransform(0, 14);
        group.Children.Add(sc);
        group.Children.Add(tr);
        card.RenderTransform = group;

        var dur = TimeSpan.FromMilliseconds(230);
        sc.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.965, 1.0, dur) { EasingFunction = EaseOut });
        sc.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.965, 1.0, dur) { EasingFunction = EaseOut });
        tr.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, dur) { EasingFunction = EaseOut });
    }

    public static void HideModal(Border backdrop, FrameworkElement? card = null)
    {
        if (backdrop.Visibility != Visibility.Visible) return;
        var fade = new DoubleAnimation(backdrop.Opacity, 0, TimeSpan.FromMilliseconds(145)) { EasingFunction = EaseOut };
        fade.Completed += (_, _) =>
        {
            backdrop.Visibility = Visibility.Collapsed;
            backdrop.BeginAnimation(UIElement.OpacityProperty, null);
            backdrop.Opacity = 1;
            if (card != null) card.RenderTransform = Transform.Identity;
        };
        backdrop.BeginAnimation(UIElement.OpacityProperty, fade);

        if (card?.RenderTransform is TransformGroup tg)
        {
            foreach (var c in tg.Children)
            {
                if (c is ScaleTransform sc)
                {
                    sc.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, 0.975, TimeSpan.FromMilliseconds(130)) { EasingFunction = EaseOut });
                    sc.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, 0.975, TimeSpan.FromMilliseconds(130)) { EasingFunction = EaseOut });
                }
                else if (c is TranslateTransform tr)
                {
                    tr.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, 8, TimeSpan.FromMilliseconds(130)) { EasingFunction = EaseOut });
                }
            }
        }
    }

    public static void StartPulse(UIElement halo, ScaleTransform scale, double periodSec = 2.0, double maxScale = 1.95)
    {
        var dur = TimeSpan.FromSeconds(periodSec / 2.0);
        var op = new DoubleAnimation(0.14, 0.58, dur) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = Sine };
        var sx = new DoubleAnimation(1.0, maxScale, dur) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = Sine };
        var sy = new DoubleAnimation(1.0, maxScale, dur) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = Sine };
        halo.BeginAnimation(UIElement.OpacityProperty, op);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
    }

    public static void StopPulse(UIElement halo, ScaleTransform scale, double idleOpacity = 0.22)
    {
        halo.BeginAnimation(UIElement.OpacityProperty, null);
        halo.Opacity = idleOpacity;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        scale.ScaleX = 1;
        scale.ScaleY = 1;
    }

    public static void StartBreathing(UIElement el, double fromOp = 0.22, double toOp = 0.52, double periodSec = 3.2)
    {
        var anim = new DoubleAnimation(fromOp, toOp, TimeSpan.FromSeconds(periodSec / 2.0))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = Sine
        };
        el.BeginAnimation(UIElement.OpacityProperty, anim);
    }

    // Subtle synthesized PCM sine chime (no external audio assets needed)
    public static void PlayChime(bool online)
    {
        _ = Task.Run(() =>
        {
            try
            {
                const int sampleRate = 22050;
                double[] freqs = online ? [523.25, 659.25, 783.99] : [587.33, 783.99];
                int noteSamples = (int)(sampleRate * 0.085);
                int tailSamples = (int)(sampleRate * 0.14);
                int totalSamples = freqs.Length * noteSamples + tailSamples;
                using var ms = new MemoryStream(44 + totalSamples * 2);
                using var bw = new BinaryWriter(ms);
                bw.Write("RIFF"u8);
                bw.Write(36 + totalSamples * 2);
                bw.Write("WAVE"u8);
                bw.Write("fmt "u8);
                bw.Write(16);
                bw.Write((short)1); // PCM
                bw.Write((short)1); // Mono
                bw.Write(sampleRate);
                bw.Write(sampleRate * 2);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write("data"u8);
                bw.Write(totalSamples * 2);

                var buf = new double[totalSamples];
                for (int i = 0; i < freqs.Length; i++)
                {
                    int start = i * noteSamples;
                    int len = noteSamples + tailSamples;
                    double f = freqs[i];
                    for (int s = 0; s < len && start + s < totalSamples; s++)
                    {
                        double t = s / (double)sampleRate;
                        double env = Math.Min(1.0, s / 220.0) * Math.Exp(-t * 14.0);
                        buf[start + s] += Math.Sin(2 * Math.PI * f * t) * env * 0.11;
                    }
                }
                for (int s = 0; s < totalSamples; s++)
                    bw.Write((short)Math.Clamp(buf[s] * 32767.0, -32767.0, 32767.0));

                ms.Position = 0;
                using var player = new SoundPlayer(ms);
                player.PlaySync();
            }
            catch { }
        });
    }
}
