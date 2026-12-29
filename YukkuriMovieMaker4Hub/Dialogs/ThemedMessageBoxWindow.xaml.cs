using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace YukkuriMovieMaker4Hub
{
    public partial class ThemedMessageBoxWindow : Window
    {
        private readonly MessageBoxButton _buttons;
        public MessageBoxResult Result { get; private set; } = MessageBoxResult.None;

        public ThemedMessageBoxWindow(
            string messageBoxText,
            string caption,
            MessageBoxButton button,
            MessageBoxImage icon)
        {
            InitializeComponent();
            ThemeHelper.Sync(this);

            _buttons = button;
            Title = string.IsNullOrEmpty(caption) ? "YukkuriMovieMaker4Hub" : caption;
            MessageTextBox.Text = messageBoxText ?? string.Empty;

            ApplyIcon(icon);
            BuildButtons(button);
        }

        private void ApplyIcon(MessageBoxImage icon)
        {
            string? pathData = null;
            Brush? brush = null;

            switch (icon)
            {
                case MessageBoxImage.Information:
                    pathData = "M11,9H13V7H11M12,20C7.59,20 4,16.41 4,12C4,7.59 7.59,4 12,4C16.41,4 20,7.59 20,12C20,16.41 16.41,20 12,20M12,2A10,10 0 0,0 2,12A10,10 0 0,0 12,22A10,10 0 0,0 22,12A10,10 0 0,0 12,2M11,17H13V11H11V17Z";
                    brush = TryFindResource("AccentBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD4));
                    break;
                case MessageBoxImage.Question:
                    pathData = "M15.07,11.25L14.17,12.17C13.45,12.89 13,13.5 13,15H11V14.5C11,13.39 11.45,12.39 12.17,11.67L13.41,10.41C13.78,10.05 14,9.55 14,9C14,7.89 13.1,7 12,7A2,2 0 0,0 10,9H8A4,4 0 0,1 12,5A4,4 0 0,1 16,9C16,9.88 15.64,10.67 15.07,11.25M13,19H11V17H13M12,2A10,10 0 0,0 2,12A10,10 0 0,0 12,22A10,10 0 0,0 22,12C22,6.47 17.5,2 12,2Z";
                    brush = TryFindResource("AccentBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD4));
                    break;
                case MessageBoxImage.Warning:
                    pathData = "M13,14H11V9H13M13,18H11V16H13M1,21H23L12,2L1,21Z";
                    brush = new SolidColorBrush(Color.FromRgb(0xE0, 0xA8, 0x00));
                    break;
                case MessageBoxImage.Error:
                    pathData = "M12,2C17.53,2 22,6.47 22,12C22,17.53 17.53,22 12,22C6.47,22 2,17.53 2,12C2,6.47 6.47,2 12,2M15.59,7L12,10.59L8.41,7L7,8.41L10.59,12L7,15.59L8.41,17L12,13.41L15.59,17L17,15.59L13.41,12L17,8.41L15.59,7Z";
                    brush = new SolidColorBrush(Color.FromRgb(0xE0, 0x4F, 0x4F));
                    break;
            }

            if (pathData == null)
            {
                IconViewbox.Visibility = Visibility.Collapsed;
                return;
            }

            IconPath.Data = Geometry.Parse(pathData);
            IconPath.Fill = brush;
            IconViewbox.Visibility = Visibility.Visible;
        }

        private void BuildButtons(MessageBoxButton button)
        {
            ButtonPanel.Children.Clear();

            switch (button)
            {
                case MessageBoxButton.OK:
                    Result = MessageBoxResult.OK;
                    AddButton(Translate.OkButton, MessageBoxResult.OK, isPrimary: true, isDefault: true, isCancel: true);
                    break;
                case MessageBoxButton.OKCancel:
                    Result = MessageBoxResult.Cancel;
                    AddButton(Translate.OkButton, MessageBoxResult.OK, isPrimary: true, isDefault: true, isCancel: false);
                    AddButton(Translate.Cancel, MessageBoxResult.Cancel, isPrimary: false, isDefault: false, isCancel: true);
                    break;
                case MessageBoxButton.YesNo:
                    Result = MessageBoxResult.No;
                    AddButton(Translate.YesButton, MessageBoxResult.Yes, isPrimary: true, isDefault: true, isCancel: false);
                    AddButton(Translate.NoButton, MessageBoxResult.No, isPrimary: false, isDefault: false, isCancel: true);
                    break;
                case MessageBoxButton.YesNoCancel:
                    Result = MessageBoxResult.Cancel;
                    AddButton(Translate.YesButton, MessageBoxResult.Yes, isPrimary: true, isDefault: true, isCancel: false);
                    AddButton(Translate.NoButton, MessageBoxResult.No, isPrimary: false, isDefault: false, isCancel: false);
                    AddButton(Translate.Cancel, MessageBoxResult.Cancel, isPrimary: false, isDefault: false, isCancel: true);
                    break;
            }
        }

        private void AddButton(string text, MessageBoxResult result, bool isPrimary, bool isDefault, bool isCancel)
        {
            var btn = new Button
            {
                Content = text,
                MinWidth = 78,
                Height = 28,
                Padding = new Thickness(14, 0, 14, 0),
                Margin = new Thickness(ButtonPanel.Children.Count > 0 ? 8 : 0, 0, 0, 0),
                IsDefault = isDefault,
                IsCancel = isCancel,
                Cursor = Cursors.Hand
            };

            if (isPrimary)
            {
                btn.SetResourceReference(BackgroundProperty, "AccentBrush");
                btn.SetResourceReference(ForegroundProperty, "AccentTextBrush");
                btn.SetResourceReference(BorderBrushProperty, "AccentBrush");
            }

            btn.Click += (_, _) =>
            {
                Result = result;
                Close();
            };

            ButtonPanel.Children.Add(btn);
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Result = _buttons switch
                {
                    MessageBoxButton.OK => MessageBoxResult.OK,
                    MessageBoxButton.YesNo => MessageBoxResult.No,
                    _ => MessageBoxResult.Cancel
                };
                Close();
                e.Handled = true;
            }
        }
    }

    /// <summary>
    /// アプリのテーマ（ライト・ダーク・ブラック・YMM4連動・カスタムテーマ・フォント）に
    /// 完全追従するメッセージボックス。
    /// </summary>
    public static class ThemedMessageBox
    {
        public static MessageBoxResult Show(string messageBoxText)
            => Show(null, messageBoxText, "YukkuriMovieMaker4Hub", MessageBoxButton.OK, MessageBoxImage.None);

        public static MessageBoxResult Show(string messageBoxText, string caption)
            => Show(null, messageBoxText, caption, MessageBoxButton.OK, MessageBoxImage.None);

        public static MessageBoxResult Show(string messageBoxText, string caption, MessageBoxButton button)
            => Show(null, messageBoxText, caption, button, MessageBoxImage.None);

        public static MessageBoxResult Show(string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon)
            => Show(null, messageBoxText, caption, button, icon);

        public static MessageBoxResult Show(Window? owner, string messageBoxText)
            => Show(owner, messageBoxText, "YukkuriMovieMaker4Hub", MessageBoxButton.OK, MessageBoxImage.None);

        public static MessageBoxResult Show(Window? owner, string messageBoxText, string caption)
            => Show(owner, messageBoxText, caption, MessageBoxButton.OK, MessageBoxImage.None);

        public static MessageBoxResult Show(Window? owner, string messageBoxText, string caption, MessageBoxButton button)
            => Show(owner, messageBoxText, caption, button, MessageBoxImage.None);

        public static MessageBoxResult Show(
            Window? owner,
            string messageBoxText,
            string caption,
            MessageBoxButton button,
            MessageBoxImage icon)
        {
            var app = Application.Current;
            if (app == null)
            {
                return MessageBox.Show(messageBoxText, caption, button, icon);
            }

            if (!app.Dispatcher.CheckAccess())
            {
                return app.Dispatcher.Invoke(() => ShowInternal(owner, messageBoxText, caption, button, icon));
            }

            return ShowInternal(owner, messageBoxText, caption, button, icon);
        }

        private static MessageBoxResult ShowInternal(
            Window? owner,
            string messageBoxText,
            string caption,
            MessageBoxButton button,
            MessageBoxImage icon)
        {
            var resolvedOwner = ResolveOwner(owner);
            var dlg = new ThemedMessageBoxWindow(messageBoxText, caption, button, icon);

            if (resolvedOwner != null)
            {
                dlg.Owner = resolvedOwner;
                dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            dlg.ShowDialog();

            if (resolvedOwner != null && resolvedOwner.IsVisible)
            {
                try { resolvedOwner.Activate(); } catch { }
            }

            return dlg.Result;
        }

        private static Window? ResolveOwner(Window? explicitOwner)
        {
            if (explicitOwner != null && explicitOwner.IsVisible && explicitOwner.IsLoaded)
            {
                return explicitOwner;
            }

            var app = Application.Current;
            if (app == null) return null;

            var active = app.Windows.OfType<Window>()
                .FirstOrDefault(w => w.IsActive && w.IsVisible && w.IsLoaded);
            if (active != null) return active;

            var main = app.MainWindow;
            if (main != null && main.IsVisible && main.IsLoaded)
            {
                return main;
            }

            return app.Windows.OfType<Window>().FirstOrDefault(w => w.IsVisible && w.IsLoaded);
        }
    }
}
