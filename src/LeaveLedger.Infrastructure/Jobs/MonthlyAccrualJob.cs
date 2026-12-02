using LeaveLedger.Application.Accruals;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LeaveLedger.Infrastructure.Jobs;

public sealed class AccrualJobOptions
{
    public const string SectionName = "AccrualJob";

    public bool Enabled { get; set; } = true;

    /// <summary>How often the job looks for ended months that have not been run.</summary>
    public TimeSpan CheckInterval { get; set; } = TimeSpan.FromHours(1);
}

/// <summary>
/// Runs the month end for every ended month that has not been run yet. It checks on start-up and then
/// at a fixed interval; running a month again never accrues it twice.
/// </summary>
public sealed partial class MonthlyAccrualJob(
    IServiceScopeFactory scopeFactory,
    IOptions<AccrualJobOptions> options,
    TimeProvider timeProvider,
    ILogger<MonthlyAccrualJob> logger) : BackgroundService
{
    /// <summary>Runs the due months once and returns how many were run.</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var runs = await scope.ServiceProvider.GetRequiredService<AccrualService>().RunDueAsync(cancellationToken);
            foreach (var run in runs)
            {
                LogRun(run.Period, run.AccountsAccrued, run.DaysAccrued);
            }

            return runs.Count;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogFailed(exception);
            return 0;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            LogDisabled();
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            await RunOnceAsync(stoppingToken);
            try
            {
                await Task.Delay(options.Value.CheckInterval, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Monthly accrual job is disabled")]
    private partial void LogDisabled();

    [LoggerMessage(Level = LogLevel.Information, Message = "Ran month end for {Period}: {Accounts} accounts accrued {Days} days")]
    private partial void LogRun(string period, int accounts, decimal days);

    [LoggerMessage(Level = LogLevel.Error, Message = "Monthly accrual job failed")]
    private partial void LogFailed(Exception exception);
}
