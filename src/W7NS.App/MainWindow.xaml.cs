using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.IO;
using System.Windows.Threading;
using W7NS.NotificationListener;
using Forms = System.Windows.Forms;

namespace W7NS.App;

public partial class MainWindow : Window
{
    private const int MaxVisibleToasts = 4;
    private const string HistoryActionId = "W7NS:OpenHistory";
    private readonly ToastListener _listener = new();
    private string _theme = "Aero";
    private readonly List<string> _history = [];
    private readonly List<ToastWindow> _activeToasts = [];
    private readonly Dictionary<string, byte[]> _appIconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _appIconLookups = new(StringComparer.OrdinalIgnoreCase);
    private ToastWindow? _overflowToast;
    private int _overflowCount;
    private int _receivedCount;
    private int _shownCount;
    private readonly Forms.NotifyIcon _trayIcon;
    private bool _allowExit;

    public MainWindow(bool startHidden = false)
    {
        InitializeComponent();
        _trayIcon = CreateTrayIcon();
        ListenerStatus.Text = "Permission: " + _listener.AccessStatus + ". Grant access to read supported Windows Toast notifications.";
        _listener.NotificationReceived += Listener_NotificationReceived;
        _listener.ListenerUnavailable += message => Dispatcher.BeginInvoke(() => ListenerStatus.Text = message);
        _listener.ListenerRecovered += () => Dispatcher.BeginInvoke(() => ListenerStatus.Text = ListenerReadyText());
        Closing += (_, e) =>
        {
            if (_allowExit) return;
            e.Cancel = true;
            Hide();
        };
        Closed += (_, _) => { _trayIcon.Visible = false; _trayIcon.Dispose(); _listener.Dispose(); };
        if (_listener.AccessStatus == "Allowed")
            Dispatcher.BeginInvoke(new Action(async () =>
            {
                try { await _listener.StartAsync(); ListenerStatus.Text = ListenerReadyText(); }
                catch (Exception ex) { ListenerStatus.Text = "Listener unavailable · " + ex.Message + " · diagnostics: " + _listener.DiagnosticsPath; }
            }), DispatcherPriority.Background);
    }

