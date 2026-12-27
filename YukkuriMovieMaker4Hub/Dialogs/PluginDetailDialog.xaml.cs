using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;

namespace YukkuriMovieMaker4Hub
{
    public partial class PluginDetailDialog : Window
    {
        private static readonly HttpClient _http = new HttpClient();
        private readonly PluginCatalogItem _plugin;
        private readonly MainWindow _owner;
        private bool _githubLoaded = false;
        private bool _boothLoaded = false;

        static PluginDetailDialog()
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36 YukkuriMovieMaker4Hub/1.0");
        }

        public PluginDetailDialog(PluginCatalogItem plugin, MainWindow owner)
        {
            _plugin = plugin;
            _owner = owner;
            InitializeComponent();
            ThemeHelper.Sync(this);
            DataContext = plugin;

            SuppressScriptErrors(GitHubReadmeBrowser);
            SuppressScriptErrors(BoothBrowser);

            ConfigureTabs();
            LoadLinks();
        }

        private static void SuppressScriptErrors(WebBrowser? wb)
        {
            if (wb == null) return;
            wb.Navigated += (s, e) =>
            {
                try
                {
                    dynamic? doc = wb.Document;
                    if (doc != null)
                    {
                        var parent = doc.parentWindow;
                        if (parent != null) parent.onerror = null;
                    }
                }
                catch { }
            };
        }

        private void ConfigureTabs()
        {
            _plugin.EnsureGitHubOwnerRepo();
            bool hasGh = _plugin.HasGitHub;
            bool hasBooth = _plugin.HasBooth;

            if (GitHubReadmeTab != null)
                GitHubReadmeTab.Visibility = hasGh ? Visibility.Visible : Visibility.Collapsed;

            if (BoothTab != null)
                BoothTab.Visibility = hasBooth ? Visibility.Visible : Visibility.Collapsed;

            if (VersionSelectButton != null)
                VersionSelectButton.Visibility = hasGh ? Visibility.Visible : Visibility.Collapsed;

            // デフォルトで GitHub があれば GitHub を自動読み込み準備、BOOTH があれば BOOTH 読み込み準備
            if (hasGh)
            {
                _ = LoadGitHubReadmeAsync();
            }
            if (hasBooth)
            {
                _ = LoadBoothDescriptionAsync();
            }
        }

