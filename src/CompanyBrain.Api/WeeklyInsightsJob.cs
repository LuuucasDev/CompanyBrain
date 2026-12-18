using CompanyBrain.Core.Data;
using CompanyBrain.Core.Insights;

namespace CompanyBrain.Api;

/// <summary>Builds the weekly executive report on a schedule and keeps the latest one ready to serve.</summary>
public sealed partial class WeeklyInsightsJob(IServiceProvider services, CompanyData data, ILogger<WeeklyInsightsJob> logger) : BackgroundService
{
    public WeeklyReport? Latest { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromDays(7));
        do
        {
            try
            {
                // The sample dataset ends in June 2026, so "this week" is the last week with data.
                Latest = await services.GetRequiredService<InsightsService>().BuildAsync(data.LastDay, stoppingToken);
                LogBuilt(logger, Latest.WeekStart, Latest.Findings.Count);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Weekly report for {Week} built with {Count} findings")]
    private static partial void LogBuilt(ILogger logger, string week, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Weekly report failed")]
    private static partial void LogFailed(ILogger logger, Exception ex);
}
