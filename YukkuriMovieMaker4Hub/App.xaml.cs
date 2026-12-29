using System;
using System.Globalization;
using System.Threading;
using System.Windows;

namespace YukkuriMovieMaker4Hub
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // 設定を先行読み込みして、起動画面から選択言語・フォント・RTLを反映する
            var settingsManager = new SettingsManager();
            var settings = settingsManager.Load();
            string langCode = string.IsNullOrWhiteSpace(settings.LanguageCode) ? "ja-JP" : settings.LanguageCode;

            try
            {
                var culture = new CultureInfo(langCode);
                CultureInfo.CurrentCulture = culture;
                CultureInfo.CurrentUICulture = culture;
                Thread.CurrentThread.CurrentCulture = culture;
                Thread.CurrentThread.CurrentUICulture = culture;
            }
            catch { }

            var flowDirection = string.Equals(langCode, "ar-SA", StringComparison.OrdinalIgnoreCase)
                ? FlowDirection.RightToLeft
                : FlowDirection.LeftToRight;

            // 起動画面表示前に設定テーマとフォントを適用する
            var linkedThemeInstance = settings.Instances?.Find(i => i.Id == settings.LinkedThemeInstanceId)
                ?? settings.Instances?.Find(i => i.Id == settings.LastSelectedInstanceId)
                ?? (settings.Instances != null && settings.Instances.Count > 0 ? settings.Instances[0] : null);
            ThemeHelper.ApplyAppTheme(settings.Theme, settings.FontFamily, linkedThemeInstance);

            using var startupCts = new CancellationTokenSource();
            var splash = new SplashWindow(settings.FontFamily, flowDirection);
            splash.Closed += (s, args) =>
            {
                if (splash.WasCancelledByUser)
                {
                    startupCts.Cancel();
                }
            };
            splash.Show();

            try
            {
                splash.SetStatus(Translate.StartingUp);

                // MainWindow はネットワーク取得を保留して構築（画面はまだ表示しない）
                var mainWindow = new MainWindow(deferNetworkStartup: true);

                // YMM4 / Hub 本体の更新確認はバックグラウンドで開始
                mainWindow.StartBackgroundUpdateChecks();

                // プラグインポータル情報を全件取得し終えるまで待機（失敗時は自動リトライ）
                splash.SetStatus(Translate.FetchingPluginInfo);
                await mainWindow.LoadAllPortalDataOnStartupAsync(
                    (status, progress) => splash.SetStatus(status, progress),
                    startupCts.Token);

                if (startupCts.IsCancellationRequested || splash.WasCancelledByUser)
                {
                    Shutdown();
                    return;
                }

                // 準備完了後に MainWindow を表示し、起動画面を閉じる
                MainWindow = mainWindow;
                ShutdownMode = ShutdownMode.OnMainWindowClose;
                mainWindow.Show();
                mainWindow.Activate();
                splash.Close();
            }
            catch (OperationCanceledException)
            {
                Shutdown();
            }
            catch (Exception ex)
            {
                try { splash.Close(); } catch { }
                ThemedMessageBox.Show(ex.Message, Translate.ErrorTitle, MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
            }
        }
    }
}
