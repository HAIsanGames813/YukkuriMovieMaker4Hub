using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace YukkuriMovieMaker4Hub
{
    public partial class SplashWindow : Window
    {
        public bool WasCancelledByUser { get; private set; }

        public SplashWindow(string? fontFamilyName = null, FlowDirection flowDirection = FlowDirection.LeftToRight)
        {
            InitializeComponent();
            FlowDirection = flowDirection;

            if (!string.IsNullOrWhiteSpace(fontFamilyName))
            {
                try
                {
                    var font = new FontFamily(fontFamilyName);
                    Resources["AppFont"] = font;
                    FontFamily = font;
                }
                catch { }
            }

            AppNameText.Text = FormatTwoLineAppName(Translate.SplashAppName);
            StatusText.Text = Translate.StartingUp;
            Loaded += (_, _) => ThemeHelper.ApplyTitleBarTheme(this, ThemeHelper.IsCurrentDarkTheme);
        }

        private static string FormatTwoLineAppName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Contains('\n'))
                return name;

            int makerIndex = name.IndexOf("Maker", StringComparison.OrdinalIgnoreCase);
            if (makerIndex > 0)
            {
                return name.Substring(0, makerIndex).TrimEnd() + "\n" + name.Substring(makerIndex).TrimStart();
            }

            return name;
        }

        public void SetStatus(string status, double? progress = null)
        {
            void Update()
            {
                StatusText.Text = status;
                if (progress.HasValue)
                {
                    StartupProgressBar.IsIndeterminate = false;
                    StartupProgressBar.Value = Math.Clamp(progress.Value, 0.0, 1.0);
                }
                else
                {
                    StartupProgressBar.IsIndeterminate = true;
                }
            }

            if (Dispatcher.CheckAccess())
                Update();
            else
                Dispatcher.Invoke(Update);
        }

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            WasCancelledByUser = true;
            Close();
        }
    }
}
