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
                        if (Application.Current?.Resources["AccentBrush"] is System.Windows.Media.Brush accent)
                            btn.Background = accent;
                        if (Application.Current?.Resources["AccentTextBrush"] is System.Windows.Media.Brush accentText)
                            btn.Foreground = accentText;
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
                    string rawBase = $"https://raw.githubusercontent.com/{_plugin.Owner}/{_plugin.Repo}/{release.TagName}/";
                    string html = GitHubMarkdownRenderer.Render(body, $"{_plugin.Owner}/{_plugin.Repo} {release.TagName}", rawBase, compact: true);
                    Dispatcher.Invoke(() => { if (ReleaseBrowser != null) ReleaseBrowser.NavigateToString(html); });
                }
            }
            catch { }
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