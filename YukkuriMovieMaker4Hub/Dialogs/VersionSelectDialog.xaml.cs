using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace YukkuriMovieMaker4Hub
{
    public partial class VersionSelectDialog : Window
    {
        private readonly PluginCatalogItem _plugin;
        private readonly MainWindow _owner;
        private GitHubReleaseDetail? _selectedRelease;

        public VersionSelectDialog(PluginCatalogItem plugin, MainWindow owner)
        {
            _plugin = plugin;
            _owner = owner;
            InitializeComponent();
            ThemeHelper.Sync(this);
            DataContext = this;
            SuppressScriptErrors(ReleaseBrowser);
            LoadReleases();
        }

        private static void SuppressScriptErrors(WebBrowser? wb)
        {
            if (wb == null) return;
            try
            {
                var axIWebBrowser2 = typeof(WebBrowser).GetProperty(
                    "AxIWebBrowser2",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var comObj = axIWebBrowser2?.GetValue(wb);
                comObj?.GetType().InvokeMember(
                    "Silent",
                    System.Reflection.BindingFlags.SetProperty,
                    null, comObj, new object[] { true });
            }
            catch { }
        }

        public string DialogTitle => string.Format(Translate.VersionReleaseSelectTitle, _plugin.Owner?.ToUpper(), _plugin.Repo?.ToUpper());
        public PluginCatalogItem Plugin => _plugin;

        private void LoadReleases()
        {
            if (_plugin.Releases == null) return;
            foreach (var release in _plugin.Releases)
            {
                var btn = new Button
                {
                    Content = release.TagName,
                    Margin = new Thickness(0, 0, 8, 8),
                    Padding = new Thickness(12, 6, 12, 6),
                    Tag = release
                };
                btn.Click += SelectTag_Click;
                VersionTagsPanel.Children.Add(btn);
            }
            if (_plugin.Releases.Count > 0)
            {
                UpdateSelectedRelease(_plugin.Releases[0]);
            }
        }

        private void SelectTag_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is GitHubReleaseDetail release)
            {
                UpdateSelectedRelease(release);
            }
        }

        private void UpdateSelectedRelease(GitHubReleaseDetail release)
        {
            _selectedRelease = release;
            foreach (UIElement child in VersionTagsPanel.Children)
            {
                if (child is Button btn)
                {
                    if (btn.Tag == release)
                    {
                        btn.Background = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#0078D4"));
                        btn.Foreground = System.Windows.Media.Brushes.White;
                    }
                    else
                    {
                        btn.ClearValue(Button.BackgroundProperty);
                        btn.ClearValue(Button.ForegroundProperty);
                    }
                }
            }

            ReleaseNameText.Text = release.TagName;
            TagText.Text = release.TagName;
            DateText.Text = release.PublishedAt.ToString("yyyy/MM/dd HH:mm");
            
            LoadReleaseNotes(release);
            LoadAssets(release);
        }

        private async void LoadReleaseNotes(GitHubReleaseDetail release)
        {
            if (string.IsNullOrEmpty(_plugin.Owner) || string.IsNullOrEmpty(_plugin.Repo)) return;
            try
            {
                var http = new System.Net.Http.HttpClient();
                http.DefaultRequestHeaders.UserAgent.ParseAdd("YukkuriMovieMaker4Hub");
                var url = $"https://api.github.com/repos/{_plugin.Owner}/{_plugin.Repo}/releases/tags/{release.TagName}";
                var response = await http.GetAsync(url);
                if (!response.IsSuccessStatusCode) return;
                var json = await response.Content.ReadAsStringAsync();
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                string? body = doc.RootElement.GetProperty("body").GetString();
                if (body != null)
                {
                    string html = ConvertMarkdownToHtml(body);
                    Dispatcher.Invoke(() => { if (ReleaseBrowser != null) ReleaseBrowser.NavigateToString(html); });
                }
            }
            catch { }
        }

        private static string ConvertMarkdownToHtml(string markdown)
        {
            markdown = Regex.Replace(
                markdown,
                @"(?<prefix><img\b[^>]*?\bsrc\s*=\s*(?<quote>[""']))\[(?:[^\]]*)\]\((?<url>https?://[^)\s]+)\)(?<suffix>\k<quote>)",
                match => $"{match.Groups["prefix"].Value}{match.Groups["url"].Value}{match.Groups["suffix"].Value}",
                RegexOptions.IgnoreCase);

            bool isDark = ThemeHelper.IsCurrentDarkTheme;
            string bgColor = isDark ? "#1E1E1E" : "#FFFFFF";
            string textColor = isDark ? "#E0E0E0" : "#24292F";
            string headingBorder = isDark ? "#3E3E42" : "#D0D7DE";
            string linkColor = isDark ? "#58A6FF" : "#0969DA";
            string codeBg = isDark ? "#2D2D30" : "#F6F8FA";
            string codeBorder = isDark ? "#3E3E42" : "#D0D7DE";
            string blockquoteColor = isDark ? "#8B949E" : "#57606A";
            string blockquoteBorder = isDark ? "#3E3E42" : "#D0D7DE";

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("<!DOCTYPE html><html><head><meta charset='utf-8'>");
            sb.AppendLine("<meta http-equiv='X-UA-Compatible' content='IE=edge'/>");
            sb.AppendLine("<style>");
            sb.AppendLine($"html {{ color-scheme: {(isDark ? "dark" : "light")}; }}");
            if (isDark)
            {
                sb.AppendLine("html, body {");
                sb.AppendLine("  scrollbar-face-color: #454545;");
                sb.AppendLine("  scrollbar-track-color: #1E1E1E;");
                sb.AppendLine("  scrollbar-arrow-color: #CCCCCC;");
                sb.AppendLine("  scrollbar-highlight-color: #454545;");
                sb.AppendLine("  scrollbar-3dlight-color: #1E1E1E;");
                sb.AppendLine("  scrollbar-shadow-color: #1E1E1E;");
                sb.AppendLine("  scrollbar-darkshadow-color: #1E1E1E;");
                sb.AppendLine("  scrollbar-base-color: #1E1E1E;");
                sb.AppendLine("  scrollbar-color: #555555 #1E1E1E;");
                sb.AppendLine("  scrollbar-width: thin;");
                sb.AppendLine("}");
                sb.AppendLine("::-webkit-scrollbar { width: 10px; height: 10px; background: #1E1E1E; }");
                sb.AppendLine("::-webkit-scrollbar-thumb { background: #454545; border: 1px solid #1E1E1E; }");
                sb.AppendLine("::-webkit-scrollbar-thumb:hover { background: #555555; }");
                sb.AppendLine("::-webkit-scrollbar-track { background: #1E1E1E; }");
            }
            else
            {
                sb.AppendLine("html, body {");
                sb.AppendLine("  scrollbar-face-color: #C6C6C6;");
                sb.AppendLine("  scrollbar-track-color: #F0F0F0;");
                sb.AppendLine("  scrollbar-arrow-color: #333333;");
                sb.AppendLine("  scrollbar-highlight-color: #FFFFFF;");
                sb.AppendLine("  scrollbar-3dlight-color: #D0D0D0;");
                sb.AppendLine("  scrollbar-shadow-color: #A0A0A0;");
                sb.AppendLine("  scrollbar-darkshadow-color: #808080;");
                sb.AppendLine("  scrollbar-base-color: #F0F0F0;");
                sb.AppendLine("  scrollbar-color: #A0A0A0 #F0F0F0;");
                sb.AppendLine("  scrollbar-width: thin;");
                sb.AppendLine("}");
                sb.AppendLine("::-webkit-scrollbar { width: 10px; height: 10px; background: #F0F0F0; }");
                sb.AppendLine("::-webkit-scrollbar-thumb { background: #C6C6C6; border: 1px solid #F0F0F0; }");
                sb.AppendLine("::-webkit-scrollbar-thumb:hover { background: #A0A0A0; }");
                sb.AppendLine("::-webkit-scrollbar-track { background: #F0F0F0; }");
            }
            sb.AppendLine($"body {{ font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', 'Meiryo', sans-serif; font-size: 13px; line-height: 1.6; padding: 12px; margin: 0; background-color: {bgColor}; color: {textColor}; }}");
            sb.AppendLine($"h1, h2, h3, h4, h5, h6 {{ margin-top: 18px; margin-bottom: 8px; font-weight: bold; line-height: 1.25; border-bottom: 1px solid {headingBorder}; padding-bottom: 4px; color: {textColor}; }}");
            sb.AppendLine("h1 { font-size: 18px; } h2 { font-size: 16px; } h3 { font-size: 14px; }");
            sb.AppendLine("p { margin-top: 0; margin-bottom: 10px; }");
            sb.AppendLine($"a {{ color: {linkColor}; text-decoration: none; }}");
            sb.AppendLine("a:hover { text-decoration: underline; }");
            sb.AppendLine($"pre {{ background-color: {codeBg}; border: 1px solid {codeBorder}; padding: 8px; border-radius: 4px; overflow-x: auto; font-family: Consolas, monospace; font-size: 12px; color: {textColor}; }}");
            sb.AppendLine($"code {{ background-color: {codeBg}; padding: 1px 4px; border-radius: 2px; font-family: Consolas, monospace; font-size: 12px; color: {textColor}; }}");
            sb.AppendLine("pre code { background: none; padding: 0; }");
            sb.AppendLine($"blockquote {{ padding: 0 1em; color: {blockquoteColor}; border-left: 0.25em solid {blockquoteBorder}; margin: 0 0 12px 0; }}");
            sb.AppendLine("img { max-width: 100% !important; height: auto !important; }");
            sb.AppendLine("</style></head><body>");

            var lines = markdown.Replace("\r\n", "\n").Split('\n');
            foreach (var line in lines)
            {
                string l = line;
                if (l.StartsWith("### ")) sb.AppendLine($"<h3>{System.Web.HttpUtility.HtmlEncode(l.Substring(4))}</h3>");
                else if (l.StartsWith("## ")) sb.AppendLine($"<h2>{System.Web.HttpUtility.HtmlEncode(l.Substring(3))}</h2>");
                else if (l.StartsWith("# ")) sb.AppendLine($"<h1>{System.Web.HttpUtility.HtmlEncode(l.Substring(2))}</h1>");
                else if (Regex.IsMatch(l, @"^\s*</?p(?:\s+align\s*=\s*[""'][^""']*[""'])?\s*>\s*$", RegexOptions.IgnoreCase)
                    || Regex.IsMatch(l, "^\\s*<img\\b[^>]*>\\s*$", RegexOptions.IgnoreCase))
                    sb.AppendLine(l);
                else sb.AppendLine($"<p>{System.Web.HttpUtility.HtmlEncode(l)}</p>");
            }
            sb.AppendLine("</body></html>");
            return sb.ToString();
        }

        private void LoadAssets(GitHubReleaseDetail release)
        {
            AssetsCountText.Text = Translate.DistributionAssets;
            AssetList.ItemsSource = new[] { release };
        }

        private void DownloadAsset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is GitHubReleaseDetail asset)
            {
                _plugin.SelectedVersion = asset;
                _owner?.ExecuteDirectDownloadAsync(_plugin);
                Close();
            }
        }

        private void DownloadSourceZip_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedRelease != null)
            {
                _plugin.EnsureGitHubOwnerRepo();
                if (!string.IsNullOrEmpty(_plugin.Owner) && !string.IsNullOrEmpty(_plugin.Repo))
                {
                    var url = $"https://github.com/{_plugin.Owner}/{_plugin.Repo}/archive/refs/tags/{_selectedRelease.TagName}.zip";
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
                }
            }
        }

        private void OpenGitHub_Click(object sender, RoutedEventArgs e)
        {
            _plugin.EnsureGitHubOwnerRepo();
            string? url = _plugin.GitHubReleasesUrl ?? _plugin.GitHubUrl ?? _plugin.BestSiteUrl;
            if (!string.IsNullOrEmpty(url))
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
            }
        }

        private void Select_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedRelease != null)
            {
                _plugin.SelectedVersion = _selectedRelease;
                _owner?.ExecuteDirectDownloadAsync(_plugin);
            }
            Close();
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}