using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Treachery.Server;

public sealed class GameServerStartupService(
    IServiceScopeFactory serviceScopeFactory,
    DbContextOptions<TreacheryContext> dbContextOptions,
    IConfiguration configuration,
    GameInfoSummaryCache gameInfoSummaryCache,
    ILogger<GameHub> gameHubLogger,
    ILogger<GameServerStartupService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = serviceScopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TreacheryContext>();

        try
        {
            logger.LogInformation("Starting game database migration...");
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var compressedGames = GameStorageMigration.Migrate(context, logger);
            logger.LogInformation("Game database migration completed in {Elapsed}.", stopwatch.Elapsed);
            if (compressedGames > 0)
                logger.LogInformation("Compressed legacy JSON for {GameCount} games.", compressedGames);
            var deletedErrorLogs = context.ErrorLogs
                .Where(entry => entry.OccurredAt < DateTime.UtcNow.AddDays(-30))
                .ExecuteDelete();
            logger.LogInformation("Deleted {DeletedCount} error-log entries older than 30 days.", deletedErrorLogs);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Game database migration failed; the server will not start.");
            throw;
        }

        try
        {
            var deletedDuplicates = await new ErrorLogService(context).DeleteDuplicatesAsync(cancellationToken);
            logger.LogInformation("Deleted {DeletedCount} duplicate error-log entries.", deletedDuplicates);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Unable to delete duplicate error-log entries; continuing startup.");
        }

        await GameHub.RestoreGamesAndUserCache(
            dbContextOptions, configuration, gameInfoSummaryCache, gameHubLogger);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
