using Android.App;
using Android.App.Job;
using Android.Content;
using MomentumGroves.Mobile.Service.Supabase;

namespace MomentumGroves.Mobile;

[Service(Name = "dk.momentumgroves.privatefood.NutritionSyncJob", Permission = "android.permission.BIND_JOB_SERVICE",
    Exported = true)]
public sealed class NutritionSyncJob : JobService
{
    private const int JobId = 53814;
    private CancellationTokenSource? _active;

    /// <summary>
    /// Registers one network-constrained job for the durable queue.
    /// </summary>
    internal static void Schedule()
    {
        try
        {
            var context = Android.App.Application.Context;
            if (context.GetSystemService(Context.JobSchedulerService) is not JobScheduler scheduler ||
                scheduler.GetPendingJob(JobId) is not null)
            {
                return;
            }

            var component = new ComponentName(context.PackageName!, "dk.momentumgroves.privatefood.NutritionSyncJob");
            using var builder = new JobInfo.Builder(JobId, component);
            builder.SetRequiredNetworkType(NetworkType.Any);
            builder.SetBackoffCriteria(30_000, BackoffPolicy.Exponential);
            using var job = builder.Build();
            if (job is null || scheduler.Schedule(job) != JobScheduler.ResultSuccess)
            {
                System.Diagnostics.Debug.WriteLine("Android deferred scheduling the nutrition queue.");
            }
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine($"Nutrition job could not be scheduled: {exception.GetType().Name}");
        }
    }

    /// <summary>
    /// Starts replay off the UI thread in the Android job process.
    /// </summary>
    /// <param name="parameters">The scheduled job parameters.</param>
    /// <returns>Whether asynchronous work was started.</returns>
    public override bool OnStartJob(JobParameters? parameters)
    {
        if (parameters is null || IPlatformApplication.Current?.Services.GetService<SupabaseNutritionStore>() is not
                { } store)
        {
            return false;
        }

        _active?.Cancel();
        var run = new CancellationTokenSource();
        _active = run;
        // ReplayAsync must run its completion cleanup even if Android stops the job before dispatch.
        _ = Task.Run(() => ReplayAsync(parameters, store, run), CancellationToken.None);
        return true;
    }

    /// <summary>
    /// Lets Android schedule another attempt if connectivity goes away.
    /// </summary>
    /// <param name="parameters">The interrupted job parameters.</param>
    /// <returns>Whether Android should retry the job.</returns>
    public override bool OnStopJob(JobParameters? parameters)
    {
        _active?.Cancel();
        _active = null;
        return true;
    }

    /// <summary>
    /// Replays pending writes and requests a retry only while eligible work remains.
    /// </summary>
    /// <param name="parameters">The scheduled job parameters.</param>
    /// <param name="store">The cloud nutrition queue.</param>
    /// <param name="run">The Android job completion lifetime.</param>
    /// <returns>The replay task.</returns>
    private async Task ReplayAsync(JobParameters parameters, SupabaseNutritionStore store, CancellationTokenSource run)
    {
        var retry = true;
        try
        {
            await store.RunScheduledSyncAsync(run.Token);
            if (run.IsCancellationRequested)
            {
                return;
            }

            retry = (await store.PendingAsync()).Any(item => item.State is "Pending" or "Sending");
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine($"Nutrition job deferred: {exception.GetType().Name}");
        }
        finally
        {
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                if (!run.IsCancellationRequested && _active == run)
                {
                    _active = null;
                    JobFinished(parameters, retry);
                }

                run.Dispose();
            });
        }
    }
}