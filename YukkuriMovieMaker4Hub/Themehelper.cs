using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace YukkuriMovieMaker4Hub
{
    /// <summary>
    /// アプリ全体およびダイアログのテーマを YMM4 / DynamicAero2 の色キー
    /// (Color900〜Color600, ForegroundColor, ForegroundSecondaryColor, ForegroundDisabledColor,
    /// SelectionColor1, SelectionColor2, SystemColors.*BrushKey) を基準に統一管理するヘルパー。
    /// </summary>
    public static class ThemeHelper
    {
        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWA_CAPTION_COLOR = 35;
        private const int DWMWA_TEXT_COLOR = 36;

        public static bool IsCurrentDarkTheme
        {
            get
            {
                var appRes = Application.Current?.Resources;
                if (appRes != null)
                {
                    if (appRes["Color900"] is Color c900)
                        return Ymm4ThemeReader.GetBrightness(c900) < 128;

                    if (appRes[SystemColors.WindowBrushKey] is SolidColorBrush wb)
                        return Ymm4ThemeReader.GetBrightness(wb.Color) < 128;

                    if (appRes["ThemeBrush"] is SolidColorBrush tb)
                        return Ymm4ThemeReader.GetBrightness(tb.Color) < 128;
                }
                return false;
            }
        }

        private static readonly string[] BrushKeys =
        {
            "ThemeBrush", "PanelBrush", "ItemBrush",
            "TextBrush",  "SubTextBrush", "AccentBrush", "AccentTextBrush", "BorderBrush"
        };

        private static readonly string[] CustomColorKeys =
        {
            "Color900", "Color850", "Color800", "Color700", "Color600",
            "ForegroundColor", "ForegroundSecondaryColor", "ForegroundDisabledColor",
            "SelectionColor1", "SelectionColor2"
        };

        private static readonly ResourceKey[] CustomSystemBrushKeys =
        {
            SystemColors.WindowBrushKey,
            SystemColors.ControlBrushKey,
            SystemColors.ControlDarkBrushKey,
            SystemColors.ControlDarkDarkBrushKey,
            SystemColors.ActiveBorderBrushKey,
            SystemColors.WindowTextBrushKey,
            SystemColors.ControlTextBrushKey,
            SystemColors.MenuTextBrushKey,
            SystemColors.GrayTextBrushKey,
            SystemColors.HighlightBrushKey,
            SystemColors.HighlightTextBrushKey,
            SystemColors.InactiveSelectionHighlightBrushKey,
            SystemColors.InactiveSelectionHighlightTextBrushKey,
        };

        public static void ApplyAppTheme(AppTheme mode, string? fontFamilyName, InstanceInfo? linkedInstance = null)
        {
            var app = Application.Current;
            if (app == null) return;

            ResolvedYmm4Theme? ymmTheme = null;
            AppTheme effectiveMode = mode;
            if (mode == AppTheme.Ymm4)
            {
                ymmTheme = Ymm4ThemeReader.Read(linkedInstance);
                effectiveMode = ymmTheme.BaseTheme;
            }

            var aeroColor = effectiveMode switch
            {
                AppTheme.Light => DynamicAero2.ThemeColor.Light,
                AppTheme.Dark => DynamicAero2.ThemeColor.Dark,
                AppTheme.Black => DynamicAero2.ThemeColor.Black,
                _ => DynamicAero2.ThemeColor.NormalColor,
            };

            string fontName = string.IsNullOrWhiteSpace(fontFamilyName)
                ? "Yu Gothic UI, Segoe UI, sans-serif"
                : fontFamilyName;
            var font = new FontFamily(fontName);

            // 1. 前回のカスタムテーマ上書きキーを App.Resources から除去する
            foreach (var key in CustomColorKeys)
                app.Resources.Remove(key);
            foreach (var key in CustomSystemBrushKeys)
                app.Resources.Remove(key);

            // 2. YMM4 カスタムテーマ有効時は DynamicAero2 が参照する色キーを直接 App.Resources に設定する
            if (ymmTheme is { HasCustomColors: true })
            {
                app.Resources["Color900"] = ymmTheme.BackgroundColor;
                app.Resources["Color850"] = ymmTheme.PanelColor;
                app.Resources["Color800"] = ymmTheme.ItemColor;
                app.Resources["Color700"] = ymmTheme.ControlDarkColor;
                app.Resources["Color600"] = ymmTheme.BorderColor;
                app.Resources["ForegroundColor"] = ymmTheme.TextColor;
                app.Resources["ForegroundSecondaryColor"] = ymmTheme.SecondaryTextColor;
                app.Resources["ForegroundDisabledColor"] = ymmTheme.SubTextColor;
                app.Resources["SelectionColor1"] = ymmTheme.SelectionColor1;
                app.Resources["SelectionColor2"] = ymmTheme.SelectionColor2;
            }

            // 3. DynamicAero2.Theme を差し替えて、内部の SolidColorBrush (Button/ListBox/TextBox等) を
            //    現在の Color900〜Color600 / ForegroundColor 等で確実に再評価させる
            ReplaceAeroTheme(app.Resources, aeroColor);

            // 4. カスタムテーマで明示指定された ControlBrushKey やシステムブラシを上書き
            if (ymmTheme is { HasCustomColors: true })
            {
                var accentText = Ymm4ThemeReader.GetBrightness(ymmTheme.AccentColor) < 140
                    ? Colors.White
                    : Color.FromRgb(0x11, 0x11, 0x11);

                app.Resources[SystemColors.WindowBrushKey] = CreateFrozenBrush(ymmTheme.BackgroundColor);
                app.Resources[SystemColors.ControlBrushKey] = CreateFrozenBrush(ymmTheme.ControlColor);
                app.Resources[SystemColors.ControlDarkBrushKey] = CreateFrozenBrush(ymmTheme.ControlDarkColor);
                app.Resources[SystemColors.ControlDarkDarkBrushKey] = CreateFrozenBrush(ymmTheme.BorderColor);
                app.Resources[SystemColors.ActiveBorderBrushKey] = CreateFrozenBrush(ymmTheme.BorderColor);
                app.Resources[SystemColors.WindowTextBrushKey] = CreateFrozenBrush(ymmTheme.TextColor);
                app.Resources[SystemColors.ControlTextBrushKey] = CreateFrozenBrush(ymmTheme.TextColor);
                app.Resources[SystemColors.MenuTextBrushKey] = CreateFrozenBrush(ymmTheme.TextColor);
                app.Resources[SystemColors.GrayTextBrushKey] = CreateFrozenBrush(ymmTheme.SubTextColor);
                app.Resources[SystemColors.HighlightBrushKey] = CreateFrozenBrush(ymmTheme.AccentColor);
                app.Resources[SystemColors.HighlightTextBrushKey] = CreateFrozenBrush(accentText);
                app.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = CreateFrozenBrush(ymmTheme.SelectionColor1);
                app.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey] = CreateFrozenBrush(ymmTheme.TextColor);
            }

            // 5. 全テーマ共通で YMM4 / DynamicAero2 の実色から互換ブラシキーを同期する
            var bgColor = ResolveColor(app, "Color900", SystemColors.WindowBrushKey, SystemColors.WindowColor);
            var panelColor = ResolveColor(app, "Color850", SystemColors.ControlBrushKey, SystemColors.ControlColor);
            var itemColor = ResolveColor(app, "Color800", "Button.Static.Background", SystemColors.ControlColor);
            var textColor = ResolveColor(app, "ForegroundColor", SystemColors.WindowTextBrushKey, SystemColors.WindowTextColor);
            var subTextColor = ResolveColor(app, "ForegroundSecondaryColor", "ForegroundDisabledColor", SystemColors.GrayTextBrushKey, SystemColors.GrayTextColor);
            var accentColor = ResolveColor(app, "SelectionColor2", SystemColors.HighlightBrushKey, SystemColors.HighlightColor);
            var borderColor = ResolveColor(app, "Color600", SystemColors.ActiveBorderBrushKey, SystemColors.ControlDarkColor);
            var accentTextColor = Ymm4ThemeReader.GetBrightness(accentColor) < 140
                ? Colors.White
                : Color.FromRgb(0x11, 0x11, 0x11);

            var brushes = new Dictionary<string, SolidColorBrush>
            {
                ["ThemeBrush"] = CreateFrozenBrush(bgColor),
                ["PanelBrush"] = CreateFrozenBrush(panelColor),
                ["ItemBrush"] = CreateFrozenBrush(itemColor),
                ["TextBrush"] = CreateFrozenBrush(textColor),
                ["SubTextBrush"] = CreateFrozenBrush(subTextColor),
                ["AccentBrush"] = CreateFrozenBrush(accentColor),
                ["AccentTextBrush"] = CreateFrozenBrush(accentTextColor),
                ["BorderBrush"] = CreateFrozenBrush(borderColor),
            };

            app.Resources["AppFont"] = font;
            foreach (var kv in brushes)
                app.Resources[kv.Key] = kv.Value;

            // 6. 既に開いている全ウィンドウのリソース・フォント・タイトルバー色を即時更新
            bool isDark = Ymm4ThemeReader.GetBrightness(bgColor) < 128;
            foreach (Window win in app.Windows)
            {
                win.FontFamily = font;
                if (win.Resources.Contains("AppFont"))
                    win.Resources["AppFont"] = font;
                foreach (var kv in brushes)
                    if (win.Resources.Contains(kv.Key))
                        win.Resources[kv.Key] = kv.Value;
                ApplyTitleBarTheme(win, isDark);
            }
        }

        private static void ReplaceAeroTheme(ResourceDictionary appResources, DynamicAero2.ThemeColor aeroColor)
        {
            var merged = appResources.MergedDictionaries;
            for (int i = 0; i < merged.Count; i++)
            {
                if (merged[i] is DynamicAero2.Theme)
                {
                    merged[i] = new DynamicAero2.Theme { Color = aeroColor };
                    return;
                }
            }
            merged.Insert(0, new DynamicAero2.Theme { Color = aeroColor });
        }

        private static Color ResolveColor(Application app, string colorKey, object brushFallbackKey, Color defaultColor)
        {
            if (TryExtractColor(app.TryFindResource(colorKey), out var c1)) return c1;
            if (TryExtractColor(app.TryFindResource(brushFallbackKey), out var c2)) return c2;
            return defaultColor;
        }

        private static Color ResolveColor(Application app, string colorKey1, string colorKey2, object brushFallbackKey, Color defaultColor)
        {
            if (TryExtractColor(app.TryFindResource(colorKey1), out var c1)) return c1;
            if (TryExtractColor(app.TryFindResource(colorKey2), out var c2)) return c2;
            if (TryExtractColor(app.TryFindResource(brushFallbackKey), out var c3)) return c3;
            return defaultColor;
        }

        private static bool TryExtractColor(object? resource, out Color color)
        {
            if (resource is Color c)
            {
                color = c;
                return true;
            }
            if (resource is SolidColorBrush b)
            {
                color = b.Color;
                return true;
            }
            color = default;
            return false;
        }

        public sealed record HtmlThemePalette(
            bool IsDark,
            string Background,
            string Panel,
            string Item,
            string Text,
            string SubText,
            string Border,
            string Accent,
            string FontFamilyCss);

        public static HtmlThemePalette GetHtmlThemePalette()
        {
            var app = Application.Current;
            var bg = app != null ? ResolveColor(app, "ThemeBrush", SystemColors.WindowBrushKey, Colors.White) : Colors.White;
            var panel = app != null ? ResolveColor(app, "PanelBrush", SystemColors.ControlBrushKey, Color.FromRgb(0xF5, 0xF5, 0xF5)) : Color.FromRgb(0xF5, 0xF5, 0xF5);
            var item = app != null ? ResolveColor(app, "ItemBrush", "Button.Static.Background", panel) : panel;
            var text = app != null ? ResolveColor(app, "TextBrush", SystemColors.WindowTextBrushKey, Colors.Black) : Colors.Black;
            var subText = app != null ? ResolveColor(app, "SubTextBrush", SystemColors.GrayTextBrushKey, Color.FromRgb(0x55, 0x55, 0x55)) : Color.FromRgb(0x55, 0x55, 0x55);
            var border = app != null ? ResolveColor(app, "BorderBrush", SystemColors.ActiveBorderBrushKey, Color.FromRgb(0xCC, 0xCC, 0xCC)) : Color.FromRgb(0xCC, 0xCC, 0xCC);
            var accent = app != null ? ResolveColor(app, "AccentBrush", SystemColors.HighlightBrushKey, Color.FromRgb(0x00, 0x78, 0xD4)) : Color.FromRgb(0x00, 0x78, 0xD4);
            bool isDark = Ymm4ThemeReader.GetBrightness(bg) < 128;

            string fontSource = (app?.Resources["AppFont"] as FontFamily)?.Source ?? "Yu Gothic UI, Segoe UI, sans-serif";
            var fontCssParts = new List<string>();
            foreach (var part in fontSource.Split(','))
            {
                var trimmed = part.Trim().Trim('\'', '"');
                if (string.IsNullOrEmpty(trimmed)) continue;
                fontCssParts.Add(trimmed.Contains(' ') ? $"'{trimmed}'" : trimmed);
            }
            if (!fontCssParts.Contains("sans-serif"))
                fontCssParts.Add("sans-serif");

            return new HtmlThemePalette(
                isDark,
                ToCssHex(bg),
                ToCssHex(panel),
                ToCssHex(item),
                ToCssHex(text),
                ToCssHex(subText),
                ToCssHex(border),
                ToCssHex(accent),
                string.Join(", ", fontCssParts));
        }

        public static string BuildHtmlScrollbarCss(HtmlThemePalette p)
        {
            return
                $"html {{ color-scheme: {(p.IsDark ? "dark" : "light")}; }}\n" +
                "html, body {\n" +
                $"  scrollbar-face-color: {p.Border};\n" +
                $"  scrollbar-track-color: {p.Background};\n" +
                $"  scrollbar-arrow-color: {p.Text};\n" +
                $"  scrollbar-highlight-color: {p.Panel};\n" +
                $"  scrollbar-3dlight-color: {p.Panel};\n" +
                $"  scrollbar-shadow-color: {p.Background};\n" +
                $"  scrollbar-darkshadow-color: {p.Background};\n" +
                $"  scrollbar-base-color: {p.Background};\n" +
                $"  scrollbar-color: {p.Border} {p.Background};\n" +
                "  scrollbar-width: thin;\n" +
                "}\n" +
                $"::-webkit-scrollbar {{ width: 10px; height: 10px; background: {p.Background}; }}\n" +
                $"::-webkit-scrollbar-thumb {{ background: {p.Border}; border: 1px solid {p.Background}; }}\n" +
                $"::-webkit-scrollbar-thumb:hover {{ background: {p.SubText}; }}\n" +
                $"::-webkit-scrollbar-track {{ background: {p.Background}; }}\n";
        }

        private static string ToCssHex(Color color)
            => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

        private static SolidColorBrush CreateFrozenBrush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static int ToColorRef(Color color)
            => (color.B << 16) | (color.G << 8) | color.R;

        public static void ApplyTitleBarTheme(Window window, bool isDark)
        {
            try
            {
                var hwnd = new WindowInteropHelper(window).EnsureHandle();
                int useDarkMode = isDark ? 1 : 0;
                if (DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDarkMode, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref useDarkMode, sizeof(int));
                }

                // Windows 11 以降: タイトルバー背景色・文字色・ウィンドウ枠色もテーマ色に合わせる
                var app = Application.Current;
                if (app != null)
                {
                    var captionColor = ResolveColor(app, "Color900", "ThemeBrush", SystemColors.WindowColor);
                    var textColor = ResolveColor(app, "ForegroundColor", "TextBrush", isDark ? Colors.White : Colors.Black);
                    var borderColor = ResolveColor(app, "Color600", "BorderBrush", SystemColors.ActiveBorderColor);

                    int captionRef = ToColorRef(captionColor);
                    int textRef = ToColorRef(textColor);
                    int borderRef = ToColorRef(borderColor);

                    DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionRef, sizeof(int));
                    DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref textRef, sizeof(int));
                    DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderRef, sizeof(int));
                }
            }
            catch { }
        }

        public static void Sync(Window window)
        {
            var appRes = Application.Current?.Resources;
            if (appRes == null) return;

            // フォントの同期（Window自体のFontFamilyおよびリソース）
            if (appRes["AppFont"] is FontFamily font)
            {
                window.FontFamily = font;
                if (window.Resources.Contains("AppFont"))
                    window.Resources["AppFont"] = font;
            }

            // ブラシの同期
            foreach (var key in BrushKeys)
                if (appRes[key] is SolidColorBrush brush && window.Resources.Contains(key))
                    window.Resources[key] = brush;

            ApplyTitleBarTheme(window, IsCurrentDarkTheme);

            // 表示確定後にも DWM タイトルバー色を再適用する（一部環境で初回描画後にリセットされる対策）
            window.Loaded += (_, _) => ApplyTitleBarTheme(window, IsCurrentDarkTheme);

            // ダイアログが閉じられたときにMainWindowが裏側にいかないよう、Ownerを自動補完し閉鎖時にアクティブ化
            var mainWin = Application.Current?.MainWindow;
            if (window != mainWin)
            {
                if (window.Owner == null && mainWin != null && mainWin.IsLoaded)
                {
                    try { window.Owner = mainWin; } catch { }
                }

                window.Closed += (s, e) =>
                {
                    try
                    {
                        if (window.Owner != null && window.Owner.IsVisible)
                        {
                            window.Owner.Activate();
                        }
                        else if (mainWin != null && mainWin.IsVisible)
                        {
                            mainWin.Activate();
                        }
                    }
                    catch { }
                };
            }
        }
    }
}