    private Forms.NotifyIcon CreateTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Windows 7 Notification System", null, (_, _) => Dispatcher.BeginInvoke(new Action(BringToFront)));
        menu.Items.Add("Test notification", null, (_, _) => Dispatcher.BeginInvoke(new Action(() => TestNotification_Click(this, new RoutedEventArgs()))));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Dispatcher.BeginInvoke(new Action(ExitApplication)));
        var icon = new Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Information,
            Text = "Windows 7 Notification System",
            ContextMenuStrip = menu,
            Visible = true
        };
        icon.DoubleClick += (_, _) => Dispatcher.BeginInvoke(new Action(BringToFront));
        return icon;
    }

    private void ExitApplication()
    {
        _allowExit = true;
        _trayIcon.Visible = false;
        System.Windows.Application.Current.Shutdown();
    }
    private void Listener_NotificationReceived(object? sender, NotificationItem item)
    {
        Dispatcher.Invoke(() =>
        {
            _receivedCount++;
            _shownCount++;
            _history.Insert(0, $"{item.AppName}: {item.Title} · {item.ReceivedAt:T}");
            ShowToast(item.AppName, item.AppId, item.Title, item.Body, item.AppLogo);
            StatusText.Text = $"Running · external Toasts received: {_receivedCount} · notifications shown: {_shownCount}";
        });
    }
    private void ShowPage(string page, string info)
    {
        PageTitle.Text = page;
        InfoText.Text = info;
        DashboardPanel.Visibility = page == "Dashboard" ? Visibility.Visible : Visibility.Collapsed;
        AppearancePanel.Visibility = page == "Appearance" ? Visibility.Visible : Visibility.Collapsed;
        BehaviorPanel.Visibility = page == "Behavior" ? Visibility.Visible : Visibility.Collapsed;
        ApplicationsPanel.Visibility = page == "Applications" ? Visibility.Visible : Visibility.Collapsed;
        HistoryPanel.Visibility = page == "History" ? Visibility.Visible : Visibility.Collapsed;
        GeneralPanel.Visibility = page == "General" ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Dashboard_Click(object sender, RoutedEventArgs e) => ShowPage("Dashboard", "Listener: " + _listener.AccessStatus + $" · external Toasts received: {_receivedCount} · notifications shown: {_shownCount}");
    private void Appearance_Click(object sender, RoutedEventArgs e) => ShowPage("Appearance", "Choose a visual style. Changes are applied immediately to new notifications.");
    private void Behavior_Click(object sender, RoutedEventArgs e) => ShowPage("Behavior", "Duration and Always on top are applied to notifications.");
    private void Applications_Click(object sender, RoutedEventArgs e) => ShowPage("Applications", "Supported notification sources appear here as they arrive.");
    private void History_Click(object sender, RoutedEventArgs e)
    {
        HistoryContent.Text = _history.Count == 0 ? "History is empty. Notification content is held in memory only." : string.Join("\n", _history);
        ShowPage("History", _history.Count == 0 ? "No notifications have been received yet." : $"Recent notifications · {_history.Count} items in this session");
    }
    private void General_Click(object sender, RoutedEventArgs e) => ShowPage("General", "W7NS runs in the notification area and starts with Windows. Manage its startup status in Windows Settings.");
    private void TestNotification_Click(object sender, RoutedEventArgs e)
    {
        _shownCount++;
        _history.Insert(0, $"W7NS test notification · {DateTime.Now:T}");
        ShowToast("W7NS", string.Empty, "Test notification", "معاينة عربية · Mixed English text\nCustom Windows 7 style toast.", null);
        StatusText.Text = $"Running · external Toasts received: {_receivedCount} · notifications shown: {_shownCount}";
    }
    private void ShowToast(string appName, string appId, string title, string body, byte[]? appLogo)
    {
        if (appLogo is not { Length: > 0 } && !string.IsNullOrWhiteSpace(appId))
        {
            _appIconCache.TryGetValue(appId, out appLogo);
            if (appLogo is not { Length: > 0 } && _appIconLookups.Add(appId))
                _ = LoadAppIconAsync(appId, appName);
        }
        var groupKey = string.Join("|", string.IsNullOrWhiteSpace(appId) ? appName : appId, title.Trim());
        if (string.IsNullOrWhiteSpace(title)) groupKey += "|" + body.Trim();
        var existing = GroupSimilarCheck.IsChecked == true
            ? _activeToasts.FirstOrDefault(t => string.Equals(t.GroupKey, groupKey, StringComparison.OrdinalIgnoreCase))
            : null;
        if (GroupSimilarCheck.IsChecked != true) groupKey += "|" + Guid.NewGuid().ToString("N");
        if (existing is not null)
        {
            existing.UpdateNotification(appName, appId, title, body, appLogo, TimeSpan.FromSeconds(DurationSlider.Value));
            _activeToasts.Remove(existing);
            _activeToasts.Add(existing);
            UpdateToastStack();
            if (BalloonSoundCheck.IsChecked == true) WindowsBalloonSound.Play();
            return;
        }

        if (_activeToasts.Count >= MaxVisibleToasts)
        {
            ShowOverflowToast();
            if (BalloonSoundCheck.IsChecked == true) WindowsBalloonSound.Play();
            return;
        }

        AddToast(appName, appId, title, body, appLogo, groupKey);
        if (BalloonSoundCheck.IsChecked == true) WindowsBalloonSound.Play();
    }
    private async Task LoadAppIconAsync(string appId, string appName)
    {
        byte[]? icon;
        try { icon = await Task.Run(async () => await AppIconResolver.TryGetIconAsync(appId, appName)); }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("Could not load icon for {0}: {1}", appId, ex.Message);
            return;
        }
        if (icon is not { Length: > 0 } || Dispatcher.HasShutdownStarted) return;
        await Dispatcher.InvokeAsync(() =>
        {
            _appIconCache[appId] = icon;
            foreach (var toast in _activeToasts.Where(t => string.Equals(t.AppId, appId, StringComparison.OrdinalIgnoreCase)))
                toast.SetAppLogo(icon);
        });
    }
    private ToastWindow AddToast(string appName, string appId, string title, string body, byte[]? appLogo, string groupKey)
    {
        var toast = new ToastWindow(_theme, DurationSlider.Value, AlwaysOnTopBox.IsChecked == true,
            PauseOnHoverCheck.IsChecked == true, appName, appId, title, body, appLogo, groupKey);
        toast.AppLaunchRequested += LaunchApplication;
        toast.SettingsRequested += OpenToastSettings;
        toast.LayoutSizeChanging += UpdateToastStack;
        toast.Closed += (_, _) =>
        {
            _activeToasts.Remove(toast);
            if (ReferenceEquals(_overflowToast, toast)) _overflowToast = null;
            UpdateToastStack();
        };
        _activeToasts.Add(toast);
        UpdateToastStack();
        toast.Show();
        return toast;
    }
    private void ShowOverflowToast()
    {
        _overflowCount++;
        if (_overflowToast is not null && _activeToasts.Contains(_overflowToast))
        {
            _overflowToast.UpdateNotification("W7NS", HistoryActionId, "More notifications",
                $"{_overflowCount} more notifications · click to review History", null,
                TimeSpan.FromSeconds(DurationSlider.Value));
            _activeToasts.Remove(_overflowToast);
            _activeToasts.Add(_overflowToast);
            UpdateToastStack();
            return;
        }

        if (_activeToasts.Count >= MaxVisibleToasts)
            _activeToasts[0].Dismiss();
        _overflowToast = AddToast("W7NS", HistoryActionId, "More notifications",
            $"{_overflowCount} more notifications · click to review History", null, "W7NS:Overflow");
    }
    private void LaunchApplication(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return;
        if (appId == HistoryActionId)
        {
            ShowPage("History", _history.Count == 0 ? "History is empty." : string.Join("\n", _history));
            BringToFront();
            return;
        }
        try
        {
            var start = new System.Diagnostics.ProcessStartInfo("explorer.exe") { UseShellExecute = true };
            start.ArgumentList.Add($"shell:AppsFolder\\{appId}");
            System.Diagnostics.Process.Start(start);
        }
        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("Could not launch notification source {0}: {1}", appId, ex.Message); }
    }
    private void OpenToastSettings()
    {
        ShowPage("Behavior", "Choose how W7NS notifications behave.");
        BringToFront();
    }
    private void BringToFront()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }
    private void UpdateToastStack()
    {
        var offset = 0d;
        foreach (var toast in _activeToasts)
        {
            toast.StackOffset = offset;
            offset += toast.StackLayoutHeight + ToastWindow.StackSpacing;
        }
    }
    private async void RequestAccess_Click(object sender, RoutedEventArgs e)
    {
        ListenerStatus.Text = "Requesting listener access…";
        try
        {
            var status = await _listener.RequestAccessAsync();
            if (status == Windows.UI.Notifications.Management.UserNotificationListenerAccessStatus.Allowed)
            {
                ListenerStatus.Text = "Permission allowed · starting Toast listener…";
                await _listener.StartAsync();
                ListenerStatus.Text = ListenerReadyText();
            }
            else ListenerStatus.Text = "Permission: " + status;
        }
        catch (Exception ex) { ListenerStatus.Text = "Listener error · " + ex.Message + " · diagnostics: " + _listener.DiagnosticsPath; }
    }
    private async void RestartListener_Click(object sender, RoutedEventArgs e)
    {
        ListenerStatus.Text = "Restarting listener…";
        try { await _listener.RestartAsync(); ListenerStatus.Text = ListenerReadyText(); }
        catch (Exception ex) { ListenerStatus.Text = "Listener unavailable · " + ex.Message + " · diagnostics: " + _listener.DiagnosticsPath; }
    }
    private string ListenerReadyText() => _listener.UsesPollingFallback
        ? "Listener running · polling notifications every second"
        : "Listener running · permission: " + _listener.AccessStatus;
    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsInitialized || ThemeBox.SelectedItem is not ComboBoxItem item) return;
        _theme = item.Content?.ToString()?.Contains("Classic") == true ? "Classic" : "Aero";
        if (PreviewCard is null) return;
        PreviewShape.Fill = _theme == "Classic" ? new SolidColorBrush(Color.FromRgb(244, 244, 244)) : new LinearGradientBrush(Color.FromRgb(255, 255, 255), Color.FromRgb(238, 241, 246), 90);
        PreviewShape.Stroke = _theme == "Classic" ? Brushes.Gray : new SolidColorBrush(Color.FromRgb(103, 124, 151));
    }

    private void OpenNotificationSettings_Click(object sender, RoutedEventArgs e)
        => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:notifications") { UseShellExecute = true });
}

