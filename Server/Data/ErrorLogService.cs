using Treachery.Bots;

namespace Treachery.Server;

public class ErrorLogService(TreacheryContext context)
{
    // Identical errors (same source, message, details, game and user) are stored at most once per window.
    public static readonly TimeSpan DuplicateWindow = TimeSpan.FromHours(24);

    public async Task RecordAsync(
        string source,
        string message,
        string details,
        string url,
        string userAgent,
        int? userId = null,
        string? username = null)
    {
        var entry = new ErrorLogEntry
        {
            OccurredAt = DateTime.UtcNow,
            GameVersion = Game.LatestVersion,
            Source = Limit(source, 64),
            Message = Limit(message, 4000),
            Details = Limit(details, 16000),
            Url = Limit(url, 2048),
            UserAgent = Limit(userAgent, 1024),
            UserId = userId,
            Username = username is null ? null : Limit(username, 4000)
        };

        if (await IsDuplicateAsync(entry))
            return;

        context.ErrorLogs.Add(entry);
        await context.SaveChangesAsync();
    }

    public async Task RecordBotDecisionAsync(string gameId, InvalidBotDecision decision)
    {
        var entry = new ErrorLogEntry
        {
            OccurredAt = decision.OccurredAt,
            GameVersion = Game.LatestVersion,
            GameId = Limit(gameId, 36),
            Source = "Server/BotDecision",
            Message = Limit($"Invalid bot decision: {decision.ActionType}", 4000),
            Details = Limit(
                $"Faction: {decision.Faction}, seat: {decision.Seat}{Environment.NewLine}" +
                $"Decision: {decision.Message}{Environment.NewLine}" +
                $"Validation error: {decision.ValidationError}",
                16000),
            Url = string.Empty,
            UserAgent = string.Empty,
            GameSnapshot = new ErrorLogSnapshot { GameState = decision.GameState }
        };

        if (await IsDuplicateAsync(entry))
            return;

        context.ErrorLogs.Add(entry);
        await context.SaveChangesAsync();
    }

    private Task<bool> IsDuplicateAsync(ErrorLogEntry entry)
    {
        var since = entry.OccurredAt - DuplicateWindow;
        return context.ErrorLogs.AnyAsync(existing =>
            existing.OccurredAt >= since &&
            existing.Source == entry.Source &&
            existing.Message == entry.Message &&
            existing.GameId == entry.GameId &&
            existing.UserId == entry.UserId &&
            existing.Details == entry.Details);
    }

    /// <summary>
    /// Removes repeated errors, keeping the most recent entry per error, game, user and UTC day.
    /// </summary>
    public async Task<int> DeleteDuplicatesAsync(CancellationToken cancellationToken = default)
    {
        const string duplicateIds = """
            SELECT "Id" FROM (
                SELECT "Id", ROW_NUMBER() OVER (
                    PARTITION BY "Source", "Message", "Details", IFNULL("GameId", ''), IFNULL("UserId", -1),
                                 substr("OccurredAt", 1, 10)
                    ORDER BY "OccurredAt" DESC, "Id" DESC) AS "Rank"
                FROM "ErrorLogs")
            WHERE "Rank" > 1
            """;

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            $"""DELETE FROM "ErrorLogSnapshots" WHERE "ErrorLogEntryId" IN ({duplicateIds})""", cancellationToken);
        var deleted = await context.Database.ExecuteSqlRawAsync(
            $"""DELETE FROM "ErrorLogs" WHERE "Id" IN ({duplicateIds})""", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return deleted;
    }

    public async Task<int> DeleteExpiredAsync(CancellationToken cancellationToken = default)
    {
        var retentionDate = DateTime.UtcNow.AddDays(-30);
        var expiredEntryIds = context.ErrorLogs
            .Where(entry => entry.OccurredAt < retentionDate)
            .Select(entry => entry.Id);
        await context.ErrorLogSnapshots
            .Where(snapshot => expiredEntryIds.Contains(snapshot.ErrorLogEntryId))
            .ExecuteDeleteAsync(cancellationToken);

        return await context.ErrorLogs
            .Where(entry => entry.OccurredAt < retentionDate)
            .ExecuteDeleteAsync(cancellationToken);
    }

    private static string Limit(string? value, int maximumLength)
    {
        var text = value ?? string.Empty;
        return text.Length <= maximumLength ? text : text[..maximumLength];
    }
}
