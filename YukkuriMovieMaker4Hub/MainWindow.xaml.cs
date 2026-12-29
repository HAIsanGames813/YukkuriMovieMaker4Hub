using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace YukkuriMovieMaker4Hub
{
    public partial class MainWindow : Window, INotifyPropertyChanged
    {
        private string _latestOnlineVersion = string.Empty;
        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        private SettingsManager _settingsManager = new SettingsManager();
        private AppSettings _currentSettings = new AppSettings();
        private HttpClient _http = new HttpClient();
        // APIへの同時リクエスト数を制限するセマフォ（サーバー負荷・レート制限対策）
        private readonly SemaphoreSlim _apiSemaphore = new SemaphoreSlim(4, 4);
        public ObservableCollection<InstanceInfo> Instances { get; set; } = new ObservableCollection<InstanceInfo>();
        public ObservableCollection<LocalPluginInfo> LocalPlugins { get; set; } = new ObservableCollection<LocalPluginInfo>();
        public ObservableCollection<PluginCatalogItem> OnlinePlugins { get; set; } = new ObservableCollection<PluginCatalogItem>();
        public ObservableCollection<List<PluginCatalogItem>> PortalCardRows { get; } = new ObservableCollection<List<PluginCatalogItem>>();
        private List<PluginCatalogItem> _filteredOnlinePlugins = new List<PluginCatalogItem>();
        private int _portalColumnCount = 2;
        private System.Windows.Threading.DispatcherTimer? _portalSearchDebounceTimer;
        public ObservableCollection<string> ProjectDirectories { get; set; } = new ObservableCollection<string>();
        private List<ProjectFileItem> _allProjects = new List<ProjectFileItem>();
        public ObservableCollection<ProjectFileItem> FilteredProjects { get; set; } = new ObservableCollection<ProjectFileItem>();
        private string _projectSearchText = string.Empty;

        private bool _hasAnyUpdate;
        public bool HasAnyUpdate
        {
            get => _hasAnyUpdate;
            set { _hasAnyUpdate = value; OnPropertyChanged(nameof(HasAnyUpdate)); }
        }

        private bool _hasAnyNew;
        public bool HasAnyNew
        {
            get => _hasAnyNew;
            set { _hasAnyNew = value; OnPropertyChanged(nameof(HasAnyNew)); }
        }

        public bool IsViewTile
        {
            get => _currentSettings.IsViewTile;
            set { _currentSettings.IsViewTile = value; SaveAll(); OnPropertyChanged(nameof(IsViewTile)); }
        }

        // ソート順保存用
        private string _lastPluginSortField = "DisplayName";
        private ListSortDirection _lastPluginSortDirection = ListSortDirection.Ascending;

        public bool ShowBackup
        {
            get => _showBackup;
            set
            {
                _showBackup = value;
                RefreshRecentProjects(); // ← ApplyProjectFilterではなくRefreshRecentProjectsを呼ぶ
                OnPropertyChanged(nameof(ShowBackup));
            }
        }
        // バックアップフィルタ用
        private bool _showBackup = false;
        public string ProjectSearchText { get => _projectSearchText; set { _projectSearchText = value; ApplyProjectFilter(); OnPropertyChanged(nameof(ProjectSearchText)); } }
        private bool _showYmmp = true;
        public bool ShowYmmp { get => _showYmmp; set { _showYmmp = value; ApplyProjectFilter(); OnPropertyChanged(nameof(ShowYmmp)); } }
        private bool _showYmmpx = true;
        public bool ShowYmmpx { get => _showYmmpx; set { _showYmmpx = value; ApplyProjectFilter(); OnPropertyChanged(nameof(ShowYmmpx)); } }
        private bool _showYmmx = true;
        public bool ShowYmmx { get => _showYmmx; set { _showYmmx = value; ApplyProjectFilter(); OnPropertyChanged(nameof(ShowYmmx)); } }
        private List<FontItem> _allFonts = new List<FontItem>();

        private string _localPluginSearchText = string.Empty;
        public string LocalPluginSearchText
        {
            get => _localPluginSearchText;
            set { _localPluginSearchText = value; ApplyLocalPluginFilter(); OnPropertyChanged(nameof(LocalPluginSearchText)); }
        }

        private string _onlinePluginSearchText = string.Empty;
        public string OnlinePluginSearchText
        {
            get => _onlinePluginSearchText;
            set
            {
                if (_onlinePluginSearchText == value) return;
                _onlinePluginSearchText = value;
                OnPropertyChanged(nameof(OnlinePluginSearchText));
                SchedulePortalSearchFilter();
            }
        }

        private void SchedulePortalSearchFilter()
        {
            if (_portalSearchDebounceTimer == null)
            {
                _portalSearchDebounceTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(150)
                };
                _portalSearchDebounceTimer.Tick += (s, e) =>
                {
                    _portalSearchDebounceTimer.Stop();
                    ApplyOnlinePluginFilter(resetPage: true);
                };
            }
            _portalSearchDebounceTimer.Stop();
            _portalSearchDebounceTimer.Start();
        }

        private string _selectedPluginType = Translate.All;
        public string SelectedPluginType
        {
            get => _selectedPluginType;
            set { _selectedPluginType = value; OnPropertyChanged(nameof(SelectedPluginType)); ApplyOnlinePluginFilter(resetPage: true); }
        }


        private ObservableCollection<FontItem> _filteredFonts = new ObservableCollection<FontItem>();
        public ObservableCollection<FontItem> FilteredFonts
        {
            get => _filteredFonts;
            set { _filteredFonts = value; OnPropertyChanged(nameof(FilteredFonts)); }
        }

        public ObservableCollection<PluginTypeFilterItem> PluginTypeFilters { get; } = new ObservableCollection<PluginTypeFilterItem>();

        private static IEnumerable<string> SplitPluginTypes(string? rawType)
        {
            if (string.IsNullOrWhiteSpace(rawType))
                return new[] { "その他" };

            var parts = rawType
                .Split(new[] { ',', '、' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim())
                .Where(t => !string.IsNullOrEmpty(t))
                .ToList();

            return parts.Count > 0 ? parts : new[] { "その他" };
        }

        private void AddPluginTypeFilterItem(string internalName, bool isSelected = true)
        {
            if (PluginTypeFilters.Any(f => string.Equals(f.InternalName, internalName, StringComparison.OrdinalIgnoreCase)))
                return;

            var item = new PluginTypeFilterItem { InternalName = internalName, IsSelected = isSelected };
            item.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(PluginTypeFilterItem.IsSelected))
                    ApplyOnlinePluginFilter(resetPage: true);
            };
            PluginTypeFilters.Add(item);
        }

        private void InitializePluginFilters()
        {
            var types = new[] { "映像エフェクト", "音声エフェクト", "音声合成", "動画出力", "動画読み込み", "音声読み込み", "画像読み込み", "場面切り替え", "図形", "立ち絵", "ツール", "テキスト補完", "模様", "文字起こし", "波形", "その他", "配布終了" };
            foreach (var t in types)
            {
                AddPluginTypeFilterItem(t, true);
            }
        }
        public ObservableCollection<LanguageInfo> Languages { get; } = new ObservableCollection<LanguageInfo>
        {
            new LanguageInfo { Name = Translate.LanguageJapanese, Code = "ja-JP" },
            new LanguageInfo { Name = Translate.LanguageEnglish, Code = "en-US" },
            new LanguageInfo { Name = Translate.LanguageSimplifiedChinese, Code = "zh-CN" },
            new LanguageInfo { Name = Translate.LanguageTraditionalChinese, Code = "zh-TW" },
            new LanguageInfo { Name = Translate.LanguageKorean, Code = "ko-KR" },
            new LanguageInfo { Name = Translate.LanguageSpanish, Code = "es-ES" },
            new LanguageInfo { Name = Translate.LanguageArabic, Code = "ar-SA" },
            new LanguageInfo { Name = Translate.LanguageIndonesian, Code = "id-ID" }
        };

        private LanguageInfo _selectedLanguage;
        public LanguageInfo SelectedLanguage
        {
            get => _selectedLanguage;
            set
            {
                if (_selectedLanguage != value)
                {
                    _selectedLanguage = value;
                    OnPropertyChanged(nameof(SelectedLanguage));

                    if (value != null && _currentSettings != null)
                    {
                        _currentSettings.LanguageCode = value.Code;
                        _settingsManager.Save(_currentSettings);
                        InitializeFonts();
                    }
                }
            }
        }

        private List<LocalPluginInfo> _allLocalPlugins = new List<LocalPluginInfo>();
        private List<PluginCatalogItem> _allOnlinePlugins = new List<PluginCatalogItem>();
        private string _fontSearchText = string.Empty;
        public string FontSearchText { get => _fontSearchText; set { _fontSearchText = value; ApplyFontFilter(); OnPropertyChanged(nameof(FontSearchText)); } }
        public Array ThemeModes => Enum.GetValues(typeof(AppTheme));
        private readonly InstanceInfo _dummyInstance = new InstanceInfo { Name = Translate.SelectInstance, ExePath = string.Empty };

        public string HubTitle => $"YukkuriMovieMaker4Hub  v{HubVersion}";

        private InstanceInfo? _selectedInstance;
        public InstanceInfo SelectedInstance
        {
            get => _selectedInstance ?? _dummyInstance;
            set
            {
                _selectedInstance = value;
                OnPropertyChanged(nameof(SelectedInstance));
                _currentSettings.LastSelectedInstanceId = value?.Id;
                _settingsManager.Save(_currentSettings);
                RefreshLocalPlugins(); // ソート順はRefreshLocalPlugins→ApplyLocalPluginFilter内で復元される
            }
        }
        private PluginCatalogItem? _selectedOnlinePlugin;
        public PluginCatalogItem? SelectedOnlinePlugin
        {
            get => _selectedOnlinePlugin;
            set
            {
                _selectedOnlinePlugin = value;
                OnPropertyChanged(nameof(SelectedOnlinePlugin));
                if (value != null && !value.AllReleasesLoaded)
                    _ = EnsureReleaseDetailsLoadedAsync(value);
            }
        }
        public FontItem? SelectedFontItem
        {
            get => FilteredFonts.FirstOrDefault(f => f.InternalName == _currentSettings.FontFamily)
                ?? _allFonts.FirstOrDefault(f => f.InternalName == _currentSettings.FontFamily);
            set { if (value != null) { _currentSettings.FontFamily = value.InternalName; ApplyTheme(); SaveAll(); OnPropertyChanged(nameof(SelectedFontItem)); } }
        }

        private void ResetFont_Click(object sender, RoutedEventArgs e)
        {
            _currentSettings.FontFamily = "Yu Gothic UI, Segoe UI, sans-serif";
            ApplyTheme();
            SaveAll();
            OnPropertyChanged(nameof(SelectedFontItem));
        }
        private bool _isEditingUiScale;
        private bool _uiScaleDirtyDuringEdit;

        public double UiScale
        {
            get => _currentSettings.UiScale <= 0 ? 1.0 : _currentSettings.UiScale;
            set
            {
                double clamped = Math.Clamp(Math.Round(value, 2), 0.5, 2.5);
                if (Math.Abs(_currentSettings.UiScale - clamped) > 0.001)
                {
                    _currentSettings.UiScale = clamped;
                    OnPropertyChanged(nameof(UiScale));
                    OnPropertyChanged(nameof(UiScalePercent));
                    if (_isEditingUiScale)
                    {
                        _uiScaleDirtyDuringEdit = true;
                    }
                    else
                    {
                        SaveAll();
                    }
                }
            }
        }

        public double UiScalePercent
        {
            get => Math.Round(UiScale * 100);
            set
            {
                double clamped = Math.Clamp(Math.Round(value), 50, 250);
                UiScale = clamped / 100.0;
            }
        }

        private void ResetUiScale_Click(object sender, RoutedEventArgs e)
        {
            _isEditingUiScale = false;
            _uiScaleDirtyDuringEdit = false;
            UiScale = 1.0;
        }

        private void UiScaleSlider_BeginEdit(object? sender, EventArgs e)
        {
            _isEditingUiScale = true;
        }

        private void UiScaleSlider_EndEdit(object? sender, EventArgs e)
        {
            _isEditingUiScale = false;
            if (_uiScaleDirtyDuringEdit)
            {
                _uiScaleDirtyDuringEdit = false;
                SaveAll();
            }
        }

        // 既存の ItemSize を以下のように書き換えてください
        public double ItemSize
        {
            get => _currentSettings.ItemSize;
            set
            {
                if (_currentSettings.ItemSize != value)
                {
                    _currentSettings.ItemSize = value;
                    OnPropertyChanged(nameof(ItemSize));
                    SaveAll(); // ここでファイルに保存されます
                }
            }
        }
        public bool CloseOnLaunch
        {
            get => _currentSettings.CloseOnLaunch;
            set { _currentSettings.CloseOnLaunch = value; SaveAll(); OnPropertyChanged(nameof(CloseOnLaunch)); }
        }
        public bool HideExePath
        {
            get => _currentSettings.HideExePath;
            set { _currentSettings.HideExePath = value; SaveAll(); OnPropertyChanged(nameof(HideExePath)); }
        }
        public bool AutoOpenSiteOnBulkDownload
        {
            get => _currentSettings.AutoOpenSiteOnBulkDownload;
            set { _currentSettings.AutoOpenSiteOnBulkDownload = value; SaveAll(); OnPropertyChanged(nameof(AutoOpenSiteOnBulkDownload)); }
        }
        public bool KeepInstancePanelVisible
        {
            get => _currentSettings.KeepInstancePanelVisible;
            set
            {
                _currentSettings.KeepInstancePanelVisible = value;
                if (value) { ShowInstancePanel(); _instancePanelAutoHidden = false; }
                else UpdateResponsiveLayout(ActualWidth);
                UpdateToggleLanes();
                SaveAll();
                OnPropertyChanged(nameof(KeepInstancePanelVisible));
            }
        }
        public bool KeepPortalMenuVisible
        {
            get => _currentSettings.KeepPortalMenuVisible;
            set
            {
                _currentSettings.KeepPortalMenuVisible = value;
                if (value) { ShowPortalMenu(); _portalMenuAutoHidden = false; }
                else UpdateResponsiveLayout(ActualWidth);
                UpdatePortalMenuLayout();
                UpdateToggleLanes();
                SaveAll();
                OnPropertyChanged(nameof(KeepPortalMenuVisible));
            }
        }

        private bool _isCompactLayout;
        public bool IsCompactLayout
        {
            get => _isCompactLayout;
            private set
            {
                if (_isCompactLayout == value) return;
                _isCompactLayout = value;
                OnPropertyChanged(nameof(IsCompactLayout));
            }
        }

        private bool _isInstancePanelVisible = true;
        private bool _instancePanelAutoHidden;
        private double _lastLayoutWindowWidth;
        public bool IsInstancePanelVisible
        {
            get => _isInstancePanelVisible;
            private set
            {
                if (_isInstancePanelVisible == value) return;
                _isInstancePanelVisible = value;
                OnPropertyChanged(nameof(IsInstancePanelVisible));
            }
        }

        private bool _isPortalMenuVisible = true;
        private bool _portalMenuAutoHidden;
        public bool IsPortalMenuVisible
        {
            get => _isPortalMenuVisible;
            private set
            {
                if (_isPortalMenuVisible == value) return;
                _isPortalMenuVisible = value;
                OnPropertyChanged(nameof(IsPortalMenuVisible));
            }
        }

        private bool _isPortalTabSelected;
        public bool IsPortalTabSelected
        {
            get => _isPortalTabSelected;
            private set
            {
                if (_isPortalTabSelected == value) return;
                _isPortalTabSelected = value;
                OnPropertyChanged(nameof(IsPortalTabSelected));
            }
        }

        private string _lastSortField = "DisplayName";
        private ListSortDirection _lastSortDir = ListSortDirection.Ascending;
        private List<YmmUpdateItem> _ymmUpdates = new List<YmmUpdateItem>();

        private async Task CheckYmmUpdates()
        {
            try
            {
                // RSSを優先し、取得範囲外の版だけmanjubox.postsのMarkdownで補完する。
                var updates = await LoadYmmUpdatesFromRssAsync();
                Version? oldestLocalVersion = Instances
                    .Select(instance => Version.TryParse(instance.GetLocalVersion(), out var version) ? version : null)
                    .Where(version => version != null)
                    .Cast<Version>()
                    .OrderBy(version => version)
                    .FirstOrDefault();

                if (oldestLocalVersion != null)
                    updates.AddRange(await LoadMissingYmmReleaseNotesAsync(oldestLocalVersion, updates));

                _ymmUpdates = updates
                    .GroupBy(update => update.Version)
                    .Select(group => group.First())
                    .OrderByDescending(update => update.Version)
                    .ToList();
                if (_ymmUpdates.Count == 0) return;
                var latest = _ymmUpdates[0].Version;

                foreach (var instance in Instances)
                {
                    if (Version.TryParse(instance.GetLocalVersion(), out var localV))
                    {
                        instance.HasUpdate = latest > localV;
                    }
                }
            }
            catch { }
        }

        private async Task<List<YmmUpdateItem>> LoadYmmUpdatesFromRssAsync()
        {
            var updates = new List<YmmUpdateItem>();
            var xml = await _http.GetStringAsync("https://manjubox.net/rss.xml");
            var document = new System.Xml.XmlDocument();
            document.LoadXml(xml);
            var nodes = document.SelectNodes("//item");
            if (nodes == null) return updates;

            foreach (System.Xml.XmlNode node in nodes)
            {
                string title = node.SelectSingleNode("title")?.InnerText ?? string.Empty;
                string description = node.SelectSingleNode("description")?.InnerText ?? string.Empty;
                string fullContent = node.ChildNodes.Cast<System.Xml.XmlNode>()
                    .FirstOrDefault(child => child.LocalName == "encoded")?.InnerText ?? string.Empty;
                if (fullContent.Length > description.Length) description = fullContent;

                var match = Regex.Match(title, @"v(\d+\.\d+\.\d+\.\d+)");
                if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var version)) continue;

                updates.Add(new YmmUpdateItem
                {
                    Title = title,
                    Description = description,
                    ArticleUrl = node.SelectSingleNode("link")?.InnerText ?? string.Empty,
                    Version = version,
                });
            }
            return updates;
        }

        private async Task<List<YmmUpdateItem>> LoadMissingYmmReleaseNotesAsync(
            Version oldestLocalVersion,
            IReadOnlyCollection<YmmUpdateItem> rssUpdates)
        {
            const string repository = "manju-summoner/manjubox.posts";
            const string prefix = "ymm4/release/";
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"https://api.github.com/repos/{repository}/git/trees/master?recursive=1");
            request.Headers.UserAgent.ParseAdd("YukkuriMovieMaker4Hub");
            using var response = await _http.SendAsync(request);
            response.EnsureSuccessStatusCode();

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var existingVersions = rssUpdates.Where(update => update.Version != null)
                .Select(update => update.Version!)
                .ToHashSet();
            var paths = document.RootElement.GetProperty("tree").EnumerateArray()
                .Select(entry => entry.GetProperty("path").GetString() ?? string.Empty)
                .Where(path => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                .Select(path => new { Path = path, FileName = Path.GetFileNameWithoutExtension(path) })
                .Where(item => Version.TryParse(item.FileName.TrimStart('v', 'V'), out _))
                .Select(item => new { item.Path, Version = Version.Parse(item.FileName.TrimStart('v', 'V')) })
                .Where(item => item.Version > oldestLocalVersion && !existingVersions.Contains(item.Version))
                .ToList();

            using var semaphore = new SemaphoreSlim(8, 8);
            var tasks = paths.Select(async item =>
            {
                await semaphore.WaitAsync();
                try
                {
                    string rawUrl = $"https://raw.githubusercontent.com/{repository}/master/{item.Path}";
                    string markdown = await _http.GetStringAsync(rawUrl);
                    string title = Regex.Match(markdown, @"^\s*#\s+(.+)$", RegexOptions.Multiline).Groups[1].Value.Trim();
                    return new YmmUpdateItem
                    {
                        Title = string.IsNullOrEmpty(title) ? string.Format(Translate.Ymm4VersionTitle, item.Version) : title,
                        Description = markdown,
                        ArticleUrl = $"https://github.com/{repository}/blob/master/{item.Path}",
                        Version = item.Version,
                    };
                }
                catch { return null; }
                finally { semaphore.Release(); }
            });

            return (await Task.WhenAll(tasks)).Where(item => item != null).Cast<YmmUpdateItem>().ToList();
        }

        private void ShowUpdateInfo_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedInstance == null || !SelectedInstance.IsRealInstance) return;
            ShowUpdateInfoForInstance(SelectedInstance);
        }


        public MainWindow() : this(deferNetworkStartup: false)
        {
        }

        public MainWindow(bool deferNetworkStartup)
        {
            _currentSettings = _settingsManager.Load();

            string langCode = _currentSettings.LanguageCode ?? "ja-JP";
            var culture = new CultureInfo(langCode);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            System.Threading.Thread.CurrentThread.CurrentCulture = culture;
            System.Threading.Thread.CurrentThread.CurrentUICulture = culture;

            InitializeComponent();
            this.DataContext = this;
            RestoreWindowBounds();

            // インスタンスパネルの初期幅を復元
            if (InstancePanelColumn != null)
                InstancePanelColumn.Width = new GridLength(_currentSettings.InstancePanelWidth);

            _selectedLanguage = Languages.FirstOrDefault(l => l.Code == langCode) ?? Languages[0];
            OnPropertyChanged(nameof(SelectedLanguage));

            this.FlowDirection = (langCode == "ar-SA") ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

            _http.DefaultRequestHeaders.UserAgent.ParseAdd("YukkuriMovieMaker4Hub");
            InitializePluginFilters();
            InitializeFonts();
            foreach (var i in _currentSettings.Instances)
            {
                i.PropertyChanged += (s, e) => SaveAll();
                Instances.Add(i);
            }
            foreach (var p in _currentSettings.ProjectDirectories)
                ProjectDirectories.Add(p);
            SystemEvents.UserPreferenceChanged += (s, e) => { if (SelectedTheme == AppTheme.Windows) ApplyTheme(); };

            ApplyTheme();
            RestoreLastSelection();
            RefreshRecentProjects();
            if (!deferNetworkStartup)
            {
                StartBackgroundUpdateChecks();
                _ = LoadOnlinePlugins(forceRefresh: true);
            }

            // 起動中インスタンスのポーリングタイマー（2秒間隔）
            var runningTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            runningTimer.Tick += (s, e) => RefreshRunningStatus();
            runningTimer.Start();
        }

        public void StartBackgroundUpdateChecks()
        {
            _ = CheckYmmUpdates();
            _ = CheckForHubUpdateAsync();
        }
        public string HubVersionText => string.Format(Translate.HubCurrentVersion, HubVersion);

        private static readonly string HubVersion =
            System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "5.1.0";

        private enum HubVersionComparison
        {
            Unknown,
            Same,
            ReleaseIsNewer,
            CurrentBuildIsNewer,
        }

        private static HubVersionComparison CompareHubVersions(string latestTag, string currentVersion)
        {
            if (string.IsNullOrEmpty(latestTag)) return HubVersionComparison.Unknown;
            string v1Str = latestTag.TrimStart('v', 'V').Trim();
            string v2Str = currentVersion.TrimStart('v', 'V').Trim();

            // "4.2" のような2要素の場合に備えて補正
            static Version? ParseVer(string s)
            {
                if (Version.TryParse(s, out var v)) return v;
                var parts = s.Split('.');
                if (parts.Length == 1 && int.TryParse(parts[0], out int p0)) return new Version(p0, 0);
                if (parts.Length == 2 && int.TryParse(parts[0], out int m0) && int.TryParse(parts[1], out int m1)) return new Version(m0, m1);
                return null;
            }

            var ver1 = ParseVer(v1Str);
            var ver2 = ParseVer(v2Str);
            if (ver1 != null && ver2 != null)
            {
                if (ver1 == ver2) return HubVersionComparison.Same;
                return ver1 > ver2
                    ? HubVersionComparison.ReleaseIsNewer
                    : HubVersionComparison.CurrentBuildIsNewer;
            }
            return HubVersionComparison.Unknown;
        }

        private async Task CheckForHubUpdateAsync(bool isManual = false)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/HAIsanGames813/YukkuriMovieMaker4Hub/releases/latest");
                request.Headers.UserAgent.ParseAdd("YukkuriMovieMaker4Hub");

                var response = await _http.SendAsync(request);
                if (response.IsSuccessStatusCode)
                {
                    var json = await response.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(json);
                    var latestTag = doc.RootElement.GetProperty("tag_name").GetString() ?? string.Empty;

                    var versionComparison = CompareHubVersions(latestTag, HubVersion);
                    bool hasVersionDifference = versionComparison is HubVersionComparison.ReleaseIsNewer
                        or HubVersionComparison.CurrentBuildIsNewer;

                    if (hasVersionDifference)
                    {
                        if (!isManual && !string.IsNullOrEmpty(_currentSettings.IgnoreHubUpdateTag) &&
                            string.Equals(_currentSettings.IgnoreHubUpdateTag, latestTag, StringComparison.OrdinalIgnoreCase))
                        {
                            return;
                        }

                        bool canExecuteUpdate = versionComparison == HubVersionComparison.ReleaseIsNewer;
                        string? downloadUrl = null;
                        string? fileName = null;
                        if (canExecuteUpdate && doc.RootElement.TryGetProperty("assets", out var assets) && assets.GetArrayLength() > 0)
                        {
                            var asset = assets[0];
                            downloadUrl = asset.GetProperty("browser_download_url").GetString();
                            fileName = asset.GetProperty("name").GetString();
                        }

                        var dlg = new HubUpdateDialog(HubVersion, latestTag, downloadUrl, fileName, canExecuteUpdate) { Owner = this };
                        dlg.ShowDialog();

                        if (dlg.DoNotShowAgain)
                        {
                            _currentSettings.IgnoreHubUpdateTag = latestTag;
                            SaveAll();
                        }

                        if (dlg.ExecuteUpdate && !string.IsNullOrEmpty(downloadUrl) && !string.IsNullOrEmpty(fileName))
                        {
                            await DownloadAndExecuteUpdateAsync(downloadUrl, fileName);
                        }
                    }
                    else if (isManual)
                    {
                        ThemedMessageBox.Show(string.Format(Translate.HubAlreadyLatest, HubVersion), Translate.UpdateCheckTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
                else if (isManual)
                {
                    ThemedMessageBox.Show(Translate.LatestInfoFetchFailed, Translate.ErrorTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                if (isManual)
                {
                    ThemedMessageBox.Show(string.Format(Translate.HubUpdateCheckFailed.Replace("\\n", "\n"), ex.Message), Translate.ErrorTitle, MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private async void CheckHubUpdate_Click(object sender, RoutedEventArgs e)
        {
            await CheckForHubUpdateAsync(isManual: true);
        }

        private async void ExecuteHubUpdate_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/HAIsanGames813/YukkuriMovieMaker4Hub/releases/latest");
                request.Headers.UserAgent.ParseAdd("YukkuriMovieMaker4Hub");

                var response = await _http.SendAsync(request);
                if (response.IsSuccessStatusCode)
                {
                    var json = await response.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(json);
                    var latestTag = doc.RootElement.GetProperty("tag_name").GetString() ?? string.Empty;

                    if (doc.RootElement.TryGetProperty("assets", out var assets) && assets.GetArrayLength() > 0)
                    {
                        var asset = assets[0];
                        var downloadUrl = asset.GetProperty("browser_download_url").GetString();
                        var fileName = asset.GetProperty("name").GetString();

                        if (!string.IsNullOrEmpty(downloadUrl) && !string.IsNullOrEmpty(fileName))
                        {
                            var r = ThemedMessageBox.Show(string.Format(Translate.HubUpdateExecuteConfirm, latestTag), Translate.HubUpdateExecuteTitle, MessageBoxButton.YesNo, MessageBoxImage.Question);
                            if (r == MessageBoxResult.Yes)
                            {
                                await DownloadAndExecuteUpdateAsync(downloadUrl, fileName);
                            }
                            return;
                        }
                    }
                }
                ThemedMessageBox.Show(Translate.NoDownloadAsset, Translate.ErrorTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                ThemedMessageBox.Show(string.Format(Translate.HubUpdateExecutionFailed.Replace("\\n", "\n"), ex.Message), Translate.ErrorTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async Task DownloadAndExecuteUpdateAsync(string url, string fileName)
        {
            try
            {
                string tempDir = Path.Combine(Path.GetTempPath(), "YMM4HubUpdate");
                if (!Directory.Exists(tempDir)) Directory.CreateDirectory(tempDir);
                string savePath = Path.Combine(tempDir, fileName);

                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.UserAgent.ParseAdd("YukkuriMovieMaker4Hub");
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();

                using (var contentStream = await response.Content.ReadAsStreamAsync())
                using (var fileStream = File.Create(savePath))
                {
                    await contentStream.CopyToAsync(fileStream);
                }

                var psi = new ProcessStartInfo
                {
                    FileName = savePath,
                    UseShellExecute = true
                };
                Process.Start(psi);
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                ThemedMessageBox.Show($"{Translate.DownloadError}\r\n{ex.Message}", Translate.ErrorTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void RestoreLastSelection()
        {
            if (Instances.Count == 0) return;
            var lastId = _currentSettings.LastSelectedInstanceId;
            var target = Instances.FirstOrDefault(i => i.Id == lastId) ?? Instances[0];
            SelectedInstance = target;
        }
        private void InitializeFonts()
        {
            var currentLang = XmlLanguage.GetLanguage(_currentSettings.LanguageCode ?? "ja-JP");
            var enLang = XmlLanguage.GetLanguage("en-US");

            _allFonts.Clear();
            foreach (var ff in Fonts.SystemFontFamilies)
            {
                if (!ff.FamilyNames.TryGetValue(currentLang, out string name))
                {
                    if (!ff.FamilyNames.TryGetValue(enLang, out name))
                    {
                        name = ff.Source;
                    }
                }

                _allFonts.Add(new FontItem { DisplayName = name, InternalName = ff.Source, Family = ff });
            }
            _allFonts = _allFonts.OrderBy(f => f.DisplayName).ToList();
            ApplyFontFilter();
        }

        private void ApplyFontFilter()
        {
            var filtered = _allFonts.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(FontSearchText)) filtered = filtered.Where(f => f.DisplayName.IndexOf(FontSearchText, StringComparison.OrdinalIgnoreCase) >= 0);
            FilteredFonts.Clear();
            foreach (var f in filtered) FilteredFonts.Add(f);
            OnPropertyChanged(nameof(SelectedFontItem));
        }
        public AppTheme SelectedTheme
        {
            get => _currentSettings.Theme;
            set
            {
                if (_currentSettings.Theme != value)
                {
                    _currentSettings.Theme = value;
                    if (value == AppTheme.Ymm4 && string.IsNullOrEmpty(_currentSettings.LinkedThemeInstanceId))
                    {
                        var fallback = Instances.FirstOrDefault(i => i.Id == _selectedInstance?.Id) ?? Instances.FirstOrDefault();
                        _currentSettings.LinkedThemeInstanceId = fallback?.Id;
                    }
                    OnPropertyChanged(nameof(SelectedTheme));
                    OnPropertyChanged(nameof(IsYmm4ThemeSelected));
                    OnPropertyChanged(nameof(LinkedThemeInstance));
                    ApplyTheme();
                    SaveAll();
                }
            }
        }

        public bool IsYmm4ThemeSelected => _currentSettings.Theme == AppTheme.Ymm4;

        public InstanceInfo? LinkedThemeInstance
        {
            get
            {
                if (!string.IsNullOrEmpty(_currentSettings.LinkedThemeInstanceId))
                {
                    var matched = Instances.FirstOrDefault(i => i.Id == _currentSettings.LinkedThemeInstanceId);
                    if (matched != null) return matched;
                }
                return Instances.FirstOrDefault(i => i.Id == _selectedInstance?.Id) ?? Instances.FirstOrDefault();
            }
            set
            {
                var newId = value?.Id;
                if (_currentSettings.LinkedThemeInstanceId != newId)
                {
                    _currentSettings.LinkedThemeInstanceId = newId;
                    OnPropertyChanged(nameof(LinkedThemeInstance));
                    if (SelectedTheme == AppTheme.Ymm4)
                    {
                        ApplyTheme();
                    }
                    SaveAll();
                }
            }
        }

        private void ApplyTheme()
        {
            try
            {
                ThemeHelper.ApplyAppTheme(SelectedTheme, _currentSettings.FontFamily, LinkedThemeInstance);
                if (Application.Current?.Resources["AppFont"] is FontFamily font)
                    this.FontFamily = font;
                ThemeHelper.ApplyTitleBarTheme(this, ThemeHelper.IsCurrentDarkTheme);
            }
            catch { }
        }

        // 各インスタンスの起動状態を更新する
        private void RefreshRunningStatus()
        {
            foreach (var instance in Instances)
            {
                if (string.IsNullOrEmpty(instance.ExePath)) { instance.IsRunning = false; continue; }
                string procName = Path.GetFileNameWithoutExtension(instance.ExePath);
                instance.IsRunning = Process.GetProcessesByName(procName)
                    .Any(p =>
                    {
                        try { return string.Equals(p.MainModule?.FileName, instance.ExePath, StringComparison.OrdinalIgnoreCase); }
                        catch { return false; }
                    });
            }
        }

        // インスタンスパネル幅グリッパー：ドラッグ完了時に保存
        private void InstancePanelSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        {
            if (InstancePanelColumn != null)
            {
                _currentSettings.InstancePanelWidth = InstancePanelColumn.ActualWidth;
                SaveAll();
            }
        }

        private void ToggleInstancePanel_Click(object sender, RoutedEventArgs e)
        {
            if (IsInstancePanelVisible)
            {
                HideInstancePanel();
                _instancePanelAutoHidden = false;
                SaveAll();
                return;
            }

            ShowInstancePanel();
            _instancePanelAutoHidden = false;
        }

        private void TogglePortalMenu_Click(object sender, RoutedEventArgs e)
        {
            if (IsPortalMenuVisible)
            {
                HidePortalMenu();
                _portalMenuAutoHidden = false;
                return;
            }

            ShowPortalMenu();
            _portalMenuAutoHidden = false;
        }

        private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            IsCompactLayout = e.NewSize.Width < 900;
            UpdateResponsiveLayout(e.NewSize.Width);
        }

        private void UpdateResponsiveLayout(double windowWidth)
        {
            const double compactWidth = 900;

            if (windowWidth < compactWidth)
            {
                if (!KeepInstancePanelVisible && IsInstancePanelVisible)
                {
                    HideInstancePanel();
                    _instancePanelAutoHidden = true;
                }
                if (!KeepPortalMenuVisible && IsPortalMenuVisible)
                {
                    HidePortalMenu();
                    _portalMenuAutoHidden = true;
                }
                _lastLayoutWindowWidth = windowWidth;
                return;
            }

            if (_instancePanelAutoHidden)
            {
                ShowInstancePanel();
                _instancePanelAutoHidden = false;
            }
            if (_portalMenuAutoHidden)
            {
                ShowPortalMenu();
                _portalMenuAutoHidden = false;
            }

            if (IsInstancePanelVisible)
                AdjustInstancePanelForWindowWidth(windowWidth);

            _lastLayoutWindowWidth = windowWidth;
        }

        private void AdjustInstancePanelForWindowWidth(double windowWidth)
        {
            // コンパクトから復帰した直後は差分を無視し、ユーザーが決めた幅を保つ。
            if (_lastLayoutWindowWidth < 900)
                return;

            double delta = windowWidth - _lastLayoutWindowWidth;
            if (Math.Abs(delta) < 0.5)
                return;

            const double minWidth = 150;
            const double maxWidth = 400;
            double current = InstancePanelColumn.ActualWidth;
            if (current <= 0)
                current = InstancePanelColumn.Width.IsAbsolute
                    ? InstancePanelColumn.Width.Value
                    : _currentSettings.InstancePanelWidth;

            // 増減分はインスタンス一覧に先に割り当て、メインエリア幅を維持する。
            double desired = Math.Clamp(current + delta, minWidth, maxWidth);
            InstancePanelColumn.Width = new GridLength(desired);
            _currentSettings.InstancePanelWidth = desired;
        }

        private void HideInstancePanel()
        {
            _currentSettings.InstancePanelWidth = Math.Clamp(InstancePanelColumn.ActualWidth, 150, 400);
            InstancePanel.Visibility = Visibility.Collapsed;
            InstancePanelColumn.MinWidth = 0;
            InstancePanelColumn.Width = new GridLength(0);
            InstancePanelSplitter.Width = 0;
            IsInstancePanelVisible = false;
        }

        private void ShowInstancePanel()
        {
            InstancePanelColumn.MinWidth = 150;
            InstancePanelColumn.Width = new GridLength(Math.Clamp(_currentSettings.InstancePanelWidth, 150, 400));
            InstancePanelSplitter.Width = 4;
            InstancePanel.Visibility = Visibility.Visible;
            IsInstancePanelVisible = true;
        }

        private void HidePortalMenu()
        {
            PortalMenuPanel.Visibility = Visibility.Collapsed;
            UpdatePortalMenuLayout();
            IsPortalMenuVisible = false;
        }

        private void ShowPortalMenu()
        {
            PortalMenuPanel.Visibility = Visibility.Visible;
            UpdatePortalMenuLayout();
            IsPortalMenuVisible = true;
        }

        private void UpdatePortalMenuLayout()
        {
            if (KeepPortalMenuVisible)
            {
                // 固定時は通常のサイドバーとして一覧領域を確保する。
                PortalToggleColumn.Width = new GridLength(0);
                PortalMenuColumn.Width = new GridLength(230);
                Grid.SetColumn(PortalMenuPanel, 1);
                Grid.SetColumnSpan(PortalMenuPanel, 1);
                PortalMenuPanel.Width = double.NaN;
                PortalMenuPanel.HorizontalAlignment = HorizontalAlignment.Stretch;
                PortalMenuPanel.Margin = new Thickness(0);
            }
            else
            {
                // 非固定時は操作レーンだけを確保し、メニューは一覧の上に重ねる。
                PortalToggleColumn.Width = new GridLength(36);
                PortalMenuColumn.Width = new GridLength(0);
                Grid.SetColumn(PortalMenuPanel, 0);
                Grid.SetColumnSpan(PortalMenuPanel, 3);
                PortalMenuPanel.Width = 230;
                PortalMenuPanel.HorizontalAlignment = HorizontalAlignment.Left;
                PortalMenuPanel.Margin = new Thickness(36, 0, 0, 0);
            }
        }

        private void UpdateToggleLanes()
        {
            // インスタンス一覧を固定する場合、メイン側の操作は不要。
            // ポータルが非固定なら、そのタブ内の専用レーンを使う。
            MainToggleColumn.Width = KeepInstancePanelVisible
                ? new GridLength(0)
                : new GridLength(36);
        }

        private void SaveAll()
        {
            try
            {
                _currentSettings.Instances = Instances.ToList();
                _currentSettings.ProjectDirectories = ProjectDirectories.ToList();
                _settingsManager.Save(_currentSettings);
            }
            catch (UnauthorizedAccessException)
            {
                ThemedMessageBox.Show(
                    Translate.AccessDenied + " " + Translate.AdminPrivilegeRequired,
                    "Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            catch (Exception ex)
            {
                ThemedMessageBox.Show($"Save Error: {ex.Message}");
            }
        }

        // --- インスタンスリスト ドラッグ&ドロップ並び替え ---
        private Point _instanceDragStart;
        private InstanceInfo? _instanceDragItem;
        private bool _instanceDragging = false;

        private void InstanceList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _instanceDragStart = e.GetPosition(null);
            _instanceDragItem = null;
            _instanceDragging = false;

            // クリックされた ListBoxItem の DataContext を取得
            var element = e.OriginalSource as DependencyObject;
            while (element != null && !(element is ListBoxItem))
                element = System.Windows.Media.VisualTreeHelper.GetParent(element);
            if (element is ListBoxItem item && item.DataContext is InstanceInfo info)
                _instanceDragItem = info;
        }

        private void InstanceList_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _instanceDragItem == null || _instanceDragging)
                return;

            var pos = e.GetPosition(null);
            var diff = pos - _instanceDragStart;
            // 長押し判定の代わりに最小ドラッグ距離で開始（SystemParameters 準拠）
            if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;

            _instanceDragging = true;
            DragDrop.DoDragDrop(InstanceListBox, _instanceDragItem, DragDropEffects.Move);
            _instanceDragging = false;
            _instanceDragItem = null;
        }

        private void InstanceList_Drop(object sender, DragEventArgs e)
        {
            if (_instanceDragItem == null) return;

            // ドロップ先の ListBoxItem を特定
            var element = e.OriginalSource as DependencyObject;
            while (element != null && !(element is ListBoxItem))
                element = System.Windows.Media.VisualTreeHelper.GetParent(element);

            InstanceInfo? target = null;
            if (element is ListBoxItem dropItem && dropItem.DataContext is InstanceInfo ti)
                target = ti;

            if (target == null || target == _instanceDragItem) return;

            int fromIndex = Instances.IndexOf(_instanceDragItem);
            int toIndex = Instances.IndexOf(target);
            if (fromIndex < 0 || toIndex < 0) return;

            Instances.Move(fromIndex, toIndex);
            InstanceListBox.SelectedItem = _instanceDragItem;
            SaveAll();
        }


        private void AddInstance_Click(object sender, RoutedEventArgs e)
        {
            var setupDialog = new InstanceSetupDialog { Owner = this };
            if (setupDialog.ShowDialog() != true || string.IsNullOrEmpty(setupDialog.ResultExePath))
                return;

            try
            {
                var newInstance = new InstanceInfo
                {
                    Name = setupDialog.InstanceName,
                    ExePath = setupDialog.ResultExePath,
                };
                setupDialog.CopyIconSettingsTo(newInstance);
                newInstance.PropertyChanged += (s, ev) => SaveAll();
                Instances.Add(newInstance);
                SelectedInstance = newInstance;
                SaveAll();

                // 設定ファイルのコピー
                if (setupDialog.InheritedSettingFiles.Count > 0)
                    CopyInheritedSettings(setupDialog.InheritedSettingFiles, newInstance);
            }
            catch (Exception ex)
            {
                ThemedMessageBox.Show(string.Format(Translate.AddInstanceFailed, ex.Message));
            }
        }

        private void DeleteInstance_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedInstance != null && !string.IsNullOrEmpty(SelectedInstance.ExePath))
            {
                var result = ThemedMessageBox.Show(
                    string.Format(Translate.DeleteInstanceConfirm.Replace("\\n", "\n"), SelectedInstance.Name),
                    Translate.DeleteInstanceTitle,
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (result != MessageBoxResult.Yes) return;

                _currentSettings.Instances.Remove(SelectedInstance);
                Instances.Remove(SelectedInstance);
                _settingsManager.Save(_currentSettings);
                SelectedInstance = Instances.Count > 0 ? Instances[0] : _dummyInstance;
            }
        }

        private void MoveInstanceUp_Click(object sender, RoutedEventArgs e) => MoveSelectedInstance(-1);
        private void MoveInstanceDown_Click(object sender, RoutedEventArgs e) => MoveSelectedInstance(1);

        private void MoveSelectedInstance(int offset)
        {
            if (SelectedInstance == null || string.IsNullOrEmpty(SelectedInstance.ExePath)) return;
            int currentIndex = Instances.IndexOf(SelectedInstance);
            int targetIndex = currentIndex + offset;
            if (currentIndex < 0 || targetIndex < 0 || targetIndex >= Instances.Count) return;

            Instances.Move(currentIndex, targetIndex);
            InstanceListBox.SelectedItem = SelectedInstance;
            SaveAll();
        }

        private async void TabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.Source is TabControl tc && tc.SelectedItem is TabItem ti && ti.Header != null)
            {
                string header = ti.Header.ToString() ?? "";
                IsPortalTabSelected = header == Translate.TabPluginPortal || header == Translate.PluginPortal;
                if (IsPortalTabSelected) await LoadOnlinePlugins();
                if (header == Translate.Overview)
                {
                    RefreshRecentProjects();
                    _ = CheckYmmUpdates();
                }
            }
        }

        private bool _isPortalLoading = false;
        private bool _portalDataLoaded = false;
        private CancellationTokenSource? _portalDetailCts;

        public Task LoadAllPortalDataOnStartupAsync(Action<string, double?>? reportStatus, CancellationToken cancellationToken)
        {
            return LoadOnlinePluginsCoreAsync(
                forceRefresh: true,
                waitForMissingDetails: true,
                retryUntilSuccess: true,
                reportStatus: reportStatus,
                cancellationToken: cancellationToken);
        }

        private Task LoadOnlinePlugins(bool forceRefresh = false)
        {
            return LoadOnlinePluginsCoreAsync(
                forceRefresh: forceRefresh,
                waitForMissingDetails: false,
                retryUntilSuccess: false,
                reportStatus: null,
                cancellationToken: CancellationToken.None);
        }

        private async Task LoadOnlinePluginsCoreAsync(
            bool forceRefresh,
            bool waitForMissingDetails,
            bool retryUntilSuccess,
            Action<string, double?>? reportStatus,
            CancellationToken cancellationToken)
        {
            // フィルターで OnlinePlugins が 0 件になっていても、取得済みキャッシュがあれば再取得しない
            if (!forceRefresh && (_portalDataLoaded || _allOnlinePlugins.Count > 0)) return;
            if (_isPortalLoading) return;
            _isPortalLoading = true;
            PortalIsLoading = true;

            // 前回のバックグラウンド詳細取得が残っていればキャンセルする
            _portalDetailCts?.Cancel();
            _portalDetailCts?.Dispose();
            var detailCts = cancellationToken.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                : new CancellationTokenSource();
            _portalDetailCts = detailCts;

            // 強制リフレッシュ時は即座にクリアして「更新中」を見せる
            if (forceRefresh)
            {
                _portalDataLoaded = false;
                OnlinePlugins.Clear();
                _filteredOnlinePlugins.Clear();
                PortalCardRows.Clear();
                _allOnlinePlugins = new List<PluginCatalogItem>();
            }

            try
            {
                string yml;
                int coreAttempt = 0;
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    reportStatus?.Invoke(Translate.FetchingPluginInfo, null);
                    try
                    {
                        yml = await _http.GetStringAsync("https://manjubox.net/ymm4plugins.yml", cancellationToken);
                        break;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        if (!retryUntilSuccess) throw;
                        coreAttempt++;
                        int delaySec = Math.Min(5, 2 * coreAttempt);
                        await Task.Delay(delaySec * 1000, cancellationToken);
                    }
                }

                var catalog = ParseYmm4PluginsYaml(yml);

                // 全YAMLプラグインのGitHub Owner/Repoを抽出し、O(1)突合用辞書を作成
                var repoMap = new Dictionary<string, PluginCatalogItem>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in catalog)
                {
                    p.EnsureGitHubOwnerRepo();
                    if (!string.IsNullOrEmpty(p.Owner) && !string.IsNullOrEmpty(p.Repo))
                    {
                        var key = $"{p.Owner}/{p.Repo}";
                        if (!repoMap.ContainsKey(key))
                            repoMap[key] = p;
                    }
                }

                // GitHub連携・未掲載プラグイン一覧API取得 (manjubox.net/api/ymm4plugins/github/list)
                var matchedRepos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    string ghListJson;
                    int ghAttempt = 0;
                    while (true)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            ghListJson = await _http.GetStringAsync("https://manjubox.net/api/ymm4plugins/github/list", cancellationToken);
                            break;
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch
                        {
                            if (!retryUntilSuccess) throw;
                            ghAttempt++;
                            int delaySec = Math.Min(5, 2 * ghAttempt);
                            await Task.Delay(delaySec * 1000, cancellationToken);
                        }
                    }
                    using var doc = JsonDocument.Parse(ghListJson);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in doc.RootElement.EnumerateArray())
                        {
                            // "user" または "owner"
                            string owner = "";
                            if (item.TryGetProperty("user", out var u) && !string.IsNullOrEmpty(u.GetString()))
                                owner = u.GetString()!;
                            else if (item.TryGetProperty("owner", out var o) && !string.IsNullOrEmpty(o.GetString()))
                                owner = o.GetString()!;

                            string repo = item.TryGetProperty("repo", out var r) ? r.GetString() ?? "" : "";
                            if (string.IsNullOrEmpty(owner) || string.IsNullOrEmpty(repo)) continue;

                            string tagName = item.TryGetProperty("tag_name", out var tn) ? tn.GetString() ?? "" : "";
                            string relName = item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : tagName;
                            string fileName = item.TryGetProperty("file_name", out var fn) ? fn.GetString() ?? "" : "";
                            string downloadUrl = item.TryGetProperty("browser_download_url", out var dl) ? dl.GetString() ?? "" : "";
                            DateTime pubDate = DateTime.MinValue;
                            if (item.TryGetProperty("published_at", out var pa) && DateTime.TryParse(pa.GetString(), out var pd))
                                pubDate = pd;
                            bool isPre = item.TryGetProperty("prerelease", out var pre) && pre.GetBoolean();

                            var releaseDetail = new GitHubReleaseDetail
                            {
                                TagName = !string.IsNullOrEmpty(tagName) ? tagName : relName,
                                FileName = fileName,
                                BrowserDownloadUrl = downloadUrl,
                                PublishedAt = pubDate,
                                Prerelease = isPre
                            };

                            var repoKey = $"{owner}/{repo}";
                            matchedRepos.Add(repoKey);

                            // catalog 内で同一リポジトリのプラグインを検索（Owner/Repo 完全一致・O(1)）
                            if (repoMap.TryGetValue(repoKey, out var existing))
                            {
                                existing.EnsureGitHubOwnerRepo();
                                if (string.IsNullOrWhiteSpace(existing.Name))
                                {
                                    existing.Name = repo;
                                }
                                if (existing.Releases.All(rel => rel.TagName != releaseDetail.TagName))
                                {
                                    existing.Releases.Add(releaseDetail);
                                    var ordered = existing.Releases.OrderByDescending(rel => rel.PublishedAt).ToList();
                                    existing.Releases = new ObservableCollection<GitHubReleaseDetail>(ordered);
                                }
                                existing.ReleaseLoaded = true;
                                existing.HasNoRelease = false;
                                if (existing.SelectedVersion == null || releaseDetail.PublishedAt >= (existing.SelectedVersion?.PublishedAt ?? DateTime.MinValue))
                                {
                                    existing.SelectedVersion = releaseDetail;
                                }
                            }
                            else
                            {
                                // YAML に未掲載のリポジトリの場合、リポジトリ単位で1件のみ追加
                                var newPlugin = new PluginCatalogItem
                                {
                                    Name = repo,
                                    Author = owner,
                                    Description = "",
                                    Type = "その他",
                                    Owner = owner,
                                    Repo = repo,
                                    Url = $"https://github.com/{owner}/{repo}",
                                    IsEnabled = true,
                                    IsYmlItem = false,
                                    IsExternalGh = true,
                                    ReleaseLoaded = true,
                                    HasNoRelease = false
                                };
                                newPlugin.Releases.Add(releaseDetail);
                                newPlugin.SelectedVersion = releaseDetail;
                                catalog.Add(newPlugin);
                                repoMap[repoKey] = newPlugin;
                            }
                        }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch { }

                _allOnlinePlugins = catalog;
                _portalDataLoaded = true;

                // 各カテゴリの件数更新
                UpdateCategoryFilterCounts();

                // 最新バージョンRSS取得
                try
                {
                    var rss = await _http.GetStringAsync("https://manjubox.net/rss.xml");
                    var match = Regex.Match(rss, @"v(\d+\.\d+\.\d+\.\d+)");
                    if (match.Success)
                        Ymm4LatestVersionText = string.Format(Translate.Ymm4LatestVersion, match.Value);
                }
                catch { }

                // ローカルプラグイン状態を必ず同期してからフィルターを適用する
                // （未同期だと起動時や更新直後に「インストール済み」「更新あり」等で空表示になる）
                SyncPortalStatus();

                // github/list で最新リリースが取れなかった GitHub プラグインだけバックグラウンドで補完する
                // （全件の再取得を避けて通信量を大幅に削減。全バージョン履歴はバージョン選択画面を開いたときに遅延取得）
                var missingDetailPlugins = _allOnlinePlugins
                    .Where(p => p.IsGitHub && !p.AllReleasesLoaded &&
                                (string.IsNullOrEmpty(p.Owner) || string.IsNullOrEmpty(p.Repo) ||
                                 !matchedRepos.Contains($"{p.Owner}/{p.Repo}")))
                    .ToList();

                int totalCatalogCount = _allOnlinePlugins.Count;
                int alreadyReadyCount = Math.Max(0, totalCatalogCount - missingDetailPlugins.Count);

                if (missingDetailPlugins.Count > 0)
                {
                    var token = detailCts.Token;
                    int completedDetails = 0;

                    if (waitForMissingDetails)
                    {
                        double initialProgress = totalCatalogCount > 0 ? (double)alreadyReadyCount / totalCatalogCount : 0.0;
                        reportStatus?.Invoke(
                            string.Format(Translate.FetchingPluginInfoProgress, alreadyReadyCount, totalCatalogCount),
                            initialProgress);
                    }

                    var detailTasks = missingDetailPlugins.Select(async plugin =>
                    {
                        try
                        {
                            await _apiSemaphore.WaitAsync(token);
                            try
                            {
                                await LoadReleaseDetails(plugin, token, retryUntilResolved: retryUntilSuccess);
                                if (!token.IsCancellationRequested)
                                    plugin.OnPropertyChanged(nameof(plugin.LatestVersionName));
                            }
                            finally
                            {
                                _apiSemaphore.Release();
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            if (waitForMissingDetails) throw;
                        }
                        finally
                        {
                            if (waitForMissingDetails && !token.IsCancellationRequested)
                            {
                                int done = alreadyReadyCount + Interlocked.Increment(ref completedDetails);
                                double progress = totalCatalogCount > 0 ? (double)done / totalCatalogCount : 1.0;
                                reportStatus?.Invoke(
                                    string.Format(Translate.FetchingPluginInfoProgress, done, totalCatalogCount),
                                    progress);
                            }
                        }
                    }).ToList();

                    if (waitForMissingDetails)
                    {
                        await Task.WhenAll(detailTasks);
                        SyncPortalStatus();
                    }
                    else
                    {
                        _ = Task.WhenAll(detailTasks);
                    }
                }
                else if (waitForMissingDetails)
                {
                    reportStatus?.Invoke(
                        string.Format(Translate.FetchingPluginInfoProgress, totalCatalogCount, totalCatalogCount),
                        1.0);
                }
            }
            catch (OperationCanceledException)
            {
                if (retryUntilSuccess) throw;
            }
            catch (Exception ex)
            {
                if (retryUntilSuccess) throw;
                ThemedMessageBox.Show(Translate.PortalLoadFailed + ex.Message);
            }
            finally
            {
                _isPortalLoading = false;
                PortalIsLoading = false;
            }
        }

        internal async Task EnsureReleaseDetailsLoadedAsync(PluginCatalogItem plugin)
        {
            if (plugin == null || plugin.AllReleasesLoaded || !plugin.IsGitHub) return;
            await LoadReleaseDetails(plugin);
        }

        private async Task LoadReleaseDetails(PluginCatalogItem plugin, CancellationToken cancellationToken = default, bool retryUntilResolved = false)
        {
            if (plugin.AllReleasesLoaded) return;

            var githubUrl = FindGitHubRepositoryUrl(plugin);
            if (githubUrl == null)
            {
                // GitHub URL なし → サイトで確認扱い（取得完了とみなす）
                Dispatcher.Invoke(() => { plugin.AllReleasesLoaded = true; plugin.ReleaseLoaded = true; });
                return;
            }

            var match = Regex.Match(githubUrl, @"github\.com/([^/]+)/([^/]+)");
            if (!match.Success)
            {
                Dispatcher.Invoke(() => { plugin.AllReleasesLoaded = true; plugin.ReleaseLoaded = true; });
                return;
            }

            string owner = match.Groups[1].Value;
            string repo = match.Groups[2].Value.Replace(".git", "").TrimEnd('/');

            // 429 レート制限や一時的通信エラーが来た場合に備えてリトライ
            const int maxRetries = 3;
            for (int attempt = 0; retryUntilResolved || attempt < maxRetries; attempt++)
            {
                if (cancellationToken.IsCancellationRequested) return;
                try
                {
                    var request = new HttpRequestMessage(HttpMethod.Get,
                        $"https://manjubox.net/api/ymm4plugins/github/detail/{owner}/{repo}");
                    var response = await _http.SendAsync(request, cancellationToken);

                    // 403 Forbidden → GitHub側のブロック、リトライ不要
                    if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
                    {
                        Dispatcher.Invoke(() => { plugin.AllReleasesLoaded = true; plugin.ReleaseLoaded = true; });
                        return;
                    }

                    // 429 Too Many Requests → Retry-After を待ってリトライ
                    if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                    {
                        int waitSec = Math.Min(30, 10 * (attempt + 1)); // 10s, 20s, 30s
                        if (response.Headers.TryGetValues("Retry-After", out var retryVals)
                            && int.TryParse(retryVals.FirstOrDefault(), out int ra))
                            waitSec = Math.Max(1, ra + 1);
                        await Task.Delay(waitSec * 1000, cancellationToken);
                        continue; // リトライ
                    }

                    // その他の非成功ステータス
                    if (!response.IsSuccessStatusCode)
                    {
                        Dispatcher.Invoke(() => { plugin.AllReleasesLoaded = true; plugin.ReleaseLoaded = true; });
                        return;
                    }

                    var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

                    // レスポンスが JSON 配列でない場合（HTMLエラーページ等）は無視
                    var trimmed = responseBody.TrimStart();
                    if (!trimmed.StartsWith("[") && !trimmed.StartsWith("{"))
                    {
                        Dispatcher.Invoke(() => { plugin.AllReleasesLoaded = true; plugin.ReleaseLoaded = true; });
                        return;
                    }

                    using var doc = JsonDocument.Parse(responseBody);
                    var releaseList = new List<GitHubReleaseDetail>();

                    foreach (var rel in doc.RootElement.EnumerateArray())
                    {
                        var tagName = rel.GetProperty("tag_name").GetString() ?? "";
                        var publishedAt = rel.GetProperty("published_at").GetDateTime();
                        var isPrerelease = rel.GetProperty("prerelease").GetBoolean();
                        var assets = rel.GetProperty("assets");

                        // 対応拡張子（.ymme/.zip/.dll）のアセットを優先して選ぶ
                        GitHubReleaseDetail? detail = null;
                        foreach (var asset in assets.EnumerateArray())
                        {
                            var assetName = asset.GetProperty("name").GetString() ?? "";
                            var lower = assetName.ToLower();
                            var downloadUrl = asset.TryGetProperty("browser_download_url", out var downloadUrlProperty)
                                ? downloadUrlProperty.GetString() ?? ""
                                : "";
                            if ((lower.EndsWith(".ymme") || lower.EndsWith(".zip") || lower.EndsWith(".dll"))
                                && Uri.TryCreate(downloadUrl, UriKind.Absolute, out var downloadUri)
                                && (downloadUri.Scheme == Uri.UriSchemeHttp || downloadUri.Scheme == Uri.UriSchemeHttps))
                            {
                                detail = new GitHubReleaseDetail
                                {
                                    TagName = tagName,
                                    PublishedAt = publishedAt,
                                    Prerelease = isPrerelease,
                                    BrowserDownloadUrl = downloadUrl,
                                    FileName = assetName
                                };
                                break; // 最初の対応アセットで確定
                            }
                        }
                        // 対応アセットがなくてもリリース自体は記録（アセットなし扱い）
                        if (detail == null && assets.GetArrayLength() > 0)
                        {
                            var first = assets[0];
                            detail = new GitHubReleaseDetail
                            {
                                TagName = tagName,
                                PublishedAt = publishedAt,
                                Prerelease = isPrerelease,
                                BrowserDownloadUrl = "",
                                FileName = first.GetProperty("name").GetString() ?? ""
                            };
                        }
                        else if (detail == null)
                        {
                            // アセット0のリリース（タグのみ）も記録
                            detail = new GitHubReleaseDetail
                            {
                                TagName = tagName,
                                PublishedAt = publishedAt,
                                Prerelease = isPrerelease,
                                BrowserDownloadUrl = "",
                                FileName = ""
                            };
                        }
                        releaseList.Add(detail);
                    }

                    // UIスレッドでデータをセット
                    var orderedReleases = releaseList.OrderByDescending(r => r.PublishedAt).ToList();
                    Dispatcher.Invoke(() => {
                        plugin.Releases = new ObservableCollection<GitHubReleaseDetail>(orderedReleases);
                        if (plugin.Releases.Count > 0)
                        {
                            // 対応アセット付きリリースを優先して SelectedVersion に設定
                            plugin.SelectedVersion = GetLatestDownloadableRelease(plugin) ?? plugin.Releases[0];
                            plugin.HasNoRelease = false;
                        }
                        else
                        {
                            plugin.HasNoRelease = true;
                        }
                        plugin.AllReleasesLoaded = true;
                        plugin.ReleaseLoaded = true;
                        SyncSinglePluginStatus(plugin);
                        UpdatePortalUpdateSummary();
                        plugin.OnPropertyChanged(nameof(plugin.LatestVersionName));
                        plugin.OnPropertyChanged(nameof(plugin.IsAssetDownloadable));
                        plugin.OnPropertyChanged(nameof(plugin.HasUpdate));
                        plugin.OnPropertyChanged(nameof(plugin.FirstPublishedAt));
                        plugin.OnPropertyChanged(nameof(plugin.LatestPublishedAt));
                        if (PortalInstallFilterIndex == 3)
                        {
                            SchedulePortalFilterRefresh();
                        }
                    });
                    return; // 成功したのでループ終了
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (System.Text.Json.JsonException)
                {
                    // JSONパース失敗（HTMLエラーページ等）→ リトライしても無駄なので終了
                    Dispatcher.Invoke(() => { plugin.AllReleasesLoaded = true; plugin.ReleaseLoaded = true; });
                    return;
                }
                catch (HttpRequestException) when (retryUntilResolved || attempt < maxRetries - 1)
                {
                    // 接続エラー → 少し待ってリトライ
                    int delaySec = Math.Min(10, 3 * (attempt + 1));
                    await Task.Delay(delaySec * 1000, cancellationToken);
                }
                catch
                {
                    // その他のエラー → 取得失敗扱いで終了
                    Dispatcher.Invoke(() => { plugin.AllReleasesLoaded = true; plugin.ReleaseLoaded = true; });
                    return;
                }
            }

            // リトライ上限到達
            Dispatcher.Invoke(() => { plugin.AllReleasesLoaded = true; plugin.ReleaseLoaded = true; });
        }
        private async void IndividualDownload_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is GitHubReleaseDetail release)
            {
                if (SelectedInstance == null)
                {
                    ThemedMessageBox.Show(Translate.SelectInstance);
                    return;
                }

                if (SelectedOnlinePlugin != null)
                {
                    SelectedOnlinePlugin.SelectedVersion = release;
                    await ExecuteDownload(SelectedOnlinePlugin, SelectedInstance);
                }
            }
        }

        private List<PluginCatalogItem> ParseYmm4PluginsYaml(string yaml)
        {
            var plugins = new List<PluginCatalogItem>();
            if (string.IsNullOrEmpty(yaml)) return plugins;
            yaml = yaml.TrimStart('\uFEFF');
            var lines = yaml.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
            PluginCatalogItem? current = null;
            bool inLinks = false;
            bool inTags = false;
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;
                if (line.StartsWith("- "))
                {
                    current = new PluginCatalogItem();
                    plugins.Add(current);
                    inLinks = false;
                    inTags = false;
                    var firstKeyValue = trimmed.Substring(2).Split(new[] { ':' }, 2);
                    if (firstKeyValue.Length == 2) ApplyYamlValue(current, firstKeyValue[0].Trim(), firstKeyValue[1].Trim(), ref inLinks, ref inTags);
                }
                else if (current != null)
                {
                    if (trimmed.StartsWith("-") && inLinks)
                        current.Links.Add(trimmed.Substring(1).Trim().Trim('\'', '\"'));
                    else if (trimmed.StartsWith("-") && inTags)
                        current.Tags.Add(trimmed.Substring(1).Trim().Trim('\'', '\"'));
                    else
                    {
                        var keyValue = trimmed.Split(new[] { ':' }, 2);
                        if (keyValue.Length == 2) ApplyYamlValue(current, keyValue[0].Trim(), keyValue[1].Trim(), ref inLinks, ref inTags);
                    }
                }
            }
            return plugins;
        }

        private void ApplyYamlValue(PluginCatalogItem item, string key, string value, ref bool inLinks, ref bool inTags)
        {
            value = value.Trim('\'', '\"');
            switch (key.ToLower())
            {
                case "name": item.Name = value; inLinks = false; inTags = false; break;
                case "author": item.Author = value; inLinks = false; inTags = false; break;
                case "description": item.Description = value; inLinks = false; inTags = false; break;
                case "type": item.Type = value; inLinks = false; inTags = false; break;
                case "price": item.Price = value; inLinks = false; inTags = false; break;
                case "license": item.License = value; inLinks = false; inTags = false; break;
                case "date":
                case "publishedat":
                    if (DateTime.TryParse(value, out var pubDt)) item.PublishedAt = pubDt;
                    inLinks = false; inTags = false; break;
                case "updatedat":
                    if (DateTime.TryParse(value, out var updDt)) item.UpdatedAt = updDt;
                    inLinks = false; inTags = false; break;
                case "isenabled":
                    if (bool.TryParse(value, out bool enabled)) item.IsEnabled = enabled;
                    inLinks = false; inTags = false;
                    break;
                case "url": item.Url = value; inLinks = false; inTags = false; break;
                case "links": inLinks = true; inTags = false; break;
                case "tags": inTags = true; inLinks = false; break;
                default: inLinks = false; inTags = false; break;
            }
        }

        private void SelectAllPlugins_Click(object sender, RoutedEventArgs e)
        {
            if (OnlinePlugins == null) return;
            foreach (var p in OnlinePlugins) p.IsSelected = true;
        }

        private void UnselectAllPlugins_Click(object sender, RoutedEventArgs e)
        {
            if (OnlinePlugins == null) return;
            foreach (var p in OnlinePlugins) p.IsSelected = false;
        }
        private async void VersionDownload_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is GitHubReleaseDetail release)
            {
                if (SelectedInstance == null || SelectedOnlinePlugin == null) return;
                SelectedOnlinePlugin.SelectedVersion = release;
                await ExecuteDownload(SelectedOnlinePlugin, SelectedInstance);
            }
        }
        private void ListView_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            // ItemSizeSlider removed in new UI
        }

        private void ListContent_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.Shift) return;

            if (sender is not DependencyObject source) return;
            var scrollViewer = FindVisualChild<ScrollViewer>(source);
            if (scrollViewer == null) return;

            scrollViewer.ScrollToHorizontalOffset(scrollViewer.HorizontalOffset - e.Delta);
            e.Handled = true;
        }

        private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T typed) return typed;
                var result = FindVisualChild<T>(child);
                if (result != null) return result;
            }
            return null;
        }

        private async void DirectDownload_Click(object sender, RoutedEventArgs e)
        {
            var plugin = (sender as Button)?.DataContext as PluginCatalogItem ?? SelectedOnlinePlugin;
            if (plugin == null || SelectedInstance == null) return;

            // DL不可（サイトで確認状態）のときは BestSiteUrl を規定ブラウザで開く
            if (!plugin.IsAssetDownloadable)
            {
                var url = plugin.BestSiteUrl;
                if (!string.IsNullOrEmpty(url))
                {
                    try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                    catch (Exception ex) { ThemedMessageBox.Show(Translate.OpenLinkFailed + ex.Message); }
                }
                return;
            }

            if (!plugin.IsEnabled || plugin.Releases == null || plugin.Releases.Count == 0)
            {
                ThemedMessageBox.Show(Translate.SkipNoRelease, Translate.SkipTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            await ExecuteDownload(plugin, SelectedInstance, null, false);

            RefreshLocalPlugins();
        }
        private void BulkDownload_Click(object sender, RoutedEventArgs e)
        {
            BulkDownloadSelected_Click(sender, e);
        }

        private async Task ExecuteDownload(PluginCatalogItem plugin, InstanceInfo instance, DownloadProgressWindow? progressWin = null, bool isBulk = false)
        {
            var release = plugin.SelectedVersion;
            if (release == null || instance == null)
            {
                if (progressWin != null && !isBulk)
                {
                    progressWin.UpdateStatus(Translate.ErrorNoDownloadVersion, 100, "");
                    progressWin.ShowFinalClose();
                }
                return;
            }

            // ファイル拡張子チェック：.ymme, .zip, .dllのみダウンロード
            if (!Uri.TryCreate(release.BrowserDownloadUrl, UriKind.Absolute, out var downloadUri)
                || (downloadUri.Scheme != Uri.UriSchemeHttp && downloadUri.Scheme != Uri.UriSchemeHttps))
            {
                if (progressWin != null && !isBulk)
                {
                    progressWin.UpdateStatus(Translate.ErrorNoDownloadVersion, 100, "");
                    progressWin.ShowFinalClose();
                }
                return;
            }
            string fileName = release.FileName.ToLower();
            if (!fileName.EndsWith(".ymme") && !fileName.EndsWith(".zip") && !fileName.EndsWith(".dll"))
            {
                if (progressWin != null && !isBulk)
                {
                    progressWin.UpdateStatus(string.Format(Translate.SkipUnsupportedFormat, release.FileName), 100, "");
                    progressWin.ShowFinalClose();
                }
                return;
            }

            if (progressWin == null)
            {
                progressWin = new DownloadProgressWindow();
                progressWin.Owner = this;
                progressWin.Show();
            }

            int maxRetries = 3;

            for (int i = 0; i < maxRetries; i++)
            {
                try
                {
                    string uniqueId = Guid.NewGuid().ToString("N");
                    string tempBase = Path.Combine(Path.GetTempPath(), "YMM4Hub_" + uniqueId);
                    string downloadFile = Path.Combine(tempBase, release.FileName);
                    string extractPath = Path.Combine(tempBase, "extract");

                    Directory.CreateDirectory(tempBase);
                    Directory.CreateDirectory(extractPath);

                    using (var request = new HttpRequestMessage(HttpMethod.Get, release.BrowserDownloadUrl))
                    {
                        request.Headers.UserAgent.ParseAdd("YukkuriMovieMaker4Hub");
                        using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead))
                        {
                            response.EnsureSuccessStatusCode();
                            using (var fs = File.Create(downloadFile)) await response.Content.CopyToAsync(fs);
                        }
                    }

                    string pluginBaseDir = Path.Combine(instance.RootDirectory, "user", "plugin");
                    DateTime? releasePublishedAt = release.PublishedAt == default ? (DateTime?)null : release.PublishedAt;

                    await Task.Run(async () =>
                    {
                        if (!Directory.Exists(pluginBaseDir)) Directory.CreateDirectory(pluginBaseDir);

                        // .dllファイル → プラグイン名のフォルダを作成してその中に配置
                        if (release.FileName.ToLower().EndsWith(".dll"))
                        {
                            string pluginDirName = Path.GetFileNameWithoutExtension(release.FileName);
                            // portal名があればそちらをフォルダ名に使う
                            if (!string.IsNullOrEmpty(plugin.Name))
                                pluginDirName = plugin.Name;

                            string targetDir = Path.Combine(pluginBaseDir, pluginDirName);
                            if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);

                            string targetPath = Path.Combine(targetDir, release.FileName);
                            File.Copy(downloadFile, targetPath, true);

                            UpdateCentralPluginsInfo(pluginBaseDir, pluginDirName, plugin, release.TagName, releasePublishedAt);
                            Dispatcher.Invoke(() => progressWin.AddReadme(plugin.Name, $"【{instance.Name}】\r\n\r\n{string.Format(Translate.DllInstalledMsg, pluginDirName)}"));
                            return;
                        }

                        // .zip / .ymme → 解凍してプラグインフォルダに配置
                        ZipFile.ExtractToDirectory(downloadFile, extractPath);

                        var dllFile = Directory.GetFiles(extractPath, "*.dll", SearchOption.AllDirectories).FirstOrDefault();

                        if (dllFile != null)
                        {
                            string pluginSourceDir = Path.GetDirectoryName(dllFile)!;
                            string pluginDirName = Path.GetFileName(pluginSourceDir);

                            if (string.Equals(pluginDirName, "extract", StringComparison.OrdinalIgnoreCase))
                            {
                                pluginDirName = Path.GetFileNameWithoutExtension(release.FileName).Replace(".ymme", "");
                            }

                            string targetDir = Path.Combine(pluginBaseDir, pluginDirName);

                            if (Directory.Exists(targetDir))
                            {
                                for (int d = 0; d < 5; d++)
                                {
                                    try { Directory.Delete(targetDir, true); break; }
                                    catch { await Task.Delay(500); }
                                }
                            }

                            Directory.CreateDirectory(targetDir);

                            foreach (var dirPath in Directory.GetDirectories(pluginSourceDir, "*", SearchOption.AllDirectories))
                                Directory.CreateDirectory(dirPath.Replace(pluginSourceDir, targetDir));
                            foreach (var filePath in Directory.GetFiles(pluginSourceDir, "*", SearchOption.AllDirectories))
                                File.Copy(filePath, filePath.Replace(pluginSourceDir, targetDir), true);

                            UpdateCentralPluginsInfo(pluginBaseDir, pluginDirName, plugin, release.TagName, releasePublishedAt);

                            var readmeFile = Directory.GetFiles(targetDir, "*", SearchOption.AllDirectories)
                                .FirstOrDefault(f => {
                                    string n = Path.GetFileNameWithoutExtension(f).ToLower();
                                    return n.Contains("readme") || n.Contains("説明書") || n.Contains("はじめに");
                                });
                            string readmeContent = readmeFile != null ? File.ReadAllText(readmeFile) : Translate.NoReadme;
                            Dispatcher.Invoke(() => progressWin.AddReadme(plugin.Name, $"【{instance.Name}】\r\n\r\n{readmeContent}"));
                        }
                        else
                        {
                            throw new Exception(Translate.NoDllFound);
                        }
                    });

                    if (Directory.Exists(tempBase)) Directory.Delete(tempBase, true);
                    break;
                }
                catch (Exception)
                {
                    if (i == maxRetries - 1) throw;
                    await Task.Delay(1000 * (i + 1));
                }
            }

            if (!isBulk)
            {
                RefreshLocalPlugins();
                progressWin.ShowFinalClose();
            }
        }
        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var plugin in OnlinePlugins)
            {
                plugin.IsSelected = false;
            }
        }

        private void PluginListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // ハイライト選択の変化は何もしない
            // IsSelected（予約チェック）は「予約に追加」ボタン押下時のみ更新する
        }

        // リストの複数選択（ハイライト）されているものを一括で予約(チェック)に入れる
        private void BulkAddReservation_Click(object sender, RoutedEventArgs e)
        {
            foreach (var plugin in OnlinePlugins) plugin.IsSelected = true;
            UpdatePortalSelectionBar();
        }

        private System.Windows.Threading.DispatcherTimer? _portalFilterDebounceTimer;

        private void SchedulePortalFilterRefresh()
        {
            if (_portalFilterDebounceTimer == null)
            {
                _portalFilterDebounceTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(250)
                };
                _portalFilterDebounceTimer.Tick += (s, e) =>
                {
                    _portalFilterDebounceTimer.Stop();
                    ApplyOnlinePluginFilter(resetPage: false);
                };
            }
            _portalFilterDebounceTimer.Stop();
            _portalFilterDebounceTimer.Start();
        }

        private static bool IsDownloadableRelease(GitHubReleaseDetail? release)
        {
            if (release == null || string.IsNullOrEmpty(release.FileName)) return false;
            var fn = release.FileName.ToLowerInvariant();
            return (fn.EndsWith(".ymme") || fn.EndsWith(".zip") || fn.EndsWith(".dll"))
                && Uri.TryCreate(release.BrowserDownloadUrl, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        }

        private static GitHubReleaseDetail? GetLatestDownloadableRelease(PluginCatalogItem plugin)
        {
            if (plugin.Releases == null || plugin.Releases.Count == 0) return null;
            return plugin.Releases
                .Where(IsDownloadableRelease)
                .OrderByDescending(r => r.PublishedAt)
                .FirstOrDefault();
        }

        private void SyncSinglePluginStatus(PluginCatalogItem online)
        {
            if (_allLocalPlugins == null) return;

            online.IsUnlinked = false;
            var local = FindLocalPlugin(online);

            if (local != null)
            {
                online.IsNew = false;
                online.LocalVersion = local.Version ?? "-";
                online.IsLocalEnabled = local.IsEnabled;

                var latestRelease = GetLatestDownloadableRelease(online)
                    ?? online.Releases?.OrderByDescending(r => r.PublishedAt).FirstOrDefault();

                if (!string.IsNullOrEmpty(local.Version) && local.Version != "-" && latestRelease != null && !string.IsNullOrEmpty(latestRelease.TagName))
                {
                    var latest = latestRelease.TagName.TrimStart('v', 'V').Trim();
                    var current = local.Version.TrimStart('v', 'V').Trim();

                    if (!string.Equals(latest, current, StringComparison.OrdinalIgnoreCase))
                    {
                        online.HasUpdate = true;
                        online.LocalStatus = PluginLocalStatus.HasUpdate;
                    }
                    else
                    {
                        online.HasUpdate = false;
                        online.LocalStatus = PluginLocalStatus.UpToDate;
                    }
                }
                else
                {
                    online.HasUpdate = false;
                    online.LocalStatus = PluginLocalStatus.UpToDate;
                }

                // ローカルプラグイン側にもポータル情報・更新状態を反映
                local.LinkedPortalPlugin = online;
                local.HasUpdate = online.HasUpdate;
                local.CanManageVersion = online.IsDirectDownloadSupported && (!online.ReleaseLoaded || online.IsAssetDownloadable);
            }
            else
            {
                online.IsNew = true;
                online.HasUpdate = false;
                online.LocalVersion = "";
                online.LocalStatus = PluginLocalStatus.NotInstalled;
                online.IsLocalEnabled = true;
            }
        }

        private List<PluginCatalogItem> GetUpdatablePlugins()
        {
            if (_allOnlinePlugins == null) return new List<PluginCatalogItem>();
            return _allOnlinePlugins
                .Where(p => p.HasUpdate && p.IsDirectDownloadSupported && p.IsAssetDownloadable)
                .ToList();
        }

        private void UpdatePortalUpdateSummary()
        {
            HasAnyUpdate = _allOnlinePlugins?.Any(p => p.HasUpdate) ?? false;
            HasAnyNew = _allOnlinePlugins?.Any(p => p.IsNew) ?? false;
            PortalUpdateCount = GetUpdatablePlugins().Count;
            OnPropertyChanged(nameof(HasPortalUpdates));
            OnPropertyChanged(nameof(PortalUpdateAllText));
        }

        private void SyncPortalStatus()
        {
            if (_allOnlinePlugins == null || _allLocalPlugins == null) return;

            // ローカル側のリンク・更新状態を一度リセットしてから再同期
            foreach (var local in _allLocalPlugins)
            {
                local.LinkedPortalPlugin = null;
                local.HasUpdate = false;
                local.CanManageVersion = false;
            }

            // フィルター済みの OnlinePlugins ではなく _allOnlinePlugins 全体を走査する。
            // こうすることで「フィルターで隠れているプラグイン」の LocalStatus も正しく更新され、
            // インスタンス変更後や起動・再取得後でも正確なフィルター結果になる。
            foreach (var online in _allOnlinePlugins)
            {
                SyncSinglePluginStatus(online);
            }

            UpdatePortalUpdateSummary();
            // 全プラグインの LocalStatus 更新後にフィルターを再適用
            ApplyOnlinePluginFilter(resetPage: false);
        }

        private async void UpdatePlugin_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is PluginCatalogItem onlinePlugin)
            {
                // バージョン情報がなければ取得
                if (onlinePlugin.Releases.Count == 0) await LoadReleaseDetails(onlinePlugin);

                // 最新版をセットして実行
                onlinePlugin.SelectedVersion = onlinePlugin.Releases.FirstOrDefault();
                if (onlinePlugin.SelectedVersion != null && SelectedInstance != null)
                {
                    await ExecuteDownload(onlinePlugin, SelectedInstance);
                }
            }
        }

        private async void UpdateLocalPlugin_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is LocalPluginInfo localPlugin)
            {
                var onlinePlugin = localPlugin.LinkedPortalPlugin ?? FindPortalPluginForLocal(localPlugin);
                if (onlinePlugin == null || !onlinePlugin.HasUpdate) return;

                if (onlinePlugin.IsDirectDownloadSupported)
                {
                    if (onlinePlugin.Releases.Count == 0)
                    {
                        await LoadReleaseDetails(onlinePlugin);
                    }
                    onlinePlugin.SelectedVersion = GetLatestDownloadableRelease(onlinePlugin) ?? onlinePlugin.Releases.FirstOrDefault();
                    await ExecuteDirectDownloadAsync(onlinePlugin);
                }
                else if (!string.IsNullOrEmpty(onlinePlugin.BestSiteUrl))
                {
                    try { Process.Start(new ProcessStartInfo(onlinePlugin.BestSiteUrl) { UseShellExecute = true }); } catch { }
                }
            }
        }

        private async void ChangeLocalPluginVersion_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is LocalPluginInfo localPlugin)
            {
                var onlinePlugin = localPlugin.LinkedPortalPlugin ?? FindPortalPluginForLocal(localPlugin);
                if (onlinePlugin == null || !onlinePlugin.IsGitHub) return;

                if (!onlinePlugin.AllReleasesLoaded)
                {
                    await EnsureReleaseDetailsLoadedAsync(onlinePlugin);
                }

                var dlg = new VersionSelectDialog(onlinePlugin, this) { Owner = this };
                dlg.ShowDialog();
            }
        }

        private PluginCatalogItem? FindPortalPluginForLocal(LocalPluginInfo localPlugin)
        {
            return _allOnlinePlugins?.FirstOrDefault(o =>
                (!string.IsNullOrEmpty(localPlugin.Owner) && !string.IsNullOrEmpty(o.Owner) &&
                 string.Equals(localPlugin.Owner, o.Owner, StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(localPlugin.Repo, o.Repo, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(o.Name) && string.Equals(localPlugin.DisplayName, o.Name, StringComparison.OrdinalIgnoreCase)));
        }


        private void BulkToggleFromPortal_Click(object sender, RoutedEventArgs e)
        {
            var selectedOnline = OnlinePlugins.Where(p => p.IsSelected).ToList();
            if (selectedOnline.Count == 0 || !EnsureYmmClosed()) return;

            foreach (var online in selectedOnline)
            {
                var local = _allLocalPlugins.FirstOrDefault(l => l.Owner == online.Owner && l.Repo == online.Repo);
                if (local != null) ToggleOne(local);
            }
        }


        private static string? FindGitHubRepositoryUrl(PluginCatalogItem? plugin)
        {
            if (plugin == null) return null;
            if (plugin.Url != null && plugin.Url.Contains("github.com")) return plugin.Url;
            return plugin.Links.FirstOrDefault(link => link?.Contains("github.com") ?? false);
        }

        private void OpenUrl_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string url && !string.IsNullOrEmpty(url))
            {
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                catch (Exception ex) { ThemedMessageBox.Show(Translate.OpenLinkFailed + ex.Message); }
            }
        }

        // BOOTH→情報サイト→X→YouTube→ニコニコ→その他 の優先順位で開く
        private void OpenBestSite_Click(object sender, RoutedEventArgs e)
        {
            var url = SelectedOnlinePlugin?.BestSiteUrl;
            if (string.IsNullOrEmpty(url)) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { ThemedMessageBox.Show(Translate.OpenLinkFailed + ex.Message); }
        }

        private void RefreshLocalPlugins()
        {
            // pluginフォルダが未作成・存在しない場合はエラーなしで0件扱い
            if (SelectedInstance == null
                || string.IsNullOrEmpty(SelectedInstance.PluginDirectory)
                || !Directory.Exists(SelectedInstance.PluginDirectory))
            {
                _allLocalPlugins = new List<LocalPluginInfo>();
                ApplyLocalPluginFilter();
                SyncPortalStatus();
                return;
            }

            var newLocalPlugins = new List<LocalPluginInfo>();

            try
            {
                // 統合info.jsonのパス
                string centralInfoPath = Path.Combine(SelectedInstance.PluginDirectory, "info.json");

                // 既存の統合info.jsonを読み込む（存在する場合）
                PluginsInfo? pluginsInfo = null;
                if (File.Exists(centralInfoPath))
                {
                    try
                    {
                        var json = File.ReadAllText(centralInfoPath);
                        pluginsInfo = JsonSerializer.Deserialize<PluginsInfo>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    }
                    catch { }
                }

                if (pluginsInfo == null)
                {
                    pluginsInfo = new PluginsInfo();
                }

                var dirs = Directory.GetDirectories(SelectedInstance.PluginDirectory);
                // 直下の .dll（有効）と .dll.disabled（無効）を両方列挙
                var files = Directory.GetFiles(SelectedInstance.PluginDirectory, "*.dll")
                    .Concat(Directory.GetFiles(SelectedInstance.PluginDirectory, "*.dll.disabled"))
                    .ToArray();
                bool infoUpdated = false;

                foreach (var path in dirs.Concat(files))
                {
                    var info = new LocalPluginInfo();
                    info.FullPath = path;
                    info.IsDirectory = Directory.Exists(path);

                    // ディレクトリの場合：内部に .dll または .dll.disabled が1つもなければスキップ
                    if (info.IsDirectory)
                    {
                        bool hasDll = Directory.EnumerateFiles(path, "*.dll", SearchOption.AllDirectories).Any()
                                   || Directory.EnumerateFiles(path, "*.dll.disabled", SearchOption.AllDirectories).Any();
                        if (!hasDll) continue;
                    }

                    // プラグイン名を取得（ディレクトリ/ファイル名から）
                    string pluginFileName = Path.GetFileName(path);
                    string pluginName = Path.GetFileNameWithoutExtension(path);

                    // _プレフィックスや.disabled拡張子を除去して本来の名前を取得
                    string actualName = pluginFileName;
                    if (info.IsDirectory && pluginFileName.StartsWith("_"))
                    {
                        actualName = pluginFileName.Substring(1);
                    }
                    else if (!info.IsDirectory && pluginFileName.EndsWith(".disabled"))
                    {
                        actualName = pluginFileName.Substring(0, pluginFileName.Length - 9);
                        pluginName = Path.GetFileNameWithoutExtension(actualName);
                    }

                    info.DisplayName = pluginName;

                    // 個別のinfo.jsonとhub_info.jsonから情報を読み取る（削除はしない）
                    string oldInfoPath = string.Empty;
                    string oldHubInfoPath = string.Empty;

                    if (info.IsDirectory)
                    {
                        oldInfoPath = Path.Combine(path, "info.json");
                        oldHubInfoPath = Path.Combine(path, "hub_info.json");
                    }
                    else
                    {
                        var dirName = Path.GetDirectoryName(path);
                        if (dirName != null)
                        {
                            string baseName = Path.GetFileNameWithoutExtension(path);
                            oldInfoPath = Path.Combine(dirName, baseName + ".info.json");
                            oldHubInfoPath = Path.Combine(dirName, baseName + ".hub_info.json");
                        }
                    }

                    // 個別のinfo.jsonから情報を読み取る（削除しない）
                    HubInfo? oldHubInfo = null;
                    if (File.Exists(oldInfoPath))
                    {
                        try
                        {
                            var json = File.ReadAllText(oldInfoPath);
                            oldHubInfo = JsonSerializer.Deserialize<HubInfo>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        }
                        catch { }
                    }

                    // hub_info.jsonからも読み取る（削除しない）
                    if (oldHubInfo == null && File.Exists(oldHubInfoPath))
                    {
                        try
                        {
                            var json = File.ReadAllText(oldHubInfoPath);
                            oldHubInfo = JsonSerializer.Deserialize<HubInfo>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        }
                        catch { }
                    }

                    // 統合info.jsonから情報を取得（優先）
                    var metadata = pluginsInfo.Plugins.FirstOrDefault(p => p.Name == actualName);
                    if (metadata != null)
                    {
                        info.Owner = metadata.Owner;
                        info.Repo = metadata.Repo;
                        info.Version = metadata.Version;
                        info.Author = metadata.Author;
                        info.Type = metadata.Type;
                        info.PublishedAt = metadata.PublishedAt;
                        info.DownloadedAt = metadata.DownloadedAt;
                        if (!string.IsNullOrEmpty(metadata.PortalName))
                        {
                            info.DisplayName = metadata.PortalName;
                        }
                    }
                    else if (oldHubInfo != null)
                    {
                        // 統合info.jsonになければ個別JSONから取得
                        info.Owner = oldHubInfo.Owner;
                        info.Repo = oldHubInfo.Repo;
                        info.Version = oldHubInfo.Version;
                        info.Author = oldHubInfo.Author;
                        if (!string.IsNullOrEmpty(oldHubInfo.PortalName))
                        {
                            info.DisplayName = oldHubInfo.PortalName;
                        }
                    }

                    newLocalPlugins.Add(info);
                }

                // 統合info.jsonを保存（更新があった場合）
                if (infoUpdated)
                {
                    SaveCentralPluginsInfo(SelectedInstance.PluginDirectory, pluginsInfo);
                }
            }
            catch (Exception ex)
            {
                ThemedMessageBox.Show(Translate.LoadError + ex.Message);
            }

            _allLocalPlugins = newLocalPlugins;
            ApplyLocalPluginFilter(); // LocalPluginsを更新
            SyncPortalStatus();
        }

        // 統合info.jsonを更新・保存するヘルパーメソッド
        private void UpdateCentralPluginsInfo(string pluginDirectory, string pluginName, PluginCatalogItem plugin, string version, DateTime? publishedAt = null)
        {
            if (string.IsNullOrEmpty(pluginDirectory) || !Directory.Exists(pluginDirectory)) return;

            try
            {
                string centralInfoPath = Path.Combine(pluginDirectory, "info.json");
                PluginsInfo pluginsInfo;

                // 既存のinfo.jsonを読み込む
                if (File.Exists(centralInfoPath))
                {
                    var json = File.ReadAllText(centralInfoPath);
                    pluginsInfo = JsonSerializer.Deserialize<PluginsInfo>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new PluginsInfo();
                }
                else
                {
                    pluginsInfo = new PluginsInfo();
                }

                var now = DateTime.Now;

                // 既存のエントリを探す
                var existingMeta = pluginsInfo.Plugins.FirstOrDefault(p => p.Name == pluginName);
                if (existingMeta != null)
                {
                    existingMeta.PortalName = plugin.Name;
                    existingMeta.Author = plugin.Author;
                    existingMeta.Version = version;
                    existingMeta.Owner = plugin.Owner;
                    existingMeta.Repo = plugin.Repo;
                    existingMeta.Type = plugin.Type;
                    existingMeta.DownloadedAt = now;
                    if (publishedAt.HasValue) existingMeta.PublishedAt = publishedAt;
                }
                else
                {
                    pluginsInfo.Plugins.Add(new PluginMetadata
                    {
                        Name = pluginName,
                        PortalName = plugin.Name,
                        Author = plugin.Author,
                        Version = version,
                        Owner = plugin.Owner,
                        Repo = plugin.Repo,
                        Type = plugin.Type,
                        PublishedAt = publishedAt,
                        DownloadedAt = now
                    });
                }

                SaveCentralPluginsInfo(pluginDirectory, pluginsInfo);
            }
            catch (Exception ex)
            {
                ThemedMessageBox.Show(string.Format(Translate.CentralInfoUpdateFailed, ex.Message));
            }
        }

        // 統合info.jsonを保存する共通メソッド
        private void SaveCentralPluginsInfo(string pluginDirectory, PluginsInfo pluginsInfo)
        {
            try
            {
                string centralInfoPath = Path.Combine(pluginDirectory, "info.json");
                var options = new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                };
                var jsonString = JsonSerializer.Serialize(pluginsInfo, options);
                File.WriteAllText(centralInfoPath, jsonString);
            }
            catch (Exception ex)
            {
                ThemedMessageBox.Show(string.Format(Translate.CentralInfoSaveFailed, ex.Message));
            }
        }

        private void RefreshRecentProjects()
        {
            _allProjects.Clear();
            foreach (var dir in ProjectDirectories)
            {
                if (!Directory.Exists(dir)) continue;
                try
                {
                    var files = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Where(s => s.EndsWith(".ymmp") || s.EndsWith(".ymmpx") || s.EndsWith(".ymmx"));
                    foreach (var f in files)
                    {
                        var info = new FileInfo(f);
                        _allProjects.Add(new ProjectFileItem { Name = info.Name, FullPath = info.FullName, LastWriteTime = info.LastWriteTime, FileSize = info.Length, Extension = info.Extension.ToLower() });
                    }
                }
                catch { }
            }

            // バックアップフォルダ（各インスタンスの user/backup）
            if (_showBackup)
            {
                foreach (var instance in Instances)
                {
                    if (string.IsNullOrEmpty(instance.ExePath)) continue;
                    var backupDir = Path.Combine(instance.RootDirectory, "user", "backup");
                    if (!Directory.Exists(backupDir)) continue;
                    try
                    {
                        var files = Directory.EnumerateFiles(backupDir, "*", SearchOption.AllDirectories)
                            .Where(s => s.EndsWith(".ymmp") || s.EndsWith(".ymmpx") || s.EndsWith(".ymmx"));
                        foreach (var f in files)
                        {
                            var info = new FileInfo(f);
                            // 重複チェック
                            if (!_allProjects.Any(p => p.FullPath == info.FullName))
                                _allProjects.Add(new ProjectFileItem { Name = info.Name, FullPath = info.FullName, LastWriteTime = info.LastWriteTime, FileSize = info.Length, Extension = info.Extension.ToLower() });
                        }
                    }
                    catch { }
                }
            }

            ApplyProjectFilter();
        }

        private void ApplyProjectFilter()
        {
            var filtered = _allProjects.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(ProjectSearchText)) filtered = filtered.Where(p => p.Name.IndexOf(ProjectSearchText, StringComparison.OrdinalIgnoreCase) >= 0);
            if (!ShowYmmp) filtered = filtered.Where(p => p.Extension != ".ymmp");
            if (!ShowYmmpx) filtered = filtered.Where(p => p.Extension != ".ymmpx");
            if (!ShowYmmx) filtered = filtered.Where(p => p.Extension != ".ymmx");
            FilteredProjects.Clear();
            foreach (var p in filtered.OrderByDescending(x => x.LastWriteTime)) FilteredProjects.Add(p);
        }
        /// <summary>
        /// 操作対象インスタンス（SelectedInstance）のプロセスのみを確認・終了する。
        /// インスタンスのexeパスが特定できない場合や、そのプロセスが起動していない場合は即 true を返す。
        /// </summary>
        private bool EnsureYmmClosed()
        {
            // SelectedInstance の exe パスから対象プロセスを特定する
            string? targetExe = SelectedInstance?.ExePath;
            if (string.IsNullOrEmpty(targetExe)) return true;

            string targetName = Path.GetFileNameWithoutExtension(targetExe);
            var processes = Process.GetProcessesByName(targetName)
                .Where(p =>
                {
                    try { return string.Equals(p.MainModule?.FileName, targetExe, StringComparison.OrdinalIgnoreCase); }
                    catch { return false; }
                })
                .ToArray();

            if (processes.Length == 0) return true;

            if (ThemedMessageBox.Show(Translate.ExitYmm4ForPlugin, Translate.Confirm, MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            {
                foreach (var p in processes) { try { p.CloseMainWindow(); if (!p.WaitForExit(3000)) p.Kill(); } catch { } }
                return true;
            }
            return false;
        }
        private void TogglePluginFromPortal_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is PluginCatalogItem onlinePlugin)
            {
                var local = FindLocalPlugin(onlinePlugin);
                if (local != null) ToggleOne(local);
            }
        }

        private void DeletePluginFromPortal_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureYmmClosed()) return;
            if (sender is Button btn && btn.DataContext is PluginCatalogItem onlinePlugin)
            {
                var local = FindLocalPlugin(onlinePlugin);
                if (local != null)
                {
                    DeleteOne(local);
                    RefreshLocalPlugins();
                }
            }
        }

        private void ToggleOne(LocalPluginInfo plugin)
        {
            if (SelectedInstance == null) return;

            string currentPath = plugin.FullPath;

            // ディレクトリまたはファイルが存在するか確認
            bool isDirectory = Directory.Exists(currentPath);
            bool isFile = File.Exists(currentPath);

            if (!isDirectory && !isFile)
            {
                ThemedMessageBox.Show($"{Translate.TargetNotFound}\r\n{currentPath}");
                return;
            }

            try
            {
                if (isDirectory)
                {
                    string parentDir = Path.GetDirectoryName(currentPath) ?? string.Empty;
                    string dirName = Path.GetFileName(currentPath);

                    if (plugin.IsEnabled)
                    {
                        // 有効 -> 無効：
                        // 1. フォルダ先頭に _ を付加
                        string newPath = currentPath;
                        if (!dirName.StartsWith("_"))
                        {
                            newPath = Path.Combine(parentDir, "_" + dirName);
                            Directory.Move(currentPath, newPath);
                            currentPath = newPath;
                        }
                        // 2. 内部の *.dll を *.dll.disabled にリネーム
                        if (Directory.Exists(currentPath))
                        {
                            foreach (var dll in Directory.GetFiles(currentPath, "*.dll", SearchOption.AllDirectories))
                            {
                                try { File.Move(dll, dll + ".disabled"); } catch { }
                            }
                        }
                        plugin.FullPath = currentPath;
                    }
                    else
                    {
                        // 無効 -> 有効：
                        // 1. フォルダ先頭の _ を除去
                        string newPath = currentPath;
                        if (dirName.StartsWith("_"))
                        {
                            string baseName = dirName.TrimStart('_');
                            newPath = Path.Combine(parentDir, baseName);
                            Directory.Move(currentPath, newPath);
                            currentPath = newPath;
                        }
                        // 2. 内部の *.dll.disabled を *.dll にリネーム
                        if (Directory.Exists(currentPath))
                        {
                            foreach (var dis in Directory.GetFiles(currentPath, "*.disabled", SearchOption.AllDirectories))
                            {
                                if (dis.EndsWith(".dll.disabled", StringComparison.OrdinalIgnoreCase))
                                {
                                    string orig = dis.Substring(0, dis.Length - ".disabled".Length);
                                    try { File.Move(dis, orig); } catch { }
                                }
                            }
                        }
                        plugin.FullPath = currentPath;
                    }
                }
                else
                {
                    // ファイルの場合：DLLファイルに.disabledを付け外し
                    if (plugin.IsEnabled)
                    {
                        // 有効 -> 無効
                        if (!currentPath.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                        {
                            string newPath = currentPath + ".disabled";
                            File.Move(currentPath, newPath);
                            plugin.FullPath = newPath;
                        }
                    }
                    else
                    {
                        // 無効 -> 有効
                        if (currentPath.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                        {
                            string newPath = currentPath.Substring(0, currentPath.Length - 9);
                            File.Move(currentPath, newPath);
                            plugin.FullPath = newPath;
                        }
                    }
                }

                plugin.NotifyPathChanged();
            }
            catch (Exception ex)
            {
                ThemedMessageBox.Show($"{Translate.RenameError}\r\n{ex.Message}");
            }
        }

        private void DeleteOne(LocalPluginInfo plugin)
        {
            try
            {
                // プラグイン名を取得（_プレフィックスや.disabled拡張子を除去）
                string pluginFileName = Path.GetFileName(plugin.FullPath);
                string actualName = pluginFileName;
                if (plugin.IsDirectory && pluginFileName.StartsWith("_"))
                {
                    actualName = pluginFileName.Substring(1);
                }
                else if (!plugin.IsDirectory && pluginFileName.EndsWith(".disabled"))
                {
                    actualName = pluginFileName.Substring(0, pluginFileName.Length - 9);
                }

                // プラグインの削除
                if (Directory.Exists(plugin.FullPath)) Directory.Delete(plugin.FullPath, true);
                else if (File.Exists(plugin.FullPath)) File.Delete(plugin.FullPath);

                // 統合info.jsonからエントリを削除
                if (SelectedInstance != null && !string.IsNullOrEmpty(SelectedInstance.PluginDirectory))
                {
                    RemoveFromCentralPluginsInfo(SelectedInstance.PluginDirectory, actualName);
                }
            }
            catch (Exception ex) { ThemedMessageBox.Show(ex.Message); }
        }

        // 統合info.jsonからプラグインエントリを削除するヘルパーメソッド
        private void RemoveFromCentralPluginsInfo(string pluginDirectory, string pluginName)
        {
            try
            {
                string centralInfoPath = Path.Combine(pluginDirectory, "info.json");
                if (!File.Exists(centralInfoPath)) return;

                var json = File.ReadAllText(centralInfoPath);
                var pluginsInfo = JsonSerializer.Deserialize<PluginsInfo>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (pluginsInfo != null)
                {
                    pluginsInfo.Plugins.RemoveAll(p => p.Name == pluginName);
                    SaveCentralPluginsInfo(pluginDirectory, pluginsInfo);
                }
            }
            catch (Exception ex)
            {
                ThemedMessageBox.Show(string.Format(Translate.CentralInfoDeleteFailed, ex.Message));
            }
        }

        private void BulkToggle_Click(object sender, RoutedEventArgs e)
        {
            var selected = LocalPluginList?.SelectedItems.Cast<LocalPluginInfo>().Where(p => p.IsSelectionValid).ToList()
                           ?? new List<LocalPluginInfo>();
            if (selected.Count == 0 || !EnsureYmmClosed()) return;
            foreach (var p in selected) ToggleOne(p);
            RefreshLocalPlugins();
        }

        private void TogglePlugin_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureYmmClosed())
            {
                RefreshLocalPlugins();
                return;
            }

            LocalPluginInfo? target = null;
            if (sender is FrameworkElement fe && fe.DataContext is LocalPluginInfo single)
            {
                target = single;
            }

            if (target == null) return;

            ToggleOne(target);
            RefreshLocalPlugins();
        }

        private void DeletePlugin_Click(object sender, RoutedEventArgs e)
        {
            // LocalPluginList でハイライト選択されている全アイテムを取得
            List<LocalPluginInfo> targets = new List<LocalPluginInfo>();
            if (LocalPluginList != null && LocalPluginList.SelectedItems.Count > 1)
            {
                targets = LocalPluginList.SelectedItems.Cast<LocalPluginInfo>().Where(p => p.IsSelectionValid).ToList();
            }
            else if (sender is FrameworkElement fe && fe.DataContext is LocalPluginInfo single)
            {
                targets.Add(single);
            }

            if (targets.Count == 0) return;

            if (!EnsureYmmClosed()) return;

            foreach (var plugin in targets)
                DeleteOne(plugin);

            RefreshLocalPlugins();
        }

                private void EnablePlugin_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureYmmClosed()) return;
            if (SelectedOnlinePlugin != null)
            {
                var local = FindLocalPlugin(SelectedOnlinePlugin);
                if (local != null && !local.IsEnabled) ToggleOne(local);
            }
            RefreshLocalPlugins();
        }

                private void DisablePlugin_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureYmmClosed()) return;
            if (SelectedOnlinePlugin != null)
            {
                var local = FindLocalPlugin(SelectedOnlinePlugin);
                if (local != null && local.IsEnabled) ToggleOne(local);
            }
            RefreshLocalPlugins();
        }

        private void TogglePluginEnabled_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedOnlinePlugin == null) return;
            var local = FindLocalPlugin(SelectedOnlinePlugin);
            if (local != null) { ToggleOne(local); RefreshLocalPlugins(); }
        }

                private void UninstallPlugin_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureYmmClosed()) return;
            if (SelectedOnlinePlugin != null)
            {
                var local = FindLocalPlugin(SelectedOnlinePlugin);
                if (local != null) { DeleteOne(local); RefreshLocalPlugins(); }
            }
        }

        private void RegenerateInfoJson_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedInstance == null || string.IsNullOrEmpty(SelectedInstance.PluginDirectory))
            {
                ThemedMessageBox.Show(Translate.InstanceNotSelected);
                return;
            }

            var result = ThemedMessageBox.Show(
                Translate.RegenerateConfirm,
                Translate.Confirm,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result != MessageBoxResult.Yes) return;

            try
            {
                var pluginsInfo = new PluginsInfo();

                // 個別のinfo.json/hub_info.jsonから情報を収集
                var dirs = Directory.GetDirectories(SelectedInstance.PluginDirectory);
                var files = Directory.GetFiles(SelectedInstance.PluginDirectory, "*.dll");

                foreach (var path in dirs.Concat(files))
                {
                    string pluginFileName = Path.GetFileName(path);
                    string actualName = pluginFileName;

                    // .disabledを除去
                    if (!Directory.Exists(path) && pluginFileName.EndsWith(".disabled"))
                    {
                        actualName = pluginFileName.Substring(0, pluginFileName.Length - 9);
                    }

                    // info.jsonまたはhub_info.jsonを探す
                    string oldInfoPath = string.Empty;
                    string oldHubInfoPath = string.Empty;

                    if (Directory.Exists(path))
                    {
                        oldInfoPath = Path.Combine(path, "info.json");
                        oldHubInfoPath = Path.Combine(path, "hub_info.json");
                    }
                    else
                    {
                        var dirName = Path.GetDirectoryName(path);
                        if (dirName != null)
                        {
                            string baseName = Path.GetFileNameWithoutExtension(path);
                            oldInfoPath = Path.Combine(dirName, baseName + ".info.json");
                            oldHubInfoPath = Path.Combine(dirName, baseName + ".hub_info.json");
                        }
                    }

                    HubInfo? hubInfo = null;
                    if (File.Exists(oldInfoPath))
                    {
                        try
                        {
                            var json = File.ReadAllText(oldInfoPath);
                            hubInfo = JsonSerializer.Deserialize<HubInfo>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        }
                        catch { }
                    }

                    if (hubInfo == null && File.Exists(oldHubInfoPath))
                    {
                        try
                        {
                            var json = File.ReadAllText(oldHubInfoPath);
                            hubInfo = JsonSerializer.Deserialize<HubInfo>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        }
                        catch { }
                    }

                    if (hubInfo != null)
                    {
                        pluginsInfo.Plugins.Add(new PluginMetadata
                        {
                            Name = actualName,
                            PortalName = hubInfo.PortalName,
                            Author = hubInfo.Author,
                            Version = hubInfo.Version,
                            Owner = hubInfo.Owner,
                            Repo = hubInfo.Repo
                        });
                    }
                }

                // 統合info.jsonを保存
                SaveCentralPluginsInfo(SelectedInstance.PluginDirectory, pluginsInfo);

                ThemedMessageBox.Show(string.Format(Translate.RegenerateSuccess, pluginsInfo.Plugins.Count));

                RefreshLocalPlugins();
            }
            catch (Exception ex)
            {
                ThemedMessageBox.Show(string.Format(Translate.RegenerateFailed, ex.Message));
            }
        }

        private async void ReloadPluginPortal_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // プラグインポータルを再読み込み
                await LoadOnlinePlugins(forceRefresh: true);
                RefreshLocalPlugins();
                ThemedMessageBox.Show(Translate.ReloadPortalSuccess);
            }
            catch (Exception ex)
            {
                ThemedMessageBox.Show(string.Format(Translate.ReloadPortalFailed, ex.Message));
            }
        }

        private void OpenPluginDirectoryRoot_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedInstance == null || string.IsNullOrEmpty(SelectedInstance.PluginDirectory)) return;

            try
            {
                if (Directory.Exists(SelectedInstance.PluginDirectory))
                {
                    System.Diagnostics.Process.Start("explorer.exe", SelectedInstance.PluginDirectory);
                }
                else
                {
                    ThemedMessageBox.Show(Translate.PluginFolderNotFound);
                }
            }
            catch (Exception ex)
            {
                ThemedMessageBox.Show(string.Format(Translate.FolderOpenError, ex.Message));
            }
        }

        private void OpenPluginFolder_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is PluginCatalogItem plugin)
            {
                var local = FindLocalPlugin(plugin);
                if (local != null && Directory.Exists(local.FullPath))
                {
                    try
                    {
                        System.Diagnostics.Process.Start("explorer.exe", local.FullPath);
                    }
                    catch (Exception ex)
                    {
                        ThemedMessageBox.Show(string.Format(Translate.FolderOpenError, ex.Message));
                    }
                }
                else
                {
                    ThemedMessageBox.Show(Translate.PluginFolderNotFound);
                }
            }
        }

        private void SortOrder_Changed(object sender, RoutedEventArgs e)
        {
            ApplySorting();
        }

        private void ApplySorting()
        {
            // Sorting is now handled by ApplyOnlinePluginFilter via step_891
            ApplyOnlinePluginFilter();
        }

        private LocalPluginInfo? FindLocalPlugin(PluginCatalogItem online)
        {
            return _allLocalPlugins?.FirstOrDefault(l =>
                (!string.IsNullOrEmpty(l.Owner) && !string.IsNullOrEmpty(online.Owner) &&
                 string.Equals(l.Owner, online.Owner, StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(l.Repo, online.Repo, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(online.Name) && string.Equals(l.DisplayName, online.Name, StringComparison.OrdinalIgnoreCase)));
        }
        private void BulkDelete_Click(object sender, RoutedEventArgs e)
        {
            var selected = LocalPluginList?.SelectedItems.Cast<LocalPluginInfo>().Where(p => p.IsSelectionValid).ToList()
                           ?? new List<LocalPluginInfo>();
            if (selected.Count == 0) return;
            if (!EnsureYmmClosed()) return;
            foreach (var p in selected) DeleteOne(p);
            RefreshLocalPlugins();
        }

        // OpenLocalPluginFolder_Clickメソッド
        private void OpenLocalPluginFolder_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is LocalPluginInfo plugin)
            {
                if (Directory.Exists(plugin.FullPath))
                {
                    try
                    {
                        System.Diagnostics.Process.Start("explorer.exe", plugin.FullPath);
                    }
                    catch (Exception ex)
                    {
                        ThemedMessageBox.Show(string.Format(Translate.FolderOpenError, ex.Message));
                    }
                }
                else
                {
                    ThemedMessageBox.Show(Translate.FolderNotFound);
                }
            }
        }

        private void GridViewColumnHeader_Click(object sender, RoutedEventArgs e)
        {
            if (sender is GridViewColumnHeader header && header.Column != null)
            {
                string? field = header.Tag as string ?? header.Content?.ToString();
                if (string.IsNullOrEmpty(field)) return;

                // プラグイン管理リストのソート
                var view = CollectionViewSource.GetDefaultView(LocalPlugins);
                if (view != null)
                {
                    // 同じフィールドなら方向を反転
                    if (field == _lastPluginSortField)
                    {
                        _lastPluginSortDirection = _lastPluginSortDirection == ListSortDirection.Ascending
                            ? ListSortDirection.Descending
                            : ListSortDirection.Ascending;
                    }
                    else
                    {
                        _lastPluginSortField = field;
                        _lastPluginSortDirection = ListSortDirection.Ascending;
                    }

                    view.SortDescriptions.Clear();
                    // プラグイン名は日本語順（DisplayNameSortKey）でソート
                    string sortField = field == "DisplayName" ? "DisplayNameSortKey" : field;
                    view.SortDescriptions.Add(new SortDescription(sortField, _lastPluginSortDirection));
                }
            }
        }


        private void ApplyCurrentSort()
        {
            var list = LocalPlugins.ToList();
            if (_lastSortField == "DisplayName")
                list = _lastSortDir == ListSortDirection.Ascending ? list.OrderBy(p => p.DisplayName.TrimStart('_')).ToList() : list.OrderByDescending(p => p.DisplayName.TrimStart('_')).ToList();
            else if (_lastSortField == "IsEnabled")
                list = _lastSortDir == ListSortDirection.Ascending ? list.OrderBy(p => p.IsEnabled).ThenBy(p => p.DisplayName.TrimStart('_')).ToList() : list.OrderByDescending(p => p.IsEnabled).ThenBy(p => p.DisplayName.TrimStart('_')).ToList();
            LocalPlugins.Clear();
            foreach (var p in list) LocalPlugins.Add(p);
        }

        private void LaunchYmm(InstanceInfo? instance, string args = "")
        {
            var target = instance ?? SelectedInstance;
            if (target == null || !File.Exists(target.ExePath)) return;
            Process.Start(new ProcessStartInfo(target.ExePath, args) { WorkingDirectory = target.RootDirectory, UseShellExecute = true });

            if (CloseOnLaunch)
            {
                Application.Current.Shutdown();
            }
        }


        private void ApplyLocalPluginFilter()
        {
            var filtered = _allLocalPlugins.Where(p =>
                string.IsNullOrWhiteSpace(LocalPluginSearchText) ||
                (p.DisplayName != null && p.DisplayName.Contains(LocalPluginSearchText, StringComparison.OrdinalIgnoreCase)) ||
                (p.Author != null && p.Author.Contains(LocalPluginSearchText, StringComparison.OrdinalIgnoreCase)) ||
                (p.Version != null && p.Version.Contains(LocalPluginSearchText, StringComparison.OrdinalIgnoreCase)));

            IEnumerable<LocalPluginInfo> sorted = LocalPluginSortIndex switch
            {
                0 => LocalPluginSortAscending ? filtered.OrderBy(p => p.DisplayNameSortKey) : filtered.OrderByDescending(p => p.DisplayNameSortKey),
                1 => LocalPluginSortAscending ? filtered.OrderBy(p => p.IsEnabled).ThenBy(p => p.DisplayNameSortKey) : filtered.OrderByDescending(p => p.IsEnabled).ThenBy(p => p.DisplayNameSortKey),
                2 => LocalPluginSortAscending ? filtered.OrderBy(p => p.Author) : filtered.OrderByDescending(p => p.Author),
                3 => LocalPluginSortAscending ? filtered.OrderBy(p => p.Type) : filtered.OrderByDescending(p => p.Type),
                4 => LocalPluginSortAscending ? filtered.OrderBy(p => p.Version) : filtered.OrderByDescending(p => p.Version),
                5 => LocalPluginSortAscending ? filtered.OrderBy(p => p.PublishedAt) : filtered.OrderByDescending(p => p.PublishedAt),
                6 => LocalPluginSortAscending ? filtered.OrderBy(p => p.DownloadedAt) : filtered.OrderByDescending(p => p.DownloadedAt),
                _ => LocalPluginSortAscending ? filtered.OrderBy(p => p.DisplayNameSortKey) : filtered.OrderByDescending(p => p.DisplayNameSortKey),
            };

            LocalPlugins.Clear();
            foreach (var p in sorted) LocalPlugins.Add(p);
        }

        private void InstanceLaunchOrKill_Click(object sender, RoutedEventArgs e)
        {
            var instance = (sender as FrameworkElement)?.DataContext as InstanceInfo;
            if (instance == null) return;
            if (instance.IsRunning)
            {
                // 起動中 → 強制終了
                if (string.IsNullOrEmpty(instance.ExePath)) return;
                string procName = Path.GetFileNameWithoutExtension(instance.ExePath);
                var procs = Process.GetProcessesByName(procName)
                    .Where(p =>
                    {
                        try { return string.Equals(p.MainModule?.FileName, instance.ExePath, StringComparison.OrdinalIgnoreCase); }
                        catch { return false; }
                    }).ToList();
                foreach (var proc in procs) { try { proc.Kill(); } catch { } }
                instance.IsRunning = false;
            }
            else
            {
                // 停止中 → 起動
                LaunchYmm(instance);
            }
        }

        private void InstanceLaunch_Click(object sender, RoutedEventArgs e)
        {
            var instance = (sender as FrameworkElement)?.DataContext as InstanceInfo;
            LaunchYmm(instance);
        }

        private void InstanceLaunchLastProject_Click(object sender, RoutedEventArgs e)
        {
            var instance = (sender as FrameworkElement)?.DataContext as InstanceInfo;
            LaunchYmm(instance, "OpenLatestProject");
        }

        private void InstanceCreateNewProject_Click(object sender, RoutedEventArgs e)
        {
            var instance = (sender as FrameworkElement)?.DataContext as InstanceInfo;
            LaunchYmm(instance, "CreateNewProject");
        }
        private void ForceKillInstance_Click(object sender, RoutedEventArgs e)
        {
            var instance = (sender as FrameworkElement)?.DataContext as InstanceInfo;
            if (instance == null || string.IsNullOrEmpty(instance.ExePath)) return;

            string procName = Path.GetFileNameWithoutExtension(instance.ExePath);
            var processes = Process.GetProcessesByName(procName)
                .Where(p =>
                {
                    try { return string.Equals(p.MainModule?.FileName, instance.ExePath, StringComparison.OrdinalIgnoreCase); }
                    catch { return false; }
                })
                .ToArray();

            foreach (var p in processes)
            {
                try { p.Kill(); } catch { }
            }
        }
        private void LaunchInstance_Click(object sender, RoutedEventArgs e)
        {
            LaunchYmm(SelectedInstance);
        }

        private void LaunchLastProject_Click(object sender, RoutedEventArgs e)
        {
            LaunchYmm(SelectedInstance, "OpenLatestProject");
        }

        private void CreateNewProject_Click(object sender, RoutedEventArgs e)
        {
            LaunchYmm(SelectedInstance, "CreateNewProject");
        }
        private void OpenFolder_Click(object sender, RoutedEventArgs e) { if (SelectedInstance != null) Process.Start("explorer.exe", SelectedInstance.RootDirectory); }
        private void InstanceSettings_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedInstance == null || !SelectedInstance.IsRealInstance) return;
            var dlg = new InstanceSettingsDialog(SelectedInstance) { Owner = this };
            dlg.ShowDialog();
            SaveAll();
        }

        /// <summary>引き継ぎ対象ファイルをコピーする（新規DL時・再引き継ぎ共通）</summary>
        private void CopyInheritedSettings(System.Collections.Generic.List<string> files, InstanceInfo target)
        {
            if (SelectedInstance == null || string.IsNullOrEmpty(SelectedInstance.ExePath)) return;
            try
            {
                // コピー元：現在選択インスタンスの最新バージョンフォルダ
                string srcSettings = Path.Combine(SelectedInstance.RootDirectory, "user", "setting");
                string srcBase = srcSettings;
                if (Directory.Exists(srcSettings))
                {
                    var vDirs = new DirectoryInfo(srcSettings).GetDirectories()
                        .OrderByDescending(d => d.LastWriteTime).ToArray();
                    if (vDirs.Length > 0) srcBase = vDirs[0].FullName;
                }

                // コピー先：新インスタンスの最新バージョンフォルダ
                string dstSettings = Path.Combine(target.RootDirectory, "user", "setting");
                string dstBase = dstSettings;
                if (Directory.Exists(dstSettings))
                {
                    var vDirs = new DirectoryInfo(dstSettings).GetDirectories()
                        .OrderByDescending(d => d.LastWriteTime).ToArray();
                    if (vDirs.Length > 0) dstBase = vDirs[0].FullName;
                }
                if (!Directory.Exists(dstBase)) Directory.CreateDirectory(dstBase);

                foreach (var fn in files)
                {
                    string src = Path.Combine(srcBase, fn);
                    string dst = Path.Combine(dstBase, fn);
                    if (File.Exists(src)) File.Copy(src, dst, overwrite: true);
                }
            }
            catch (Exception ex)
            {
                ThemedMessageBox.Show($"{Translate.InheritFailed}\r\n{ex.Message}");
            }
        }
        private void AddProjectDir_Click(object sender, RoutedEventArgs e)
        {
            var d = new OpenFolderDialog();
            if (d.ShowDialog() == true)
            {
                if (!ProjectDirectories.Contains(d.FolderName))
                {
                    ProjectDirectories.Add(d.FolderName);
                    SaveAll();
                    RefreshRecentProjects();
                }
            }
        }
        private void RemoveProjectDir_Click(object sender, RoutedEventArgs e)
        {
            if (ProjectDirListBox.SelectedItem is string dir)
            {
                ProjectDirectories.Remove(dir);
                SaveAll();
                RefreshRecentProjects();
            }
        }

        private void OpenWatchFolder_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is string dir && Directory.Exists(dir))
                Process.Start("explorer.exe", dir);
        }
        private void OpenProject_Click(object sender, RoutedEventArgs e)
        {
            if (ProjectGrid.SelectedItem is ProjectFileItem project)
                LaunchYmm(SelectedInstance, $"\"{project.FullPath}\"");
        }
        private void ResetProjectFilters_Click(object sender, RoutedEventArgs e)
        {
            ProjectSearchText = string.Empty;
            ShowYmmp = true;
            ShowYmmpx = true;
            ShowYmmx = true;
            RefreshRecentProjects();
        }

        // ==========================================
        // プラグインポータル フィルタ・ソート・ページネーション (完全版)
        // ==========================================
        private void SelectAllPortalCards_Click(object sender, RoutedEventArgs e)
        {
            foreach (var plugin in OnlinePlugins) plugin.IsSelected = true;
            UpdatePortalSelectionBar();
        }

        private bool _isApplyingPortalFilter = false;

        private void PluginTypeFilter_Click(object sender, RoutedEventArgs e)
        {
            ApplyOnlinePluginFilter(resetPage: true);
        }

        private void UpdateCategoryFilterCounts()
        {
            if (_allOnlinePlugins == null) return;

            // YML に新しいカテゴリが含まれていれば自動追加
            foreach (var plugin in _allOnlinePlugins)
            {
                foreach (var t in SplitPluginTypes(plugin.Type))
                {
                    AddPluginTypeFilterItem(t, true);
                }
            }

            foreach (var filter in PluginTypeFilters)
            {
                filter.Count = _allOnlinePlugins.Count(p =>
                    SplitPluginTypes(p.Type).Any(t =>
                        string.Equals(t, filter.InternalName, StringComparison.OrdinalIgnoreCase)));
            }

            // 配布サイト動的フィルターの集計・更新
            var siteGroups = _allOnlinePlugins
                .GroupBy(p => string.IsNullOrWhiteSpace(p.SiteTag) ? Translate.Others : p.SiteTag)
                .OrderByDescending(g => g.Count())
                .ToList();

            var currentStates = PluginSiteFilters.ToDictionary(f => f.SiteName, f => f.IsSelected, StringComparer.OrdinalIgnoreCase);

            PluginSiteFilters.Clear();
            foreach (var g in siteGroups)
            {
                bool isSelected = currentStates.TryGetValue(g.Key, out bool sel) ? sel : true;
                PluginSiteFilters.Add(new PluginSiteFilterItem
                {
                    SiteName = g.Key,
                    Count = g.Count(),
                    IsSelected = isSelected
                });
            }

            OnPropertyChanged(nameof(PortalSiteGitHubText));
            OnPropertyChanged(nameof(PortalSiteBoothText));
            OnPropertyChanged(nameof(PortalSiteInfoText));
            OnPropertyChanged(nameof(PortalSiteOtherText));
            PortalFilteredVsTotalText = string.Format(Translate.FilteredItemCount, PortalTotalCount, _allOnlinePlugins.Count);
        }

        private void ApplyOnlinePluginFilter(bool resetPage = false)
        {
            if (_isApplyingPortalFilter) return;
            if (OnlinePlugins == null || _allOnlinePlugins == null) return;

            _isApplyingPortalFilter = true;
            try
            {
                var selectedTypes = PluginTypeFilters
                    .Where(f => f.IsSelected)
                    .Select(f => f.InternalName)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                var selectedSites = PluginSiteFilters.Count > 0
                    ? PluginSiteFilters.Where(f => f.IsSelected).Select(f => f.SiteName).ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : null;

                var query = OnlinePluginSearchText?.Trim() ?? "";

                var filtered = _allOnlinePlugins.Where(p =>
                {
                    // 検索フィルタ（アロケーションを抑えた高速大文字小文字無視比較）
                    if (!string.IsNullOrEmpty(query))
                    {
                        bool matchesSearch =
                            (p.Name?.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
                            (p.Repo?.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
                            (p.Author?.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
                            (p.Description?.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
                            (p.LatestVersionName?.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
                            (p.LocalVersion?.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
                            (p.Tags != null && p.Tags.Any(t => t != null && t.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0));

                        if (!matchesSearch) return false;
                    }

                    // タイプフィルタ（カンマ区切りの複数カテゴリに対応）
                    if (selectedTypes.Count > 0)
                    {
                        if (!SplitPluginTypes(p.Type).Any(t => selectedTypes.Contains(t))) return false;
                    }

                    // 状況フィルター (0:すべて, 1:インストール済み, 2:未インストール, 3:更新あり)
                    if (PortalInstallFilterIndex == 1 && !p.IsInstalled) return false;
                    if (PortalInstallFilterIndex == 2 && p.IsInstalled) return false;
                    if (PortalInstallFilterIndex == 3 && !p.HasUpdate) return false;

                    // 配布ステータス (0:すべて, 1:配布中, 2:配布終了)
                    if (PortalStatusIndex == 1 && !p.IsEnabled) return false;
                    if (PortalStatusIndex == 2 && p.IsEnabled) return false;

                    // 配布サイト動的フィルター
                    if (selectedSites != null)
                    {
                        string tag = string.IsNullOrWhiteSpace(p.SiteTag) ? Translate.Others : p.SiteTag;
                        if (!selectedSites.Contains(tag)) return false;
                    }

                    return true;
                });

                // 並び替え (0:公開日, 1:更新日, 2:名前, 3:作者, 4:カテゴリ, 5:価格, 6:配布元)
                IEnumerable<PluginCatalogItem> sorted = PortalSortFieldIndex switch
                {
                    0 => PortalSortAscending ? filtered.OrderBy(p => p.FirstPublishedAt) : filtered.OrderByDescending(p => p.FirstPublishedAt),
                    1 => PortalSortAscending ? filtered.OrderBy(p => p.LatestPublishedAt) : filtered.OrderByDescending(p => p.LatestPublishedAt),
                    2 => PortalSortAscending ? filtered.OrderBy(p => p.Name) : filtered.OrderByDescending(p => p.Name),
                    3 => PortalSortAscending ? filtered.OrderBy(p => p.Author) : filtered.OrderByDescending(p => p.Author),
                    4 => PortalSortAscending ? filtered.OrderBy(p => p.DisplayType) : filtered.OrderByDescending(p => p.DisplayType),
                    5 => PortalSortAscending ? filtered.OrderBy(p => p.Price) : filtered.OrderByDescending(p => p.Price),
                    6 => PortalSortAscending ? filtered.OrderBy(p => p.SiteTag) : filtered.OrderByDescending(p => p.SiteTag),
                    _ => PortalSortAscending ? filtered.OrderBy(p => p.FirstPublishedAt) : filtered.OrderByDescending(p => p.FirstPublishedAt),
                };

                var list = sorted.ToList();
                PortalTotalCount = list.Count;
                PortalFilteredVsTotalText = string.Format(Translate.FilteredItemCount, PortalTotalCount, _allOnlinePlugins.Count);

                if (!_filteredOnlinePlugins.SequenceEqual(list))
                {
                    _filteredOnlinePlugins = list;
                    OnlinePlugins.Clear();
                    foreach (var p in list) OnlinePlugins.Add(p);
                    RebuildPortalCardRows();
                }
            }
            finally
            {
                _isApplyingPortalFilter = false;
            }
        }

        private void RebuildPortalCardRows()
        {
            int cols = Math.Max(1, _portalColumnCount);
            PortalCardRows.Clear();
            for (int i = 0; i < _filteredOnlinePlugins.Count; i += cols)
            {
                int count = Math.Min(cols, _filteredOnlinePlugins.Count - i);
                PortalCardRows.Add(_filteredOnlinePlugins.GetRange(i, count));
            }
        }

        // ==========================================
        // プラグインポータル プロパティ＆イベントハンドラ
        // ==========================================
        private int _portalStatusIndex = 0; // 0:すべて, 1:配布中, 2:配布終了
        public int PortalStatusIndex
        {
            get => _portalStatusIndex;
            set
            {
                if (_portalStatusIndex == value) return;
                _portalStatusIndex = value;
                OnPropertyChanged(nameof(PortalStatusIndex));
                ApplyOnlinePluginFilter(resetPage: true);
            }
        }

        private bool _portalSiteGitHub = true;
        public bool PortalSiteGitHub { get => _portalSiteGitHub; set { _portalSiteGitHub = value; OnPropertyChanged(nameof(PortalSiteGitHub)); } }
        private bool _portalSiteBooth = true;
        public bool PortalSiteBooth { get => _portalSiteBooth; set { _portalSiteBooth = value; OnPropertyChanged(nameof(PortalSiteBooth)); } }
        private bool _portalSiteInfo = true;
        public bool PortalSiteInfo { get => _portalSiteInfo; set { _portalSiteInfo = value; OnPropertyChanged(nameof(PortalSiteInfo)); } }
        private bool _portalSiteOther = true;
        public bool PortalSiteOther { get => _portalSiteOther; set { _portalSiteOther = value; OnPropertyChanged(nameof(PortalSiteOther)); } }

        public string PortalSiteGitHubText => $"GitHub ({_allOnlinePlugins?.Count(p => p.IsGitHub) ?? 0})";
        public string PortalSiteBoothText => $"Booth ({_allOnlinePlugins?.Count(p => p.IsBooth) ?? 0})";
        public string PortalSiteInfoText => string.Format(Translate.SiteItemCount, Translate.InformationSite, _allOnlinePlugins?.Count(p => p.SiteTag == Translate.InformationSite) ?? 0);
        public string PortalSiteOtherText => string.Format(Translate.SiteItemCount, Translate.Others, _allOnlinePlugins?.Count(p => !p.IsGitHub && !p.IsBooth && p.SiteTag != Translate.InformationSite) ?? 0);

        private string _ymm4LatestVersionText = Translate.Ymm4LatestVersionLoading;
        public string Ymm4LatestVersionText
        {
            get => _ymm4LatestVersionText;
            set { _ymm4LatestVersionText = value; OnPropertyChanged(nameof(Ymm4LatestVersionText)); }
        }

        private string _portalFilteredVsTotalText = string.Format(Translate.FilteredItemCount, 0, 0);
        public string PortalFilteredVsTotalText
        {
            get => _portalFilteredVsTotalText;
            set { _portalFilteredVsTotalText = value; OnPropertyChanged(nameof(PortalFilteredVsTotalText)); }
        }

        private bool _portalIsLoading = false;
        public bool PortalIsLoading
        {
            get => _portalIsLoading;
            set { _portalIsLoading = value; OnPropertyChanged(nameof(PortalIsLoading)); }
        }

        private int _portalUpdateCount = 0;
        public int PortalUpdateCount
        {
            get => _portalUpdateCount;
            set
            {
                if (_portalUpdateCount == value) return;
                _portalUpdateCount = value;
                OnPropertyChanged(nameof(PortalUpdateCount));
                OnPropertyChanged(nameof(HasPortalUpdates));
                OnPropertyChanged(nameof(PortalUpdateAllText));
            }
        }
        public bool HasPortalUpdates => _portalUpdateCount > 0;
        public string PortalUpdateAllText => _portalUpdateCount > 0
            ? string.Format(Translate.UpdateAllCount, _portalUpdateCount)
            : Translate.UpdateAll;

        private int _portalSortFieldIndex = 0; // 0:公開日, 1:更新日, 2:名前, 3:作者, 4:カテゴリ, 5:価格, 6:配布元
        public int PortalSortFieldIndex
        {
            get => _portalSortFieldIndex;
            set
            {
                if (_portalSortFieldIndex == value) return;
                _portalSortFieldIndex = value;
                OnPropertyChanged(nameof(PortalSortFieldIndex));
                ApplyOnlinePluginFilter(resetPage: true);
            }
        }
        private bool _portalSortAscending = false; // デフォルトは降順（最新→最古）
        public bool PortalSortAscending
        {
            get => _portalSortAscending;
            set
            {
                if (_portalSortAscending == value) return;
                _portalSortAscending = value;
                OnPropertyChanged(nameof(PortalSortAscending));
                ApplyOnlinePluginFilter(resetPage: true);
            }
        }

        private int _portalTotalCount = 0;
        public int PortalTotalCount { get => _portalTotalCount; set { _portalTotalCount = value; OnPropertyChanged(nameof(PortalTotalCount)); } }

        private int _portalInstallFilterIndex = 0; // 0:すべて, 1:インストール済み, 2:未インストール, 3:更新あり
        public int PortalInstallFilterIndex
        {
            get => _portalInstallFilterIndex;
            set
            {
                if (_portalInstallFilterIndex == value) return;
                _portalInstallFilterIndex = value;
                OnPropertyChanged(nameof(PortalInstallFilterIndex));
                ApplyOnlinePluginFilter(resetPage: true);
            }
        }

        private double _portalCardWidth = 260;
        public double PortalCardWidth { get => _portalCardWidth; set { _portalCardWidth = value; OnPropertyChanged(nameof(PortalCardWidth)); } }

        private bool _portalSelectionBarVisible = false;
        public bool PortalSelectionBarVisible { get => _portalSelectionBarVisible; set { _portalSelectionBarVisible = value; OnPropertyChanged(nameof(PortalSelectionBarVisible)); } }
        private int _portalSelectedCount = 0;
        public int PortalSelectedCount { get => _portalSelectedCount; set { _portalSelectedCount = value; OnPropertyChanged(nameof(PortalSelectedCount)); } }
        private int _portalGitHubCount = 0;
        public int PortalGitHubCount { get => _portalGitHubCount; set { _portalGitHubCount = value; OnPropertyChanged(nameof(PortalGitHubCount)); } }
        private int _portalExternalCount = 0;
        public int PortalExternalCount { get => _portalExternalCount; set { _portalExternalCount = value; OnPropertyChanged(nameof(PortalExternalCount)); } }

        // ローカルプラグインソートプロパティ
        private int _localPluginSortIndex = 0;
        public int LocalPluginSortIndex
        {
            get => _localPluginSortIndex;
            set
            {
                _localPluginSortIndex = value;
                OnPropertyChanged(nameof(LocalPluginSortIndex));
                _lastPluginSortField = value switch
                {
                    1 => "IsEnabled",
                    2 => "Author",
                    3 => "DisplayType",
                    4 => "Version",
                    5 => "DisplayPublishedAt",
                    6 => "DisplayDownloadedAt",
                    _ => "DisplayName"
                };
                ApplyLocalPluginFilter();
            }
        }

        private bool _localPluginSortAscending = true;
        public bool LocalPluginSortAscending
        {
            get => _localPluginSortAscending;
            set
            {
                _localPluginSortAscending = value;
                _lastPluginSortDirection = value ? ListSortDirection.Ascending : ListSortDirection.Descending;
                OnPropertyChanged(nameof(LocalPluginSortAscending));
                ApplyLocalPluginFilter();
            }
        }

        private void LocalPluginSort_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (sender is ComboBox cb)
                LocalPluginSortIndex = cb.SelectedIndex;
        }

        private void LocalPluginSortOrder_Click(object sender, RoutedEventArgs e)
        {
            LocalPluginSortAscending = !LocalPluginSortAscending;
        }

        private void LocalPluginHeader_Click(object sender, RoutedEventArgs e)
        {
            if (e.OriginalSource is GridViewColumnHeader header && header.Column != null)
            {
                string? headerText = header.Column.Header?.ToString();
                if (headerText != null)
                {
                    if (headerText == Translate.PluginName || headerText == "プラグイン名") SetLocalPluginSort(0);
                    else if (headerText == Translate.StatusColumn || headerText == "状態") SetLocalPluginSort(1);
                    else if (headerText == Translate.AuthorColumn || headerText == "作者") SetLocalPluginSort(2);
                    else if (headerText == Translate.TypeColumn || headerText == "タイプ") SetLocalPluginSort(3);
                    else if (headerText == Translate.VersionColumn || headerText == "バージョン") SetLocalPluginSort(4);
                    else if (headerText == Translate.PublishedAt || headerText == "公開日時") SetLocalPluginSort(5);
                    else if (headerText == Translate.DownloadedAt || headerText == "DL日時") SetLocalPluginSort(6);
                }
            }
        }

        private void SetLocalPluginSort(int sortIndex)
        {
            if (LocalPluginSortIndex == sortIndex)
                LocalPluginSortAscending = !LocalPluginSortAscending;
            else
                LocalPluginSortIndex = sortIndex;
        }

        private void SelectAllTypeFilters_Click(object sender, RoutedEventArgs e)
        {
            _isApplyingPortalFilter = true;
            try { foreach (var t in PluginTypeFilters) t.IsSelected = true; }
            finally { _isApplyingPortalFilter = false; }
            ApplyOnlinePluginFilter(resetPage: true);
        }

        private void ClearAllTypeFilters_Click(object sender, RoutedEventArgs e)
        {
            _isApplyingPortalFilter = true;
            try { foreach (var t in PluginTypeFilters) t.IsSelected = false; }
            finally { _isApplyingPortalFilter = false; }
            ApplyOnlinePluginFilter(resetPage: true);
        }

        private void SelectAllSiteFilters_Click(object sender, RoutedEventArgs e)
        {
            foreach (var s in PluginSiteFilters) s.IsSelected = true;
            PortalSiteGitHub = true;
            PortalSiteBooth = true;
            PortalSiteInfo = true;
            PortalSiteOther = true;
            ApplyOnlinePluginFilter(resetPage: true);
        }

        private void ClearAllSiteFilters_Click(object sender, RoutedEventArgs e)
        {
            foreach (var s in PluginSiteFilters) s.IsSelected = false;
            PortalSiteGitHub = false;
            PortalSiteBooth = false;
            PortalSiteInfo = false;
            PortalSiteOther = false;
            ApplyOnlinePluginFilter(resetPage: true);
        }

        private void PortalClearSearch_Click(object sender, RoutedEventArgs e)
        {
            _portalSearchDebounceTimer?.Stop();
            _onlinePluginSearchText = string.Empty;
            OnPropertyChanged(nameof(OnlinePluginSearchText));
            ApplyOnlinePluginFilter(resetPage: true);
        }

        private void PortalStatusFilter_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (sender is ComboBox cb && cb.SelectedIndex >= 0)
                PortalStatusIndex = cb.SelectedIndex;
        }

        private void ResetPortalFilters_Click(object sender, RoutedEventArgs e)
        {
            _isApplyingPortalFilter = true;
            try
            {
                OnlinePluginSearchText = string.Empty;
                foreach (var t in PluginTypeFilters) t.IsSelected = true;
                foreach (var s in PluginSiteFilters) s.IsSelected = true;
                PortalSiteGitHub = true;
                PortalSiteBooth = true;
                PortalSiteInfo = true;
                PortalSiteOther = true;
                PortalStatusIndex = 0;
                PortalInstallFilterIndex = 0;
                PortalSortFieldIndex = 0;
                PortalSortAscending = false; // デフォルトは降順
            }
            finally
            {
                _isApplyingPortalFilter = false;
            }
            ApplyOnlinePluginFilter(resetPage: true);
        }

        // ==========================================
        // 設定タブ 除外ディレクトリ一覧
        // ==========================================
        public ObservableCollection<string> ExcludeDirectories { get; set; } = new ObservableCollection<string>();

        private void AddExcludeDir_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFolderDialog();
            if (dlg.ShowDialog() == true)
            {
                if (!ExcludeDirectories.Contains(dlg.FolderName))
                {
                    ExcludeDirectories.Add(dlg.FolderName);
                    _currentSettings.ExcludeDirectories = ExcludeDirectories.ToList();
                    _settingsManager.Save(_currentSettings);
                    RefreshRecentProjects();
                }
            }
        }

        private void RemoveExcludeDir_Click(object sender, RoutedEventArgs e)
        {
            if (ExcludeDirListBox.SelectedItem is string selected)
            {
                ExcludeDirectories.Remove(selected);
                _currentSettings.ExcludeDirectories = ExcludeDirectories.ToList();
                _settingsManager.Save(_currentSettings);
                RefreshRecentProjects();
            }
        }

        // ==========================================
        // プラグインポータル ハンドラ & UI 連携
        // ==========================================
        public ObservableCollection<PluginSiteFilterItem> PluginSiteFilters { get; set; } = new ObservableCollection<PluginSiteFilterItem>();

        private void PortalSearch_Click(object sender, RoutedEventArgs e)
        {
            _portalSearchDebounceTimer?.Stop();
            ApplyOnlinePluginFilter(resetPage: true);
        }
        private void PortalRefresh_Click(object sender, RoutedEventArgs e) => _ = LoadOnlinePlugins(forceRefresh: true);

        private void PluginSiteFilter_Click(object sender, RoutedEventArgs e) => ApplyOnlinePluginFilter(resetPage: true);
        private void PortalInstallFilter_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (sender is ComboBox cb && cb.SelectedIndex >= 0)
                PortalInstallFilterIndex = cb.SelectedIndex;
        }
        private void PortalSort_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (sender is ComboBox cb && cb.SelectedIndex >= 0)
                PortalSortFieldIndex = cb.SelectedIndex;
        }
        private void PortalSortOrder_Click(object sender, RoutedEventArgs e) => PortalSortAscending = !PortalSortAscending;

        private async void UpdateAllPlugins_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedInstance == null || string.IsNullOrEmpty(SelectedInstance.RootDirectory))
            {
                ThemedMessageBox.Show(Translate.InstanceNotSelected, Translate.Confirm, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var targets = GetUpdatablePlugins();
            if (targets.Count == 0)
            {
                ThemedMessageBox.Show(Translate.NoPluginsToUpdate, Translate.Confirm, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            const int maxPreview = 15;
            var previewLines = targets.Take(maxPreview).Select(p =>
            {
                var latest = GetLatestDownloadableRelease(p)?.TagName ?? p.LatestVersionName;
                return $"• {p.Name} ({p.LocalVersion} → {latest})";
            }).ToList();
            if (targets.Count > maxPreview)
            {
                previewLines.Add(string.Format(Translate.AndMoreItems, targets.Count - maxPreview));
            }

            var message = string.Format(Translate.UpdateAllConfirm.Replace("\\n", "\n"), targets.Count, string.Join("\n", previewLines));
            if (ThemedMessageBox.Show(message, Translate.UpdateAll, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            await ExecuteBulkDownload(targets, new List<InstanceInfo> { SelectedInstance });
        }

        /// <summary>起動中インスタンスを強制終了する</summary>
        private void InstanceKill_Click(object sender, RoutedEventArgs e)
        {
            var instance = (sender as FrameworkElement)?.DataContext as InstanceInfo;
            if (instance == null || string.IsNullOrEmpty(instance.ExePath)) return;
            string procName = Path.GetFileNameWithoutExtension(instance.ExePath);
            var procs = Process.GetProcessesByName(procName)
                .Where(p =>
                {
                    try { return string.Equals(p.MainModule?.FileName, instance.ExePath, StringComparison.OrdinalIgnoreCase); }
                    catch { return false; }
                })
                .ToList();
            foreach (var proc in procs)
            {
                try { proc.Kill(); } catch { }
            }
            instance.IsRunning = false;
        }

        /// <summary>編集データフォルダ一覧から選択項目をエクスプローラーで開く</summary>
        private void OpenProjectDirFolder_Click(object sender, RoutedEventArgs e)
        {
            if (ProjectDirListBox.SelectedItem is string path && Directory.Exists(path))
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true }); } catch { }
            }
        }

        /// <summary>除外フォルダ一覧から選択項目をエクスプローラーで開く</summary>
        private void OpenExcludeDirFolder_Click(object sender, RoutedEventArgs e)
        {
            if (ExcludeDirListBox.SelectedItem is string path && Directory.Exists(path))
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true }); } catch { }
            }
        }

        /// <summary>饅頭遣いのおもちゃ箱のプラグインリストを開く</summary>
        private void OpenManjuboxPluginList_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo("https://manjubox.net/ymm4/faq/plugin/list/") { UseShellExecute = true }); } catch { }
        }

        /// <summary>起動タブのプラグイン更新通知／全更新ボタン。更新があれば全更新、なければ再確認する。</summary>
        private async void PluginUpdateButton_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedInstance == null || !SelectedInstance.IsRealInstance) return;

            if (HasPortalUpdates)
            {
                UpdateAllPlugins_Click(sender, e);
                return;
            }

            await LoadOnlinePlugins(forceRefresh: true);
            RefreshLocalPlugins();
            UpdatePortalUpdateSummary();
        }

        /// <summary>選択中インスタンスのYMM4アップデートを確認する。</summary>
        private async void CheckSelectedInstanceYmmUpdate_Click(object sender, RoutedEventArgs e)
        {
            var instance = SelectedInstance;
            if (instance == null || !instance.IsRealInstance) return;

            await CheckYmmUpdates();
            if (instance.HasUpdate)
                ShowUpdateInfoForInstance(instance);
        }

        /// <summary>指定インスタンスのYMM4アップデート情報を表示する</summary>
        private void ShowUpdateInfoForInstance(InstanceInfo instance)
        {
            string localVersionText = instance.GetLocalVersion() ?? "?";
            Version.TryParse(localVersionText, out var localV);
            var latestVersion = _ymmUpdates.Count > 0 ? _ymmUpdates[0].Version : null;
            var filteredUpdates = _ymmUpdates
                .Where(u => u.Version > localV && (latestVersion == null || u.Version <= latestVersion))
                .ToList();
            if (filteredUpdates.Count == 0) return;
            var dlg = new YmmUpdateDialog(
                instanceName: instance.Name,
                localVersion: localVersionText,
                latestVersion: latestVersion,
                updates: filteredUpdates)
            { Owner = this };

            if (dlg.ShowDialog() == true && dlg.ExecuteUpdate && latestVersion != null)
            {
                ExecuteYmm4Update(instance, latestVersion);
            }
        }

        /// <summary>指定インスタンスのYMM4を指定バージョンへ更新／変更する</summary>
        private void ExecuteYmm4Update(InstanceInfo instance, Version targetVersion)
        {
            if (!instance.IsRealInstance || !File.Exists(instance.ExePath)) return;

            bool isLite = Ymm4UpdaterService.DetectIsLite(instance.RootDirectory);
            var progressWin = new YmmUpdateProgressWindow(instance, targetVersion, isLite, launchAfterUpdate: false)
            {
                Owner = this
            };
            progressWin.ShowDialog();

            if (progressWin.Succeeded)
            {
                var latestKnown = _ymmUpdates.Count > 0 ? _ymmUpdates[0].Version : targetVersion;
                string updatedVerText = progressWin.LaunchedExternalUpdater
                    ? targetVersion.ToString()
                    : instance.GetLocalVersion();
                if (Version.TryParse(updatedVerText, out var updatedV) && latestKnown != null)
                {
                    instance.HasUpdate = latestKnown > updatedV;
                }
            }
        }

        private void PortalScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.NewSize.Width > 0)
            {
                double availableWidth = e.NewSize.Width - 32;
                int columns = Math.Max(1, (int)(availableWidth / 330));
                PortalCardWidth = Math.Max(280, (availableWidth / columns) - 16);
                if (columns != _portalColumnCount)
                {
                    _portalColumnCount = columns;
                    RebuildPortalCardRows();
                }
            }
        }

        private void PortalCardHeader_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is PluginCatalogItem plugin)
            {
                var dialog = new PluginDetailDialog(plugin, this) { Owner = this };
                dialog.ShowDialog();
            }
        }

        private void PortalCardCheck_Click(object sender, RoutedEventArgs e) => UpdatePortalSelectionBar();

        private async void PortalCardPrimaryAction_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is PluginCatalogItem item)
            {
                if (item.IsGitHub)
                {
                    if (!item.AllReleasesLoaded)
                    {
                        await EnsureReleaseDetailsLoadedAsync(item);
                    }
                    var dlg = new VersionSelectDialog(item, this) { Owner = this };
                    dlg.ShowDialog();
                }
                else if (!string.IsNullOrEmpty(item.BestSiteUrl))
                {
                    try { Process.Start(new ProcessStartInfo(item.BestSiteUrl) { UseShellExecute = true }); } catch { }
                }
                else if (!string.IsNullOrEmpty(item.Url))
                {
                    try { Process.Start(new ProcessStartInfo(item.Url) { UseShellExecute = true }); } catch { }
                }
            }
        }

        private async void PortalCardUpdate_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is PluginCatalogItem plugin)
            {
                if (plugin.IsDirectDownloadSupported)
                {
                    // 更新時は、ダウンロード可能な最新リリースを選択する
                    if (plugin.Releases.Count == 0)
                    {
                        await LoadReleaseDetails(plugin);
                    }
                    plugin.SelectedVersion = GetLatestDownloadableRelease(plugin) ?? plugin.Releases.FirstOrDefault();
                    await ExecuteDirectDownloadAsync(plugin);
                }
                else if (!string.IsNullOrEmpty(plugin.BestSiteUrl))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(plugin.BestSiteUrl) { UseShellExecute = true });
                    }
                    catch { }
                }
            }
        }

        private void PortalCardInfo_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is PluginCatalogItem plugin)
            {
                var dialog = new PluginDetailDialog(plugin, this) { Owner = this };
                dialog.ShowDialog();
            }
        }

        private void PortalDeselectCurrentPage_Click(object sender, RoutedEventArgs e)
        {
            foreach (var plugin in OnlinePlugins) plugin.IsSelected = false;
            UpdatePortalSelectionBar();
        }

        private void PortalClearSelection_Click(object sender, RoutedEventArgs e)
        {
            if (_allOnlinePlugins != null)
            {
                foreach (var plugin in _allOnlinePlugins) plugin.IsSelected = false;
            }
            foreach (var plugin in OnlinePlugins) plugin.IsSelected = false;
            UpdatePortalSelectionBar();
        }

        public void UpdatePortalSelectionBar()
        {
            var selected = (_allOnlinePlugins ?? OnlinePlugins.ToList()).Where(p => p.IsSelected).ToList();
            PortalSelectedCount = selected.Count;
            PortalSelectionBarVisible = PortalSelectedCount > 0;
            PortalGitHubCount = selected.Count(p => p.IsDirectDownloadSupported);
            PortalExternalCount = selected.Count(p => !p.IsDirectDownloadSupported);
        }

        public async Task ExecuteDirectDownloadAsync(PluginCatalogItem plugin)
        {
            if (SelectedInstance == null || string.IsNullOrEmpty(SelectedInstance.RootDirectory))
            {
                ThemedMessageBox.Show(Translate.InstanceNotSelected, Translate.Confirm, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!EnsureYmmClosed()) return;

            if (plugin.Releases.Count == 0)
            {
                await LoadReleaseDetails(plugin);
            }
            if (plugin.SelectedVersion == null)
            {
                plugin.SelectedVersion = plugin.Releases.FirstOrDefault();
            }

            if (plugin.SelectedVersion == null)
            {
                ThemedMessageBox.Show(Translate.ErrorNoDownloadVersion, Translate.Confirm, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var progressWindow = new DownloadProgressWindow { Owner = this };
            progressWindow.Show();
            progressWindow.UpdateStatus($"{SelectedInstance.Name}/{plugin.Name}", 0, "0/1");

            try
            {
                await ExecuteDownload(plugin, SelectedInstance, progressWindow, false);
                progressWindow.UpdateStatus($"{SelectedInstance.Name}/{plugin.Name}", 100, "1/1", completed: true);
                RefreshLocalPlugins();
            }
            catch (Exception ex)
            {
                progressWindow.Close();
                ThemedMessageBox.Show(string.Format(Translate.DownloadError, ex.Message), Translate.Confirm, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

    
        private async void BulkDownloadSelected_Click(object sender, RoutedEventArgs e)
        {
            var selected = (_allOnlinePlugins ?? OnlinePlugins.ToList()).Where(p => p.IsSelected).ToList();
            if (selected.Count == 0)
            {
                ThemedMessageBox.Show(Translate.SelectDownloadPlugin);
                return;
            }

            var bulkWindow = new BulkDownloadWindow(selected, Instances.ToList(), SelectedInstance?.Id);
            if (bulkWindow.ShowDialog() == true)
            {
                var selectedInstances = bulkWindow.SelectedInstances;
                var selectedPlugins = bulkWindow.SelectedPlugins;
                await ExecuteBulkDownload(selectedPlugins, selectedInstances);
            }
        }

        private async Task ExecuteBulkDownload(List<PluginCatalogItem> plugins, List<InstanceInfo> instances)
        {
            if (!EnsureYmmClosed()) return;

            var progressWin = new DownloadProgressWindow();
            progressWin.Owner = this;
            progressWin.Show();

            int totalTasks = plugins.Count * instances.Count;
            int currentTask = 0;

            foreach (var instance in instances)
            {
                foreach (var plugin in plugins)
                {
                    currentTask++;
                    string statusMsg = $"{instance.Name}/{plugin.Name}";
                    progressWin.UpdateStatus(statusMsg, ((double)(currentTask - 1) / totalTasks) * 100, $"{currentTask}/{totalTasks}");

                    try
                    {
                        if (plugin.Releases.Count == 0)
                        {
                            await LoadReleaseDetails(plugin);
                        }

                        plugin.SelectedVersion = GetLatestDownloadableRelease(plugin) ?? plugin.Releases.FirstOrDefault();

                        if (plugin.SelectedVersion != null)
                        {
                            await ExecuteDownload(plugin, instance, progressWin, true);
                        }
                        else if (_currentSettings.AutoOpenSiteOnBulkDownload
                                 && !string.IsNullOrEmpty(plugin.BestSiteUrl))
                        {
                            try
                            {
                                System.Diagnostics.Process.Start(
                                new System.Diagnostics.ProcessStartInfo(plugin.BestSiteUrl) { UseShellExecute = true });
                            }
                            catch { }
                        }
                    }
                    catch (Exception ex)
                    {
                        progressWin.AddReadme(plugin.Name, $"[{instance.Name}]\r\n\r\n{Translate.LoadError}{ex.Message}");
                    }

                    progressWin.UpdateStatus(statusMsg, ((double)currentTask / totalTasks) * 100, $"{currentTask}/{totalTasks}");
                }
            }

            RefreshLocalPlugins();
            progressWin.ShowFinalClose();
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // ウィンドウ表示後にテーマを再適用してWindow.Resourcesを確実に更新する
            ApplyTheme();
            ThemeHelper.ApplyTitleBarTheme(this, ThemeHelper.IsCurrentDarkTheme);
            IsCompactLayout = ActualWidth < 900;
            UpdateResponsiveLayout(ActualWidth);
            UpdatePortalMenuLayout();
            UpdateToggleLanes();
        }

        private void MainWindow_Closing(object sender, CancelEventArgs e)
        {
            SaveWindowBounds();
        }

        private void RestoreWindowBounds()
        {
            if (_currentSettings.WindowWidth is not double width ||
                _currentSettings.WindowHeight is not double height)
                return;

            width = Math.Clamp(width, MinWidth, SystemParameters.VirtualScreenWidth);
            height = Math.Clamp(height, MinHeight, SystemParameters.VirtualScreenHeight);

            if (_currentSettings.WindowLeft is double left && _currentSettings.WindowTop is double top)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                double vsLeft = SystemParameters.VirtualScreenLeft;
                double vsTop = SystemParameters.VirtualScreenTop;
                double vsRight = vsLeft + SystemParameters.VirtualScreenWidth;
                double vsBottom = vsTop + SystemParameters.VirtualScreenHeight;

                bool offScreen = left + width < vsLeft + 50
                    || left > vsRight - 50
                    || top + 40 < vsTop
                    || top > vsBottom - 50;
                if (offScreen)
                {
                    var workArea = SystemParameters.WorkArea;
                    left = workArea.Left + Math.Max(0, (workArea.Width - width) / 2);
                    top = workArea.Top + Math.Max(0, (workArea.Height - height) / 2);
                }

                Left = left;
                Top = top;
            }

            Width = width;
            Height = height;

            if (_currentSettings.WindowMaximized)
                WindowState = System.Windows.WindowState.Maximized;
        }

        private void SaveWindowBounds()
        {
            var bounds = WindowState == System.Windows.WindowState.Normal
                ? new Rect(Left, Top, Width, Height)
                : RestoreBounds;

            _currentSettings.WindowLeft = bounds.Left;
            _currentSettings.WindowTop = bounds.Top;
            _currentSettings.WindowWidth = bounds.Width;
            _currentSettings.WindowHeight = bounds.Height;
            _currentSettings.WindowMaximized = WindowState == System.Windows.WindowState.Maximized;
            if (IsInstancePanelVisible && InstancePanelColumn.ActualWidth > 0)
                _currentSettings.InstancePanelWidth = Math.Clamp(InstancePanelColumn.ActualWidth, 150, 400);
            SaveAll();
        }

        private void PortalCardSelection_Click(object sender, MouseButtonEventArgs e)
        {
            // チェックボックス自身のクリックはバインディングに任せ、上帯のタグ部分だけで予約を切り替える。
            for (DependencyObject? element = e.OriginalSource as DependencyObject;
                 element != null;
                 element = VisualTreeHelper.GetParent(element))
            {
                if (element is CheckBox) return;
            }

            if (sender is FrameworkElement fe && fe.DataContext is PluginCatalogItem plugin)
            {
                plugin.IsSelected = !plugin.IsSelected;
                UpdatePortalSelectionBar();
            }
        }

    }
}
