using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

namespace desktop_csharp.LinuxApp
{
    /// <summary>
    /// Applies HackingCube 5.0 DarkTheme.xaml and LightTheme.xaml palettes onto Avalonia resources.
    /// </summary>
    public static class ThemeManager
    {
        public static bool IsDark { get; private set; } = true;

        public static event Action<bool>? ThemeChanged;

        public static void Apply(bool dark)
        {
            IsDark = dark;
            var app = Application.Current;
            if (app == null) return;

            app.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
            var res = app.Resources;

            if (dark)
            {
                res["FluidBg"] = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(Color.Parse("#08101a"), 0),
                        new GradientStop(Color.Parse("#182d46"), 0.5),
                        new GradientStop(Color.Parse("#0c2533"), 1)
                    }
                };
                SetBrush(res, "BgLevel1", "#CC0A1520");
                SetBrush(res, "BgLevel2", "#D80A1520");
                SetBrush(res, "BgLevel3", "#E5070E16");
                SetBrush(res, "PanelBg", "#D80A1520");
                SetBrush(res, "ControlBg", "#26FFFFFF");
                SetBrush(res, "ControlHover", "#38FFFFFF");
                SetBrush(res, "BorderEdge", "#30FFFFFF");
                SetBrush(res, "TextPrimary", "#FFFFFF");
                SetBrush(res, "TextSecondary", "#D0E0F0");
                SetBrush(res, "TextMuted", "#8899AA");
                SetBrush(res, "Accent", "#00a8cc");
                SetBrush(res, "AccentHover", "#00c4ff");
                SetBrush(res, "AccentText", "#00d4ff");
                SetBrush(res, "SuccessBrush", "#2ecc71");
                SetBrush(res, "CriticalBrush", "#ff3366");
                SetBrush(res, "HighBrush", "#ff9900");
                SetBrush(res, "MediumBrush", "#ffcc00");
                SetBrush(res, "LowBrush", "#00a8cc");
                SetBrush(res, "InfoBrush", "#888888");
                SetBrush(res, "StartBtnBg", "#1a7a42");
                SetBrush(res, "StopBtnBg", "#8b1a1a");
                SetBrush(res, "RowBgEven", "#14FFFFFF");
                SetBrush(res, "RowBgOdd", "#0AFFFFFF");
                SetBrush(res, "StatsPanelBg", "#D00d1e2d");
            }
            else
            {
                res["FluidBg"] = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(Color.Parse("#e0f2fe"), 0),
                        new GradientStop(Color.Parse("#bae6fd"), 0.5),
                        new GradientStop(Color.Parse("#e0e7ff"), 1)
                    }
                };
                SetBrush(res, "BgLevel1", "#CCf0f7ff");
                SetBrush(res, "BgLevel2", "#EEfafcff");
                SetBrush(res, "BgLevel3", "#F5f1f5ff");
                SetBrush(res, "PanelBg", "#EEfafcff");
                SetBrush(res, "ControlBg", "#E8f0f7ff");
                SetBrush(res, "ControlHover", "#dbeafe");
                SetBrush(res, "BorderEdge", "#30000000");
                SetBrush(res, "TextPrimary", "#0f172a");
                SetBrush(res, "TextSecondary", "#334155");
                SetBrush(res, "TextMuted", "#475569");
                SetBrush(res, "Accent", "#0ea5e9");
                SetBrush(res, "AccentHover", "#0284c7");
                SetBrush(res, "AccentText", "#0284c7");
                SetBrush(res, "SuccessBrush", "#16a34a");
                SetBrush(res, "CriticalBrush", "#e11d48");
                SetBrush(res, "HighBrush", "#ea580c");
                SetBrush(res, "MediumBrush", "#ca8a04");
                SetBrush(res, "LowBrush", "#0ea5e9");
                SetBrush(res, "InfoBrush", "#64748b");
                SetBrush(res, "StartBtnBg", "#16a34a");
                SetBrush(res, "StopBtnBg", "#dc2626");
                SetBrush(res, "RowBgEven", "#dbeafe");
                SetBrush(res, "RowBgOdd", "#eff6ff");
                SetBrush(res, "StatsPanelBg", "#EEe0f2fe");
            }

            ThemeChanged?.Invoke(dark);
        }

        private static void SetBrush(Avalonia.Controls.IResourceDictionary res, string key, string hex)
        {
            res[key] = new SolidColorBrush(Color.Parse(hex));
        }

        public static IBrush SeverityBrush(desktop_csharp.Core.SeverityLevel level)
        {
            var res = Application.Current?.Resources;
            string key = level switch
            {
                desktop_csharp.Core.SeverityLevel.Critical => "CriticalBrush",
                desktop_csharp.Core.SeverityLevel.High => "HighBrush",
                desktop_csharp.Core.SeverityLevel.Medium => "MediumBrush",
                desktop_csharp.Core.SeverityLevel.Low => "LowBrush",
                _ => "InfoBrush"
            };
            if (res != null && res.TryGetResource(key, null, out var obj) && obj is IBrush b)
                return b;
            return Brushes.Gray;
        }
    }
}
