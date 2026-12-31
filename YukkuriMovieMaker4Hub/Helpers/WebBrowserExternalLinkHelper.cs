using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;

namespace YukkuriMovieMaker4Hub
{
    /// <summary>
    /// WPF の WebBrowser（MSHTML / IE コントロール）内の埋め込みリンクをクリックした際に
    /// Internet Explorer が開いたり内蔵フレーム内で遷移したりするのを防ぎ、
    /// すべての外部リンクをユーザーの既定のブラウザーで開くためのヘルパー。
    /// </summary>
    public static class WebBrowserExternalLinkHelper
    {
        private static readonly Guid DWebBrowserEvents2Guid = new("34A715A0-6587-11D0-924A-0020AFC7AC4D");
        private static readonly ConditionalWeakTable<WebBrowser, AttachmentState> _states = new();

        public static void Attach(WebBrowser? browser)
        {
            if (browser == null) return;
            if (_states.TryGetValue(browser, out _)) return;

            var state = new AttachmentState(browser);
            _states.Add(browser, state);

            browser.Navigating += state.OnNavigating;
            browser.Navigated += state.OnNavigated;
            browser.LoadCompleted += state.OnLoadCompleted;
            browser.Loaded += state.OnLoaded;
            browser.Unloaded += state.OnUnloaded;

            state.TryAttachCom();
        }

        public static bool OpenInDefaultBrowser(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
            if (!IsExternalScheme(uri)) return false;

            try
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsExternalScheme(Uri uri) =>
            uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
            uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            uri.Scheme.Equals(Uri.UriSchemeMailto, StringComparison.OrdinalIgnoreCase);

        private sealed class AttachmentState
        {
            private readonly WebBrowser _browser;
            private IConnectionPoint? _connectionPoint;
            private int _cookie;
            private bool _silentApplied;

            public AttachmentState(WebBrowser browser)
            {
                _browser = browser;
            }

            public void OnLoaded(object sender, RoutedEventArgs e)
            {
                TryAttachCom();
            }

            public void OnUnloaded(object sender, RoutedEventArgs e)
            {
                DetachCom();
            }

            public void OnNavigating(object sender, NavigatingCancelEventArgs e)
            {
                if (e.Uri != null && IsExternalScheme(e.Uri))
                {
                    e.Cancel = true;
                    OpenInDefaultBrowser(e.Uri.AbsoluteUri);
                }
            }

            public void OnNavigated(object sender, NavigationEventArgs e)
            {
                TryAttachCom();
                TrySuppressWindowError();
            }

            public void OnLoadCompleted(object sender, NavigationEventArgs e)
            {
                TryAttachCom();
                TrySuppressWindowError();
                RewriteLinkTargetsToSelf();
            }

            private void TrySuppressWindowError()
            {
                try
                {
                    dynamic? doc = _browser.Document;
                    var parent = doc?.parentWindow;
                    if (parent != null)
                    {
                        parent.onerror = null;
                    }
                }
                catch { }
            }

            private void RewriteLinkTargetsToSelf()
            {
                try
                {
                    dynamic? doc = _browser.Document;
                    if (doc == null) return;

                    // <base target="_blank"> による IE 起動を防ぐ
                    try
                    {
                        dynamic bases = doc.getElementsByTagName("base");
                        int baseCount = bases.length;
                        for (int i = 0; i < baseCount; i++)
                        {
                            bases.item(i).setAttribute("target", "_self");
                        }
                    }
                    catch { }

                    // すべての <a> タグの target を _self に統一し、クリックを Navigating イベント経由で捕捉する
                    dynamic links = doc.getElementsByTagName("a");
                    int count = links.length;
                    for (int i = 0; i < count; i++)
                    {
                        dynamic a = links.item(i);
                        string? target = a.getAttribute("target") as string;
                        if (!string.IsNullOrEmpty(target) &&
                            !string.Equals(target, "_self", StringComparison.OrdinalIgnoreCase))
                        {
                            a.setAttribute("target", "_self");
                        }
                    }
                }
                catch { }
            }

            public void TryAttachCom()
            {
                try
                {
                    var prop = typeof(WebBrowser).GetProperty(
                        "AxIWebBrowser2",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    object? comObj = prop?.GetValue(_browser);
                    if (comObj == null) return;

                    if (!_silentApplied)
                    {
                        try
                        {
                            comObj.GetType().InvokeMember(
                                "Silent",
                                BindingFlags.SetProperty,
                                null,
                                comObj,
                                new object[] { true });
                            _silentApplied = true;
                        }
                        catch { }
                    }

                    if (_connectionPoint == null && comObj is IConnectionPointContainer cpc)
                    {
                        Guid iid = DWebBrowserEvents2Guid;
                        cpc.FindConnectionPoint(ref iid, out var cp);
                        if (cp != null)
                        {
                            var sink = new BrowserEventsSink();
                            cp.Advise(sink, out int cookie);
                            _connectionPoint = cp;
                            _cookie = cookie;
                        }
                    }
                }
                catch { }
            }

            private void DetachCom()
            {
                try
                {
                    if (_connectionPoint != null && _cookie != 0)
                    {
                        _connectionPoint.Unadvise(_cookie);
                    }
                }
                catch { }
                finally
                {
                    _connectionPoint = null;
                    _cookie = 0;
                    _silentApplied = false;
                }
            }
        }

        [ComVisible(true)]
        [ClassInterface(ClassInterfaceType.None)]
        private sealed class BrowserEventsSink : DWebBrowserEvents2
        {
            public void NewWindow2(ref object? ppDisp, ref bool Cancel)
            {
                Cancel = true;
            }

            public void NewWindow3(
                ref object? ppDisp,
                ref bool Cancel,
                uint dwFlags,
                string bstrUrlContext,
                string bstrUrl)
            {
                Cancel = true;
                OpenInDefaultBrowser(bstrUrl);
            }
        }

        [ComImport]
        [Guid("34A715A0-6587-11D0-924A-0020AFC7AC4D")]
        [InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
        private interface DWebBrowserEvents2
        {
            [DispId(251)]
            void NewWindow2(
                [In, Out, MarshalAs(UnmanagedType.IDispatch)] ref object? ppDisp,
                [In, Out] ref bool Cancel);

            [DispId(273)]
            void NewWindow3(
                [In, Out, MarshalAs(UnmanagedType.IDispatch)] ref object? ppDisp,
                [In, Out] ref bool Cancel,
                uint dwFlags,
                string bstrUrlContext,
                string bstrUrl);
        }
    }
}
