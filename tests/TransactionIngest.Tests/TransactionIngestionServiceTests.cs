using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TransactionIngest.Data;
using TransactionIngest.Entities;
using TransactionIngest.Enums;
using TransactionIngest.Models;
using TransactionIngest.Services;
using TransactionIngest.Utilities;
using Xunit;

namespace TransactionIngest.Tests;

public sealed class TransactionIngestionServiceTests
{
    [Fact]
    public async Task PersistsOnlySafeCardData()
    {
        await using var harness = TestHarness.Create(Utc("2026-03-10T15:00:00Z"));

        harness.Feed.Snapshot =
        [
            CreateSnapshot("T-1001", "2026-03-10T14:00:00Z", cardNumber: "4111 1111 1111 1111")
        ];

        await harness.Service.RunOnceAsync();

        var record = await harness.Db.TransactionRecords.SingleAsync(x => x.TransactionId == "T-1001");
        Assert.Equal("1111", record.CardLast4);
        Assert.False(string.IsNullOrWhiteSpace(record.CardHash));
        Assert.NotEqual("4111111111111111", record.CardHash);
    }

    [Fact]
    public async Task InsertsNewTransactionsIntoEmptyDatabase()
    {
        await using var harness = TestHarness.Create(Utc("2026-03-10T15:00:00Z"));

        harness.Feed.Snapshot =
        [
            CreateSnapshot("T-1001", "2026-03-10T14:00:00Z"),
            CreateSnapshot("T-1002", "2026-03-10T14:05:00Z")
        ];

        var result = await harness.Service.RunOnceAsync();

        Assert.Equal(2, result.Inserted);
        Assert.Equal(0, result.Updated);
        Assert.Equal(0, result.Revoked);
        Assert.Equal(0, result.Finalized);

        Assert.Equal(2, await harness.Db.TransactionRecords.CountAsync());
        Assert.Equal(2, await harness.Db.TransactionAudits.CountAsync(a => a.ChangeType == AuditChangeType.Insert));
    }

    [Fact]
    public async Task UpdatesExistingTransactionWhenTrackedFieldChanges()
    {
        await using var harness = TestHarness.Create(Utc("2026-03-10T15:00:00Z"));

        harness.Feed.Snapshot = [CreateSnapshot("T-1001", "2026-03-10T14:00:00Z", productName: "Coffee")];
        await harness.Service.RunOnceAsync();

        harness.FakeClock.UtcNow = Utc("2026-03-10T15:10:00Z");
        harness.Feed.Snapshot = [CreateSnapshot("T-1001", "2026-03-10T14:00:00Z", productName: "Iced Coffee")];

        var result = await harness.Service.RunOnceAsync();

        Assert.Equal(1, result.Updated);
        var record = await harness.Db.TransactionRecords.SingleAsync(x => x.TransactionId == "T-1001");
        Assert.Equal("Iced Coffee", record.ProductName);
    }

    [Fact]
    public async Task RecordsFieldLevelAuditEntriesForUpdates()
    {
        await using var harness = TestHarness.Create(Utc("2026-03-10T15:00:00Z"));

        harness.Feed.Snapshot =
        [
            CreateSnapshot("T-1001", "2026-03-10T14:00:00Z", productName: "Coffee", amount: 4.75m)
        ];
        await harness.Service.RunOnceAsync();

        harness.FakeClock.UtcNow = Utc("2026-03-10T15:05:00Z");
        harness.Feed.Snapshot =
        [
            CreateSnapshot("T-1001", "2026-03-10T14:00:00Z", productName: "Latte", amount: 5.25m)
        ];

        await harness.Service.RunOnceAsync();

        var updateAudits = await harness.Db.TransactionAudits
            .Where(x => x.TransactionId == "T-1001" && x.ChangeType == AuditChangeType.Update)
            .ToListAsync();

        Assert.Single(updateAudits, x => x.FieldName == nameof(TransactionRecord.ProductName)
                                         && x.OldValue == "Coffee"
                                         && x.NewValue == "Latte");
        Assert.Single(updateAudits, x => x.FieldName == nameof(TransactionRecord.Amount)
                                         && x.OldValue == "4.75"
                                         && x.NewValue == "5.25");
    }

