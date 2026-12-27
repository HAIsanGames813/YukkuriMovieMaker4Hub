using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Media;

namespace YukkuriMovieMaker4Hub
{
    public sealed class ResolvedYmm4Theme
    {
        public AppTheme BaseTheme { get; init; } = AppTheme.Windows;
        public bool HasCustomColors { get; init; }

        public Color BackgroundColor { get; init; }
        public Color PanelColor { get; init; }
        public Color ItemColor { get; init; }
        public Color ControlDarkColor { get; init; }
        public Color BorderColor { get; init; }
        public Color ControlColor { get; init; }
        public Color TextColor { get; init; }
        public Color SecondaryTextColor { get; init; }
        public Color SubTextColor { get; init; }
        public Color SelectionColor1 { get; init; }
        public Color SelectionColor2 { get; init; }
        public Color AccentColor { get; init; }
        public bool IsDark { get; init; }
    }

    public static class Ymm4ThemeReader
    {
        private const string YmmSettingsFileName = "YukkuriMovieMaker.Settings.YMMSettings.json";
        private const string CustomThemeFileName = "CustomThemePlugin.Setting.CustomThemeSettings.json";
        private const string CustomThemePresetFileName = "CustomThemePresetAddon.Setting.CustomThemePresetSettings.json";

        public static ResolvedYmm4Theme Read(InstanceInfo? instance)
        {
            var rootDir = instance?.RootDirectory;
            if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))
                return new ResolvedYmm4Theme { BaseTheme = AppTheme.Windows };

            var settingDirs = GetOrderedSettingDirectories(rootDir);
            if (settingDirs.Count == 0)
                return new ResolvedYmm4Theme { BaseTheme = AppTheme.Windows };

            // 1. YMM4 本体の標準テーマを取得
            var baseTheme = ReadBaseTheme(settingDirs);

            // 2. CustomThemePlugin が有効な場合は、プラグインのカスタム色設定を最優先で読み込む
            if (IsPluginEnabled(rootDir, "CustomThemePlugin"))
            {
                var custom = TryReadCustomThemePlugin(settingDirs, baseTheme);
                if (custom != null)
                    return custom;

                if (IsPluginEnabled(rootDir, "CustomThemePresetAddon"))
                {
                    var presetTheme = TryReadCustomThemePresetAddon(settingDirs, baseTheme);
                    if (presetTheme != null)
                        return presetTheme;
                }
            }

