using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Hamricks5250.Core;

namespace Hamricks5250.App;

/// <summary>Hamrick's brand colors and shared styles. Change brand colors here.</summary>
public static class Theme
{
    // Hamrick's brand red (hamricks.com) and its darker press/hover shade.
    public static readonly Color BrandColor = Color.FromRgb(0xC3, 0x1D, 0x2E);
    public static readonly Color BrandDarkColor = Color.FromRgb(0x9E, 0x16, 0x25);

    public static readonly Brush Brand = Freeze(new SolidColorBrush(BrandColor));
    public static readonly Brush BrandDark = Freeze(new SolidColorBrush(BrandDarkColor));
    public static readonly Brush BrandTint = Freeze(new SolidColorBrush(Color.FromRgb(0xFB, 0xE9, 0xEB)));   // light red hover
    public static readonly Brush BrandTintDown = Freeze(new SolidColorBrush(Color.FromRgb(0xF5, 0xCF, 0xD4)));
    public static readonly Brush BrandHover = Freeze(new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)));
    public static readonly Brush BrandPressed = Freeze(new SolidColorBrush(Color.FromArgb(0x55, 0x00, 0x00, 0x00)));
    public static readonly Brush Header = Brushes.White;
    public static readonly Brush Chrome = Freeze(new SolidColorBrush(Color.FromRgb(0xF4, 0xF4, 0xF5)));
    public static readonly Brush ChromeBorder = Freeze(new SolidColorBrush(Color.FromRgb(0xD4, 0xD4, 0xD8)));
    public static readonly Brush StatusBar = Freeze(new SolidColorBrush(Color.FromRgb(0x1F, 0x1F, 0x24)));
    public static readonly Brush StatusText = Freeze(new SolidColorBrush(Color.FromRgb(0xE4, 0xE4, 0xE7)));
    public static readonly Brush KeyBar = Freeze(new SolidColorBrush(Color.FromRgb(0x27, 0x27, 0x2A)));
    public static readonly Brush KeyFace = Freeze(new SolidColorBrush(Color.FromRgb(0x3F, 0x3F, 0x46)));
    public static readonly Brush KeyHover = Freeze(new SolidColorBrush(Color.FromRgb(0x52, 0x52, 0x5B)));
    public static readonly Brush TextDark = Freeze(new SolidColorBrush(Color.FromRgb(0x1F, 0x1F, 0x24)));
    public static readonly Brush TextMuted = Freeze(new SolidColorBrush(Color.FromRgb(0x52, 0x52, 0x5B)));
    public static readonly Brush Ok = Freeze(new SolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80)));
    public static readonly Brush Warn = Freeze(new SolidColorBrush(Color.FromRgb(0xFA, 0xCC, 0x15)));
    public static readonly Brush Bad = Freeze(new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71)));

    // ---- Screen themes --------------------------------------------------------------------------

    /// <summary>Colors for drawing the 5250 screen. Index order matches CellColor:
    /// green, white, red, turquoise, yellow, pink, blue.</summary>
    public sealed class ScreenPalette
    {
        public required string Name { get; init; }
        public required Brush Background { get; init; }
        public required Brush[] Colors { get; init; }
        public required Brush Separator { get; init; }
        public required Brush Cursor { get; init; }
        public required Brush Selection { get; init; }
        public required Brush Crosshair { get; init; }
        public required Brush Hotspot { get; init; }
        public bool Light { get; init; }
        public Brush ForColor(CellColor c) => Colors[(int)c];
    }

    private static Brush B(byte r, byte g, byte b, byte a = 0xFF) => Freeze(new SolidColorBrush(Color.FromArgb(a, r, g, b)));

    public static readonly ScreenPalette Classic = new()
    {
        Name = "Classic green screen",
        Background = Brushes.Black,
        Colors = new[] { B(0x4A, 0xE5, 0x6A), B(0xF4, 0xF4, 0xF5), B(0xFF, 0x5C, 0x5C), B(0x3C, 0xE0, 0xE0), B(0xFA, 0xE3, 0x4B), B(0xFF, 0x80, 0xE8), B(0x6C, 0xA8, 0xFF) },
        Separator = B(0x3C, 0xE0, 0xE0, 0x70),
        Cursor = B(0xF4, 0xF4, 0xF5, 0xD0),
        Selection = B(0x60, 0xA5, 0xFA, 0x66),
        Crosshair = B(0xFF, 0xFF, 0xFF, 0x30),
        Hotspot = B(0xFF, 0xFF, 0xFF, 0x22),
    };

    /// <summary>Charcoal background, softer colors, Hamrick's red for errors, cursor and accents.</summary>
    public static readonly ScreenPalette HamricksDark = new()
    {
        Name = "Hamrick's Dark",
        Background = B(0x16, 0x16, 0x19),
        Colors = new[] { B(0x7E, 0xE0, 0x9C), B(0xFF, 0xFF, 0xFF), B(0xFF, 0x6B, 0x78), B(0x67, 0xD4, 0xDC), B(0xF8, 0xD8, 0x6A), B(0xF2, 0xA0, 0xD8), B(0x8A, 0xB6, 0xFF) },
        Separator = B(0x67, 0xD4, 0xDC, 0x55),
        Cursor = B(0xE0, 0x3A, 0x4B, 0xE6),
        Selection = B(0xC3, 0x1D, 0x2E, 0x66),
        Crosshair = B(0xFF, 0xFF, 0xFF, 0x1C),
        Hotspot = B(0xC3, 0x1D, 0x2E, 0x40),
    };

    /// <summary>White "paper" look: dark text, headings in Hamrick's red.</summary>
    public static readonly ScreenPalette HamricksLight = new()
    {
        Name = "Hamrick's Light",
        Background = B(0xFF, 0xFF, 0xFF),
        Colors = new[] { B(0x1F, 0x29, 0x37), B(0x9E, 0x16, 0x25), B(0xC3, 0x1D, 0x2E), B(0x0E, 0x74, 0x90), B(0x92, 0x5C, 0x05), B(0xA2, 0x1C, 0xAF), B(0x1D, 0x4E, 0xD8) },
        Separator = B(0x0E, 0x74, 0x90, 0x60),
        Cursor = B(0xC3, 0x1D, 0x2E, 0xE6),
        Selection = B(0xC3, 0x1D, 0x2E, 0x40),
        Crosshair = B(0x00, 0x00, 0x00, 0x14),
        Hotspot = B(0xC3, 0x1D, 0x2E, 0x26),
        Light = true,
    };

    public static ScreenPalette Palette(ScreenTheme t) => t switch
    {
        ScreenTheme.Classic => Classic,
        ScreenTheme.HamricksLight => HamricksLight,
        _ => HamricksDark,
    };

    public static string ThemeName(ScreenTheme t) => Palette(t).Name;

    public static readonly FontFamily UiFont = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily BrandFont = new("Georgia");
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    public static readonly FontFamily TerminalFont = new("Cascadia Mono, Consolas, Courier New");

    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    /// <summary>Flat button: transparent until hover. Not focusable so the terminal keeps the keyboard.</summary>
    public static Style FlatButton(Brush foreground, Brush hover, Brush pressed, Brush? background = null, double radius = 6)
    {
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border)) { Name = "bd" };
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        template.VisualTree = border;

        var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        over.Setters.Add(new Setter(Border.BackgroundProperty, hover, "bd"));
        var down = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        down.Setters.Add(new Setter(Border.BackgroundProperty, pressed, "bd"));
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
        template.Triggers.Add(over);
        template.Triggers.Add(down);
        template.Triggers.Add(disabled);

        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(Control.ForegroundProperty, foreground));
        style.Setters.Add(new Setter(Control.BackgroundProperty, background ?? Brushes.Transparent));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 6, 10, 6)));
        style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
        style.Setters.Add(new Setter(UIElement.FocusableProperty, false));
        style.Setters.Add(new Setter(Control.FontFamilyProperty, UiFont));
        return style;
    }

    /// <summary>Primary action button for dialogs (brand fill, white text).</summary>
    public static Style PrimaryButton()
    {
        var s = FlatButton(Brushes.White, BrandDark, BrandDark, Brand, 6);
        s.Setters.Add(new Setter(UIElement.FocusableProperty, true));
        s.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(18, 8, 18, 8)));
        return s;
    }

    public static Style SecondaryButton()
    {
        var s = FlatButton(TextDark, ChromeBorder, ChromeBorder, Chrome, 6);
        s.Setters.Add(new Setter(UIElement.FocusableProperty, true));
        s.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(18, 8, 18, 8)));
        return s;
    }

    /// <summary>Icon glyph + label stacked for the header toolbar.</summary>
    public static object IconLabel(string glyph, string label, double iconSize = 15, Brush? glyphBrush = null)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = new TextBlock
        {
            Text = glyph, FontFamily = IconFont, FontSize = iconSize,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 7, 0),
        };
        if (glyphBrush != null) icon.Foreground = glyphBrush;
        panel.Children.Add(icon);
        panel.Children.Add(new TextBlock { Text = label, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        return panel;
    }

    public static ImageSource? Logo()
    {
        try
        {
            return new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/logo.png"));
        }
        catch { return null; }
    }

    /// <summary>The Hamrick's logo in brand red, for the white header.</summary>
    public static ImageSource? LogoRed()
    {
        try
        {
            return new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/logo-red.png"));
        }
        catch { return Logo(); }
    }

    public static ImageSource? AppIcon()
    {
        try
        {
            return System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/hamricks.ico"));
        }
        catch { return null; }
    }
}