    [Fact]
    public async Task RepeatedIdenticalRunIsIdempotent()
    {
        await using var harness = TestHarness.Create(Utc("2026-03-10T15:00:00Z"));

        harness.Feed.Snapshot = [CreateSnapshot("T-1001", "2026-03-10T14:00:00Z")];
        await harness.Service.RunOnceAsync();

        var auditCountAfterFirstRun = await harness.Db.TransactionAudits.CountAsync();

        harness.FakeClock.UtcNow = Utc("2026-03-10T15:02:00Z");
        var secondResult = await harness.Service.RunOnceAsync();

        Assert.Equal(0, secondResult.Inserted);
        Assert.Equal(0, secondResult.Updated);
        Assert.Equal(0, secondResult.Revoked);
        Assert.Equal(0, secondResult.Finalized);
        Assert.Equal(1, secondResult.Unchanged);

        Assert.Equal(1, await harness.Db.TransactionRecords.CountAsync());
        Assert.Equal(auditCountAfterFirstRun, await harness.Db.TransactionAudits.CountAsync());
    }

    [Fact]
    public async Task MissingInWindowTransactionBecomesRevoked()
    {
        await using var harness = TestHarness.Create(Utc("2026-03-10T15:00:00Z"));

        harness.Feed.Snapshot = [CreateSnapshot("T-1001", "2026-03-10T14:00:00Z")];
        await harness.Service.RunOnceAsync();

        harness.FakeClock.UtcNow = Utc("2026-03-10T15:15:00Z");
        harness.Feed.Snapshot = [];

        var result = await harness.Service.RunOnceAsync();

        Assert.Equal(1, result.Revoked);

        var record = await harness.Db.TransactionRecords.SingleAsync(x => x.TransactionId == "T-1001");
        Assert.Equal(TransactionStatus.Revoked, record.Status);
        Assert.Equal(Utc("2026-03-10T15:15:00Z"), record.RevokedAtUtc);

        Assert.Equal(1, await harness.Db.TransactionAudits.CountAsync(x => x.TransactionId == "T-1001" && x.ChangeType == AuditChangeType.Revoked));
    }

    [Fact]
    public async Task RepeatedRunAfterRevocationDoesNotCreateDuplicateRevocationAudit()
    {
        await using var harness = TestHarness.Create(Utc("2026-03-10T15:00:00Z"));

        harness.Feed.Snapshot = [CreateSnapshot("T-1001", "2026-03-10T14:00:00Z")];
        await harness.Service.RunOnceAsync();

        harness.FakeClock.UtcNow = Utc("2026-03-10T15:15:00Z");
        harness.Feed.Snapshot = [];
        await harness.Service.RunOnceAsync();

        harness.FakeClock.UtcNow = Utc("2026-03-10T15:30:00Z");
        var thirdRun = await harness.Service.RunOnceAsync();

        Assert.Equal(0, thirdRun.Revoked);
        Assert.Equal(1, await harness.Db.TransactionAudits.CountAsync(x => x.TransactionId == "T-1001" && x.ChangeType == AuditChangeType.Revoked));
    }

