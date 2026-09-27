using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace YukkuriMovieMaker4Hub
{
    public class SettingsFileItem : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        void OnPropertyChanged(string n) => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(n));

        public string FileName { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public bool IsPlugin { get; set; }

        private bool _isChecked;
        public bool IsChecked
        {
            get => _isChecked;
            set { _isChecked = value; OnPropertyChanged(nameof(IsChecked)); }
        }
    }

    public partial class SettingsInheritDialog : Window
    {
        private static readonly Dictionary<string, (Func<string> GetDescription, bool DefaultChecked)> _knownDefinitions = new(StringComparer.OrdinalIgnoreCase)
        {
            ["YukkuriMovieMaker.Controls.BrushPresetSettings.json"] = (() => Translate.SettingDesc_Controls_BrushPreset, false),
            ["YukkuriMovieMaker.Controls.BrushTypeComboBoxSettings.json"] = (() => Translate.SettingDesc_Controls_BrushTypeComboBox, false),
            ["YukkuriMovieMaker.Controls.ControlSettings.json"] = (() => Translate.SettingDesc_Controls_ControlSettings, true),
            ["YukkuriMovieMaker.KanjiToYomi.Core.KanjiToYomiCoreSettings.json"] = (() => Translate.SettingDesc_KanjiToYomi_Core, false),
            ["YukkuriMovieMaker.KanjiToYomi.UserDictionary.json"] = (() => Translate.SettingDesc_KanjiToYomi_UserDictionary, true),
            ["YukkuriMovieMaker.Plugin.Community.Effect.Audio.Vst3.Vst3ScanCacheSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Effect_Audio_Vst3_ScanCache, false),
            ["YukkuriMovieMaker.Plugin.Community.Effect.Audio.Vst3.Vst3Settings.json"] = (() => Translate.SettingDesc_Plugin_Community_Effect_Audio_Vst3_Settings, false),
            ["YukkuriMovieMaker.Plugin.Community.Effect.Video.Container.EffectTabSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Effect_Video_Container_EffectTab, false),
            ["YukkuriMovieMaker.Plugin.Community.Effect.Video.OpenFx.OpenFxScanCacheSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Effect_Video_OpenFx_ScanCache, false),
            ["YukkuriMovieMaker.Plugin.Community.Effect.Video.OpenFx.OpenFxSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Effect_Video_OpenFx_Settings, false),
            ["YukkuriMovieMaker.Plugin.Community.Effect.Video.PuppetDeformation.PuppetDeformationEditorSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Effect_Video_PuppetDeformation, false),
            ["YukkuriMovieMaker.Plugin.Community.Effect.Video.VectorFieldWarp.VectorFieldWarpEditorSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Effect_Video_VectorFieldWarp, false),
            ["YukkuriMovieMaker.Plugin.Community.FileSource.Audio.MIDI.MidiPluginSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_FileSource_Audio_MIDI, false),
            ["YukkuriMovieMaker.Plugin.Community.Shape.Pen.PenSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Shape_Pen, false),
            ["YukkuriMovieMaker.Plugin.Community.TextCompletion.ClaudeCode.ClaudeCodeSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_TextCompletion_ClaudeCode, false),
            ["YukkuriMovieMaker.Plugin.Community.TextCompletion.CodexCLI.CodexCLISettings.json"] = (() => Translate.SettingDesc_Plugin_Community_TextCompletion_CodexCLI, false),
            ["YukkuriMovieMaker.Plugin.Community.TextCompletion.GoogleAI.GeminiTextCompletionSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_TextCompletion_Gemini, false),
            ["YukkuriMovieMaker.Plugin.Community.TextCompletion.Grok.GrokSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_TextCompletion_Grok, false),
            ["YukkuriMovieMaker.Plugin.Community.TextCompletion.Others.OthersSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_TextCompletion_Others, false),
            ["YukkuriMovieMaker.Plugin.Community.Tool.Browser.BrowserSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Tool_Browser, true),
            ["YukkuriMovieMaker.Plugin.Community.Tool.Explorer.ExplorerSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Tool_Explorer, true),
            ["YukkuriMovieMaker.Plugin.Community.Tool.Notepad.NotepadSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Tool_Notepad, true),
            ["YukkuriMovieMaker.Plugin.Community.Tool.PluginPortal.PluginPortalSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Tool_PluginPortal, false),
            ["YukkuriMovieMaker.Plugin.Community.Tool.Recording.RecordingSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Tool_Recording, false),
            ["YukkuriMovieMaker.Plugin.Community.Transcription.Whisper.WhisperTranscriptionSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Transcription_Whisper, false),
            ["YukkuriMovieMaker.Plugin.Community.Voice.AivisCloudAPI.AivisCloudAPISettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Voice_AivisCloudAPI, false),
            ["YukkuriMovieMaker.Plugin.Community.Voice.ElevenLabs.ElevenLabsSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Voice_ElevenLabs, false),
            ["YukkuriMovieMaker.Plugin.Community.Voice.GeminiTTS.GeminiTTSSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Voice_GeminiTTS, false),
            ["YukkuriMovieMaker.Plugin.Community.Voice.GrokTTS.GrokTTSSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Voice_GrokTTS, false),
            ["YukkuriMovieMaker.Plugin.Community.Voice.IrodoriTTS.IrodoriTTSSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Voice_IrodoriTTS, false),
            ["YukkuriMovieMaker.Plugin.Community.Voice.Kotodama.KotodamaSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Voice_Kotodama, false),
            ["YukkuriMovieMaker.Plugin.Community.Voice.LivetoonTTS.LivetoonTTSSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Voice_LivetoonTTS, false),
            ["YukkuriMovieMaker.Plugin.Community.Voice.PiperPlus.PiperPlusSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Voice_PiperPlus, false),
            ["YukkuriMovieMaker.Plugin.Community.Voice.VoiSonaTalk.VoiSonaTalkSettings.json"] = (() => Translate.SettingDesc_Plugin_Community_Voice_VoiSonaTalk, false),
            ["YukkuriMovieMaker.Plugin.FileSource.FFmpeg.FFmpegVideoFileWriterSettings.json"] = (() => Translate.SettingDesc_Plugin_FileSource_FFmpeg, true),
            ["YukkuriMovieMaker.Plugin.FileWriter.MediaFoundation.MFVideoFileWriterSettings.json"] = (() => Translate.SettingDesc_Plugin_FileWriter_MediaFoundation, true),
            ["YukkuriMovieMaker.Plugin.FileWriter.PngWav.PngWavFileWriterSettings.json"] = (() => Translate.SettingDesc_Plugin_FileWriter_PngWav, true),
            ["YukkuriMovieMaker.Plugin.PluginLoaderSettings.json"] = (() => Translate.SettingDesc_Plugin_PluginLoader, false),
            ["YukkuriMovieMaker.Plugin.Tachie.AnimationTachie.AnimationTachieManagerSettings.json"] = (() => Translate.SettingDesc_Plugin_Tachie_AnimationTachie, false),
            ["YukkuriMovieMaker.Plugin.Tachie.Psd.PsdFileSettingsViewSettings.json"] = (() => Translate.SettingDesc_Plugin_Tachie_Psd, false),
            ["YukkuriMovieMaker.Plugin.TextCompletion.OpenAI.OpenAIAPISettings.json"] = (() => Translate.SettingDesc_Plugin_TextCompletion_OpenAI_API, false),
            ["YukkuriMovieMaker.Plugin.TextCompletion.OpenAI.OpenAIChatTextCompletionPluginSettings.json"] = (() => Translate.SettingDesc_Plugin_TextCompletion_OpenAI_Chat, false),
            ["YukkuriMovieMaker.Settings.AIVOICESettings.json"] = (() => Translate.SettingDesc_Settings_AIVOICE, false),
            ["YukkuriMovieMaker.Settings.AmazonPollySettings.json"] = (() => Translate.SettingDesc_Settings_AmazonPolly, false),
            ["YukkuriMovieMaker.Settings.AqSettings.json"] = (() => Translate.SettingDesc_Settings_AqSettings, false),
            ["YukkuriMovieMaker.Settings.AudioEffectListSettings.json"] = (() => Translate.SettingDesc_Settings_AudioEffectList, false),
            ["YukkuriMovieMaker.Settings.COEIROINK2Settings.json"] = (() => Translate.SettingDesc_Settings_COEIROINK2, false),
            ["YukkuriMovieMaker.Settings.CeVIOSettings.json"] = (() => Translate.SettingDesc_Settings_CeVIOSettings, false),
            ["YukkuriMovieMaker.Settings.CharacterEditorViewSettings.json"] = (() => Translate.SettingDesc_Settings_CharacterEditorView, false),
            ["YukkuriMovieMaker.Settings.CharacterSettings.json"] = (() => Translate.SettingDesc_Settings_CharacterSettings, true),
            ["YukkuriMovieMaker.Settings.CoeFontSettings.json"] = (() => Translate.SettingDesc_Settings_CoeFont, false),
            ["YukkuriMovieMaker.Settings.ColorSettings.json"] = (() => Translate.SettingDesc_Settings_ColorSettings, true),
            ["YukkuriMovieMaker.Settings.CommandLineSettings.json"] = (() => Translate.SettingDesc_Settings_CommandLine, false),
            ["YukkuriMovieMaker.Settings.CommandSettings.json"] = (() => Translate.SettingDesc_Settings_CommandSettings, true),
            ["YukkuriMovieMaker.Settings.CommandSettingsViewProvider.json"] = (() => Translate.SettingDesc_Settings_CommandSettingsViewProvider, false),
            ["YukkuriMovieMaker.Settings.DeveloperModeSettings.json"] = (() => Translate.SettingDesc_Settings_DeveloperMode, false),
            ["YukkuriMovieMaker.Settings.DeveloperModeSettingsProvider.json"] = (() => Translate.SettingDesc_Settings_DeveloperModeSettingsProvider, false),
            ["YukkuriMovieMaker.Settings.EffectEditorSettings.json"] = (() => Translate.SettingDesc_Settings_EffectEditor, false),
            ["YukkuriMovieMaker.Settings.EffectSettings.json"] = (() => Translate.SettingDesc_Settings_EffectSettings, true),
            ["YukkuriMovieMaker.Settings.FileSettings.json"] = (() => Translate.SettingDesc_Settings_FileSettings, true),
            ["YukkuriMovieMaker.Settings.FontSettings.json"] = (() => Translate.SettingDesc_Settings_FontSettings, true),
            ["YukkuriMovieMaker.Settings.GoogleTTSSettings.json"] = (() => Translate.SettingDesc_Settings_GoogleTTS, false),
            ["YukkuriMovieMaker.Settings.GradientMeshEditorSettings.json"] = (() => Translate.SettingDesc_Settings_GradientMeshEditor, false),
            ["YukkuriMovieMaker.Settings.ItemSettings.json"] = (() => Translate.SettingDesc_Settings_ItemSettings, true),
            ["YukkuriMovieMaker.Settings.MicrosoftAzureTTSSettings.json"] = (() => Translate.SettingDesc_Settings_MicrosoftAzureTTS, false),
            ["YukkuriMovieMaker.Settings.OpenAITTSSettings.json"] = (() => Translate.SettingDesc_Settings_OpenAITTS, false),
            ["YukkuriMovieMaker.Settings.ResourceDirectorySettings.json"] = (() => Translate.SettingDesc_Settings_ResourceDirectory, false),
            ["YukkuriMovieMaker.Settings.SAPI5VoiceSettings.json"] = (() => Translate.SettingDesc_Settings_SAPI5Voice, false),
            ["YukkuriMovieMaker.Settings.SearchSettings.json"] = (() => Translate.SettingDesc_Settings_SearchSettings, false),
            ["YukkuriMovieMaker.Settings.SettingsViewSettings.json"] = (() => Translate.SettingDesc_Settings_SettingsView, false),
            ["YukkuriMovieMaker.Settings.ShapeSettings.json"] = (() => Translate.SettingDesc_Settings_ShapeSettings, false),
            ["YukkuriMovieMaker.Settings.TALQuSettings.json"] = (() => Translate.SettingDesc_Settings_TALQu, false),
            ["YukkuriMovieMaker.Settings.TemplateEditorViewSettings.json"] = (() => Translate.SettingDesc_Settings_TemplateEditorView, false),
            ["YukkuriMovieMaker.Settings.TextCompletionServiceSettings.json"] = (() => Translate.SettingDesc_Settings_TextCompletionService, false),
            ["YukkuriMovieMaker.Settings.TimelineResourceSettings.json"] = (() => Translate.SettingDesc_Settings_TimelineResource, false),
            ["YukkuriMovieMaker.Settings.TimelineSettings.json"] = (() => Translate.SettingDesc_Settings_TimelineSettings, true),
            ["YukkuriMovieMaker.Settings.ToolSettings.json"] = (() => Translate.SettingDesc_Settings_ToolSettings, false),
            ["YukkuriMovieMaker.Settings.TransitionSettings.json"] = (() => Translate.SettingDesc_Settings_TransitionSettings, false),
            ["YukkuriMovieMaker.Settings.VOICEPEAKSettings.json"] = (() => Translate.SettingDesc_Settings_VOICEPEAK, false),
            ["YukkuriMovieMaker.Settings.VOICEVOXSettings.json"] = (() => Translate.SettingDesc_Settings_VOICEVOX, false),
            ["YukkuriMovieMaker.Settings.VideoEffectListSettings.json"] = (() => Translate.SettingDesc_Settings_VideoEffectList, false),
            ["YukkuriMovieMaker.Settings.VolumeAnalyzerSettings.json"] = (() => Translate.SettingDesc_Settings_VolumeAnalyzer, false),
            ["YukkuriMovieMaker.Settings.YMMSettings.json"] = (() => Translate.SettingDesc_Settings_YMMSettings, true),
            ["YukkuriMovieMaker.Settings.YomiteProgramSettings.json"] = (() => Translate.SettingDesc_Settings_YomiteProgram, false),
            ["YukkuriMovieMaker.Transcription.TranscriptionSettings.json"] = (() => Translate.SettingDesc_Transcription_Settings, false),
            ["YukkuriMovieMaker.VideoFileWriter.ResourceDirectorySettingsViewProvider.json"] = (() => Translate.SettingDesc_VideoFileWriter_ResourceDirectorySettingsViewProvider, false),
            ["YukkuriMovieMaker.VideoFileWriter.VideoFileWriterSettings.json"] = (() => Translate.SettingDesc_VideoFileWriter_Settings, false),
            ["YukkuriMovieMaker.VideoFileWriter.YMMSettingsViewProvider.json"] = (() => Translate.SettingDesc_VideoFileWriter_YMMSettingsViewProvider, false),
            ["YukkuriMovieMaker.Voice.StyleBertVits2.StyleBertVits2Settings.json"] = (() => Translate.SettingDesc_Voice_StyleBertVits2, false),
        };

        private readonly IReadOnlyList<InstanceInfo>? _instances;
        private string _settingsDir = string.Empty;
        private readonly ObservableCollection<SettingsFileItem> _items = new();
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

                        // 判定方法：最初に YukkuriMovieMaker とついてたら標準、でなければプラグイン
                        bool isStandard = fn.StartsWith("YukkuriMovieMaker", StringComparison.OrdinalIgnoreCase);
                        string category = isStandard ? Translate.CategoryStandard : Translate.CategoryPlugin;

                        string description;
                        bool defaultChecked;

                        if (_knownDefinitions.TryGetValue(fn, out var meta))
                        {
                            string desc = meta.GetDescription();
                            description = !string.IsNullOrEmpty(desc) ? desc : displayName;
                            defaultChecked = meta.DefaultChecked;
                        }
                        else
                        {
                            // 既知リスト外のもの
                            description = isStandard ? displayName : string.Format(Translate.SettingPluginFormat, displayName);
                            defaultChecked = false;
                        }

                        _items.Add(new SettingsFileItem
                        {
                            FileName = fn,
                            DisplayName = displayName,
                            Description = description,
                            Category = category,
                            IsPlugin = !isStandard,
                            IsChecked = defaultChecked
                        });
                    }
                }
            }
            catch { }

            FileListGrid.ItemsSource = null;
            FileListGrid.ItemsSource = _items;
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
            var selectedItems = FileListGrid.SelectedItems.OfType<SettingsFileItem>().ToList();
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
