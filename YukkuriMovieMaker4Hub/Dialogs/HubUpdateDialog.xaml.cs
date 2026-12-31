using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;

namespace YukkuriMovieMaker4Hub
{
    public partial class HubUpdateDialog : Window
    {
        private static readonly HttpClient _http = new HttpClient();
        private const string REPO_OWNER = "HAIsanGames813";
        private const string REPO_NAME = "YukkuriMovieMaker4Hub";

        public string CurrentVersion { get; }
        public string LatestTag { get; }
        public string? DownloadUrl { get; }
        public string? FileName { get; }

        public bool DoNotShowAgain => DoNotShowAgainCheckBox.IsChecked == true;
        public bool ExecuteUpdate { get; private set; } = false;

        public HubUpdateDialog(string currentVersion, string latestTag, string? downloadUrl, string? fileName, bool canExecuteUpdate = true)
        {
            InitializeComponent();
            ThemeHelper.Sync(this);
            WebBrowserExternalLinkHelper.Attach(ReadmeBrowser);

            CurrentVersion = currentVersion;
            LatestTag = latestTag;
            DownloadUrl = downloadUrl;
            FileName = fileName;

            CurrentVersionText.Text = $"v{currentVersion}";
            LatestVersionText.Text = latestTag.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? latestTag : $"v{latestTag}";

            if (!canExecuteUpdate)
            {
                DialogTitleText.Text = Translate.DevelopmentBuildIsNewer;
                UpdateButton.Visibility = Visibility.Collapsed;
            }

            if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
            {
                _http.DefaultRequestHeaders.UserAgent.ParseAdd("YukkuriMovieMaker4Hub");
            }

            Loaded += async (s, e) => await LoadReadmeAsync();
        }

        private async Task LoadReadmeAsync()
        {
            string markdown = string.Empty;
            string baseBranch = "master";

            try
            {
                // ① raw.githubusercontent から README.md を取得
                string masterUrl = $"https://raw.githubusercontent.com/{REPO_OWNER}/{REPO_NAME}/master/README.md";
                using var res = await _http.GetAsync(masterUrl);
                if (res.IsSuccessStatusCode)
                {
                    markdown = await res.Content.ReadAsStringAsync();
                    baseBranch = "master";
                }
                else
                {
                    string mainUrl = $"https://raw.githubusercontent.com/{REPO_OWNER}/{REPO_NAME}/main/README.md";
                    using var res2 = await _http.GetAsync(mainUrl);
                    if (res2.IsSuccessStatusCode)
                    {
                        markdown = await res2.Content.ReadAsStringAsync();
                        baseBranch = "main";
                    }
                }
            }
            catch { }

            if (string.IsNullOrWhiteSpace(markdown))
            {
                markdown = $"# YukkuriMovieMaker4Hub\n\n{Translate.HubReadmeFetchFailed}";
            }

            string rawBase = $"https://raw.githubusercontent.com/{REPO_OWNER}/{REPO_NAME}/{baseBranch}/";
            string html = ConvertMarkdownToHtml(markdown, rawBase, LatestTag);

            StatusText.Visibility = Visibility.Collapsed;
            ReadmeBrowser.NavigateToString(html);
        }

        private string ConvertMarkdownToHtml(string markdown, string rawBase, string title)
        {
            return GitHubMarkdownRenderer.Render(markdown, title, rawBase);
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }

        private void Update_Click(object sender, RoutedEventArgs e)
        {
            ExecuteUpdate = true;
            DialogResult = true;
        }
    }
}