    [Fact]
    public async Task OlderThan24HoursBecomesFinalized()
    {
        await using var harness = TestHarness.Create(Utc("2026-03-10T15:00:00Z"));

        harness.Db.TransactionRecords.Add(new TransactionRecord
        {
            TransactionId = "T-1001",
            CardLast4 = "1111",
            CardHash = "hash",
            LocationCode = "KC-001",
            ProductName = "Coffee",
            Amount = 4.75m,
            TransactionTimeUtc = Utc("2026-03-09T13:00:00Z"),
            Status = TransactionStatus.Active,
            CreatedAtUtc = Utc("2026-03-09T13:00:00Z"),
            UpdatedAtUtc = Utc("2026-03-09T13:00:00Z")
        });
        await harness.Db.SaveChangesAsync();

        harness.Feed.Snapshot = [];
        var result = await harness.Service.RunOnceAsync();

        Assert.Equal(1, result.Finalized);

        var record = await harness.Db.TransactionRecords.SingleAsync(x => x.TransactionId == "T-1001");
        Assert.Equal(TransactionStatus.Finalized, record.Status);
        Assert.Equal(Utc("2026-03-10T15:00:00Z"), record.FinalizedAtUtc);
        Assert.Equal(1, await harness.Db.TransactionAudits.CountAsync(x => x.TransactionId == "T-1001" && x.ChangeType == AuditChangeType.Finalized));
    }

    [Fact]
    public async Task FinalizedRecordDoesNotChangeOnLaterRuns()
    {
        await using var harness = TestHarness.Create(Utc("2026-03-10T15:00:00Z"));

        harness.Db.TransactionRecords.Add(new TransactionRecord
        {
            TransactionId = "T-1001",
            CardLast4 = "1111",
            CardHash = "hash",
            LocationCode = "KC-001",
            ProductName = "Coffee",
            Amount = 4.75m,
            TransactionTimeUtc = Utc("2026-03-08T13:00:00Z"),
            Status = TransactionStatus.Finalized,
            CreatedAtUtc = Utc("2026-03-08T13:00:00Z"),
            UpdatedAtUtc = Utc("2026-03-08T13:00:00Z"),
            FinalizedAtUtc = Utc("2026-03-09T13:00:00Z")
        });
        await harness.Db.SaveChangesAsync();

        harness.Feed.Snapshot =
        [
            CreateSnapshot("T-1001", "2026-03-10T14:00:00Z", productName: "Iced Coffee", amount: 5.00m)
        ];

        var result = await harness.Service.RunOnceAsync();

        Assert.Equal(0, result.Updated);
        Assert.Equal(1, result.Unchanged);

        var record = await harness.Db.TransactionRecords.SingleAsync(x => x.TransactionId == "T-1001");
        Assert.Equal("Coffee", record.ProductName);
        Assert.Equal(4.75m, record.Amount);

        Assert.Equal(0, await harness.Db.TransactionAudits.CountAsync(x => x.TransactionId == "T-1001" && x.ChangeType == AuditChangeType.Update));
    }

    [Fact]
    public async Task ReappearingRevokedTransactionReturnsToActive()
    {
        await using var harness = TestHarness.Create(Utc("2026-03-10T15:00:00Z"));

        harness.Feed.Snapshot = [CreateSnapshot("T-1001", "2026-03-10T14:00:00Z", amount: 4.75m)];
        await harness.Service.RunOnceAsync();

        harness.FakeClock.UtcNow = Utc("2026-03-10T15:15:00Z");
        harness.Feed.Snapshot = [];
        await harness.Service.RunOnceAsync();

        harness.FakeClock.UtcNow = Utc("2026-03-10T15:30:00Z");
        harness.Feed.Snapshot = [CreateSnapshot("T-1001", "2026-03-10T14:00:00Z", amount: 5.00m)];

        var result = await harness.Service.RunOnceAsync();

        Assert.Equal(1, result.Updated);

        var record = await harness.Db.TransactionRecords.SingleAsync(x => x.TransactionId == "T-1001");
        Assert.Equal(TransactionStatus.Active, record.Status);
        Assert.Null(record.RevokedAtUtc);
        Assert.Equal(5.00m, record.Amount);

        Assert.Contains(harness.Db.TransactionAudits, x =>
            x.TransactionId == "T-1001"
            && x.ChangeType == AuditChangeType.Update
            && x.FieldName == nameof(TransactionRecord.Status)
            && x.OldValue == TransactionStatus.Revoked.ToString()
            && x.NewValue == TransactionStatus.Active.ToString());
    }