internal sealed class ToastWindow : Window
{
    public const double StackSpacing = 8;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _positionTimer;
    private readonly DispatcherTimer _collapseTimer;
    private readonly bool _pauseOnHover;
    private readonly TextBlock _titleText;
    private readonly TextBlock _bodyText;
    private readonly TextBlock _countText;
    private readonly Border _countBadge;
    private readonly System.Windows.Controls.Image _appIcon;
    private readonly System.Windows.Shapes.Path _toastShape;
    private readonly ScrollViewer _bodyViewer;
    private readonly RowDefinition _titleRow;
    private readonly RowDefinition _bodyRow;
    private readonly FrameworkElement _fallbackIcon;
    private readonly System.Windows.Shapes.Ellipse _fallbackCircle;
    private readonly TextBlock _fallbackGlyph;
    private byte[]? _currentAppLogo;
    private TimeSpan _remaining;
    private DateTime _timerStartedAt;
    private bool _closing;
    private bool _paused;
    private bool _expanded;
    private readonly double _collapsedHeight = 91;
    private string _fullBody = string.Empty;
    private double _positionTarget = double.NaN;
    private double _leftTarget = double.NaN;
    private double _stackOffset;
    private int _notificationCount = 1;
    public double StackLayoutHeight { get; private set; } = 91;
    private readonly IntPtr _placementOwner;
    public string GroupKey { get; }
    public string AppId { get; private set; }
    public event Action<string>? AppLaunchRequested;
    public event Action? SettingsRequested;
    public event Action? LayoutSizeChanging;
    public double StackOffset
    {
        get => _stackOffset;
        set
        {
            _stackOffset = Math.Max(0, value);
            if (IsLoaded) UpdatePosition();
        }
    }
    public ToastWindow(string theme, double durationSeconds, bool topmost, bool pauseOnHover,
        string appName, string appId, string title, string body, byte[]? appLogo, string groupKey)
    {
        GroupKey = groupKey;
        AppId = appId;
        _pauseOnHover = pauseOnHover;
        _placementOwner = TaskbarPlacement.GetForegroundWindow();
        Width = 300; Height = 91; WindowStyle = WindowStyle.None; AllowsTransparency = true;
        Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Topmost = topmost; ResizeMode = ResizeMode.NoResize;

        var classic = theme == "Classic";
        _toastShape = new System.Windows.Shapes.Path
        {
            Data = BuildToastGeometry(),
            Fill = classic
                ? new SolidColorBrush(Color.FromRgb(244, 244, 244))
                : new LinearGradientBrush(new GradientStopCollection
                {
                    new(Color.FromArgb(250, 255, 255, 255), 0),
                    new(Color.FromArgb(244, 249, 251, 255), .42),
                    new(Color.FromRgb(231, 237, 246), 1)
                }, 90),
            Stroke = classic ? new SolidColorBrush(Color.FromRgb(111, 111, 111)) : new SolidColorBrush(Color.FromRgb(103, 124, 151)),
            StrokeThickness = 1,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 2, Direction = 315, Opacity = .38, Color = Colors.Black }
        };

