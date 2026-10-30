using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace W7NS.NotificationListener;

public sealed record NotificationItem(string Key, string AppName, string AppId, string Title, string Body, DateTimeOffset ReceivedAt, uint NativeId, byte[]? AppLogo = null);

public sealed class ToastListener : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private UserNotificationListener _listener = UserNotificationListener.Current;
    private readonly HashSet<string> _known = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _sync = new(1, 1);
    private bool _started;
    private Timer? _pollTimer;
    private SynchronizationContext? _uiContext;
    private bool _disposed;
    private int _syncQueued;
    private int _recoveryAttempt;
    private Timer? _recoveryTimer;
    private static readonly TimeSpan[] RecoveryDelays =
    [
        TimeSpan.FromSeconds(3),
        TimeSpan.FromSeconds(6),
        TimeSpan.FromSeconds(12),
        TimeSpan.FromSeconds(20),
        TimeSpan.FromSeconds(30)
    ];

    public event EventHandler<NotificationItem>? NotificationReceived;
    public event Action<string>? ListenerUnavailable;
    public event Action? ListenerRecovered;
    public bool UsesPollingFallback { get; private set; }
    public string DiagnosticsPath => ListenerFailure.LogPath;
    public string AccessStatus
    {
        get
        {
            try { return _listener.GetAccessStatus().ToString(); }
            catch (Exception ex) { ListenerFailure.Log("GetAccessStatus", ex); return $"Error 0x{ex.HResult:X8}"; }
        }
    }

    public async Task<UserNotificationListenerAccessStatus> RequestAccessAsync()
    {
        UserNotificationListenerAccessStatus currentStatus;
        try { currentStatus = _listener.GetAccessStatus(); }
        catch (Exception ex) { throw ListenerFailure.Create("GetAccessStatus before requesting permission", ex); }
        if (currentStatus == UserNotificationListenerAccessStatus.Allowed) return currentStatus;
        try { return await _listener.RequestAccessAsync(); }
        catch (Exception ex) { throw ListenerFailure.Create("RequestAccessAsync", ex); }
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        UserNotificationListenerAccessStatus accessStatus;
        try { accessStatus = _listener.GetAccessStatus(); }
        catch (Exception ex) { throw ListenerFailure.Create("GetAccessStatus", ex); }
        if (accessStatus != UserNotificationListenerAccessStatus.Allowed)
            throw new InvalidOperationException("Notification listener access has not been granted.");
        if (_started) return;
        _uiContext = SynchronizationContext.Current;
        // Seed the current snapshot so old notifications are not replayed on startup.
        IReadOnlyList<UserNotification> existing;
        try { existing = await _listener.GetNotificationsAsync(NotificationKinds.Toast); }
        catch (Exception ex) { throw ListenerFailure.Create("GetNotificationsAsync initial snapshot", ex); }
        foreach (var notification in existing)
        {
            try { _known.Add(MakeKey(notification.Id, notification.CreationTime)); }
            catch (Exception ex) { ListenerFailure.Log("Read initial notification identity", ex); }
        }
        // On this machine, adding NotificationChanged crashes WpnUserService
        // in wpncore.dll. Poll snapshots without entering that event RPC path.
        UsesPollingFallback = true;
        _started = true;
        _pollTimer = new Timer(static state => ((ToastListener)state!).QueueSync("GetNotificationsAsync polling fallback"), this, PollInterval, PollInterval);
    }

    public async Task RestartAsync(CancellationToken cancellationToken = default)
    {
        _recoveryTimer?.Dispose();
        _recoveryTimer = null;
        _pollTimer?.Dispose();
        _pollTimer = null;
        _started = false;
        _known.Clear();
        _listener = UserNotificationListener.Current;
        _recoveryAttempt = 0;
        await StartAsync(cancellationToken);
    }

    private void QueueSync(string stage)
    {
        if (_disposed || Interlocked.Exchange(ref _syncQueued, 1) != 0) return;
        if (_uiContext is { } context && !ReferenceEquals(SynchronizationContext.Current, context))
        {
            context.Post(static state =>
            {
                var (listener, stageName) = ((ToastListener, string))state!;
                _ = listener.SyncSafelyAsync(stageName);
            }, (this, stage));
            return;
        }
        _ = SyncSafelyAsync(stage);
    }

    private async Task SyncSafelyAsync(string stage)
    {
        try { await SyncAsync(CancellationToken.None); }
        catch (Exception ex)
        {
            ListenerFailure.Log(stage, ex);
            _pollTimer?.Dispose();
            _pollTimer = null;
            _started = false;
            UsesPollingFallback = false;
            if (IsTransientServiceFailure(ex) && _recoveryAttempt < RecoveryDelays.Length)
            {
                var delay = RecoveryDelays[_recoveryAttempt++];
                ListenerUnavailable?.Invoke($"Listener temporarily unavailable · Windows notification service failed (0x{ex.HResult:X8}); retrying in {delay.TotalSeconds:0} seconds · diagnostics: {DiagnosticsPath}");
                _recoveryTimer?.Dispose();
                _recoveryTimer = new Timer(static state => ((ToastListener)state!).QueueRecovery(), this, delay, Timeout.InfiniteTimeSpan);
            }
            else
            {
                ListenerUnavailable?.Invoke($"Listener stopped · {stage} failed (0x{ex.HResult:X8}): {ex.Message} · diagnostics: {DiagnosticsPath}");
            }
        }
        finally { Interlocked.Exchange(ref _syncQueued, 0); }
    }

    private static bool IsTransientServiceFailure(Exception exception)
        => exception.HResult == unchecked((int)0x800706BE) || exception.HResult == unchecked((int)0x80040154);

    private void QueueRecovery()
    {
        if (_disposed) return;
        if (_uiContext is { } context && !ReferenceEquals(SynchronizationContext.Current, context))
        {
            context.Post(static state => _ = ((ToastListener)state!).RecoverAsync(), this);
            return;
        }
        _ = RecoverAsync();
    }

    private async Task RecoverAsync()
    {
        if (_disposed) return;
        _recoveryTimer?.Dispose();
        _recoveryTimer = null;
        try
        {
            // Reacquire the WinRT proxy after SCM has restarted WpnUserService.
            _listener = UserNotificationListener.Current;
            if (_listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed)
                throw new InvalidOperationException("Notification listener access is no longer allowed.");

            await _listener.GetNotificationsAsync(NotificationKinds.Toast);
            _started = true;
            UsesPollingFallback = true;
            _pollTimer = new Timer(static state => ((ToastListener)state!).QueueSync("GetNotificationsAsync polling fallback"), this, PollInterval, PollInterval);
            ListenerRecovered?.Invoke();
        }
        catch (Exception ex)
        {
            ListenerFailure.Log("Automatic listener recovery", ex);
            if (IsTransientServiceFailure(ex) && _recoveryAttempt < RecoveryDelays.Length)
            {
                var delay = RecoveryDelays[_recoveryAttempt++];
                ListenerUnavailable?.Invoke($"Windows notification service is still unavailable (0x{ex.HResult:X8}); retrying in {delay.TotalSeconds:0} seconds · diagnostics: {DiagnosticsPath}");
                _recoveryTimer = new Timer(static state => ((ToastListener)state!).QueueRecovery(), this, delay, Timeout.InfiniteTimeSpan);
            }
            else
            {
                ListenerUnavailable?.Invoke($"Automatic listener recovery stopped (0x{ex.HResult:X8}): {ex.Message} · restart the listener after Windows notification service recovers · diagnostics: {DiagnosticsPath}");
            }
        }
    }

    private async Task SyncAsync(CancellationToken cancellationToken)
    {
        await _sync.WaitAsync(cancellationToken);
        try
        {
            if (_listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed) return;
            var notifications = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
            var current = new HashSet<string>(StringComparer.Ordinal);
            foreach (var notification in notifications)
            {
                uint notificationId;
                DateTimeOffset createdAt;
                try
                {
                    notificationId = notification.Id;
                    createdAt = notification.CreationTime;
                }
                catch (Exception ex)
                {
                    ListenerFailure.Log("Read notification identity", ex);
                    continue;
                }

                var key = MakeKey(notificationId, createdAt);
                current.Add(key);
                if (!_known.Add(key)) continue;
                try
                {
                    var binding = notification.Notification.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
                    var texts = binding?.GetTextElements();
                    var title = texts?.FirstOrDefault()?.Text ?? string.Empty;
                    var body = string.Join("\n", texts?.Skip(1).Select(t => t.Text) ?? []);
                    var appName = "Windows notification";
                    var appId = string.Empty;
                    try
                    {
                        var app = notification.AppInfo;
                        appId = app?.AppUserModelId ?? app?.Id ?? string.Empty;
                        appName = app?.DisplayInfo?.DisplayName ?? (string.IsNullOrWhiteSpace(appId) ? appName : appId);
                    }
                    catch (Exception ex)
                    {
                        // Some notification records expose their content but not AppInfo.
                        ListenerFailure.Log($"Read AppInfo for notification {notificationId}", ex);
                    }
                    NotificationReceived?.Invoke(this, new NotificationItem(key,
                        string.IsNullOrWhiteSpace(appName) ? "Windows notification" : appName,
                        appId, title, body, createdAt, notificationId));
                }
                catch (Exception ex) { ListenerFailure.Log($"Read notification {notificationId}", ex); }
            }
            _known.IntersectWith(current);
        }
        finally { _sync.Release(); }
    }

    private static string MakeKey(uint notificationId, DateTimeOffset createdAt)
        => $"{notificationId}|{createdAt.UtcTicks}";

    public void Dispose()
    {
        _disposed = true;
        _recoveryTimer?.Dispose();
        _recoveryTimer = null;
        _pollTimer?.Dispose();
        _pollTimer = null;
        _started = false;
    }
}

internal static class ListenerFailure
{
    public static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "W7NS", "logs", "listener.log");

    public static Exception Create(string stage, Exception exception)
    {
        Log(stage, exception);
        return new InvalidOperationException($"{stage} failed (0x{exception.HResult:X8}): {exception.Message}", exception);
    }

    public static void Log(string stage, Exception exception)
    {
        var line = $"{DateTimeOffset.Now:O} | {stage} | 0x{exception.HResult:X8} | {exception}{Environment.NewLine}";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, line);
        }
        catch (Exception logException)
        {
            System.Diagnostics.Trace.TraceError("Could not write listener diagnostic log: {0}", logException);
        }
    }
}