    [Fact]
    public async Task DuplicateTransactionIdsInSnapshotUseLatestTimestampThenLastOccurrence()
    {
        await using var harness = TestHarness.Create(Utc("2026-03-10T15:00:00Z"));

        harness.Feed.Snapshot =
        [
            CreateSnapshot("T-1001", "2026-03-10T14:00:00Z", productName: "Coffee", amount: 4.00m),
            CreateSnapshot("T-1001", "2026-03-10T14:10:00Z", productName: "Tea", amount: 5.00m),
            CreateSnapshot("T-1001", "2026-03-10T14:10:00Z", productName: "Juice", amount: 6.00m)
        ];

        var result = await harness.Service.RunOnceAsync();

        Assert.Equal(1, result.Inserted);
        Assert.Equal(1, result.SnapshotCount);

        var record = await harness.Db.TransactionRecords.SingleAsync(x => x.TransactionId == "T-1001");
        Assert.Equal("Juice", record.ProductName);
        Assert.Equal(6.00m, record.Amount);
    }

    [Fact]
    public async Task SkipsRowWithMissingTransactionId()
    {
        await using var harness = TestHarness.Create(Utc("2026-03-10T15:00:00Z"));

        harness.Feed.Snapshot =
        [
            new TransactionSnapshotDto
            {
                TransactionId = "",
                CardNumber = "4111111111111111",
                LocationCode = "KC-001",
                ProductName = "Coffee",
                Amount = 4.75m,
                Timestamp = "2026-03-10T14:00:00Z"
            },
            new TransactionSnapshotDto
            {
                TransactionId = "T-1001",
                CardNumber = "4111111111111111",
                LocationCode = "",
                ProductName = "Coffee",
                Amount = 4.75m,
                Timestamp = "2026-03-10T14:00:00Z"
            },
            new TransactionSnapshotDto
            {
                TransactionId = "T-1002",
                CardNumber = "4111111111111111",
                LocationCode = "KC-001",
                ProductName = "Tea",
                Amount = 3.50m,
                Timestamp = "NOT-A-DATE"
            },
            CreateSnapshot("T-1003", "2026-03-10T14:00:00Z")
        ];

        var result = await harness.Service.RunOnceAsync();

        Assert.Equal(3, result.SkippedInvalid);
        Assert.Equal(1, result.Inserted);
        Assert.Equal(1, result.SnapshotCount);
        Assert.Equal(3, result.ValidationMessages.Count);
        Assert.Equal(1, await harness.Db.TransactionRecords.CountAsync());
        Assert.Equal("T-1003", (await harness.Db.TransactionRecords.SingleAsync()).TransactionId);
    }

    [Fact]
    public async Task TransactionAtExactBoundaryBecomesFinalized()
    {
        // A transaction whose TransactionTime == runTime - 24h exactly should
        // be treated as inside the mutable window (>= comparison) and get revoked
        // when missing from the snapshot.
        var runTime = Utc("2026-03-10T15:00:00Z");

        await using var harness = TestHarness.Create(runTime);

        harness.Feed.Snapshot = [CreateSnapshot("T-1001", "2026-03-09T15:00:00Z")];
        await harness.Service.RunOnceAsync();

        harness.FakeClock.UtcNow = Utc("2026-03-10T15:05:00Z");
        harness.Feed.Snapshot = [];

        var result = await harness.Service.RunOnceAsync();

        // T-1001's TransactionTime == the new run's windowStart (15:05 - 24h = 15:05 yesterday)
        // so it has now crossed outside the window and should be finalized, not revoked
        Assert.Equal(1, result.Finalized);
        Assert.Equal(0, result.Revoked);

        var record = await harness.Db.TransactionRecords.SingleAsync(x => x.TransactionId == "T-1001");
        Assert.Equal(TransactionStatus.Finalized, record.Status);
    }