        var content = new Grid { Margin = new Thickness(10, 7, 9, 20) };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(17) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(17) });
        _titleRow = new RowDefinition { Height = new GridLength(18) };
        content.RowDefinitions.Add(_titleRow);
        _bodyRow = new RowDefinition { Height = new GridLength(36) };
        content.RowDefinitions.Add(_bodyRow);

        var infoIcon = new Grid { Width = 17, Height = 17, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 2, 0) };
        _fallbackCircle = new System.Windows.Shapes.Ellipse
        {
            Fill = new SolidColorBrush(Color.FromRgb(49, 91, 170)),
            Stroke = new SolidColorBrush(Color.FromRgb(255, 255, 255)),
            StrokeThickness = 1
        };
        _fallbackGlyph = new TextBlock { Text = "i", FontFamily = new FontFamily("Segoe UI"), FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        infoIcon.Children.Add(_fallbackCircle);
        infoIcon.Children.Add(_fallbackGlyph);
        _fallbackIcon = infoIcon;
        _appIcon = new System.Windows.Controls.Image { Width = 19, Height = 19, Margin = new Thickness(0, 1, 4, 0), Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed, Opacity = 0 };
        content.Children.Add(infoIcon);
        content.Children.Add(_appIcon);
        SetFallbackIcon(appName);
        if (appLogo is { Length: > 0 }) SetAppIcon(appLogo);

        _titleText = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(title) ? appName : title,
            FontFamily = new FontFamily("Segoe UI"), FontSize = 13, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(30, 55, 121)), TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        _titleText.Margin = new Thickness(0, 0, 27, 0);
        _titleText.Cursor = string.IsNullOrWhiteSpace(appId) ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.Hand;
        _titleText.MouseLeftButtonUp += (_, e) => { if (!string.IsNullOrWhiteSpace(AppId)) { AppLaunchRequested?.Invoke(AppId); e.Handled = true; } };
        Grid.SetColumn(_titleText, 1); content.Children.Add(_titleText);

        _countText = new TextBlock { Text = "1", FontFamily = new FontFamily("Segoe UI"), FontSize = 10, Foreground = Brushes.White, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _countBadge = new Border { Background = new SolidColorBrush(Color.FromRgb(68, 105, 166)), CornerRadius = new CornerRadius(7), Padding = new Thickness(4, 0, 4, 0), MinWidth = 14, Height = 14, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, Child = _countText };
        Grid.SetColumn(_countBadge, 1); content.Children.Add(_countBadge);

        var wrench = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M12.8,1.4 C10.5,1.1 8.6,2.3 8,4.2 L4.1,8.1 L5.9,9.9 L9.8,6 C11.7,6.6 13.8,5.5 14.2,3.4 L11.7,4.6 L10,2.9 Z M4.7,8.7 L2.1,11.3 C1.5,11.9 1.5,12.8 2.1,13.4 C2.7,14 3.6,14 4.2,13.4 L6.8,10.8 Z"),
            Fill = new SolidColorBrush(Color.FromRgb(132, 132, 132)),
            Stretch = Stretch.Uniform,
            Width = 13, Height = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        wrench.Cursor = System.Windows.Input.Cursors.Hand;
        wrench.MouseLeftButtonUp += (_, e) => { SettingsRequested?.Invoke(); e.Handled = true; };
        Grid.SetColumn(wrench, 2); content.Children.Add(wrench);

        var close = new Button
        {
            Content = new TextBlock { Text = "×", FontFamily = new FontFamily("Segoe UI"), FontSize = 16, Foreground = new SolidColorBrush(Color.FromRgb(104, 104, 104)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -2, 0, 0) },
            Width = 17, Height = 19, Padding = new Thickness(0), BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center, Focusable = false, ToolTip = "Close notification"
        };
        close.Click += (_, _) => CloseAnimated();
        var closeStyle = new Style(typeof(Button));
        closeStyle.Setters.Add(new Setter(BackgroundProperty, Brushes.Transparent));
        closeStyle.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0)));
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(BackgroundProperty, new SolidColorBrush(Color.FromRgb(231, 235, 241))));
        closeStyle.Triggers.Add(hover); close.Style = closeStyle;
        Grid.SetColumn(close, 3); content.Children.Add(close);

        _fullBody = string.IsNullOrWhiteSpace(body) ? appName : body.Replace("\r\n", "\n");
        _bodyText = new TextBlock
        {
            Text = GetCollapsedBody(),
            FontFamily = new FontFamily("Segoe UI"), FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(24, 24, 24)),
            TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 35,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0)
        };
        _bodyText.Margin = new Thickness(0, 1, 0, 0);
        _bodyText.Cursor = string.IsNullOrWhiteSpace(appId) ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.Hand;
        _bodyText.MouseLeftButtonUp += (_, e) => { if (!string.IsNullOrWhiteSpace(AppId)) { AppLaunchRequested?.Invoke(AppId); e.Handled = true; } };
        _bodyViewer = new ScrollViewer { Height = 36, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, CanContentScroll = false, Content = _bodyText };
        Grid.SetRow(_bodyViewer, 1); Grid.SetColumn(_bodyViewer, 1); content.Children.Add(_bodyViewer);

        var toastVisual = new Grid();
        toastVisual.Children.Add(_toastShape); toastVisual.Children.Add(content); Content = toastVisual;
        Opacity = 0;
        _remaining = TimeSpan.FromSeconds(Math.Max(3, durationSeconds));
        _timer = new DispatcherTimer();
        _timer.Tick += (_, _) => CloseAnimated();
        StartTimeout();
        _positionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _positionTimer.Tick += (_, _) => UpdatePosition();
        _collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1250) };
        _collapseTimer.Tick += (_, _) => { _collapseTimer.Stop(); CollapseBody(); };
        Loaded += (_, _) =>
        {
            UpdatePosition();
            var destination = Left;
            Left = destination + 12;
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            BeginAnimation(LeftProperty, new DoubleAnimation(Left, destination, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            _positionTimer.Start();
        };
        MouseEnter += (_, _) => { _collapseTimer.Stop(); PauseTimeout(); ExpandBody(); };
        MouseLeave += (_, _) => { _collapseTimer.Stop(); _collapseTimer.Start(); ResumeTimeout(); };
        SizeChanged += (_, _) => _toastShape.Data = BuildToastGeometry();
        Closed += (_, _) => { _timer.Stop(); _positionTimer.Stop(); _collapseTimer.Stop(); };
    }
    public void UpdateNotification(string appName, string appId, string title, string body, byte[]? appLogo, TimeSpan duration)
    {
        if (!string.IsNullOrWhiteSpace(appId)) AppId = appId;
        _titleText.Text = string.IsNullOrWhiteSpace(title) ? appName : title;
        _fullBody = string.IsNullOrWhiteSpace(body) ? appName : body.Replace("\r\n", "\n");
        _bodyText.Text = _expanded ? _fullBody : GetCollapsedBody();
        if (_expanded) ResizeExpandedBody();
        SetFallbackIcon(appName);
        if (appLogo is { Length: > 0 }) SetAppIcon(appLogo);
        _notificationCount++;
        _countText.Text = _notificationCount > 99 ? "99+" : _notificationCount.ToString();
        _countBadge.Visibility = Visibility.Visible;
        _remaining = duration < TimeSpan.FromSeconds(3) ? TimeSpan.FromSeconds(3) : duration;
        if (!_paused) StartTimeout();
        BeginAnimation(OpacityProperty, new DoubleAnimation(Opacity, 1, TimeSpan.FromMilliseconds(120)));
    }
    public void SetAppLogo(byte[] logo) => SetAppIcon(logo);
    private void SetFallbackIcon(string appName)
    {
        var glyph = appName.Trim().FirstOrDefault(char.IsLetterOrDigit);
        _fallbackGlyph.Text = glyph == default ? "?" : char.ToUpperInvariant(glyph).ToString();
        var hash = StringComparer.OrdinalIgnoreCase.GetHashCode(appName ?? string.Empty);
        _fallbackCircle.Fill = new SolidColorBrush(Color.FromRgb(
            (byte)(58 + (hash & 0x5F)),
            (byte)(72 + ((hash >> 8) & 0x5F)),
            (byte)(112 + ((hash >> 16) & 0x7F))));
    }
    private void SetAppIcon(byte[]? bytes)
    {
        if (bytes is not { Length: > 0 })
        {
            _appIcon.Visibility = Visibility.Collapsed;
            _fallbackIcon.Visibility = Visibility.Visible;
            return;
        }
        if (ReferenceEquals(bytes, _currentAppLogo)) return;
        try
        {
            var image = new BitmapImage();
            using var stream = new MemoryStream(bytes);
            image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = stream; image.EndInit(); image.Freeze();
            _appIcon.Source = image;
            _currentAppLogo = bytes;
            _appIcon.BeginAnimation(OpacityProperty, null);
            _appIcon.Opacity = 0;
            _appIcon.Visibility = Visibility.Visible;
            _fallbackIcon.Visibility = Visibility.Collapsed;
            _appIcon.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        catch
        {
            _appIcon.Visibility = Visibility.Collapsed;
            _fallbackIcon.Visibility = Visibility.Visible;
        }
    }
    private void StartTimeout()
    {
        _timer.Stop();
        if (_closing || _paused) return;
        _timer.Interval = _remaining <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(1) : _remaining;
        _timerStartedAt = DateTime.UtcNow;
        _timer.Start();
    }
    private void PauseTimeout()
    {
        if (!_pauseOnHover || _paused || _closing) return;
        _remaining -= DateTime.UtcNow - _timerStartedAt;
        if (_remaining < TimeSpan.Zero) _remaining = TimeSpan.Zero;
        _timer.Stop(); _paused = true;
    }
    private void ResumeTimeout()
    {
        if (!_paused || _closing) return;
        _paused = false;
        StartTimeout();
    }
    private string GetCollapsedBody()
        => _fullBody.Length > 112 ? _fullBody[..112].TrimEnd() + "…" : _fullBody;

    private Geometry BuildToastGeometry()
    {
        var cardBottom = Height - 21;
        var tailTip = cardBottom + 16;
        return Geometry.Parse(FormattableString.Invariant(
            $"M5,0 H295 Q300,0 300,5 V{cardBottom - 5} Q300,{cardBottom} 295,{cardBottom} H288 L276,{tailTip} L261,{cardBottom} H5 Q0,{cardBottom} 0,{cardBottom - 5} V5 Q0,0 5,0 Z"));
    }

    private void ExpandBody()
    {
        if (_expanded || _closing) return;
        _expanded = true;
        ResizeExpandedBody();
    }

    private void ResizeExpandedBody()
    {
        var startWindowHeight = ActualHeight > 0 ? ActualHeight : Height;
        var startBodyHeight = _bodyViewer.ActualHeight > 0 ? _bodyViewer.ActualHeight : _bodyViewer.Height;
        _titleText.TextWrapping = TextWrapping.Wrap;
        _titleText.TextTrimming = TextTrimming.None;
        _titleText.Measure(new Size(Math.Max(120, Width - 100), double.PositiveInfinity));
        var titleHeight = Math.Max(18, Math.Ceiling(_titleText.DesiredSize.Height + 1));
        _titleRow.Height = new GridLength(titleHeight);

        _bodyText.MaxHeight = double.PositiveInfinity;
        _bodyText.TextTrimming = TextTrimming.None;
        _bodyText.Text = _fullBody;
        _bodyText.Measure(new Size(Math.Max(120, Width - 71), double.PositiveInfinity));
        var requiredHeight = Math.Ceiling(_bodyText.DesiredSize.Height + 3);

        var hwnd = new WindowInteropHelper(this).Handle;
        var placement = TaskbarPlacement.GetPlacement(hwnd, Width, Height, _placementOwner);
        var transform = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice;
        var monitorTop = placement.IsDip
            ? placement.TopPixels
            : (transform?.Transform(new Point(0, placement.TopPixels)).Y ?? placement.TopPixels);
        var screenBottom = placement.IsDip
            ? placement.BottomPixels
            : (transform?.Transform(new Point(0, placement.BottomPixels)).Y ?? placement.BottomPixels);
        var chromeHeight = 55 + titleHeight - 18;
        var available = Math.Max(36, screenBottom - monitorTop - StackOffset - chromeHeight);
        var bodyHeight = Math.Min(requiredHeight, available * .78);

        _bodyViewer.Height = bodyHeight;
        _bodyViewer.VerticalScrollBarVisibility = requiredHeight > bodyHeight + 1 ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
        _bodyRow.Height = new GridLength(bodyHeight);
        AnimateSize(startWindowHeight, bodyHeight + chromeHeight, startBodyHeight, bodyHeight, collapsing: false);
        _bodyViewer.ScrollToTop();
        UpdatePosition();
    }

    private void CollapseBody()
    {
        if (!_expanded || _closing) return;
        _expanded = false;
        var startWindowHeight = ActualHeight > 0 ? ActualHeight : Height;
        var startBodyHeight = _bodyViewer.ActualHeight > 0 ? _bodyViewer.ActualHeight : _bodyViewer.Height;
        AnimateSize(startWindowHeight, _collapsedHeight, startBodyHeight, 36, collapsing: true);
        UpdatePosition();
    }

    private void AnimateSize(double startWindowHeight, double targetWindowHeight, double startBodyHeight, double targetBodyHeight, bool collapsing)
    {
        StackLayoutHeight = targetWindowHeight;
        Height = targetWindowHeight;
        _bodyViewer.Height = targetBodyHeight;
        LayoutSizeChanging?.Invoke();
        var easing = new CubicEase { EasingMode = collapsing ? EasingMode.EaseInOut : EasingMode.EaseOut };
        var windowAnimation = new DoubleAnimation(startWindowHeight, targetWindowHeight, TimeSpan.FromMilliseconds(240)) { EasingFunction = easing };
        var bodyAnimation = new DoubleAnimation(startBodyHeight, targetBodyHeight, TimeSpan.FromMilliseconds(240)) { EasingFunction = easing };
        windowAnimation.Completed += (_, _) =>
        {
            BeginAnimation(HeightProperty, null);
            _bodyViewer.BeginAnimation(FrameworkElement.HeightProperty, null);
            if (collapsing && !_expanded)
            {
                _titleText.TextWrapping = TextWrapping.NoWrap;
                _titleText.TextTrimming = TextTrimming.CharacterEllipsis;
                _titleRow.Height = new GridLength(18);
                _bodyText.MaxHeight = 35;
                _bodyText.TextTrimming = TextTrimming.CharacterEllipsis;
                _bodyText.Text = GetCollapsedBody();
                _bodyViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
                _bodyRow.Height = new GridLength(36);
            }
            _toastShape.Data = BuildToastGeometry();
            UpdatePosition();
        };
        BeginAnimation(HeightProperty, windowAnimation, HandoffBehavior.SnapshotAndReplace);
        _bodyViewer.BeginAnimation(FrameworkElement.HeightProperty, bodyAnimation, HandoffBehavior.SnapshotAndReplace);
    }
    private void UpdatePosition()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            var layoutHeight = StackLayoutHeight;
            var monitor = TaskbarPlacement.GetPlacement(hwnd, Width, layoutHeight, _placementOwner);
            var source = PresentationSource.FromVisual(this);
            var transform = source?.CompositionTarget?.TransformFromDevice;
            var left = monitor.IsDip
                ? monitor.RightPixels - monitor.RightMarginPixels - Width
                : (transform?.Transform(new Point(monitor.RightPixels - monitor.RightMarginPixels, 0)).X ?? monitor.RightPixels - monitor.RightMarginPixels) - Width;
            var top = monitor.IsDip
                ? monitor.BottomPixels - monitor.BottomMarginPixels - layoutHeight
                : (transform?.Transform(new Point(0, monitor.BottomPixels - monitor.BottomMarginPixels)).Y ?? monitor.BottomPixels - monitor.BottomMarginPixels) - layoutHeight;
            var monitorTop = monitor.IsDip
                ? monitor.TopPixels + 8
                : (transform?.Transform(new Point(0, monitor.TopPixels + 8)).Y ?? monitor.TopPixels + 8);
            top -= StackOffset;
            top = Math.Max(monitorTop, top);
            if (double.IsNaN(_positionTarget))
            {
                _positionTarget = top;
                BeginAnimation(TopProperty, null);
                Top = top;
            }
            else if (Math.Abs(top - _positionTarget) > 1)
            {
                _positionTarget = top;
                var move = new DoubleAnimation(Top, top, TimeSpan.FromMilliseconds(240))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                move.Completed += (_, _) => { BeginAnimation(TopProperty, null); Top = top; };
                BeginAnimation(TopProperty, move, HandoffBehavior.SnapshotAndReplace);
            }
            if (double.IsNaN(_leftTarget))
            {
                _leftTarget = left;
                Left = left;
            }
            else if (Math.Abs(left - _leftTarget) > 1)
            {
                _leftTarget = left;
                var move = new DoubleAnimation(Left, left, TimeSpan.FromMilliseconds(180))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                move.Completed += (_, _) => { BeginAnimation(LeftProperty, null); Left = left; };
                BeginAnimation(LeftProperty, move, HandoffBehavior.SnapshotAndReplace);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("Could not position W7NS toast relative to taskbar: {0}", ex.Message);
        }
    }
    private void CloseAnimated()
    {
        if (_closing) return; _closing = true; _timer.Stop();
        _positionTimer.Stop();
        var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(170));
        var slide = new DoubleAnimation(Left, Left + 10, TimeSpan.FromMilliseconds(170));
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
        BeginAnimation(LeftProperty, slide);
    }
    public void Dismiss() => CloseAnimated();
}

