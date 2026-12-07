using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace xPrivacyGuard
{
    public sealed class DarkMessageBox : Window
    {
        private MessageBoxResult _result = MessageBoxResult.None;

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private static void ApplyDarkTitleBar(Window window)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return;
                int dark = 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
                int borderColor = 0x00332C2C;
                DwmSetWindowAttribute(hwnd, 34, ref borderColor, sizeof(int));
                int captionColor = 0x00181515;
                DwmSetWindowAttribute(hwnd, 35, ref captionColor, sizeof(int));
                int textColor = 0x00F5F4F4;
                DwmSetWindowAttribute(hwnd, 36, ref textColor, sizeof(int));
            }
            catch { }
        }

        private DarkMessageBox(Window? owner, string message, string title, MessageBoxButton buttons, MessageBoxImage icon)
        {
            Title = string.IsNullOrWhiteSpace(title) ? "xPrivacyGuard" : title;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = owner == null || !owner.IsVisible;
            SizeToContent = SizeToContent.Height;
            Width = 460;
            MinWidth = 380;
            MaxWidth = 540;
            MaxHeight = Math.Min(560, SystemParameters.WorkArea.Height - 32);
            Background = BrushFrom("#121214");
            Foreground = BrushFrom("#F4F4F5");
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI");

            if (owner != null && owner.IsVisible)
            {
                Owner = owner;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            try
            {
                var appIcon = System.Windows.Application.Current?.MainWindow?.Icon;
                if (appIcon != null) Icon = appIcon;
            }
            catch { }

            SourceInitialized += (_, _) =>
            {
                ApplyDarkTitleBar(this);
                var wa = SystemParameters.WorkArea;
                if (Width > wa.Width - 16) Width = wa.Width - 16;
                if (ActualHeight > wa.Height - 16) Height = wa.Height - 16;
                if (Left < wa.Left) Left = wa.Left + 8;
                if (Top < wa.Top) Top = wa.Top + 8;
            };

            KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    _result = buttons switch
                    {
                        MessageBoxButton.OK => MessageBoxResult.OK,
                        MessageBoxButton.YesNo => MessageBoxResult.No,
                        _ => MessageBoxResult.Cancel
                    };
                    Close();
                }
            };

            Content = BuildContent(message, buttons, icon);
        }

        private UIElement BuildContent(string message, MessageBoxButton buttons, MessageBoxImage icon)
        {
            var root = new Grid { Background = BrushFrom("#121214") };
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var bodyBorder = new Border { Padding = new Thickness(20, 20, 20, 18), Background = BrushFrom("#121214") };
            var bodyGrid = new Grid();
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var badge = CreateIconBadge(icon);
            if (badge != null)
            {
                badge.Margin = new Thickness(0, 0, 16, 0);
                badge.VerticalAlignment = VerticalAlignment.Top;
                Grid.SetColumn(badge, 0);
                bodyGrid.Children.Add(badge);
            }

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MaxHeight = 360,
                Focusable = false,
                Content = new TextBlock
                {
                    Text = message ?? string.Empty,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = BrushFrom("#F4F4F5"),
                    FontSize = 13,
                    LineHeight = 20,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            Grid.SetColumn(scroll, 1);
            bodyGrid.Children.Add(scroll);
            bodyBorder.Child = bodyGrid;
            Grid.SetRow(bodyBorder, 0);
            root.Children.Add(bodyBorder);

            var footer = new Border
            {
                Background = BrushFrom("#151518"),
                BorderBrush = BrushFrom("#2C2C33"),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(18, 12, 18, 12)
            };

            var btnPanel = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };

            void AddButton(string text, MessageBoxResult res, bool isPrimary, bool isDefault, bool isCancel)
            {
                var btn = new System.Windows.Controls.Button
                {
                    Content = text,
                    MinWidth = 88,
                    Padding = new Thickness(16, 7, 16, 7),
                    Margin = new Thickness(8, 0, 0, 0),
                    IsDefault = isDefault,
                    IsCancel = isCancel,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 12.5,
                    Background = BrushFrom(isPrimary ? "#F38020" : "#222227"),
                    BorderBrush = BrushFrom(isPrimary ? "#F38020" : "#2C2C33"),
                    Foreground = BrushFrom(isPrimary ? "#121214" : "#F4F4F5")
                };
                btn.Click += (_, _) => { _result = res; Close(); };
                btnPanel.Children.Add(btn);
            }

            switch (buttons)
            {
                case MessageBoxButton.OK:
                    AddButton("OK", MessageBoxResult.OK, true, true, true);
                    break;
                case MessageBoxButton.OKCancel:
                    AddButton("Cancel", MessageBoxResult.Cancel, false, false, true);
                    AddButton("OK", MessageBoxResult.OK, true, true, false);
                    break;
                case MessageBoxButton.YesNo:
                    AddButton("No", MessageBoxResult.No, false, false, true);
                    AddButton("Yes", MessageBoxResult.Yes, true, true, false);
                    break;
                case MessageBoxButton.YesNoCancel:
                    AddButton("Cancel", MessageBoxResult.Cancel, false, false, true);
                    AddButton("No", MessageBoxResult.No, false, false, false);
                    AddButton("Yes", MessageBoxResult.Yes, true, true, false);
                    break;
            }

            footer.Child = btnPanel;
            Grid.SetRow(footer, 1);
            root.Children.Add(footer);
            return root;
        }

        private static FrameworkElement? CreateIconBadge(MessageBoxImage icon)
        {
            if (icon == MessageBoxImage.None) return null;
            var (bg, border, fg, glyph) = icon switch
            {
                MessageBoxImage.Error => ("#331417", "#EF4444", "#EF4444", "✕"),
                MessageBoxImage.Warning => ("#2B1B0E", "#F38020", "#FAAD3F", "!"),
                MessageBoxImage.Question => ("#2B1B0E", "#F38020", "#FAAD3F", "?"),
                _ => ("#0E2918", "#22C55E", "#22C55E", "i")
            };
            return new Border
            {
                Width = 36,
                Height = 36,
                CornerRadius = new CornerRadius(18),
                Background = BrushFrom(bg),
                BorderBrush = BrushFrom(border),
                BorderThickness = new Thickness(1.5),
                Child = new TextBlock
                {
                    Text = glyph,
                    Foreground = BrushFrom(fg),
                    FontSize = 17,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
        }

        private static SolidColorBrush BrushFrom(string hex) =>
            (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;

        public static MessageBoxResult Show(string message, string title = "xPrivacyGuard", MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None)
        {
            Window? activeOwner = null;
            try
            {
                if (System.Windows.Application.Current != null)
                {
                    foreach (Window w in System.Windows.Application.Current.Windows)
                        if (w.IsActive && w.IsVisible) { activeOwner = w; break; }
                    activeOwner ??= System.Windows.Application.Current.MainWindow is { IsVisible: true } mw ? mw : null;
                }
            }
            catch { }
            return Show(activeOwner, message, title, buttons, icon);
        }

        public static MessageBoxResult Show(Window? owner, string message, string title = "xPrivacyGuard", MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None)
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
                return dispatcher.Invoke(() => ShowInternal(owner, message, title, buttons, icon));
            return ShowInternal(owner, message, title, buttons, icon);
        }

        private static MessageBoxResult ShowInternal(Window? owner, string message, string title, MessageBoxButton buttons, MessageBoxImage icon)
        {
            var dlg = new DarkMessageBox(owner, message, title, buttons, icon);
            dlg.ShowDialog();
            if (dlg._result == MessageBoxResult.None)
                return buttons == MessageBoxButton.OK ? MessageBoxResult.OK : buttons == MessageBoxButton.YesNo ? MessageBoxResult.No : MessageBoxResult.Cancel;
            return dlg._result;
        }
    }
}
