using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Treachery.Server;

public partial class TreacheryContext(DbContextOptions<TreacheryContext> options, IConfiguration configuration)
    : DbContext(options)
{
    public DbSet<User> Users { get; set; }
    public DbSet<PersistedGame> PersistedGames { get; set; }
    public DbSet<ArchivedGame> ArchivedGames { get; set; }
    public DbSet<PersistedScheduledGame> ScheduledGames { get; set; }
    public DbSet<ErrorLogEntry> ErrorLogs { get; set; }
    public DbSet<ErrorLogSnapshot> ErrorLogSnapshots { get; set; }
    public DbSet<UsageEvent> UsageEvents { get; set; }

    // SQLite's length check also excludes legacy NULL IDs, even though EF maps GameId as required.
    internal IQueryable<PersistedGame> PersistedGamesWithIds => PersistedGames.Where(game => game.GameId.Length > 0);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var gameJson = new ValueConverter<string, byte[]>(
            json => CompressedJson.Encode(json),
            data => CompressedJson.Decode(data));

        modelBuilder.Entity<PersistedGame>().Property(g => g.GameState).HasConversion(gameJson);
        modelBuilder.Entity<PersistedGame>().Property(g => g.GameParticipation).HasConversion(gameJson);
        modelBuilder.Entity<ArchivedGame>().Property(g => g.GameState).HasConversion(gameJson);
        modelBuilder.Entity<ArchivedGame>().Property(g => g.GameParticipation).HasConversion(gameJson);
        modelBuilder.Entity<ErrorLogEntry>().HasIndex(entry => entry.OccurredAt);
        modelBuilder.Entity<ErrorLogSnapshot>()
            .Property(snapshot => snapshot.GameState)
            .HasConversion(json => CompressedJson.Compress(json), data => CompressedJson.Decompress(data));
        modelBuilder.Entity<ErrorLogSnapshot>().HasKey(snapshot => snapshot.ErrorLogEntryId);
        modelBuilder.Entity<ErrorLogSnapshot>()
            .HasOne(snapshot => snapshot.ErrorLogEntry)
            .WithOne(entry => entry.GameSnapshot)
            .HasForeignKey<ErrorLogSnapshot>(snapshot => snapshot.ErrorLogEntryId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<UsageEvent>().HasIndex(e => e.OccurredAt);
        modelBuilder.Entity<UsageEvent>().Property(e => e.Type).HasConversion<string>().HasMaxLength(40);
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        var connectionString = configuration.GetConnectionString("TreacheryDatabase");
        optionsBuilder.UseSqlite(connectionString);
    }
}