internal static class WindowsBalloonSound
{
    private const uint SndNodefault = 0x0002;
    private const uint SndFilename = 0x00020000;
    private const string SoundPath = @"C:\Windows\Media\Windows Balloon.wav";
    private static readonly System.Collections.Concurrent.BlockingCollection<string> Queue = new();

    static WindowsBalloonSound()
    {
        var playerThread = new Thread(PlayQueuedSounds)
        {
            IsBackground = true,
            Name = "W7NS notification sound queue"
        };
        playerThread.Start();
    }

    [System.Runtime.InteropServices.DllImport("winmm.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool PlaySound(string sound, IntPtr module, uint flags);

    public static void Play()
    {
        try
        {
            if (File.Exists(SoundPath)) Queue.Add(SoundPath);
            else System.Diagnostics.Trace.TraceWarning("Windows Balloon sound was not found: {0}", SoundPath);
        }
        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("Could not play Windows Balloon sound: {0}", ex.Message); }
    }

    private static void PlayQueuedSounds()
    {
        foreach (var path in Queue.GetConsumingEnumerable())
        {
            try
            {
                // Synchronous playback is isolated to this background thread so queued sounds never cut each other off.
                if (!PlaySound(path, IntPtr.Zero, SndNodefault | SndFilename))
                    System.Diagnostics.Trace.TraceWarning("Windows could not play notification sound: {0}", path);
            }
            catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("Could not play Windows Balloon sound: {0}", ex.Message); }
        }
    }
}

