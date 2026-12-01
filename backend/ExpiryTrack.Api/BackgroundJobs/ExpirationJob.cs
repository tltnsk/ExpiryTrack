using ExpiryTrack.Api.Services;

namespace ExpiryTrack.Api.BackgroundJobs;

// background job that runs the daily expiration check
// it starts together with the API and runs on its own, without an HTTP request

public class ExpirationJob : BackgroundService
{
    // the job lives for the whole time the app runs
    // but because the database context is scoped we need to create a new scope (with new context) for every run
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ExpirationJob> _logger;

    public ExpirationJob(IServiceScopeFactory scopeFactory, ILogger<ExpirationJob> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    // called once when the app starts
    // stoppingToken tells us when the app is shutting down
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // runs once at startup and then every 24 hours
        using var timer = new PeriodicTimer(TimeSpan.FromHours(24));
        // do while, so the check runs once right at start up 
        // and then every tick (which is 24 hours)
        do
        {
            try
            {
                // new scope for this run
                using var scope = _scopeFactory.CreateScope();
                // get the ExpirationService which contains the logic for the check
                var service = scope.ServiceProvider.GetRequiredService<ExpirationService>();
                // run the check for today's date
                await service.RunCheckAsync(DateOnly.FromDateTime(DateTime.UtcNow));
            }
            // the app is shutting down, so we stop the loop
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            // any other error is logged
            // in this way the job keeps running and tries again the next day
            catch (Exception e)
            {
                _logger.LogError(e, "An error occurred during expiration check.");
            }
            // WaitForNextTick waits asynchonously for the next timer tick 
            // when the app shuts down the waiting is cancelled and the loop ends
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}