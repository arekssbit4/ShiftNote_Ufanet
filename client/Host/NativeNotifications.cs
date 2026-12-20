using ShiftNote.UI;

namespace ShiftNote.Client;

internal sealed class NativeNotifications : INativeNotifications, IDisposable
{
    private const int TopMostDurationMs = 10000;

    private readonly UiDispatcher _dispatcher;
    private readonly AppSettingsStore _settings;
    private System.Windows.Forms.Timer? _timer;
    private bool _topMostActive;
    private bool _savedTopMost;
    private volatile int _soundVolume = SoundVolumePolicy.Default;

    public NativeNotifications(UiDispatcher dispatcher, AppSettingsStore settings)
    {
        _dispatcher = dispatcher;
        _settings = settings;
    }

    public Task ShowReminderAsync(ReminderNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return _dispatcher.RunAsync(() => Show(notification));
    }

    /// <summary>Персональная громкость звука уведомлений (0..100), уже загруженная с сервера.</summary>
    public void SetSoundVolume(int volumePercent)
    {
        _soundVolume = SoundVolumePolicy.Clamp(volumePercent);
    }

    private void Show(ReminderNotification notification)
    {
        if (_dispatcher.Target is not Form form || form.IsDisposed)
            return;

        var settings = _settings.Current;
        if (settings.SoundEnabled)
            NotificationSound.Play(_soundVolume);

        if (settings.WindowsToastEnabled && form is MainForm mainForm)
            mainForm.ShowToast(notification.Title, notification.Body);

        // Скрытое (в трее) или свёрнутое окно напоминание не восстанавливает, не активирует и не
        // поднимает: иначе приложение всплывало бы поверх чужой программы при каждом перезвоне.
        // Подъём окна — только по клику на тост (BalloonTipClicked) и двойному клику по трею.
        if (!ReminderWindowPolicy.ShouldRaise(form.Visible, form.WindowState == FormWindowState.Minimized))
            return;

        form.Activate();
        form.BringToFront();
        StartTopMostTimer();
    }

    private void StartTopMostTimer()
    {
        var form = _dispatcher.Target as Form;
        if (form is null || form.IsDisposed)
            return;

        if (!_topMostActive)
        {
            _savedTopMost = form.TopMost;
            _topMostActive = true;
        }

        form.TopMost = true;

        if (_timer is null)
        {
            _timer = new System.Windows.Forms.Timer { Interval = TopMostDurationMs };
            _timer.Tick += OnTimerTick;
        }

        _timer.Stop();
        _timer.Start();
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        _timer?.Stop();
        if (!_topMostActive)
            return;

        _topMostActive = false;
        if (_dispatcher.Target is Form form && !form.IsDisposed)
            form.TopMost = _savedTopMost;
    }

    public void Dispose()
    {
        if (_timer is not null)
        {
            _timer.Stop();
            _timer.Tick -= OnTimerTick;
            _timer.Dispose();
            _timer = null;
        }
    }
}