        private void DetailTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (DetailTabControl?.SelectedItem == GitHubReadmeTab && !_githubLoaded)
            {
                _ = LoadGitHubReadmeAsync();
            }
            else if (DetailTabControl?.SelectedItem == BoothTab && !_boothLoaded)
            {
                _ = LoadBoothDescriptionAsync();
            }
        }

        private void LoadLinks()
        {
            var links = _plugin.AllLinks;
            var panel = new WrapPanel { Orientation = Orientation.Horizontal };
            if (links != null)
            {
                foreach (var link in links)
                {
                    try
                    {
                        var uri = new Uri(link.Url);
                        string siteName = GetSiteName(uri.Host);
                        var btn = new Button
                        {
                            Margin = new Thickness(0, 0, 8, 6),
                            Padding = new Thickness(10, 4, 10, 4),
                            Tag = link.Url
                        };
                        var sp = new StackPanel { Orientation = Orientation.Horizontal };
                        sp.Children.Add(new System.Windows.Shapes.Path
                        {
                            Data = System.Windows.Media.Geometry.Parse("M14,3V5H17.59L7.76,14.83L9.17,16.24L19,6.41V10H21V3M19,19H5V5H12V3H5C3.89,3 3,3.9 3,5V19A2,2 0 0,0 5,21H19A2,2 0 0,0 21,19V12H19V19Z"),
                            Width = 12, Height = 12, Stretch = System.Windows.Media.Stretch.Uniform,
                            Margin = new Thickness(0, 0, 6, 0),
                            Fill = System.Windows.SystemColors.ControlTextBrush
                        });
                        sp.Children.Add(new TextBlock { Text = string.Format(Translate.OpenSiteNamed, siteName), VerticalAlignment = VerticalAlignment.Center });
                        btn.Content = sp;
                        btn.Click += (s, ev) =>
                        {
                            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo((string)((Button)s).Tag) { UseShellExecute = true }); }
                            catch { }
                        };
                        panel.Children.Add(btn);
                    }
                    catch { }
                }
            }
            if (LinksList != null) LinksList.Content = panel;
        }

        private static string GetSiteName(string host)
        {
            host = host.ToLowerInvariant();
            if (host.Contains("github.com")) return "GitHub";
            if (host.Contains("booth.pm")) return "BOOTH";
            if (host.Contains("twitter.com") || host.Contains("x.com")) return "X (Twitter)";
            if (host.Contains("youtube.com") || host.Contains("youtu.be")) return "YouTube";
            if (host.Contains("nicovideo.jp")) return Translate.Niconico;
            if (host.Contains("ymm4-info.net")) return Translate.InformationSite;
            if (host.Contains("bowlroll.net")) return "BowlRoll";
            if (host.Contains("drive.google.com")) return "Google Drive";
            if (host.Contains("dropbox.com")) return "Dropbox";
            if (host.StartsWith("www.")) host = host.Substring(4);
            return host;
        }

        // =========================================================
        // GitHub README.md 取得 & Markdownレンダリング
        // =========================================================
        private async Task LoadGitHubReadmeAsync()
        {
            if (_githubLoaded) return;
            _githubLoaded = true;

            _plugin.EnsureGitHubOwnerRepo();
            string owner = _plugin.Owner;
            string repo = _plugin.Repo;

            if (string.IsNullOrEmpty(owner) || string.IsNullOrEmpty(repo))
            {
                Dispatcher.Invoke(() =>
                {
                    if (GitHubStatusText != null) GitHubStatusText.Text = Translate.RepositoryNotFound;
                });
                return;
            }

            Dispatcher.Invoke(() =>
            {
                if (GitHubStatusText != null) GitHubStatusText.Text = string.Format(Translate.ReadmeLoading, owner, repo);
            });

            string? markdown = null;

            // 1. Raw HEAD から取得試行 (APIレート制限を回避)
            try
            {
                var rawUrl = $"https://raw.githubusercontent.com/{owner}/{repo}/HEAD/README.md";
                var res = await _http.GetAsync(rawUrl);
                if (res.IsSuccessStatusCode)
                {
                    markdown = await res.Content.ReadAsStringAsync();
                }
                else
                {
                    // master/main も試行
                    var mainUrl = $"https://raw.githubusercontent.com/{owner}/{repo}/main/README.md";
                    var resMain = await _http.GetAsync(mainUrl);
                    if (resMain.IsSuccessStatusCode) markdown = await resMain.Content.ReadAsStringAsync();
                }
            }
            catch { }

            // 2. API経由試行
            if (string.IsNullOrEmpty(markdown))
            {
                try
                {
                    var apiUrl = $"https://api.github.com/repos/{owner}/{repo}/readme";
                    var req = new HttpRequestMessage(HttpMethod.Get, apiUrl);
                    req.Headers.UserAgent.ParseAdd("YukkuriMovieMaker4Hub/1.0");
                    var res = await _http.SendAsync(req);
                    if (res.IsSuccessStatusCode)
                    {
                        var json = await res.Content.ReadAsStringAsync();
                        using var doc = JsonDocument.Parse(json);
                        if (doc.RootElement.TryGetProperty("content", out var cProp))
                        {
                            var content = cProp.GetString();
                            var enc = doc.RootElement.TryGetProperty("encoding", out var eProp) ? eProp.GetString() : "base64";
                            if (!string.IsNullOrEmpty(content))
                            {
                                markdown = enc == "base64"
                                    ? Encoding.UTF8.GetString(Convert.FromBase64String(content.Replace("\n", "").Replace("\r", "")))
                                    : content;
                            }
                        }
                    }
                }
                catch { }
            }

            if (string.IsNullOrEmpty(markdown))
            {
                Dispatcher.Invoke(() =>
                {
                    if (GitHubStatusText != null) GitHubStatusText.Text = Translate.ReadmeNotFound;
                });
                return;
            }

            string html = ConvertGitHubMarkdownToHtml(markdown, owner, repo);

            Dispatcher.Invoke(() =>
            {
                if (GitHubStatusText != null) GitHubStatusText.Text = $"GitHub: {owner}/{repo}";
                if (GitHubReadmeBrowser != null) GitHubReadmeBrowser.NavigateToString(html);
            });
        }

        // =========================================================
        // BOOTH 商品説明文・商品情報 完全取得
        // =========================================================
        private async Task LoadBoothDescriptionAsync()
        {
            if (_boothLoaded) return;
            _boothLoaded = true;

            string? boothUrl = _plugin.BoothUrl;
            if (string.IsNullOrEmpty(boothUrl))
            {
                Dispatcher.Invoke(() =>
                {
                    if (BoothStatusText != null) BoothStatusText.Text = Translate.BoothUrlNotFound;
                });
                return;
            }

            Dispatcher.Invoke(() =>
            {
                if (BoothStatusText != null) BoothStatusText.Text = string.Format(Translate.BoothDescriptionLoading, boothUrl);
            });

            try
            {
                string jsonUrl = BuildBoothJsonUrl(boothUrl);
                var htmlTask = _http.GetStringAsync(boothUrl);
                var jsonTask = TryFetchStringAsync(jsonUrl);
                await Task.WhenAll((Task)htmlTask, jsonTask);

                string html = htmlTask.Result;
                string? itemJson = jsonTask.Result;
                string descriptionHtml = ExtractBoothFullHtml(html, itemJson, boothUrl);

                Dispatcher.Invoke(() =>
                {
                    if (BoothStatusText != null) BoothStatusText.Text = $"BOOTH: {boothUrl}";
                    if (BoothBrowser != null) BoothBrowser.NavigateToString(descriptionHtml);
                });
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() =>
                {
                    if (BoothStatusText != null) BoothStatusText.Text = string.Format(Translate.BoothDescriptionLoadFailed, ex.Message);
                });
            }
        }

        private static string BuildBoothJsonUrl(string boothUrl)
        {
            var baseUrl = boothUrl.Split('?', '#')[0].TrimEnd('/');
            return baseUrl.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? baseUrl : baseUrl + ".json";
        }

        private static async Task<string?> TryFetchStringAsync(string url)
        {
            try
            {
                return await _http.GetStringAsync(url);
            }
            catch
            {
                return null;
            }
        }

        private static string ExtractBoothFullHtml(string pageHtml, string? itemJson, string boothUrl)
        {
            var sb = new StringBuilder();
            string title = Translate.BoothDescription;
            string? jsonDescription = null;

            // 1. BOOTH 公式 JSON API (.json) から全メタ情報を構築
            if (!string.IsNullOrWhiteSpace(itemJson))
            {
                try
                {
                    using var doc = JsonDocument.Parse(itemJson);
                    var root = doc.RootElement;

                    if (TryGetJsonString(root, "name", out var name) && !string.IsNullOrWhiteSpace(name))
                    {
                        title = name;
                        sb.AppendLine($"<h1>{System.Web.HttpUtility.HtmlEncode(name)}</h1>");
                    }

                    // メタ情報テーブル
                    var metaRows = new List<(string Key, string ValueHtml)>();
                    if (root.TryGetProperty("shop", out var shop) && shop.ValueKind == JsonValueKind.Object &&
                        TryGetJsonString(shop, "name", out var shopName) && !string.IsNullOrWhiteSpace(shopName))
                    {
                        string shopHtml = TryGetJsonString(shop, "url", out var shopUrl) && !string.IsNullOrWhiteSpace(shopUrl)
                            ? $"<a href=\"{System.Web.HttpUtility.HtmlAttributeEncode(shopUrl)}\" target=\"_blank\">{System.Web.HttpUtility.HtmlEncode(shopName)}</a>"
                            : System.Web.HttpUtility.HtmlEncode(shopName);
                        metaRows.Add((Translate.AuthorColumn, shopHtml));
                    }
                    if (TryGetJsonString(root, "price", out var price) && !string.IsNullOrWhiteSpace(price))
                    {
                        metaRows.Add((Translate.Price, System.Web.HttpUtility.HtmlEncode(price)));
                    }
                    if (root.TryGetProperty("category", out var cat) && cat.ValueKind == JsonValueKind.Object &&
                        TryGetJsonString(cat, "name", out var catName) && !string.IsNullOrWhiteSpace(catName))
                    {
                        metaRows.Add((Translate.Category, System.Web.HttpUtility.HtmlEncode(catName)));
                    }
                    if (TryGetJsonString(root, "published_at", out var pubRaw) && DateTime.TryParse(pubRaw, out var pubDt))
                    {
                        metaRows.Add((Translate.PublishedAt, pubDt.ToString("yyyy/MM/dd HH:mm")));
                    }
                    if (root.TryGetProperty("is_end_of_sale", out var eos) && eos.ValueKind == JsonValueKind.True)
                    {
                        metaRows.Add((Translate.Status, System.Web.HttpUtility.HtmlEncode(Translate.EndDistribution)));
                    }
                    if (metaRows.Count > 0)
                    {
                        sb.AppendLine("<table>");
                        foreach (var (k, v) in metaRows)
                            sb.AppendLine($"<tr><th style=\"width:120px; text-align:left;\">{System.Web.HttpUtility.HtmlEncode(k)}</th><td>{v}</td></tr>");
                        sb.AppendLine("</table>");
                    }

                    // バリエーション一覧
                    if (root.TryGetProperty("variations", out var variations) && variations.ValueKind == JsonValueKind.Array && variations.GetArrayLength() > 0)
                    {
                        sb.AppendLine($"<h2>{System.Web.HttpUtility.HtmlEncode(Translate.DistributionAssets)}</h2>");
                        sb.AppendLine("<table>");
                        foreach (var v in variations.EnumerateArray())
                        {
                            string vName = TryGetJsonString(v, "name", out var vn) && !string.IsNullOrWhiteSpace(vn) ? vn : "-";
                            string vPrice = v.TryGetProperty("price", out var vp) && vp.ValueKind == JsonValueKind.Number
                                ? $"¥{vp.GetInt32():N0}"
                                : "-";

                            var fileNotes = new List<string>();
                            if (v.TryGetProperty("downloadable", out var dl) && dl.ValueKind == JsonValueKind.Object)
                            {
                                foreach (var listKey in new[] { "no_musics", "musics" })
                                {
                                    if (dl.TryGetProperty(listKey, out var files) && files.ValueKind == JsonValueKind.Array)
                                    {
                                        foreach (var f in files.EnumerateArray())
                                        {
                                            string fName = TryGetJsonString(f, "name", out var fn) ? fn : "";
                                            string fSize = TryGetJsonString(f, "file_size", out var fs) ? fs : "";
                                            if (!string.IsNullOrEmpty(fName))
                                                fileNotes.Add(string.IsNullOrEmpty(fSize) ? fName : $"{fName} ({fSize})");
                                        }
                                    }
                                }
                            }

                            string detailCell = fileNotes.Count > 0
                                ? $"{System.Web.HttpUtility.HtmlEncode(vName)}<br/><small>{System.Web.HttpUtility.HtmlEncode(string.Join(", ", fileNotes))}</small>"
                                : System.Web.HttpUtility.HtmlEncode(vName);
                            sb.AppendLine($"<tr><td>{detailCell}</td><td style=\"width:90px; text-align:right; white-space:nowrap;\">{System.Web.HttpUtility.HtmlEncode(vPrice)}</td></tr>");
                        }
                        sb.AppendLine("</table>");
                    }

                    // 冒頭説明文
                    if (TryGetJsonString(root, "description", out var desc) && !string.IsNullOrWhiteSpace(desc))
                    {
                        jsonDescription = desc;
                        sb.AppendLine($"<p class='booth-description'>{LinkifyPlainText(desc)}</p>");
                    }

                    // 追加説明（factory_description があれば表示）
                    if (TryGetJsonString(root, "factory_description", out var factoryDesc) && !string.IsNullOrWhiteSpace(factoryDesc))
                    {
                        sb.AppendLine($"<p class='booth-description'>{LinkifyPlainText(factoryDesc)}</p>");
                    }

                    // HTML 側の見出し付き説明セクション（使い方・動作環境・更新履歴など）を全件取得
                    string extraSectionsHtml = ExtractBoothExtraSectionsHtml(pageHtml);
                    if (!string.IsNullOrWhiteSpace(extraSectionsHtml))
                    {
                        sb.AppendLine(extraSectionsHtml);
                    }

                    // 商品画像ギャラリー（適度なサムネイルサイズ・クリックで元画像を表示）
                    if (root.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Array && images.GetArrayLength() > 0)
                    {
                        sb.AppendLine("<hr/>");
                        sb.AppendLine("<div class='booth-gallery'>");
                        foreach (var img in images.EnumerateArray())
                        {
                            string imgUrl = TryGetJsonString(img, "original", out var orig) && !string.IsNullOrWhiteSpace(orig)
                                ? orig
                                : (TryGetJsonString(img, "resized", out var res) ? res : "");
                            if (string.IsNullOrWhiteSpace(imgUrl)) continue;
                            string caption = TryGetJsonString(img, "caption", out var cap) ? cap : "";
                            string encodedUrl = System.Web.HttpUtility.HtmlAttributeEncode(imgUrl);
                            string encodedCaption = System.Web.HttpUtility.HtmlAttributeEncode(caption);
                            sb.AppendLine($"<a href=\"{encodedUrl}\" target=\"_blank\" title=\"{encodedCaption}\"><img src=\"{encodedUrl}\" alt=\"{encodedCaption}\" /></a>");
                        }
                        sb.AppendLine("</div>");
                    }

                    // タグ一覧
                    if (root.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Array && tags.GetArrayLength() > 0)
                    {
                        var tagList = new List<string>();
                        foreach (var t in tags.EnumerateArray())
                        {
                            if (TryGetJsonString(t, "name", out var tn) && !string.IsNullOrWhiteSpace(tn))
                                tagList.Add($"<code>#{System.Web.HttpUtility.HtmlEncode(tn)}</code>");
                        }
                        if (tagList.Count > 0)
                            sb.AppendLine($"<p>{string.Join(" ", tagList)}</p>");
                    }
                }
                catch { }
            }

            // 2. JSON が取得できなかった／空だった場合の HTML フォールバック
            if (sb.Length == 0 || (string.IsNullOrWhiteSpace(jsonDescription) && string.IsNullOrWhiteSpace(ExtractBoothExtraSectionsHtml(pageHtml))))
            {
                string? bodyContent = ExtractBoothElementByClass(
                    pageHtml,
                    "js-item-description",
                    "item-description__content",
                    "js-item-description-content",
                    "item-description",
                    "description");

                if (string.IsNullOrWhiteSpace(bodyContent))
                {
                    var ogMatch = Regex.Match(pageHtml, @"<meta[^>]*property=""og:description""[^>]*content=""([^""]*)""", RegexOptions.IgnoreCase);
                    if (ogMatch.Success)
                    {
                        bodyContent = $"<p class='booth-description'>{LinkifyPlainText(System.Web.HttpUtility.HtmlDecode(ogMatch.Groups[1].Value))}</p>";
                    }
                    else
                    {
                        bodyContent = $"<p>{System.Web.HttpUtility.HtmlEncode(Translate.BoothDescriptionUnavailable)}</p>";
                    }
                }

                sb.AppendLine(bodyContent);
            }

            string resultHtml = sb.ToString();
            // BOOTH 内の相対画像URLを絶対URLに補正
            resultHtml = Regex.Replace(resultHtml, @"src=""(//[^""]+)""", "src=\"https:$1\"", RegexOptions.IgnoreCase);
            resultHtml = Regex.Replace(resultHtml, @"src=""(/[^""]+)""", "src=\"https://booth.pm$1\"", RegexOptions.IgnoreCase);
            resultHtml = Regex.Replace(resultHtml, @"<a\s+(?![^>]*\btarget\s*=)", "<a target=\"_blank\" ", RegexOptions.IgnoreCase);

            return GitHubMarkdownRenderer.WrapHtmlDocument(resultHtml, title, preserveLineBreaks: false);
        }

        private static string ExtractBoothExtraSectionsHtml(string pageHtml)
        {
            // BOOTH 最新ページは先頭に空の <div class="description"> があり、後半にモバイル用/デスクトップ用の
            // 説明セクション (<section class="shop__text"> 等) が入る。全候補を走査して中身のある最初の1つを採用する。
            var starts = Regex.Matches(
                pageHtml,
                @"<div\b[^>]*\bclass\s*=\s*([""'])[^>]*\bdescription\b[^>]*\1[^>]*>",
                RegexOptions.IgnoreCase);

            foreach (Match start in starts)
            {
                string? container = ExtractDivInnerHtmlFromMatch(pageHtml, start);
                if (string.IsNullOrWhiteSpace(container)) continue;
                if (!container.Contains("js-autolink", StringComparison.OrdinalIgnoreCase) &&
                    !container.Contains("shop__text", StringComparison.OrdinalIgnoreCase))
                    continue;

                var sb = new StringBuilder();
                var blocks = Regex.Matches(
                    container,
                    @"<h[23][^>]*>(?<heading>[\s\S]*?)</h[23]>|<p[^>]*class\s*=\s*(?<q>[""'])[^>]*\bjs-autolink\b[^>]*\k<q>[^>]*>(?<para>[\s\S]*?)</p>",
                    RegexOptions.IgnoreCase);

                foreach (Match m in blocks)
                {
                    if (m.Groups["heading"].Success)
                    {
                        string hText = System.Web.HttpUtility.HtmlDecode(Regex.Replace(m.Groups["heading"].Value, "<[^>]+>", "")).Trim();
                        if (!string.IsNullOrEmpty(hText))
                            sb.AppendLine($"<h2>{System.Web.HttpUtility.HtmlEncode(hText)}</h2>");
                    }
                    else if (m.Groups["para"].Success)
                    {
                        string pRaw = m.Groups["para"].Value.Trim();
                        if (!string.IsNullOrEmpty(pRaw))
                        {
                            // WPF WebBrowser (MSHTML) でも確実に改行させるため、改行文字を <br/> に変換
                            pRaw = pRaw.Replace("\r\n", "\n").Replace("\r", "\n");
                            pRaw = Regex.Replace(pRaw, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
                            // プレーンテキスト部分のみ URL をリンク化し、既存の <a> 等は保持
                            pRaw = LinkifyHtmlSegment(pRaw);
                            pRaw = pRaw.Replace("\n", "<br/>");
                            sb.AppendLine($"<p>{pRaw}</p>");
                        }
                    }
                }

                if (sb.Length > 0)
                    return sb.ToString();
            }

            return string.Empty;
        }

        private static string LinkifyHtmlSegment(string html)
        {
            if (html.Contains("<a ", StringComparison.OrdinalIgnoreCase))
                return html;

            string decoded = System.Web.HttpUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", ""));
            return LinkifyPlainText(decoded);
        }

        private static string LinkifyPlainText(string text)
        {
            string normalized = text.Replace("\r\n", "\n").Replace("\r", "\n");
            string encoded = System.Web.HttpUtility.HtmlEncode(normalized);
            string linked = Regex.Replace(
                encoded,
                @"https?://[^\s<]+",
                m => $"<a href=\"{m.Value}\" target=\"_blank\">{m.Value}</a>",
                RegexOptions.IgnoreCase);
            return linked.Replace("\n", "<br/>");
        }

        private static string? ExtractDivInnerHtmlFromMatch(string pageHtml, Match start)
        {
            var tags = Regex.Matches(pageHtml.Substring(start.Index), @"</?div\b[^>]*>", RegexOptions.IgnoreCase);
            int depth = 0;
            foreach (Match tag in tags)
            {
                if (tag.Value.StartsWith("</", StringComparison.Ordinal))
                {
                    if (--depth == 0)
                    {
                        int contentStart = start.Index + start.Length;
                        int closingTagIndex = start.Index + tag.Index;
                        return pageHtml.Substring(contentStart, closingTagIndex - contentStart);
                    }
                }
                else
                {
                    depth++;
                }
            }
            return null;
        }

        private static bool TryGetJsonString(JsonElement el, string propName, out string value)
        {
            value = string.Empty;
            if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.String)
            {
                value = prop.GetString() ?? string.Empty;
                return true;
            }
            return false;
        }

        private static string? ExtractBoothElementByClass(string pageHtml, params string[] classNames)
        {
            foreach (var className in classNames)
            {
                var start = Regex.Match(
                    pageHtml,
                    $@"<div\b[^>]*\bclass\s*=\s*([""'])[^>]*\b{Regex.Escape(className)}\b[^>]*\1[^>]*>",
                    RegexOptions.IgnoreCase);
                if (!start.Success) continue;

                var tags = Regex.Matches(pageHtml.Substring(start.Index), @"</?div\b[^>]*>", RegexOptions.IgnoreCase);
                int depth = 0;
                foreach (Match tag in tags)
                {
                    if (tag.Value.StartsWith("</", StringComparison.Ordinal))
                    {
                        if (--depth == 0)
                        {
                            int contentStart = start.Index + start.Length;
                            int closingTagIndex = start.Index + tag.Index;
                            return pageHtml.Substring(contentStart, closingTagIndex - contentStart);
                        }
                    }
                    else
                    {
                        depth++;
                    }
                }
            }

            return null;
        }

        // =========================================================
        // Markdown → HTML レンダラー (Markdig / GFM準拠 + GitHub画像補正)
        // =========================================================
        private static string ConvertGitHubMarkdownToHtml(string markdown, string owner, string repo)
        {
            string rawBase = $"https://raw.githubusercontent.com/{owner}/{repo}/HEAD/";
            return GitHubMarkdownRenderer.Render(markdown, $"{owner}/{repo} README.md", rawBase);
        }

        private void AddToSelection_Click(object sender, RoutedEventArgs e)
        {
            _plugin.IsSelected = true;
            _owner?.UpdatePortalSelectionBar();
            Close();
        }

        private async void OpenVersionSelect_Click(object sender, RoutedEventArgs e)
        {
            if (!_plugin.AllReleasesLoaded && _owner != null)
            {
                await _owner.EnsureReleaseDetailsLoadedAsync(_plugin);
            }
            var dlg = new VersionSelectDialog(_plugin, _owner!);
            dlg.Owner = this;
            dlg.ShowDialog();
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
