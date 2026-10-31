using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Windows.UI.ViewManagement;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace TaskbarMediaWidget.Windows;

/// <summary>
/// Provides Windows system accent color detection and real-time change notifications.
/// Uses WinRT UISettings with fallback to WPF SystemParameters / DWM registry.
/// </summary>
public static class SystemThemeHelper
{
    private static readonly UISettings? _uiSettings;

    public static event EventHandler<Color>? AccentColorChanged;

    static SystemThemeHelper()
    {
        try
        {
            _uiSettings = new UISettings();
            _uiSettings.ColorValuesChanged += (_, _) =>
            {
                Color color = GetAccentColor();
                AccentColorChanged?.Invoke(null, color);
            };
        }
        catch
        {
            _uiSettings = null;
        }

        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Color)
            {
                Color color = GetAccentColor();
                AccentColorChanged?.Invoke(null, color);
            }
        };
    }

    /// <summary>Default Echo Flyout Cyan accent color.</summary>
    public static readonly Color DefaultCyan = Color.FromRgb(0x4C, 0xC2, 0xFF);

    /// <summary>
    /// Returns the active Windows system accent color.
    /// </summary>
    public static Color GetAccentColor()
    {
        if (_uiSettings != null)
        {
            try
            {
                var c = _uiSettings.GetColorValue(UIColorType.Accent);
                return Color.FromArgb(c.A, c.R, c.G, c.B);
            }
            catch { }
        }

        try
        {
            Color glass = SystemParameters.WindowGlassColor;
            if (glass.A != 0 && (glass.R != 0 || glass.G != 0 || glass.B != 0))
            {
                return Color.FromArgb(255, glass.R, glass.G, glass.B);
            }
        }
        catch { }

        // Fallback Windows 11 default accent (Cyan)
        return Color.FromRgb(0x4C, 0xC2, 0xFF);
    }

    /// <summary>
    /// Applies the given accent color to a WPF ResourceDictionary, creating solid,
    /// glow, border, and gradient brushes.
    /// </summary>
    public static void ApplyAccentToResources(ResourceDictionary res, Color accent)
    {
        var solid = new SolidColorBrush(accent);
        solid.Freeze();

        var glow15 = new SolidColorBrush(Color.FromArgb(0x24, accent.R, accent.G, accent.B));
        glow15.Freeze();

        var glow25 = new SolidColorBrush(Color.FromArgb(0x40, accent.R, accent.G, accent.B));
        glow25.Freeze();

        var border50 = new SolidColorBrush(Color.FromArgb(0x66, accent.R, accent.G, accent.B));
        border50.Freeze();

        var border80 = new SolidColorBrush(Color.FromArgb(0x99, accent.R, accent.G, accent.B));
        border80.Freeze();

        var chipBg = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops = new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(0x40, accent.R, accent.G, accent.B), 0),
                new GradientStop(Color.FromArgb(0x22, accent.R, accent.G, accent.B), 1)
            }
        };
        chipBg.Freeze();

        var heroBorder = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops = new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(0x66, accent.R, accent.G, accent.B), 0),
                new GradientStop(Color.FromArgb(0x2A, 0x9D, 0x5B, 0xD2), 0.5),
                new GradientStop(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF), 1)
            }
        };
        heroBorder.Freeze();

        var primaryBtnBg = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops = new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(0x33, accent.R, accent.G, accent.B), 0),
                new GradientStop(Color.FromArgb(0x1A, accent.R, accent.G, accent.B), 1)
            }
        };
        primaryBtnBg.Freeze();

        var primaryBtnHoverBg = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops = new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(0x55, accent.R, accent.G, accent.B), 0),
                new GradientStop(Color.FromArgb(0x30, accent.R, accent.G, accent.B), 1)
            }
        };
        primaryBtnHoverBg.Freeze();

        res["AccentCyan"] = solid;
        res["AccentBrush"] = solid;
        res["AccentGlowBrush"] = glow15;
        res["AccentGlowMediumBrush"] = glow25;
        res["AccentBorderBrush"] = border50;
        res["AccentBorderStrongBrush"] = border80;
        res["AccentChoiceChipBg"] = chipBg;
        res["AccentHeroBorder"] = heroBorder;
        res["AccentPrimaryBtnBg"] = primaryBtnBg;
        res["AccentPrimaryBtnHoverBg"] = primaryBtnHoverBg;
        res["AccentColor"] = accent;
    }
}