    [Fact]
    public async Task RevokedRecordAgesOutToFinalizedOnNextRun()
    {
        // A record that was revoked at 23h should become Finalized once
        // it crosses the 24h boundary on the next run.
        await using var harness = TestHarness.Create(Utc("2026-03-10T15:00:00Z"));

        // Insert T-1001 with a timestamp just inside the 24h window
        harness.Feed.Snapshot = [CreateSnapshot("T-1001", "2026-03-09T15:30:00Z")];
        await harness.Service.RunOnceAsync();

        // Second run: T-1001 disappears → Revoked (still inside window at this moment)
        harness.FakeClock.UtcNow = Utc("2026-03-10T15:10:00Z");
        harness.Feed.Snapshot = [];
        await harness.Service.RunOnceAsync();

        var afterRevoke = await harness.Db.TransactionRecords.SingleAsync(x => x.TransactionId == "T-1001");
        Assert.Equal(TransactionStatus.Revoked, afterRevoke.Status);

        // Third run: clock advances so T-1001's TransactionTime is now > 24h old → Finalized
        harness.FakeClock.UtcNow = Utc("2026-03-11T16:00:00Z");
        harness.Feed.Snapshot = [];
        var result = await harness.Service.RunOnceAsync();

        Assert.Equal(1, result.Finalized);
        Assert.Equal(0, result.Revoked);

        var record = await harness.Db.TransactionRecords.SingleAsync(x => x.TransactionId == "T-1001");
        Assert.Equal(TransactionStatus.Finalized, record.Status);
        Assert.NotNull(record.FinalizedAtUtc);
    }

    [Fact]
    public async Task EmptySnapshotRevokesAllActiveInWindowRecords()
    {
        await using var harness = TestHarness.Create(Utc("2026-03-10T15:00:00Z"));

        harness.Feed.Snapshot =
        [
            CreateSnapshot("T-1001", "2026-03-10T14:00:00Z"),
            CreateSnapshot("T-1002", "2026-03-10T14:05:00Z"),
            CreateSnapshot("T-1003", "2026-03-10T14:10:00Z")
        ];
        await harness.Service.RunOnceAsync();

        harness.FakeClock.UtcNow = Utc("2026-03-10T15:30:00Z");
        harness.Feed.Snapshot = [];

        var result = await harness.Service.RunOnceAsync();

        Assert.Equal(3, result.Revoked);
        Assert.Equal(0, result.Inserted);
        Assert.Equal(0, result.Updated);

        var statuses = await harness.Db.TransactionRecords.Select(x => x.Status).ToListAsync();
        Assert.All(statuses, s => Assert.Equal(TransactionStatus.Revoked, s));
    }

    [Fact]
    public async Task AllSixTrackedFieldsChangedProducesSixAuditRows()
    {
        await using var harness = TestHarness.Create(Utc("2026-03-10T15:00:00Z"));

        harness.Feed.Snapshot =
        [
            CreateSnapshot("T-1001", "2026-03-10T10:00:00Z",
                locationCode: "NYC-001",
                productName: "Coffee",
                amount: 4.75m,
                cardNumber: "4111111111111111")
        ];
        await harness.Service.RunOnceAsync();

        harness.FakeClock.UtcNow = Utc("2026-03-10T15:05:00Z");
        harness.Feed.Snapshot =
        [
            CreateSnapshot("T-1001", "2026-03-10T11:00:00Z",
                locationCode: "LAX-009",
                productName: "Green Tea",
                amount: 3.25m,
                cardNumber: "5500000000000004")
        ];

        var result = await harness.Service.RunOnceAsync();

        Assert.Equal(1, result.Updated);

        var updateAudits = await harness.Db.TransactionAudits
            .Where(x => x.TransactionId == "T-1001" && x.ChangeType == AuditChangeType.Update)
            .ToListAsync();

        Assert.Equal(6, updateAudits.Count);
        Assert.Contains(updateAudits, x => x.FieldName == nameof(TransactionRecord.CardLast4));
        Assert.Contains(updateAudits, x => x.FieldName == nameof(TransactionRecord.CardHash));
        Assert.Contains(updateAudits, x => x.FieldName == nameof(TransactionRecord.LocationCode));
        Assert.Contains(updateAudits, x => x.FieldName == nameof(TransactionRecord.ProductName));
        Assert.Contains(updateAudits, x => x.FieldName == nameof(TransactionRecord.Amount));
        Assert.Contains(updateAudits, x => x.FieldName == nameof(TransactionRecord.TransactionTimeUtc));
    }