internal static class AppIconResolver
{
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiLargeIcon = 0x000000000;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint fileAttributes, out ShellFileInfo info, uint infoSize, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr icon);

    public static async Task<byte[]?> TryGetIconAsync(string appUserModelId, string appName)
    {
        try
        {
            var app = Windows.ApplicationModel.AppInfo.GetFromAppUserModelId(appUserModelId);
            var logoReference = app.DisplayInfo.GetLogo(new Windows.Foundation.Size(32, 32));
            using var logoStream = await logoReference.OpenReadAsync();
            if (logoStream.Size is > 0 and <= 262144)
            {
                using var reader = new Windows.Storage.Streams.DataReader(logoStream);
                await reader.LoadAsync((uint)logoStream.Size);
                var logo = new byte[(int)logoStream.Size];
                reader.ReadBytes(logo);
                return logo;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceInformation("Windows app logo unavailable for {0}: {1}", appUserModelId, ex.Message);
        }
        return TryGetShellIcon(appUserModelId, appName);
    }

    private static byte[]? TryGetShellIcon(string appUserModelId, string appName)
    {
        var executable = ResolveTargetPath(appUserModelId, appName);
        if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable)) return null;

        var info = new ShellFileInfo { DisplayName = string.Empty, TypeName = string.Empty };
        var result = SHGetFileInfo(executable, 0, out info,
            (uint)System.Runtime.InteropServices.Marshal.SizeOf<ShellFileInfo>(), ShgfiIcon | ShgfiLargeIcon);
        if (result == IntPtr.Zero || info.Icon == IntPtr.Zero) return null;
        try
        {
            var bitmap = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(32, 32));
            bitmap.Freeze();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("Could not decode source application icon for {0}: {1}", appUserModelId, ex.Message);
            return null;
        }
        finally { _ = DestroyIcon(info.Icon); }
    }

    private static string? ResolveTargetPath(string appUserModelId, string appName)
    {
        object? shellObject = null;
        object? folderObject = null;
        object? itemObject = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null) return null;
            shellObject = Activator.CreateInstance(shellType);
            if (shellObject is null) return null;
            dynamic shell = shellObject;
            folderObject = shell.NameSpace("shell:AppsFolder");
            if (folderObject is null) return null;
            dynamic folder = folderObject;

            itemObject = folder.ParseName(appUserModelId);
            if (TryGetExecutable(itemObject, out var path)) return path;

            dynamic items = folder.Items();
            foreach (dynamic item in items)
            {
                try
                {
                    var pathOrId = (string?)item.Path;
                    var name = (string?)item.Name;
                    if (!string.Equals(pathOrId, appUserModelId, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(name, appName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (TryGetExecutable((object)item, out path)) return path;
                }
                catch { }
            }
        }
        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("Could not resolve Shell item for {0}: {1}", appUserModelId, ex.Message); }
        finally
        {
            ReleaseCom(itemObject);
            ReleaseCom(folderObject);
            ReleaseCom(shellObject);
        }
        return null;
    }

    private static bool TryGetExecutable(object? itemObject, out string path)
    {
        path = string.Empty;
        if (itemObject is null) return false;
        try
        {
            dynamic item = itemObject;
            var target = (string?)item.ExtendedProperty("System.Link.TargetParsingPath");
            if (!string.IsNullOrWhiteSpace(target) && File.Exists(target)) { path = target; return true; }
        }
        catch { }
        return false;
    }

    private static void ReleaseCom(object? value)
    {
        if (value is not null && System.Runtime.InteropServices.Marshal.IsComObject(value))
            try { _ = System.Runtime.InteropServices.Marshal.ReleaseComObject(value); } catch { }
    }
}

