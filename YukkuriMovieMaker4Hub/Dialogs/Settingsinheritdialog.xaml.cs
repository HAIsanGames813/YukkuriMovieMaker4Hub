using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace YukkuriMovieMaker4Hub
{
    public class SettingsFileItem : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        void OnPropertyChanged(string n) => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(n));

        public string FileName { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Category { get; set; } = "標準";
        public bool IsPlugin { get; set; }
        public Brush BadgeBrush => IsPlugin
            ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#9C27B0"))
            : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0078D4"));

        private bool _isChecked;
        public bool IsChecked
        {
            get => _isChecked;
            set { _isChecked = value; OnPropertyChanged(nameof(IsChecked)); }
        }
    }

    public partial class SettingsInheritDialog : Window
    {
        private static readonly Dictionary<string, (string Description, bool DefaultChecked)> _knownDefinitions = new(StringComparer.OrdinalIgnoreCase)
        {
            ["YukkuriMovieMaker.Controls.BrushTypeComboBoxSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Controls.ControlSettings.json"] = ("時間制御カーブエディタテンプレート", true),
            ["YukkuriMovieMaker.KanjiToYomi.Core.KanjiToYomiCoreSettings.json"] = ("発音変換エンジン", false),
            ["YukkuriMovieMaker.KanjiToYomi.UserDictionary.json"] = ("辞書機能", true),
            ["YukkuriMovieMaker.Plugin.Community.Shape.Pen.PenSettings.json"] = ("ペン機能の設定", false),
            ["YukkuriMovieMaker.Plugin.Community.TextCompletion.GoogleAI.GeminiTextCompletionSettings.json"] = ("AIテキスト生成設定(Gemini)", false),
            ["YukkuriMovieMaker.Plugin.Community.TextCompletion.Grok.GrokSettings.json"] = ("AIテキスト生成設定(Grok)", false),
            ["YukkuriMovieMaker.Plugin.Community.TextCompletion.Others.OthersSettings.json"] = ("AIテキスト生成設定(その他)", false),
            ["YukkuriMovieMaker.Plugin.Community.Tool.Browser.BrowserSettings.json"] = ("ブラウザ設定", true),
            ["YukkuriMovieMaker.Plugin.Community.Tool.Explorer.ExplorerSettings.json"] = ("エクスプローラーブックマーク設定", true),
            ["YukkuriMovieMaker.Plugin.Community.Tool.Notepad.NotepadSettings.json"] = ("メモ帳設定", true),
            ["YukkuriMovieMaker.Plugin.Community.Tool.PluginPortal.PluginPortalSettings.json"] = ("プラグインポータル", false),
            ["YukkuriMovieMaker.Plugin.Community.Transcription.Whisper.WhisperTranscriptionSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Plugin.Community.Voice.AivisCloudAPI.AivisCloudAPISettings.json"] = ("合成音声設定(AivisSpeech)", false),
            ["YukkuriMovieMaker.Plugin.Community.Voice.ElevenLabs.ElevenLabsSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Plugin.Community.Voice.GeminiTTS.GeminiTTSSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Plugin.Community.Voice.Kotodama.KotodamaSettings.json"] = ("合成音声設定(Kotodama)", false),
            ["YukkuriMovieMaker.Plugin.Community.Voice.LivetoonTTS.LivetoonTTSSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Plugin.Community.Voice.VoiSonaTalk.VoiSonaTalkSettings.json"] = ("合成音声設定(VoiSonaTalk)", false),
            ["YukkuriMovieMaker.Plugin.FileSource.FFmpeg.FFmpegVideoFileWriterSettings.json"] = ("FFmpeg出力テンプレート", true),
            ["YukkuriMovieMaker.Plugin.FileWriter.MediaFoundation.MFVideoFileWriterSettings.json"] = ("MFVideo書き出し設定", true),
            ["YukkuriMovieMaker.Plugin.FileWriter.PngWav.PngWavFileWriterSettings.json"] = ("連番PNG+WAV出力設定", true),
            ["YukkuriMovieMaker.Plugin.PluginLoaderSettings.json"] = ("プラグイン情報表示", false),
            ["YukkuriMovieMaker.Plugin.Tachie.AnimationTachie.AnimationTachieManagerSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Plugin.Tachie.Psd.PsdFileSettingsViewSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Plugin.TextCompletion.OpenAI.OpenAIAPISettings.json"] = ("AIテキスト生成設定(トークン)", false),
            ["YukkuriMovieMaker.Plugin.TextCompletion.OpenAI.OpenAIChatTextCompletionPluginSettings.json"] = ("AIテキスト生成設定(ChatGPT)", false),
            ["YukkuriMovieMaker.Settings.AIVOICESettings.json"] = ("合成音声設定(AIVOICE)", false),
            ["YukkuriMovieMaker.Settings.AmazonPollySettings.json"] = ("", false),
            ["YukkuriMovieMaker.Settings.AqSettings.json"] = ("合成音声設定(AquesTalk)", false),
            ["YukkuriMovieMaker.Settings.CeVIOSettings.json"] = ("合成音声設定(CeVOICE)", false),
            ["YukkuriMovieMaker.Settings.CharacterEditorViewSettings.json"] = ("キャラクター設定キャラリスト表示幅", false),
            ["YukkuriMovieMaker.Settings.CharacterSettings.json"] = ("キャラクター設定", true),
            ["YukkuriMovieMaker.Settings.CoeFontSettings.json"] = ("合成音声設定(CoeFont)", false),
            ["YukkuriMovieMaker.Settings.COEIROINK2Settings.json"] = ("合成音声設定(COEIROINK2)", false),
            ["YukkuriMovieMaker.Settings.ColorSettings.json"] = ("カラーパレット設定", true),
            ["YukkuriMovieMaker.Settings.CommandSettings.json"] = ("ショートカットキー設定", true),
            ["YukkuriMovieMaker.Settings.CommandSettingsViewProvider.json"] = ("", false),
            ["YukkuriMovieMaker.Settings.DeveloperModeSettings.json"] = ("開発者モード", false),
            ["YukkuriMovieMaker.Settings.DeveloperModeSettingsProvider.json"] = ("", false),
            ["YukkuriMovieMaker.Settings.EffectEditorSettings.json"] = ("エフェクトビュー設定", false),
            ["YukkuriMovieMaker.Settings.EffectSettings.json"] = ("アイテムデフォルト設定", true),
            ["YukkuriMovieMaker.Settings.FileSettings.json"] = ("ファイル設定", true),
            ["YukkuriMovieMaker.Settings.FontSettings.json"] = ("フォント設定", true),
            ["YukkuriMovieMaker.Settings.GoogleTTSSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Settings.ItemSettings.json"] = ("テンプレート設定", true),
            ["YukkuriMovieMaker.Settings.MicrosoftAzureTTSSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Settings.OpenAITTSSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Settings.ResourceDirectorySettings.json"] = ("", false),
            ["YukkuriMovieMaker.Settings.SAPI5VoiceSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Settings.SearchSettings.json"] = ("検索設定", false),
            ["YukkuriMovieMaker.Settings.SettingsViewSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Settings.ShapeSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Settings.TALQuSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Settings.TemplateEditorViewSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Settings.TextCompletionServiceSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Settings.TimelineResourceSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Settings.TimelineSettings.json"] = ("タイムライン設定", true),
            ["YukkuriMovieMaker.Settings.TransitionSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Settings.VOICEPEAKSettings.json"] = ("合成音声設定(VOICEPEAK)", false),
            ["YukkuriMovieMaker.Settings.VOICEVOXSettings.json"] = ("合成音声設定(VOICEVOX)", false),
            ["YukkuriMovieMaker.Settings.VolumeAnalyzerSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Settings.YMMSettings.json"] = ("UI、処理、ウィンドウ配置設定", true),
            ["YukkuriMovieMaker.Settings.YomiteProgramSettings.json"] = ("", false),
            ["YukkuriMovieMaker.Transcription.TranscriptionSettings.json"] = ("", false),
            ["YukkuriMovieMaker.VideoFileWriter.ResourceDirectorySettingsViewProvider.json"] = ("", false),
            ["YukkuriMovieMaker.VideoFileWriter.VideoFileWriterSettings.json"] = ("", false),
            ["YukkuriMovieMaker.VideoFileWriter.YMMSettingsViewProvider.json"] = ("", false),
            ["YukkuriMovieMaker.Voice.StyleBertVits2.StyleBertVits2Settings.json"] = ("", false),
        };

        private readonly IReadOnlyList<InstanceInfo>? _instances;
        private string _settingsDir = string.Empty;
        private readonly List<SettingsFileItem> _items = new();
        private int _lastCheckedIndex = -1;

        public List<string> SelectedFiles { get; private set; } = new();
        public string SourceExePath { get; private set; } = string.Empty;

        public SettingsInheritDialog(IReadOnlyList<InstanceInfo> instances)
        {
            InitializeComponent();
            ThemeHelper.Sync(this);
            _instances = instances;

            SourceInstanceComboBox.ItemsSource = _instances;
            if (_instances.Count > 0)
            {
                SourceInstanceComboBox.SelectedIndex = 0;
            }
        }

        public SettingsInheritDialog(string settingsDir)
        {
            InitializeComponent();
            ThemeHelper.Sync(this);
            _settingsDir = settingsDir;
            LoadFiles();
        }

        private void SourceInstanceComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SourceInstanceComboBox.SelectedItem is InstanceInfo inst)
            {
                SourceExePath = inst.ExePath;
                _settingsDir = Path.Combine(Path.GetDirectoryName(inst.ExePath) ?? "", "user", "setting");
                LoadFiles();
            }
        }

        private void LoadFiles()
        {
            _items.Clear();
            _lastCheckedIndex = -1;
            try
            {
                string baseDir = _settingsDir;
                if (Directory.Exists(baseDir))
                {
                    var versionDirs = new DirectoryInfo(baseDir).GetDirectories()
                        .OrderByDescending(d => d.LastWriteTime).ToArray();
                    if (versionDirs.Length > 0)
                        baseDir = versionDirs[0].FullName;
                }

                if (Directory.Exists(baseDir))
                {
                    var jsonFiles = Directory.GetFiles(baseDir, "*.json")
                        .Select(Path.GetFileName)
                        .Where(f => f != null)
                        .Cast<string>()
                        .OrderBy(f => f)
                        .ToList();

                    foreach (var fn in jsonFiles)
                    {
                        string rawName = Path.GetFileNameWithoutExtension(fn);
                        string displayName = rawName.StartsWith("YukkuriMovieMaker.")
                            ? rawName.Substring("YukkuriMovieMaker.".Length)
                            : rawName;

                        string description;
                        bool defaultChecked;
                        string category;
                        bool isPlugin;

                        if (_knownDefinitions.TryGetValue(fn, out var meta))
                        {
                            description = !string.IsNullOrEmpty(meta.Description) ? meta.Description : displayName;
                            defaultChecked = meta.DefaultChecked;
                            isPlugin = fn.Contains(".Plugin.");
                            category = isPlugin ? "プラグイン" : "標準";
                        }
                        else
                        {
                            // リストに載っていない未知のファイルはすべてプラグイン設定として明示
                            description = $"プラグイン設定 ({displayName})";
                            defaultChecked = false;
                            isPlugin = true;
                            category = "プラグイン";
                        }

                        _items.Add(new SettingsFileItem
                        {
                            FileName = fn,
                            DisplayName = displayName,
                            Description = description,
                            Category = category,
                            IsPlugin = isPlugin,
                            IsChecked = defaultChecked
                        });
                    }
                }
            }
            catch { }

            FileList.ItemsSource = null;
            FileList.ItemsSource = _items;
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _items) item.IsChecked = true;
        }

        private void DeselectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _items) item.IsChecked = false;
        }

        private void CheckSelectedRange_Click(object sender, RoutedEventArgs e)
        {
            var selectedItems = FileList.SelectedItems.OfType<SettingsFileItem>().ToList();
            if (selectedItems.Count > 0)
            {
                foreach (var item in selectedItems) item.IsChecked = true;
            }
        }

        private void CheckBox_Click(object sender, RoutedEventArgs e)
        {
            if (sender is CheckBox cb && cb.DataContext is SettingsFileItem clickedItem)
            {
                int currentIndex = _items.IndexOf(clickedItem);
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && _lastCheckedIndex >= 0 && currentIndex >= 0)
                {
                    int start = Math.Min(_lastCheckedIndex, currentIndex);
                    int end = Math.Max(_lastCheckedIndex, currentIndex);
                    bool targetState = clickedItem.IsChecked;
                    for (int i = start; i <= end; i++)
                    {
                        _items[i].IsChecked = targetState;
                    }
                }
                _lastCheckedIndex = currentIndex;
            }
        }

        private void Execute_Click(object sender, RoutedEventArgs e)
        {
            SelectedFiles = _items.Where(i => i.IsChecked).Select(i => i.FileName).ToList();
            DialogResult = true;
        }
    }
}