using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Warfynx;

public partial class App : Application
{
    static readonly CubicEase ToggleEase = new() { EasingMode = EasingMode.EaseOut };
    static App()
    {
        ToggleEase.Freeze();
        EventManager.RegisterClassHandler(typeof(CheckBox), CheckBox.ClickEvent, new RoutedEventHandler(OnToggleClick));
    }

    static void OnToggleClick(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox cb || cb.Template == null) return;
        bool on = cb.IsChecked == true;
        var dur = TimeSpan.FromMilliseconds(190);
        if (cb.Template.FindName("KnobSlide", cb) is TranslateTransform slide)
            slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(on ? -17 : 17, 0, dur) { EasingFunction = ToggleEase });
        if (cb.Template.FindName("TrackOn", cb) is Border trackOn)
            trackOn.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(on ? 0 : 1, on ? 1 : 0, dur) { EasingFunction = ToggleEase });
    }
}
