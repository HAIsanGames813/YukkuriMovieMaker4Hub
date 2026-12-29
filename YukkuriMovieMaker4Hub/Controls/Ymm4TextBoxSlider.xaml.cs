using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace YukkuriMovieMaker4Hub.Controls
{
    /// <summary>
    /// YMM4の TextBoxSlider と同等のスタイル・操作感を持つ自己完結型コントロール。
    /// YMM4本体のDLLに依存せず、ScaleTransform配下でも振動ループが起きないよう
    /// ドラッグ開始時の物理スクリーン座標とトラック幅を基準に相対移動量で値を更新する。
    /// </summary>
    public partial class Ymm4TextBoxSlider : UserControl
    {
        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out Win32Point lpPoint);

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll")]
        private static extern int ShowCursor(bool bShow);

        [StructLayout(LayoutKind.Sequential)]
        private struct Win32Point
        {
            public int X;
            public int Y;
        }

        public static readonly DependencyProperty ValueProperty =
            DependencyProperty.Register(
                nameof(Value), typeof(double), typeof(Ymm4TextBoxSlider),
                new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnValueChanged));

        public static readonly DependencyProperty DefaultValueProperty =
            DependencyProperty.Register(
                nameof(DefaultValue), typeof(double), typeof(Ymm4TextBoxSlider),
                new PropertyMetadata(0.0));

        public static readonly DependencyProperty MinProperty =
            DependencyProperty.Register(
                nameof(Min), typeof(double), typeof(Ymm4TextBoxSlider),
                new PropertyMetadata(0.0));

        public static readonly DependencyProperty MaxProperty =
            DependencyProperty.Register(
                nameof(Max), typeof(double), typeof(Ymm4TextBoxSlider),
                new PropertyMetadata(100.0));

        public static readonly DependencyProperty DeltaProperty =
            DependencyProperty.Register(
                nameof(Delta), typeof(double), typeof(Ymm4TextBoxSlider),
                new PropertyMetadata(1.0));

        public static readonly DependencyProperty UnitProperty =
            DependencyProperty.Register(
                nameof(Unit), typeof(string), typeof(Ymm4TextBoxSlider),
                new PropertyMetadata(string.Empty));

        public static readonly DependencyProperty IsUnitVisibleProperty =
            DependencyProperty.Register(
                nameof(IsUnitVisible), typeof(bool), typeof(Ymm4TextBoxSlider),
                new PropertyMetadata(true, OnIsUnitVisibleChanged));

        public static readonly DependencyProperty StringFormatProperty =
            DependencyProperty.Register(
                nameof(StringFormat), typeof(string), typeof(Ymm4TextBoxSlider),
                new PropertyMetadata("F0", OnStringFormatChanged));

        public static readonly DependencyProperty TextBoxWidthProperty =
            DependencyProperty.Register(
                nameof(TextBoxWidth), typeof(double), typeof(Ymm4TextBoxSlider),
                new PropertyMetadata(50.0));

        public static readonly DependencyProperty AllowCtrlMouseWheelProperty =
            DependencyProperty.Register(
                nameof(AllowCtrlMouseWheel), typeof(bool), typeof(Ymm4TextBoxSlider),
                new PropertyMetadata(false));

        public double Value
        {
            get => (double)GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }

        public double DefaultValue
        {
            get => (double)GetValue(DefaultValueProperty);
            set => SetValue(DefaultValueProperty, value);
        }

        public double Min
        {
            get => (double)GetValue(MinProperty);
            set => SetValue(MinProperty, value);
        }

        public double Max
        {
            get => (double)GetValue(MaxProperty);
            set => SetValue(MaxProperty, value);
        }

        public double Delta
        {
            get => (double)GetValue(DeltaProperty);
            set => SetValue(DeltaProperty, value);
        }

        public string Unit
        {
            get => (string)GetValue(UnitProperty);
            set => SetValue(UnitProperty, value);
        }

        public bool IsUnitVisible
        {
            get => (bool)GetValue(IsUnitVisibleProperty);
            set => SetValue(IsUnitVisibleProperty, value);
        }

        public string StringFormat
        {
            get => (string)GetValue(StringFormatProperty);
            set => SetValue(StringFormatProperty, value);
        }

        public double TextBoxWidth
        {
            get => (double)GetValue(TextBoxWidthProperty);
            set => SetValue(TextBoxWidthProperty, value);
        }

        public bool AllowCtrlMouseWheel
        {
            get => (bool)GetValue(AllowCtrlMouseWheelProperty);
            set => SetValue(AllowCtrlMouseWheelProperty, value);
        }

        public event EventHandler? BeginEdit;
        public event EventHandler? EndEdit;

        private bool _isEditing;
        private bool _isRelativeDragging;
        private bool _isCursorLocked;
        private bool _selectAllOnMouseUp;
        private int _dragStartScreenX;
        private double _dragStartValue;
        private double _dragTrackWidthPx = 1.0;
        private Win32Point _cursorLockPoint;
        private Window? _hookedWindow;

        public Ymm4TextBoxSlider()
        {
            InitializeComponent();
            UpdateUnitColumn();
            UpdateTextBoxText();
            Unloaded += Ymm4TextBoxSlider_Unloaded;
        }

        private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is Ymm4TextBoxSlider control)
            {
                control.UpdateTextBoxText();
            }
        }

        private static void OnIsUnitVisibleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is Ymm4TextBoxSlider control)
            {
                control.UpdateUnitColumn();
            }
        }

        private static void OnStringFormatChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is Ymm4TextBoxSlider control)
            {
                control.UpdateTextBoxText();
            }
        }

        private void UpdateUnitColumn()
        {
            UnitColumn.Width = IsUnitVisible ? new GridLength(20) : new GridLength(0);
            UnitViewbox.Visibility = IsUnitVisible ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateTextBoxText()
        {
            if (PART_TextBox == null || PART_TextBox.IsFocused) return;
            string format = string.IsNullOrEmpty(StringFormat) ? "F0" : StringFormat;
            PART_TextBox.Text = Value.ToString(format, CultureInfo.CurrentCulture);
        }

        private void Ymm4TextBoxSlider_Unloaded(object sender, RoutedEventArgs e)
        {
            RemoveWindowHooks();
            EndEditing();
        }

        #region TextBox編集

        private void TextBox_GotFocus(object sender, RoutedEventArgs e)
        {
            HookWindow();
            StartEditing();
            if (Mouse.LeftButton == MouseButtonState.Pressed)
            {
                _selectAllOnMouseUp = true;
            }
            else
            {
                PART_TextBox.SelectAll();
            }
        }

        private void TextBox_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_selectAllOnMouseUp) return;
            _selectAllOnMouseUp = false;
            Dispatcher.BeginInvoke((Action)(() =>
            {
                if (string.IsNullOrEmpty(PART_TextBox.SelectedText))
                {
                    PART_TextBox.SelectAll();
                }
            }));
        }

        private void TextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            RemoveWindowHooks();
            CommitTextBox();
        }

        private void TextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                CommitTextBox();
                FocusWindowContent();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                CancelTextBoxEdit();
                FocusWindowContent();
                e.Handled = true;
            }
        }

        private void TextBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Up && e.Key != Key.Down) return;

            double step = GetStepDelta(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            double current = TryParseCurrentText(out double parsed) ? parsed : Value;
            double next = FixValue(current + (e.Key == Key.Up ? step : -step));
            Value = next;
            PART_TextBox.Text = FormatValue(next);
            PART_TextBox.CaretIndex = PART_TextBox.Text.Length;
            e.Handled = true;
        }

        private void TextBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && !AllowCtrlMouseWheel)
            {
                e.Handled = true;
                return;
            }

            if (!PART_TextBox.IsFocused && Keyboard.Modifiers == ModifierKeys.None) return;

            double step = GetStepDelta(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) * Math.Sign(e.Delta);
            if (!_isEditing)
            {
                StartEditing();
                Value = FixValue(Value + step);
                EndEditing();
            }
            else
            {
                Value = FixValue(Value + step);
            }
            PART_TextBox.Text = FormatValue(Value);
            PART_TextBox.CaretIndex = PART_TextBox.Text.Length;
            e.Handled = true;
        }

        private void CommitTextBox()
        {
            if (!_isEditing && !PART_TextBox.IsFocused) return;

            string text = PART_TextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                Value = FixValue(DefaultValue);
            }
            else if (TryParseNumeric(text, out double parsed))
            {
                Value = FixValue(parsed);
            }

            PART_TextBox.Text = FormatValue(Value);
            PART_TextBox.Select(0, 0);
            EndEditing();
        }

        private void CancelTextBoxEdit()
        {
            PART_TextBox.Text = FormatValue(Value);
            PART_TextBox.Select(0, 0);
            EndEditing();
        }

        private bool TryParseCurrentText(out double result) => TryParseNumeric(PART_TextBox.Text, out result);

        private bool TryParseNumeric(string text, out double result)
        {
            string cleaned = text.Trim();
            if (!string.IsNullOrEmpty(Unit) && cleaned.EndsWith(Unit, StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned[..^Unit.Length].Trim();
            }
            return double.TryParse(cleaned, NumberStyles.Float, CultureInfo.CurrentCulture, out result)
                || double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out result);
        }

        private string FormatValue(double value)
        {
            string format = string.IsNullOrEmpty(StringFormat) ? "F0" : StringFormat;
            return value.ToString(format, CultureInfo.CurrentCulture);
        }

        #endregion

        #region スライダー相対ドラッグ / カーソルロック相対ドラッグ

        private void Slider_IsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (!PART_Slider.IsEnabled && (_isRelativeDragging || _isCursorLocked))
            {
                EndEditing();
            }
        }

        private void Slider_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            // 修飾キー付き左ドラッグ、または右・中ドラッグはYMM4風のカーソルロック相対ドラッグ
            bool wantsCursorLock =
                (e.ChangedButton == MouseButton.Left && Keyboard.Modifiers != ModifierKeys.None) ||
                e.ChangedButton == MouseButton.Right ||
                e.ChangedButton == MouseButton.Middle;

            if (!wantsCursorLock || _isEditing) return;

            ClearTextBoxFocusIfNeeded();
            if (EnterCursorLock())
            {
                StartEditing();
                e.Handled = true;
            }
        }

        private void Slider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            if (!PART_Slider.IsLoaded) return;
            if (!GetCursorPos(out var startCursor)) return;

            ClearTextBoxFocusIfNeeded();

            if (!IsDescendantOfThumb(e.OriginalSource as DependencyObject))
            {
                // YMM4と同様、つまみ以外のバー部分をクリックしたときはクリック位置へ飛ばず、
                // つまみの左なら -Delta、右なら +Delta だけ変化させ、そのままドラッグしても値は変えない
                double thumbCenterScreenX = PART_Slider.PointToScreen(new Point(GetCurrentValuePosition(), 0.0)).X;
                double step = Delta <= 0 ? 1.0 : Delta;
                double steppedValue = Value;
                if (startCursor.X > thumbCenterScreenX)
                {
                    steppedValue = FixValue(Value + step);
                }
                else if (startCursor.X < thumbCenterScreenX)
                {
                    steppedValue = FixValue(Value - step);
                }

                StartEditing();
                Value = steppedValue;
                EndEditing();
                e.Handled = true;
                return;
            }

            // 変更前のスライダー位置・幅を物理スクリーン座標で固定し、ScaleTransform変更による振動ループを防ぐ
            double trackLeftScreen = PART_Slider.PointToScreen(new Point(5.0, 0.0)).X;
            double trackRightScreen = PART_Slider.PointToScreen(new Point(Math.Max(6.0, PART_Slider.ActualWidth - 5.0), 0.0)).X;
            double trackWidthPx = Math.Max(1.0, trackRightScreen - trackLeftScreen);

            _dragStartScreenX = startCursor.X;
            _dragTrackWidthPx = trackWidthPx;
            _dragStartValue = Value;
            _isRelativeDragging = true;
            StartEditing();

            if (!PART_Slider.CaptureMouse())
            {
                EndEditing();
                return;
            }

            e.Handled = true;
        }

        private void Slider_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (_isCursorLocked)
            {
                if (!GetCursorPos(out var cur)) return;
                int deltaPx = cur.X - _cursorLockPoint.X;
                if (deltaPx != 0)
                {
                    double dpi = GetDpiScaleX();
                    double step = deltaPx / dpi;
                    if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                    {
                        step *= 10.0;
                    }
                    else
                    {
                        step *= Math.Max(Delta, 0.01);
                    }
                    Value = FixValue(Value + step);
                    Canvas.SetLeft(PART_Arrow, GetCurrentValuePosition());
                    SetCursorPos(_cursorLockPoint.X, _cursorLockPoint.Y);
                }
                e.Handled = true;
                return;
            }

            if (!_isRelativeDragging) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndEditing();
                return;
            }
            if (!GetCursorPos(out var currentCursor)) return;

            double movePx = currentCursor.X - _dragStartScreenX;
            double range = Math.Max(1e-9, Max - Min);
            double next = FixValue(_dragStartValue + (movePx / _dragTrackWidthPx) * range);
            if (Math.Abs(Value - next) > 1e-9)
            {
                Value = next;
            }
            e.Handled = true;
        }

        private void Slider_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            if ((_isRelativeDragging || _isCursorLocked) && PART_Slider.IsMouseCaptured)
            {
                EndEditing();
                e.Handled = true;
            }
        }

        private void Slider_LostMouseCapture(object sender, MouseEventArgs e)
        {
            if (_isRelativeDragging || _isCursorLocked)
            {
                EndEditing();
            }
        }

        private void Slider_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && !AllowCtrlMouseWheel)
            {
                e.Handled = true;
                return;
            }

            if (!_isCursorLocked && Keyboard.Modifiers == ModifierKeys.None) return;

            double step = GetStepDelta(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) * Math.Sign(e.Delta);
            if (_isCursorLocked)
            {
                Value = FixValue(Value + step);
                Canvas.SetLeft(PART_Arrow, GetCurrentValuePosition());
                SetCursorPos(_cursorLockPoint.X, _cursorLockPoint.Y);
            }
            else
            {
                StartEditing();
                Value = FixValue(Value + step);
                EndEditing();
            }
            e.Handled = true;
        }

        private bool EnterCursorLock()
        {
            if (_isCursorLocked || !GetCursorPos(out _cursorLockPoint)) return false;
            if (!PART_Slider.CaptureMouse()) return false;

            _isCursorLocked = true;
            ShowCursor(false);

            Point pos = Mouse.GetPosition(ArrowCanvas);
            Canvas.SetLeft(PART_Arrow, GetCurrentValuePosition());
            Canvas.SetTop(PART_Arrow, pos.Y);
            PART_Arrow.Visibility = Visibility.Visible;
            return true;
        }

        private void ExitCursorLock()
        {
            if (!_isCursorLocked) return;
            _isCursorLocked = false;

            if (PART_Slider.IsMouseCaptured)
            {
                PART_Slider.ReleaseMouseCapture();
            }

            ShowCursor(true);
            PART_Arrow.Visibility = Visibility.Collapsed;

            if (PART_Slider.IsLoaded)
            {
                Point target = PART_Slider.PointToScreen(new Point(GetCurrentValuePosition(), 0.0));
                SetCursorPos((int)target.X, _cursorLockPoint.Y);
            }
            else
            {
                SetCursorPos(_cursorLockPoint.X, _cursorLockPoint.Y);
            }
        }

        private double GetCurrentValuePosition()
        {
            double range = Math.Max(1e-9, Max - Min);
            double width = Math.Max(10.0, PART_Slider.ActualWidth);
            return (Value - Min) / range * (width - 10.0) + 5.0;
        }

        #endregion

        #region 編集ライフサイクル・ヘルパー

        private void StartEditing()
        {
            if (_isEditing) return;
            _isEditing = true;
            BeginEdit?.Invoke(this, EventArgs.Empty);
        }

        private void EndEditing()
        {
            bool wasRelative = _isRelativeDragging;
            bool wasLocked = _isCursorLocked;
            _isRelativeDragging = false;

            if (wasLocked)
            {
                ExitCursorLock();
            }
            else if (wasRelative && PART_Slider.IsMouseCaptured)
            {
                PART_Slider.ReleaseMouseCapture();
            }

            if (!_isEditing) return;
            _isEditing = false;

            Value = FixValue(Value);
            UpdateTextBoxText();
            EndEdit?.Invoke(this, EventArgs.Empty);
        }

        private void HookWindow()
        {
            RemoveWindowHooks();
            _hookedWindow = Window.GetWindow(this);
            if (_hookedWindow != null)
            {
                _hookedWindow.PreviewMouseDown += Window_PreviewMouseDown;
                _hookedWindow.Deactivated += Window_Deactivated;
            }
        }

        private void RemoveWindowHooks()
        {
            if (_hookedWindow != null)
            {
                _hookedWindow.PreviewMouseDown -= Window_PreviewMouseDown;
                _hookedWindow.Deactivated -= Window_Deactivated;
                _hookedWindow = null;
            }
        }

        private void Window_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (VisualTreeHelper.HitTest(this, e.GetPosition(this)) == null)
            {
                CommitTextBox();
                FocusWindowContent();
            }
        }

        private void Window_Deactivated(object? sender, EventArgs e)
        {
            CommitTextBox();
        }

        private void ClearTextBoxFocusIfNeeded()
        {
            if (PART_TextBox.IsFocused)
            {
                CommitTextBox();
                FocusWindowContent();
            }
        }

        private void FocusWindowContent()
        {
            var window = Window.GetWindow(this);
            if (window != null)
            {
                FocusManager.SetFocusedElement(window, window);
            }
            Keyboard.ClearFocus();
        }

        private double FixValue(double value)
        {
            double delta = Delta <= 0 ? 1.0 : Delta;
            double rounded = Math.Round(value / delta, MidpointRounding.AwayFromZero) * delta;
            int digits = Math.Clamp((int)Math.Ceiling(-Math.Log10(delta)) + 1, 0, 15);
            if (delta >= 1.0) digits = 0;
            rounded = Math.Round(rounded, digits, MidpointRounding.AwayFromZero);
            return Math.Clamp(rounded, Min, Max);
        }

        private double GetStepDelta(bool isShift)
        {
            double baseDelta = Delta <= 0 ? 1.0 : Delta;
            return isShift ? baseDelta * 10.0 : baseDelta;
        }

        private double GetDpiScaleX()
        {
            var source = PresentationSource.FromVisual(this);
            return source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        }

        private static bool IsDescendantOfThumb(DependencyObject? element)
        {
            while (element != null)
            {
                if (element is Thumb) return true;
                element = VisualTreeHelper.GetParent(element);
            }
            return false;
        }

        #endregion
    }
}
