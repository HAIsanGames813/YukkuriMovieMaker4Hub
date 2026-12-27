using System;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using Markdig;

namespace YukkuriMovieMaker4Hub
{
    /// <summary>
    /// Markdig を用いた GitHub Flavored Markdown (GFM) 準拠の HTML レンダラー。
    /// 見出し(#〜######/Setext)、コードブロック、表(配置・th対応)、引用・ネスト、
    /// GitHub Alerts([!NOTE]/[!TIP]/[!IMPORTANT]/[!WARNING]/[!CAUTION])、
    /// 箇条書き・番号付き・ネスト・タスクリスト、打ち消し線、自動リンク、
    /// 脚注、絵文字ショートコード、HTML(<details>/<summary>/<kbd>/<img>等)、
    /// 相対画像パス補正、テーマ連動スタイルに対応する。
    /// </summary>
    public static class GitHubMarkdownRenderer
    {
        private static readonly MarkdownPipeline _pipeline = new MarkdownPipelineBuilder()
            .UseAdvancedExtensions()
            .UseEmojiAndSmiley(false)
            .Build();

        public static string Render(string markdown, string title, string? rawBase = null, bool compact = false)
        {
            if (markdown == null) markdown = string.Empty;

            // 旧GitHub記法: <img src="[alt](https://...)"> を通常の <img src="https://..."> へ正規化
            markdown = Regex.Replace(
                markdown,
                @"(?<prefix><img\b[^>]*?\bsrc\s*=\s*(?<quote>[""']))\[(?:[^\]]*)\]\((?<url>https?://[^)\s]+)\)(?<suffix>\k<quote>)",
                match => $"{match.Groups["prefix"].Value}{match.Groups["url"].Value}{match.Groups["suffix"].Value}",
                RegexOptions.IgnoreCase);

            string html = Markdown.ToHtml(markdown, _pipeline);

            if (!string.IsNullOrEmpty(rawBase))
            {
                html = RewriteRelativeImagePaths(html, rawBase);
            }

            // 外部リンクを新しいウィンドウで開けるように target="_blank" を付与（アンカーリンクは除外）
            html = Regex.Replace(
                html,
                @"<a\s+(?![^>]*\btarget\s*=)(?![^>]*\bhref\s*=\s*[""']#)",
                "<a target=\"_blank\" ",
                RegexOptions.IgnoreCase);

            return WrapHtmlDocument(html, title, preserveLineBreaks: false, compact: compact);
        }