    [Fact]
    public async Task ThrowsWhenCardHashKeyIsNotConfigured()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.MigrateAsync();

        var options = Options.Create(new AppOptions
        {
            Feed = new FeedOptions { CardHashKey = string.Empty }
        });

        var ex = Assert.Throws<InvalidOperationException>(() => new TransactionIngestionService(
            db,
            new FakeTransactionFeedService(),
            new FakeDateTimeProvider(DateTime.UtcNow),
            options,
            NullLogger<TransactionIngestionService>.Instance));
        Assert.Equal("CardHashKey is not configured.", ex.Message);

        await db.DisposeAsync();
        await connection.DisposeAsync();
    }

    private static TransactionSnapshotDto CreateSnapshot(
        string transactionId,
        string timestampUtc,
        string locationCode = "KC-001",
        string productName = "Coffee",
        decimal amount = 4.75m,
        string cardNumber = "4111111111111111")
    {
        return new TransactionSnapshotDto
        {
            TransactionId = transactionId,
            CardNumber = cardNumber,
            LocationCode = locationCode,
            ProductName = productName,
            Amount = amount,
            Timestamp = timestampUtc
        };
    }

    private static DateTime Utc(string value)
    {
        return DateTime.SpecifyKind(DateTime.Parse(value, null, System.Globalization.DateTimeStyles.RoundtripKind), DateTimeKind.Utc);
    }

    private sealed class TestHarness : IAsyncDisposable
    {
        private TestHarness(SqliteConnection connection, AppDbContext db, FakeTransactionFeedService feed, FakeDateTimeProvider fakeClock, TransactionIngestionService service, byte[] cardHashKey)
        {
            Connection = connection;
            Db = db;
            Feed = feed;
            FakeClock = fakeClock;
            Service = service;
            CardHashKey = cardHashKey;
        }

        public SqliteConnection Connection { get; }
        public AppDbContext Db { get; }
        public FakeTransactionFeedService Feed { get; }
        public FakeDateTimeProvider FakeClock { get; }
        public TransactionIngestionService Service { get; }
        public byte[] CardHashKey { get; }

        public static TestHarness Create(DateTime runTimeUtc)
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();

            var dbOptions = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(connection)
                .Options;

            var db = new AppDbContext(dbOptions);
            db.Database.MigrateAsync().GetAwaiter().GetResult();

            var feed = new FakeTransactionFeedService();
            var fakeClock = new FakeDateTimeProvider(runTimeUtc);
            var cardHashKey = new byte[32];
            var appOptions = Options.Create(new AppOptions
            {
                Feed = new FeedOptions
                {
                    CardHashKey = Convert.ToBase64String(cardHashKey)
                }
            });
            var service = new TransactionIngestionService(
                db,
                feed,
                fakeClock,
                appOptions,
                NullLogger<TransactionIngestionService>.Instance);

            return new TestHarness(connection, db, feed, fakeClock, service, cardHashKey);
        }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await Connection.DisposeAsync();
        }
    }

    private sealed class FakeTransactionFeedService : ITransactionFeedService
    {
        public IReadOnlyList<TransactionSnapshotDto> Snapshot { get; set; } = [];

        public Task<IReadOnlyList<TransactionSnapshotDto>> FetchSnapshotAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Snapshot);
        }
    }

    private sealed class FakeDateTimeProvider(DateTime utcNow) : IDateTimeProvider
    {
        public DateTime UtcNow { get; set; } = utcNow;
    }
}
