using Android.Widget;
using MomentumGroves.Mobile.Service;

namespace MomentumGroves.Mobile;

public class AchievementNotifications
{
    private readonly AchievementMonitor _monitor;
    private readonly IDispatcherTimer _timer;
    private CancellationTokenSource? _foreground;

    /// <summary>Attaches achievement monitoring to this Android window's active lifetime.</summary>
    /// <param name="window">Window whose dispatcher owns the notification and check timer.</param>
    /// <param name="monitor">Application-wide source change queue.</param>
    public AchievementNotifications(Window window, AchievementMonitor monitor)
    {
        _monitor = monitor;
        _timer = window.Dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMinutes(1);
        _timer.Tick += (_, _) => monitor.RequestRefresh();
        window.Created += Start;
        window.Resumed += Start;
        window.Stopped += Stop;
        window.Destroying += Stop;
    }

    /// <summary>Checks startup and remote changes while the foreground UI can present congratulations.</summary>
    /// <param name="sender">Active window.</param>
    /// <param name="args">Lifecycle event.</param>
    private async void Start(object? sender, EventArgs args)
    {
        if (_foreground != null)
        {
            return;
        }

        using var lifetime = new CancellationTokenSource();
        _foreground = lifetime;
        _monitor.Congratulations += Celebrate;
        _timer.Start();
        await _monitor.RunAsync(lifetime.Token);
    }

    /// <summary>Stops polling and suppresses background notifications until the next resume.</summary>
    /// <param name="sender">Window leaving the foreground.</param>
    /// <param name="args">Lifecycle event.</param>
    private void Stop(object? sender, EventArgs args)
    {
        _timer.Stop();
        _monitor.Congratulations -= Celebrate;
        _foreground?.Cancel();
        _foreground = null;
    }

    /// <summary>Shows a positive message without blocking the current editor or changing navigation.</summary>
    /// <param name="message">Earned badge and point summary.</param>
    private static void Celebrate(string message)
    {
        Toast.MakeText(Android.App.Application.Context, message, ToastLength.Long)?.Show();
    }
}