        public static string WrapHtmlDocument(string bodyContent, string title, bool preserveLineBreaks = false, bool compact = false)
        {
            var p = ThemeHelper.GetHtmlThemePalette();
            int pad = compact ? 12 : 16;

            // Alert 系のアクセント色（明暗に応じてコントラストを確保）
            string noteColor = p.IsDark ? "#58A6FF" : "#0969DA";
            string tipColor = p.IsDark ? "#3FB950" : "#1A7F37";
            string importantColor = p.IsDark ? "#A371F7" : "#8250DF";
            string warningColor = p.IsDark ? "#D29922" : "#9A6700";
            string cautionColor = p.IsDark ? "#F85149" : "#CF222E";

            var sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE html>");
            sb.AppendLine("<html><head><meta charset='utf-8'>");
            sb.AppendLine("<meta http-equiv='X-UA-Compatible' content='IE=edge'/>");
            sb.AppendLine($"<title>{HttpUtility.HtmlEncode(title)}</title>");
            sb.AppendLine("<style>");
            sb.Append(ThemeHelper.BuildHtmlScrollbarCss(p));
            sb.AppendLine($"body {{ font-family: {p.FontFamilyCss}; font-size: 13px; line-height: 1.6; padding: {pad}px; margin: 0; background-color: {p.Background}; color: {p.Text}; word-wrap: break-word; }}");
            sb.AppendLine($"h1, h2, h3, h4, h5, h6 {{ margin-top: 20px; margin-bottom: 10px; font-weight: bold; line-height: 1.25; color: {p.Text}; }}");
            sb.AppendLine($"h1, h2 {{ border-bottom: 1px solid {p.Border}; padding-bottom: 6px; }}");
            sb.AppendLine("h1 { font-size: 1.85em; }");
            sb.AppendLine("h2 { font-size: 1.45em; }");
            sb.AppendLine("h3 { font-size: 1.22em; }");
            sb.AppendLine("h4 { font-size: 1.05em; }");
            sb.AppendLine("h5 { font-size: 0.92em; }");
            sb.AppendLine($"h6 {{ font-size: 0.85em; color: {p.SubText}; }}");
            sb.AppendLine("p { margin-top: 0; margin-bottom: 12px; }");
            if (preserveLineBreaks)
                sb.AppendLine(".booth-description { white-space: pre-line; }");
            sb.AppendLine($"a {{ color: {p.Accent}; text-decoration: none; }}");
            sb.AppendLine("a:hover { text-decoration: underline; }");
            sb.AppendLine("img { max-width: 100% !important; height: auto !important; box-sizing: content-box; background-color: transparent; margin: 4px 0; }");
            sb.AppendLine(".booth-gallery { margin: 8px 0 12px 0; }");
            sb.AppendLine(".booth-gallery a { display: inline-block; margin: 0 8px 8px 0; vertical-align: top; text-decoration: none; }");
            sb.AppendLine($".booth-gallery img {{ max-width: 280px !important; max-height: 200px !important; width: auto !important; height: auto !important; margin: 0; border: 1px solid {p.Border}; border-radius: 3px; }}");
            sb.AppendLine($"pre {{ background-color: {p.Panel}; border: 1px solid {p.Border}; border-radius: 4px; padding: 12px; overflow-x: auto; font-family: Consolas, 'Liberation Mono', Menlo, monospace; font-size: 12px; line-height: 1.45; color: {p.Text}; margin: 0 0 14px 0; }}");
            sb.AppendLine($"code {{ background-color: {p.Panel}; border-radius: 3px; padding: 2px 5px; font-family: Consolas, 'Liberation Mono', Menlo, monospace; font-size: 90%; color: {p.Text}; }}");
            sb.AppendLine("pre code { background: none; padding: 0; font-size: 12px; }");
            sb.AppendLine($"kbd {{ display: inline-block; padding: 2px 5px; font-family: Consolas, monospace; font-size: 11px; line-height: 1.1; color: {p.Text}; background-color: {p.Panel}; border: 1px solid {p.Border}; border-radius: 3px; }}");
            sb.AppendLine($"mark {{ background-color: {p.Accent}; color: {p.Background}; padding: 1px 3px; border-radius: 2px; }}");
            sb.AppendLine($"blockquote {{ padding: 0 1em; color: {p.SubText}; border-left: 4px solid {p.Border}; margin: 0 0 14px 0; }}");
            sb.AppendLine("blockquote > :first-child { margin-top: 0; }");
            sb.AppendLine("blockquote > :last-child { margin-bottom: 0; }");
            sb.AppendLine("ul, ol { padding-left: 2em; margin-top: 0; margin-bottom: 12px; }");
            sb.AppendLine("ul ul, ul ol, ol ul, ol ol { margin-top: 4px; margin-bottom: 4px; }");
            sb.AppendLine("li { margin-bottom: 4px; }");
            sb.AppendLine("li.task-list-item, .contains-task-list li { list-style-type: none; }");
            sb.AppendLine("input[type='checkbox'] { margin: 0 6px 0 -1.4em; vertical-align: middle; }");
            sb.AppendLine($"table {{ border-collapse: collapse; width: 100%; margin-bottom: 14px; border: 1px solid {p.Border}; }}");
            sb.AppendLine($"table th, table td {{ padding: 6px 12px; border: 1px solid {p.Border}; color: {p.Text}; }}");
            sb.AppendLine($"table th {{ font-weight: bold; background-color: {p.Panel}; }}");
            sb.AppendLine($"table tr:nth-child(2n) td {{ background-color: {p.Item}; }}");
            sb.AppendLine($"hr {{ height: 2px; background-color: {p.Border}; border: none; margin: 20px 0; }}");
            sb.AppendLine("del { text-decoration: line-through; }");
            sb.AppendLine("sub, sup { font-size: 75%; line-height: 0; position: relative; vertical-align: baseline; }");
            sb.AppendLine("sup { top: -0.5em; } sub { bottom: -0.25em; }");
            sb.AppendLine($"details {{ border: 1px solid {p.Border}; border-radius: 4px; padding: 8px 12px; margin-bottom: 12px; background-color: {p.Panel}; }}");
            sb.AppendLine("summary { cursor: pointer; font-weight: bold; }");
            sb.AppendLine("dl dt { font-weight: bold; margin-top: 8px; }");
            sb.AppendLine("dl dd { margin-left: 1.5em; margin-bottom: 6px; }");
            sb.AppendLine($"div.footnotes {{ margin-top: 24px; padding-top: 8px; border-top: 1px solid {p.Border}; font-size: 12px; color: {p.SubText}; }}");
            // GitHub Alerts ([!NOTE], [!TIP], [!IMPORTANT], [!WARNING], [!CAUTION])
            sb.AppendLine($".markdown-alert {{ padding: 8px 14px; margin-bottom: 14px; border-left: 4px solid {p.Border}; background-color: {p.Panel}; color: {p.Text}; }}");
            sb.AppendLine(".markdown-alert > :first-child { margin-top: 0; }");
            sb.AppendLine(".markdown-alert > :last-child { margin-bottom: 0; }");
            sb.AppendLine(".markdown-alert-title { font-weight: bold; margin-bottom: 6px; }");
            sb.AppendLine($".markdown-alert-note {{ border-left-color: {noteColor}; }} .markdown-alert-note .markdown-alert-title {{ color: {noteColor}; }}");
            sb.AppendLine($".markdown-alert-tip {{ border-left-color: {tipColor}; }} .markdown-alert-tip .markdown-alert-title {{ color: {tipColor}; }}");
            sb.AppendLine($".markdown-alert-important {{ border-left-color: {importantColor}; }} .markdown-alert-important .markdown-alert-title {{ color: {importantColor}; }}");
            sb.AppendLine($".markdown-alert-warning {{ border-left-color: {warningColor}; }} .markdown-alert-warning .markdown-alert-title {{ color: {warningColor}; }}");
            sb.AppendLine($".markdown-alert-caution {{ border-left-color: {cautionColor}; }} .markdown-alert-caution .markdown-alert-title {{ color: {cautionColor}; }}");
            sb.AppendLine("</style></head><body>");
            sb.AppendLine(preserveLineBreaks ? $"<div class='booth-description'>{bodyContent}</div>" : bodyContent);
            sb.AppendLine("</body></html>");
            return sb.ToString();
        }

        private static string RewriteRelativeImagePaths(string html, string rawBase)
        {
            if (string.IsNullOrEmpty(rawBase)) return html;
            if (!rawBase.EndsWith("/")) rawBase += "/";

            return Regex.Replace(
                html,
                @"(?<prefix><img\b[^>]*?\bsrc\s*=\s*(?<quote>[""']))(?<src>[^""']+)(?<suffix>\k<quote>)",
                match =>
                {
                    string src = match.Groups["src"].Value.Trim();
                    if (src.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        src.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                        src.StartsWith("//", StringComparison.Ordinal) ||
                        src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    {
                        return match.Value;
                    }

                    string normalized = src.TrimStart('/');
                    while (normalized.StartsWith("./", StringComparison.Ordinal))
                        normalized = normalized.Substring(2);

                    return $"{match.Groups["prefix"].Value}{rawBase}{normalized}{match.Groups["suffix"].Value}";
                },
                RegexOptions.IgnoreCase);
        }
    }
}
