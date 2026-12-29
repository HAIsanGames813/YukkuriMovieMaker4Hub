using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace YukkuriMovieMaker4Hub
{
    public partial class YmmUpdateProgressWindow : Window
    {
        private readonly InstanceInfo _instance;
        private readonly Version _targetVersion;
        private readonly bool _isLite;
        private readonly CancellationTokenSource _cts = new();

        private bool _isRunning;
        private string? _tempAppDir;

        public bool Succeeded { get; private set; }
        public bool LaunchedExternalUpdater { get; private set; }

        public YmmUpdateProgressWindow(
            InstanceInfo instance,
            Version targetVersion,
            bool isLite,
            bool launchAfterUpdate = false)
        {
            InitializeComponent();
            ThemeHelper.Sync(this);

            _instance = instance;
            _targetVersion = targetVersion;
            _isLite = isLite;

            string edition = Ymm4UpdaterService.GetEditionName(isLite);
            string currentVer = instance.GetLocalVersion();
            HeaderText.Text = $"{instance.Name} ({edition})";
            VersionText.Text = $"v{currentVer} → v{targetVersion}";
            LaunchAfterCheckBox.IsChecked = launchAfterUpdate;

            Loaded += YmmUpdateProgressWindow_Loaded;
        }

        private async void YmmUpdateProgressWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (_isRunning) return;
            _isRunning = true;

            var progress = new Progress<Ymm4UpdateProgress>(p =>
            {
                StatusText.Text = p.Message;
                UpdateProgressBar.IsIndeterminate = p.IsIndeterminate;
                if (!p.IsIndeterminate)
                {
                    UpdateProgressBar.Value = Math.Clamp(p.Percent, 0, 100);
                }
            });

            try
            {
                var (tempAppDir, _) = await Ymm4UpdaterService.DownloadDiffAsync(
                    _instance.RootDirectory,
                    _isLite,
                    _targetVersion,
                    progress,
                    _cts.Token);

                _tempAppDir = tempAppDir;

                // 起動中の場合は適用前に終了確認を行う
                while (Ymm4UpdaterService.IsInstanceProcessRunning(_instance.ExePath))
                {
                    var result = ThemedMessageBox.Show(
                        this,
                        string.Format(Translate.Ymm4RunningWaitConfirm.Replace("\\n", "\n"), _instance.Name),
                        Translate.Ymm4UpdatingTitle,
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning);

                    if (result != MessageBoxResult.Yes)
                    {
                        throw new OperationCanceledException();
                    }
                }

                try
                {
                    await Ymm4UpdaterService.ApplyDownloadedFilesAsync(
                        tempAppDir,
                        _instance.RootDirectory,
                        progress,
                        _cts.Token);
                    _tempAppDir = null;
                }
                catch (UnauthorizedAccessException)
                {
                    // Program Files 等の権限保護フォルダなら YMM4 同梱の Updater.exe を管理者昇格で起動
                    if (TryLaunchBundledUpdater(tempAppDir))
                    {
                        LaunchedExternalUpdater = true;
                        _tempAppDir = null;
                        Succeeded = true;
                        FinishUi(string.Format(Translate.Ymm4UpdateComplete, _instance.Name, _targetVersion), 100);
                        Close();
                        return;
                    }
                    throw;
                }

                Succeeded = true;
                FinishUi(string.Format(Translate.Ymm4UpdateComplete, _instance.Name, _targetVersion), 100);

                if (LaunchAfterCheckBox.IsChecked == true && File.Exists(_instance.ExePath))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(_instance.ExePath)
                        {
                            UseShellExecute = true,
                            WorkingDirectory = _instance.RootDirectory
                        });
                    }
                    catch { }
                }

                ThemedMessageBox.Show(
                    this,
                    string.Format(Translate.Ymm4UpdateComplete, _instance.Name, _targetVersion),
                    Translate.Complete,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                Close();
            }
            catch (OperationCanceledException)
            {
                Ymm4UpdaterService.CleanupTempDir(_tempAppDir);
                _tempAppDir = null;
                FinishUi(Translate.Ymm4UpdateCancelled, UpdateProgressBar.Value);
                ThemedMessageBox.Show(this, Translate.Ymm4UpdateCancelled, Translate.InformationTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                Close();
            }
            catch (Exception ex)
            {
                Ymm4UpdaterService.CleanupTempDir(_tempAppDir);
                _tempAppDir = null;
                FinishUi(ex.Message, UpdateProgressBar.Value);
                ThemedMessageBox.Show(
                    this,
                    string.Format(Translate.Ymm4UpdateFailed.Replace("\\n", "\n"), ex.Message),
                    Translate.ErrorTitle,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                _isRunning = false;
            }
        }

        private bool TryLaunchBundledUpdater(string tempAppDir)
        {
            try
            {
                string updaterSrc = Path.Combine(_instance.RootDirectory, "Resources", "bin", "Updater");
                string updaterExeSrc = Path.Combine(updaterSrc, "YukkuriMovieMaker.Updater.exe");
                if (!File.Exists(updaterExeSrc)) return false;

                string updateRoot = Directory.GetParent(tempAppDir)?.FullName ?? Path.GetTempPath();
                string updaterDest = Path.Combine(updateRoot, "updater");
                if (Directory.Exists(updaterDest)) Directory.Delete(updaterDest, recursive: true);

                foreach (string src in Directory.GetFiles(updaterSrc, "*", SearchOption.AllDirectories))
                {
                    string rel = Path.GetRelativePath(updaterSrc, src);
                    string dst = Path.Combine(updaterDest, rel);
                    string? dir = Path.GetDirectoryName(dst);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.Copy(src, dst, overwrite: true);
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = Path.Combine(updaterDest, "YukkuriMovieMaker.Updater.exe"),
                    Verb = "runas",
                    Arguments = $"\"{_instance.RootDirectory}\" \"{tempAppDir}\" \"\"",
                    UseShellExecute = true
                });
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void FinishUi(string message, double percent)
        {
            _isRunning = false;
            UpdateProgressBar.IsIndeterminate = false;
            UpdateProgressBar.Value = Math.Clamp(percent, 0, 100);
            StatusText.Text = message;
            ActionButton.Content = Translate.Close;
            ActionButton.IsEnabled = true;
        }

        private void ActionButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isRunning)
            {
                ActionButton.IsEnabled = false;
                _cts.Cancel();
            }
            else
            {
                Close();
            }
        }

        private void Window_Closing(object? sender, CancelEventArgs e)
        {
            if (_isRunning)
            {
                e.Cancel = true;
                ActionButton.IsEnabled = false;
                _cts.Cancel();
            }
        }
    }
}