internal static class TaskbarPlacement
{
    private const uint ABM_GETSTATE = 0x00000004;
    private const uint ABM_GETTASKBARPOS = 0x00000005;
    private const uint ABS_AUTOHIDE = 0x00000001;
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
    private const uint GA_ROOT = 2;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct AppBarData
    {
        public int CbSize;
        public IntPtr Hwnd;
        public uint CallbackMessage;
        public uint Edge;
        public NativeRect Rect;
        public IntPtr LParam;
    }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int CbSize;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);
    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(NativePoint point);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    private static extern IntPtr GetForegroundWindowNative();
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder className, int maxCount);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr extraData);
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr extraData);

    public readonly record struct Placement(int RightPixels, int RightMarginPixels, int BottomPixels, int BottomMarginPixels, int TopPixels, bool IsDip = false);

    public static IntPtr GetForegroundWindow() => GetForegroundWindowNative();

    public static Placement GetPlacement(IntPtr owner, double widthDip, double heightDip, IntPtr preferredMonitorOwner = default)
    {
        var anchor = preferredMonitorOwner != IntPtr.Zero ? preferredMonitorOwner : owner;
        var monitorHandle = MonitorFromWindow(anchor, MONITOR_DEFAULTTONEAREST);
        var monitorInfo = new MonitorInfo { CbSize = System.Runtime.InteropServices.Marshal.SizeOf<MonitorInfo>() };
        if (monitorHandle == IntPtr.Zero || !GetMonitorInfo(monitorHandle, ref monitorInfo))
        {
            var fallback = SystemParameters.WorkArea;
            return new Placement((int)fallback.Right, 14, (int)fallback.Bottom, 8, (int)fallback.Top, true);
        }

        var appBar = new AppBarData { CbSize = System.Runtime.InteropServices.Marshal.SizeOf<AppBarData>() };
        var taskbarState = (uint)SHAppBarMessage(ABM_GETSTATE, ref appBar).ToUInt64();
        var autoHide = (taskbarState & ABS_AUTOHIDE) != 0;
        var taskbarTop = monitorInfo.Work.Bottom;
        var bottomMargin = 8;
        if (autoHide)
        {
            var taskbarData = new AppBarData { CbSize = System.Runtime.InteropServices.Marshal.SizeOf<AppBarData>() };
            _ = SHAppBarMessage(ABM_GETTASKBARPOS, ref taskbarData);
            var taskbar = FindTaskbarForMonitor(monitorInfo.Monitor);
            var rect = taskbarData.Rect;
            if (taskbar != IntPtr.Zero && GetWindowRect(taskbar, out var windowRect)) rect = windowRect;
            var probe = new NativePoint { X = monitorInfo.Monitor.Left + (monitorInfo.Monitor.Right - monitorInfo.Monitor.Left) / 2, Y = rect.Top + Math.Max(1, (rect.Bottom - rect.Top) / 2) };
            var hit = WindowFromPoint(probe);
            var taskbarIsVisible = taskbar != IntPtr.Zero && (hit == taskbar || GetAncestor(hit, GA_ROOT) == taskbar);
            taskbarTop = taskbarIsVisible ? rect.Top : monitorInfo.Monitor.Bottom;
            bottomMargin = taskbarIsVisible ? 8 : 4;
        }

        return new Placement(monitorInfo.Monitor.Right, 14, taskbarTop, bottomMargin, monitorInfo.Monitor.Top);
    }

    private static IntPtr FindTaskbarForMonitor(NativeRect monitor)
    {
        var result = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            var className = new System.Text.StringBuilder(64);
            _ = GetClassName(hwnd, className, className.Capacity);
            if (className.ToString() is not ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd")) return true;
            if (!GetWindowRect(hwnd, out var rect)) return true;
            var intersects = rect.Left < monitor.Right && rect.Right > monitor.Left && rect.Top < monitor.Bottom && rect.Bottom > monitor.Top;
            if (!intersects) return true;
            result = hwnd;
            return false;
        }, IntPtr.Zero);
        return result;
    }
}