            return new ResolvedYmm4Theme { BaseTheme = baseTheme };
        }

        private static List<string> GetOrderedSettingDirectories(string rootDir)
        {
            var settingRoot = Path.Combine(rootDir, "user", "setting");
            if (!Directory.Exists(settingRoot))
                return new List<string>();

            return Directory.GetDirectories(settingRoot)
                .OrderByDescending(dir =>
                {
                    var name = Path.GetFileName(dir);
                    return Version.TryParse(name, out var v) ? v : new Version(0, 0);
                })
                .ThenByDescending(dir => Path.GetFileName(dir), StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static bool IsPluginEnabled(string rootDir, string pluginFolderName)
        {
            var pluginDir = Path.Combine(rootDir, "user", "plugin", pluginFolderName);
            if (!Directory.Exists(pluginDir))
                return false;

            try
            {
                return Directory.EnumerateFiles(pluginDir, "*.dll", SearchOption.AllDirectories).Any();
            }
            catch
            {
                return false;
            }
        }

        private static string? FindLatestSettingFile(List<string> settingDirs, string fileName)
        {
            foreach (var dir in settingDirs)
            {
                var path = Path.Combine(dir, fileName);
                if (File.Exists(path))
                    return path;
            }
            return null;
        }

        private static AppTheme ReadBaseTheme(List<string> settingDirs)
        {
            var path = FindLatestSettingFile(settingDirs, YmmSettingsFileName);
            if (path == null) return AppTheme.Windows;

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (TryGetString(doc.RootElement, "Theme", out var themeName))
                {
                    return MapThemeName(themeName);
                }
            }
            catch { }

            return AppTheme.Windows;
        }

        private static AppTheme MapThemeName(string? themeName)
        {
            if (string.IsNullOrWhiteSpace(themeName))
                return AppTheme.Windows;

            var lower = themeName.Trim().ToLowerInvariant();
            if (lower.Contains("black")) return AppTheme.Black;
            if (lower.Contains("dark")) return AppTheme.Dark;
            if (lower.Contains("light")) return AppTheme.Light;
            return AppTheme.Windows;
        }

        private static ResolvedYmm4Theme? TryReadCustomThemePlugin(List<string> settingDirs, AppTheme fallbackBaseTheme)
        {
            var path = FindLatestSettingFile(settingDirs, CustomThemeFileName);
            if (path == null) return null;

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                return ParseCustomThemeElement(doc.RootElement, fallbackBaseTheme);
            }
            catch
            {
                return null;
            }
        }

        private static ResolvedYmm4Theme? TryReadCustomThemePresetAddon(List<string> settingDirs, AppTheme fallbackBaseTheme)
        {
            var path = FindLatestSettingFile(settingDirs, CustomThemePresetFileName);
            if (path == null) return null;

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var root = doc.RootElement;
                if (!TryGetString(root, "ActivePresetName", out var activeName) || string.IsNullOrWhiteSpace(activeName))
                    return null;

                if (!root.TryGetProperty("Presets", out var presets) || presets.ValueKind != JsonValueKind.Array)
                    return null;

                foreach (var preset in presets.EnumerateArray())
                {
                    if (TryGetString(preset, "Name", out var name) &&
                        string.Equals(name, activeName, StringComparison.Ordinal))
                    {
                        return ParseCustomThemeElement(preset, fallbackBaseTheme);
                    }
                }
            }
            catch { }

            return null;
        }

        private static ResolvedYmm4Theme? ParseCustomThemeElement(JsonElement el, AppTheme fallbackBaseTheme)
        {
            var themeFromPlugin = TryGetString(el, "Theme", out var themeStr)
                ? MapThemeName(themeStr)
                : fallbackBaseTheme;

            bool hasBg = TryGetColor(el, "Color900", out var color900);
            bool hasPanel = TryGetColor(el, "Color850", out var color850);
            bool hasItem = TryGetColor(el, "Color800", out var color800);
            bool hasDark = TryGetColor(el, "Color700", out var color700);
            bool hasBorder = TryGetColor(el, "Color600", out var color600);
            bool hasText = TryGetColor(el, "ForegroundColor", out var fgColor);
            bool hasSubText = TryGetColor(el, "ForegroundDisabledColor", out var fgDisabledColor);
            bool hasControl = TryGetColor(el, "ControlBrushKey", out var controlColor);
            bool hasSel1 = TryGetColor(el, "SelectionColor1", out var sel1Color);
            bool hasSel2 = TryGetColor(el, "SelectionColor2", out var sel2Color);

            if (!hasBg && !hasPanel && !hasItem && !hasText && !hasSel2 && !hasSel1)
                return new ResolvedYmm4Theme { BaseTheme = themeFromPlugin };

            // 不足している色だけベーステーマまたは近接色で補完
            var defaultBg = themeFromPlugin switch
            {
                AppTheme.Black => Color.FromRgb(0x00, 0x00, 0x00),
                AppTheme.Dark => Color.FromRgb(0x25, 0x25, 0x25),
                AppTheme.Light => Color.FromRgb(0xFF, 0xFF, 0xFF),
                _ => Color.FromRgb(0xF0, 0xF0, 0xF0),
            };

            var bg = hasBg ? color900 : (hasPanel ? color850 : defaultBg);
            double bgBrightness = GetBrightness(bg);
            bool isDark = bgBrightness < 128;

            var panel = hasPanel ? color850 : bg;
            var item = hasItem ? color800 : panel;
            var controlDark = hasDark ? color700 : (hasBorder ? color600 : item);
            var border = hasBorder ? color600 : controlDark;
            var control = hasControl ? controlColor : panel;
            var text = hasText ? fgColor : (isDark ? Colors.White : Colors.Black);
            var secondaryText = Color.FromArgb(0xB3, text.R, text.G, text.B);
            var subText = hasSubText ? fgDisabledColor : Color.FromArgb(0x50, text.R, text.G, text.B);
            var sel1 = hasSel1 ? sel1Color : item;
            var sel2 = hasSel2 ? sel2Color : (hasSel1 ? sel1Color : Color.FromRgb(0x36, 0xA2, 0xDB));
            var accent = sel2;

            var effectiveBaseTheme = isDark
                ? (bgBrightness < 20 ? AppTheme.Black : AppTheme.Dark)
                : AppTheme.Light;

            return new ResolvedYmm4Theme
            {
                BaseTheme = effectiveBaseTheme,
                HasCustomColors = true,
                BackgroundColor = bg,
                PanelColor = panel,
                ItemColor = item,
                ControlDarkColor = controlDark,
                BorderColor = border,
                ControlColor = control,
                TextColor = text,
                SecondaryTextColor = secondaryText,
                SubTextColor = subText,
                SelectionColor1 = sel1,
                SelectionColor2 = sel2,
                AccentColor = accent,
                IsDark = isDark
            };
        }

        private static bool TryGetString(JsonElement el, string propName, out string value)
        {
            value = string.Empty;
            if (el.ValueKind != JsonValueKind.Object) return false;

            foreach (var prop in el.EnumerateObject())
            {
                if (string.Equals(prop.Name, propName, StringComparison.OrdinalIgnoreCase) &&
                    prop.Value.ValueKind == JsonValueKind.String)
                {
                    value = prop.Value.GetString() ?? string.Empty;
                    return true;
                }
            }
            return false;
        }

        private static bool TryGetColor(JsonElement el, string propName, out Color color)
        {
            color = default;
            if (!TryGetString(el, propName, out var raw) || string.IsNullOrWhiteSpace(raw))
                return false;

            try
            {
                var parsed = ColorConverter.ConvertFromString(raw.Trim());
                if (parsed is Color c)
                {
                    color = c;
                    return true;
                }
            }
            catch { }

            return false;
        }

        public static double GetBrightness(Color color)
            => 0.299 * color.R + 0.587 * color.G + 0.114 * color.B;
    }
}
