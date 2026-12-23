using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Treachery.Bots;
using Treachery.Server;

namespace Treachery.Test;

[TestClass]
[DoNotParallelize]
public sealed class ErrorLogTests
{
    [TestMethod]
    public async Task ErrorEntriesArePersistedAndRemovedAfterThirtyDays()
    {
        var path = Path.Combine(Path.GetTempPath(), $"treachery-errors-{Guid.NewGuid():N}.db");
        try
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:TreacheryDatabase"] = new SqliteConnectionStringBuilder
                {
                    DataSource = path,
                    Pooling = false
                }.ToString()
            }).Build();

            await using var context = new TreacheryContext(new DbContextOptionsBuilder<TreacheryContext>().Options, configuration);
            GameStorageMigration.Migrate(context);
            var errorLog = new ErrorLogService(context);
            await errorLog.RecordAsync("Client/JavaScript", new string('x', 5000), "stack", "/game", "test agent", 7, "test user");
            context.ErrorLogs.Add(new ErrorLogEntry
            {
                OccurredAt = DateTime.UtcNow.AddDays(-31),
                Source = "Server/HTTP",
                Message = "expired",
                Details = "",
                Url = "/",
                UserAgent = ""
            });
            await context.SaveChangesAsync();

            Assert.AreEqual(1, await errorLog.DeleteExpiredAsync());
            var retained = await context.ErrorLogs.AsNoTracking().SingleAsync();
            Assert.AreEqual("Client/JavaScript", retained.Source);
            Assert.AreEqual(Game.LatestVersion, retained.GameVersion);
            Assert.AreEqual(4000, retained.Message.Length);
            Assert.AreEqual(7, retained.UserId);
            Assert.AreEqual("test user", retained.Username);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [TestMethod]
    public async Task RepeatedErrorsAreStoredOncePerDayAndCleanupKeepsOnePerDay()
    {
        var path = Path.Combine(Path.GetTempPath(), $"treachery-duplicate-errors-{Guid.NewGuid():N}.db");
        try
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:TreacheryDatabase"] = new SqliteConnectionStringBuilder
                {
                    DataSource = path,
                    Pooling = false
                }.ToString()
            }).Build();

            await using var context = new TreacheryContext(new DbContextOptionsBuilder<TreacheryContext>().Options, configuration);
            GameStorageMigration.Migrate(context);
            var errorLog = new ErrorLogService(context);
            var savegame = Utilities.Serialize(new GameState { Version = Game.LatestVersion, Events = [] });
            InvalidBotDecision Decision(string validationError) => new(
                DateTime.UtcNow, Faction.Grey, 3, "GreySwappedCardOnBid", "Swap", validationError, savegame);

            await errorLog.RecordBotDecisionAsync("game-a", Decision("No player after Grey"));
            await errorLog.RecordBotDecisionAsync("game-a", Decision("No player after Grey"));
            await errorLog.RecordBotDecisionAsync("game-b", Decision("No player after Grey"));
            await errorLog.RecordBotDecisionAsync("game-a", Decision("Other error"));
            await errorLog.RecordAsync("Client/JavaScript", "boom", "stack", "/a", "agent", 7, "user");
            await errorLog.RecordAsync("Client/JavaScript", "boom", "stack", "/b", "agent", 7, "user");
            await errorLog.RecordAsync("Client/JavaScript", "boom", "stack", "/a", "agent", 8, "other user");
            Assert.AreEqual(5, await context.ErrorLogs.CountAsync());
            Assert.AreEqual(3, await context.ErrorLogSnapshots.CountAsync());

            // Simulate a loop that ran before de-duplication: three repeats yesterday and two older ones today.
            var stored = await context.ErrorLogs.AsNoTracking().FirstAsync(e => e.GameId == "game-a" && e.Details.Contains("No player"));
            var yesterday = DateTime.UtcNow.Date.AddDays(-1).AddHours(12);
            for (var i = 0; i < 3; i++)
                context.ErrorLogs.Add(Copy(stored, yesterday.AddMinutes(i), savegame));
            for (var i = 0; i < 2; i++)
                context.ErrorLogs.Add(Copy(stored, stored.OccurredAt.AddSeconds(-1 - i), savegame));
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            Assert.AreEqual(4, await errorLog.DeleteDuplicatesAsync());
            var remaining = await context.ErrorLogs.AsNoTracking()
                .Where(e => e.GameId == "game-a" && e.Details.Contains("No player"))
                .OrderBy(e => e.OccurredAt).ToListAsync();
            Assert.AreEqual(2, remaining.Count);
            Assert.AreEqual(yesterday.AddMinutes(2), remaining[0].OccurredAt);
            Assert.AreEqual(stored.Id, remaining[1].Id);
            Assert.AreEqual(6, await context.ErrorLogs.CountAsync());
            Assert.AreEqual(4, await context.ErrorLogSnapshots.CountAsync());
            Assert.AreEqual(0, await errorLog.DeleteDuplicatesAsync());
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    private static ErrorLogEntry Copy(ErrorLogEntry entry, DateTime occurredAt, string savegame) => new()
    {
        OccurredAt = occurredAt,
        GameVersion = entry.GameVersion,
        GameId = entry.GameId,
        Source = entry.Source,
        Message = entry.Message,
        Details = entry.Details,
        Url = entry.Url,
        UserAgent = entry.UserAgent,
        UserId = entry.UserId,
        GameSnapshot = new ErrorLogSnapshot { GameState = savegame }
    };

    [TestMethod]
    public async Task BotDecisionErrorStoresCompressedSavegameAndRetentionRemovesIt()
    {
        var path = Path.Combine(Path.GetTempPath(), $"treachery-bot-errors-{Guid.NewGuid():N}.db");
        try
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:TreacheryDatabase"] = new SqliteConnectionStringBuilder
                {
                    DataSource = path,
                    Pooling = false
                }.ToString()
            }).Build();

            await using var context = new TreacheryContext(new DbContextOptionsBuilder<TreacheryContext>().Options, configuration);
            GameStorageMigration.Migrate(context);
            var errorLog = new ErrorLogService(context);
            var savegame = Utilities.Serialize(new GameState { Version = Game.LatestVersion, Events = [] });
            var decision = new InvalidBotDecision(
                DateTime.UtcNow,
                Faction.Yellow,
                2,
                "Shipment",
                "Test decision",
                "Test validation error",
                savegame);

            await errorLog.RecordBotDecisionAsync("test-game-id", decision);

            var entry = await context.ErrorLogs.AsNoTracking().SingleAsync();
            var snapshot = await context.ErrorLogSnapshots.AsNoTracking().SingleAsync();
            Assert.AreEqual("Server/BotDecision", entry.Source);
            Assert.AreEqual("test-game-id", entry.GameId);
            Assert.AreEqual("Faction: Yellow, seat: 2" + Environment.NewLine +
                            "Decision: Test decision" + Environment.NewLine +
                            "Validation error: Test validation error", entry.Details);
            Assert.AreEqual(savegame, snapshot.GameState);
            Assert.IsTrue(GameState.Load(snapshot.GameState).Version == Game.LatestVersion);

            await context.Database.OpenConnectionAsync();
            await using (var command = context.Database.GetDbConnection().CreateCommand())
            {
                command.CommandText = "SELECT GameState FROM ErrorLogSnapshots";
                var compressedSnapshot = (byte[])(await command.ExecuteScalarAsync())!;
                Assert.IsTrue(CompressedJson.IsCompressed(compressedSnapshot));
            }
            await context.Database.CloseConnectionAsync();

            var retainedEntry = await context.ErrorLogs.SingleAsync();
            retainedEntry.OccurredAt = DateTime.UtcNow.AddDays(-31);
            await context.SaveChangesAsync();
            Assert.AreEqual(1, await errorLog.DeleteExpiredAsync());
            Assert.AreEqual(0, await context.ErrorLogSnapshots.CountAsync());
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
