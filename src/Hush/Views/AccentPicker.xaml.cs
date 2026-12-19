using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Hush.Dictation;
using Forms = System.Windows.Forms;

namespace Hush.Views;

public partial class AccentPicker : UserControl
{
    private readonly Brush _spectrum;
    private int _active;
    private int[] _saved = [];
    internal event Action<int, int[]?>? Selected;

    public AccentPicker()
    {
        InitializeComponent();
        _spectrum = CustomSample.Fill;
        foreach (var (name, rgb) in AccentTheme.Presets)
        {
            var color = AccentTheme.FromRgb(rgb);
            var swatch = new RadioButton
            {
                Style = (Style)FindResource("Swatch"),
                Background = new SolidColorBrush(color),
                Foreground = AccentTheme.Luminance(color) > .18 ? Brushes.Black : Brushes.White,
                Tag = rgb, ToolTip = rgb == Preferences.DefaultAccent ? $"{name} (default)" : name
            };
            AutomationProperties.SetName(swatch, name);
            swatch.Click += (_, _) => Selected?.Invoke(rgb, null);
            Swatches.Children.Add(swatch);
        }
    }

    internal void Display(Preferences options)
    {
        _active = options.AccentColor;
        _saved = options.CustomColors;
        string? preset = null;
        foreach (RadioButton swatch in Swatches.Children)
        {
            swatch.IsChecked = (int)swatch.Tag == _active;
            if (swatch.IsChecked == true)
                preset = AutomationProperties.GetName(swatch);
        }
        Current.Text = $"{preset ?? "Custom"}  ·  #{_active:X6}";
        CustomSample.Fill = preset == null ? new SolidColorBrush(AccentTheme.FromRgb(_active)) : _spectrum;
        Custom.SetResourceReference(BorderBrushProperty, preset == null ? "AccentStrong" : "Line");
    }

    private void ChooseCustom(object sender, RoutedEventArgs e)
    {
        using var picker = new Forms.ColorDialog
        {
            FullOpen = true, AnyColor = true,
            Color = System.Drawing.Color.FromArgb(255, System.Drawing.Color.FromArgb(_active)),
            CustomColors = Array.ConvertAll(_saved, SwapRedBlue)
        };
        if (picker.ShowDialog(new DialogOwner(Window.GetWindow(this))) == Forms.DialogResult.OK)
            Selected?.Invoke(picker.Color.ToArgb() & 0xFFFFFF, Array.ConvertAll(picker.CustomColors, SwapRedBlue));
    }

    // The Windows custom swatches use COLORREF (BGR). The profile uses RGB throughout.
    internal static int SwapRedBlue(int value) => ((value & 255) << 16) | (value & 0xFF00) | ((value >> 16) & 255);

    private sealed class DialogOwner(Window window) : Forms.IWin32Window
    {
        public nint Handle => new WindowInteropHelper(window).Handle;
    }
}
