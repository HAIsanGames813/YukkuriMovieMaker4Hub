using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace YukkuriMovieMaker4Hub
{
    public partial class InstanceSettingsDialog : Window
    {
        private readonly InstanceInfo _instance;
        private CancellationTokenSource? _versionLoadCts;
        private List<Version> _availableVersions = new();
        private bool _isLite;

        public InstanceSettingsDialog(InstanceInfo instance)
        {
            InitializeComponent();
            ThemeHelper.Sync(this);
            _instance = instance;

            NameTextBox.Text = instance.Name;
            ExePathTextBox.Text = instance.ExePath;
            IconPathTextBox.Text = instance.IconPath ?? string.Empty;

            Loaded += InstanceSettingsDialog_Loaded;
            Closed += (_, _) =>
            {
                _versionLoadCts?.Cancel();
                _versionLoadCts?.Dispose();
                _versionLoadCts = null;
            };
        }

        private async void InstanceSettingsDialog_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadVersionsAsync(ExePathTextBox.Text.Trim());
        }

        private async Task LoadVersionsAsync(string exePath)
        {
            _versionLoadCts?.Cancel();
            _versionLoadCts?.Dispose();
            _versionLoadCts = new CancellationTokenSource();
            var ct = _versionLoadCts.Token;

            VersionComboBox.ItemsSource = null;
            VersionComboBox.IsEnabled = false;
            ApplyVersionButton.IsEnabled = false;

            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            {
                CurrentVersionInfoText.Text = string.Empty;
                return;
            }

            string rootDir = Path.GetDirectoryName(exePath) ?? string.Empty;
            _isLite = Ymm4UpdaterService.DetectIsLite(rootDir);
            string edition = Ymm4UpdaterService.GetEditionName(_isLite);
            string currentVerText = GetVersionFromExeOrInstance(exePath);
            CurrentVersionInfoText.Text = $"{string.Format(Translate.Ymm4CurrentVersionInfo, currentVerText, edition)}  -  {Translate.Ymm4LoadingVersions}";

            try
            {
                var versions = await Ymm4UpdaterService.GetVersionListAsync(_isLite, ct);
                if (ct.IsCancellationRequested) return;

                _availableVersions = versions;
                VersionComboBox.ItemsSource = versions;

                if (Version.TryParse(currentVerText, out var currentV) && versions.Contains(currentV))
                {
                    VersionComboBox.SelectedItem = currentV;
                }
                else if (versions.Count > 0)
                {
                    VersionComboBox.SelectedIndex = 0;
                }

                VersionComboBox.IsEnabled = versions.Count > 0;
                ApplyVersionButton.IsEnabled = versions.Count > 0;
                CurrentVersionInfoText.Text = string.Format(Translate.Ymm4CurrentVersionInfo, currentVerText, edition);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!ct.IsCancellationRequested)
                {
                    CurrentVersionInfoText.Text = string.Format(Translate.Ymm4VersionLoadFailed, ex.Message);
                }
            }
        }

        private string GetVersionFromExeOrInstance(string exePath)
        {
            if (File.Exists(exePath))
            {
                try
                {
                    var fvi = System.Diagnostics.FileVersionInfo.GetVersionInfo(exePath);
                    if (!string.IsNullOrWhiteSpace(fvi.FileVersion) && Version.TryParse(fvi.FileVersion, out var v))
                    {
                        return v.ToString();
                    }
                }
                catch { }
            }
            return _instance.GetLocalVersion();
        }

        private void ApplyVersion_Click(object sender, RoutedEventArgs e)
        {
            if (VersionComboBox.SelectedItem is not Version targetVersion) return;

            string exePath = ExePathTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return;

            string currentVerText = GetVersionFromExeOrInstance(exePath);
            if (Version.TryParse(currentVerText, out var currentV) && currentV == targetVersion)
            {
                ThemedMessageBox.Show(
                    this,
                    string.Format(Translate.Ymm4SameVersion, targetVersion),
                    Translate.InformationTitle,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            string edition = Ymm4UpdaterService.GetEditionName(_isLite);
            string displayName = string.IsNullOrWhiteSpace(NameTextBox.Text) ? _instance.Name : NameTextBox.Text.Trim();
            var confirm = ThemedMessageBox.Show(
                this,
                string.Format(Translate.Ymm4VersionChangeConfirm.Replace("\\n", "\n"), displayName, edition, currentVerText, targetVersion),
                Translate.Ymm4UpdatingTitle,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            // 現在のパス変更も反映した一時インスタンス情報で適用
            var targetInstance = string.Equals(exePath, _instance.ExePath, StringComparison.OrdinalIgnoreCase)
                ? _instance
                : new InstanceInfo { Name = displayName, ExePath = exePath };

            var progressWin = new YmmUpdateProgressWindow(
                targetInstance,
                targetVersion,
                _isLite,
                LaunchAfterUpdateCheckBox.IsChecked == true)
            {
                Owner = this
            };
            progressWin.ShowDialog();

            if (progressWin.Succeeded)
            {
                string updatedVerText = progressWin.LaunchedExternalUpdater
                    ? targetVersion.ToString()
                    : GetVersionFromExeOrInstance(exePath);
                CurrentVersionInfoText.Text = string.Format(Translate.Ymm4CurrentVersionInfo, updatedVerText, edition);

                if (Version.TryParse(updatedVerText, out var updatedV) && _availableVersions.Count > 0)
                {
                    _instance.HasUpdate = _availableVersions[0] > updatedV;
                }
            }
        }

        private async void BrowseExe_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = Translate.ExecutableFileFilter,
                Title = Translate.SelectExeTitle
            };
            if (dialog.ShowDialog() == true)
            {
                ExePathTextBox.Text = dialog.FileName;
                await LoadVersionsAsync(dialog.FileName);
            }
        }

        private void BrowseIcon_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = Translate.ImageFileFilter,
                Title = Translate.SelectIconTitle
            };
            if (dialog.ShowDialog() == true)
            {
                IconPathTextBox.Text = dialog.FileName;
            }
        }

        private void InheritSettings_Click(object sender, RoutedEventArgs e)
        {
            var mainWindow = Application.Current.MainWindow as MainWindow;
            if (mainWindow == null) return;

            var instances = mainWindow.Instances
                .Where(i => i.IsRealInstance && i.ExePath != _instance.ExePath)
                .ToList();

            if (instances.Count == 0)
            {
                ThemedMessageBox.Show(Translate.NoOtherInstance, Translate.InformationTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dlg = new SettingsInheritDialog(instances) { Owner = this };
            if (dlg.ShowDialog() == true && dlg.SelectedFiles.Count > 0)
            {
                CopySettingsFiles(dlg.SelectedFiles, dlg.SourceExePath, ExePathTextBox.Text);
                ThemedMessageBox.Show(string.Format(Translate.InheritComplete, dlg.SelectedFiles.Count), Translate.Complete, MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void CopySettingsFiles(System.Collections.Generic.List<string> files, string srcExePath, string dstExePath)
        {
            try
            {
                string srcBase = GetLatestVersionDir(Path.Combine(Path.GetDirectoryName(srcExePath) ?? "", "user", "setting"));
                string dstBase = GetLatestVersionDir(Path.Combine(Path.GetDirectoryName(dstExePath) ?? "", "user", "setting"));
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
                ThemedMessageBox.Show(string.Format(Translate.InheritFailed, ex.Message), Translate.ErrorTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static string GetLatestVersionDir(string settingsDir)
        {
            if (!Directory.Exists(settingsDir)) return settingsDir;
            var dirs = new DirectoryInfo(settingsDir).GetDirectories().OrderByDescending(d => d.LastWriteTime).ToArray();
            return dirs.Length > 0 ? dirs[0].FullName : settingsDir;
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(NameTextBox.Text))
            {
                string name = NameTextBox.Text.Trim();
                if (name is "." or "..")
                {
                    ThemedMessageBox.Show("インスタンス名に「.」または「..」は使用できません。", Translate.ErrorTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                    NameTextBox.Focus();
                    NameTextBox.SelectAll();
                    return;
                }
                _instance.Name = name;
            }

            if (!string.IsNullOrWhiteSpace(ExePathTextBox.Text))
            {
                _instance.ExePath = ExePathTextBox.Text.Trim();
            }

            string iconPath = IconPathTextBox.Text.Trim();
            if (!string.IsNullOrEmpty(iconPath) && File.Exists(iconPath))
            {
                _instance.IconPath = iconPath;
            }
            else
            {
                _instance.IconPath = null;
            }
            _instance.IconBgType = "None";

            DialogResult = true;
        }
    }
}
