using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TransactionIngest.Data;
using TransactionIngest.Entities;
using TransactionIngest.Enums;
using TransactionIngest.Models;
using TransactionIngest.Utilities;

namespace TransactionIngest.Services;

public sealed class TransactionIngestionService(
    AppDbContext dbContext,
    ITransactionFeedService feedService,
    IDateTimeProvider dateTimeProvider,
    IOptions<AppOptions> options,
    ILogger<TransactionIngestionService> logger)
{
    private readonly AppDbContext _dbContext = dbContext;
    private readonly ITransactionFeedService _feedService = feedService;
    private readonly IDateTimeProvider _dateTimeProvider = dateTimeProvider;
    private readonly byte[] _cardHashKey = GetCardHashKey(options.Value.Feed.CardHashKey);
    private readonly ILogger<TransactionIngestionService> _logger = logger;

    public async Task<IngestionResult> RunOnceAsync(CancellationToken cancellationToken = default)
    {
        var runTimestampUtc = EnsureUtc(_dateTimeProvider.UtcNow);
        var mutableWindowStartUtc = runTimestampUtc.AddHours(-24);

        _logger.LogInformation("Ingestion run started at {RunTimestampUtc}", runTimestampUtc);

        await using var dbTransaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            var run = new IngestionRun
            {
                StartedAtUtc = runTimestampUtc
            };

            _dbContext.IngestionRuns.Add(run);
            await _dbContext.SaveChangesAsync(cancellationToken);

            var snapshot = await _feedService.FetchSnapshotAsync(cancellationToken);
            var normalizationResult = NormalizeAndDeduplicate(snapshot);
            var normalizedSnapshot = normalizationResult.Rows;
            var snapshotIds = normalizedSnapshot.Select(x => x.TransactionId).ToHashSet(StringComparer.Ordinal);

            foreach (var validationMessage in normalizationResult.ValidationMessages)
            {
                _logger.LogInformation("{ValidationMessage}", validationMessage);
            }

            var existingByTransactionId = await _dbContext.TransactionRecords
                .Where(x => snapshotIds.Contains(x.TransactionId))
                .ToDictionaryAsync(x => x.TransactionId, cancellationToken);

            var insertedCount = 0;
            var updatedCount = 0;
            var revokedCount = 0;
            var finalizedCount = 0;
            var unchangedCount = 0;

            var audits = new List<TransactionAudit>();

            foreach (var incoming in normalizedSnapshot)
            {
                if (!existingByTransactionId.TryGetValue(incoming.TransactionId, out var existing))
                {
                    var record = new TransactionRecord
                    {
                        TransactionId = incoming.TransactionId,
                        CardLast4 = incoming.CardLast4,
                        CardHash = incoming.CardHash,
                        LocationCode = incoming.LocationCode,
                        ProductName = incoming.ProductName,
                        Amount = incoming.Amount,
                        TransactionTimeUtc = incoming.TransactionTimeUtc,
                        Status = TransactionStatus.Active,
                        CreatedAtUtc = runTimestampUtc,
                        UpdatedAtUtc = runTimestampUtc
                    };

                    _dbContext.TransactionRecords.Add(record);
                    audits.Add(new TransactionAudit
                    {
                        TransactionId = incoming.TransactionId,
                        ChangeType = AuditChangeType.Insert,
                        DetectedAtUtc = runTimestampUtc,
                        RunId = run.Id
                    });

                    insertedCount++;
                    continue;
                }

                if (existing.Status == TransactionStatus.Finalized)
                {
                    unchangedCount++;
                    continue;
                }

                var changed = false;

                if (!string.Equals(existing.CardLast4, incoming.CardLast4, StringComparison.Ordinal))
                {
                    audits.Add(CreateUpdateAudit(
                        existing.TransactionId,
                        nameof(TransactionRecord.CardLast4),
                        existing.CardLast4,
                        incoming.CardLast4,
                        run.Id,
                        runTimestampUtc));

                    existing.CardLast4 = incoming.CardLast4;
                    changed = true;
                }

                if (!string.Equals(existing.CardHash, incoming.CardHash, StringComparison.Ordinal))
                {
                    audits.Add(CreateUpdateAudit(
                        existing.TransactionId,
                        nameof(TransactionRecord.CardHash),
                        existing.CardHash,
                        incoming.CardHash,
                        run.Id,
                        runTimestampUtc));

                    existing.CardHash = incoming.CardHash;
                    changed = true;
                }

                if (!string.Equals(existing.LocationCode, incoming.LocationCode, StringComparison.Ordinal))
                {
                    audits.Add(CreateUpdateAudit(
                        existing.TransactionId,
                        nameof(TransactionRecord.LocationCode),
                        existing.LocationCode,
                        incoming.LocationCode,
                        run.Id,
                        runTimestampUtc));

                    existing.LocationCode = incoming.LocationCode;
                    changed = true;
                }

                if (!string.Equals(existing.ProductName, incoming.ProductName, StringComparison.Ordinal))
                {
                    audits.Add(CreateUpdateAudit(
                        existing.TransactionId,
                        nameof(TransactionRecord.ProductName),
                        existing.ProductName,
                        incoming.ProductName,
                        run.Id,
                        runTimestampUtc));

                    existing.ProductName = incoming.ProductName;
                    changed = true;
                }

                if (existing.Amount != incoming.Amount)
                {
                    audits.Add(CreateUpdateAudit(
                        existing.TransactionId,
                        nameof(TransactionRecord.Amount),
                        existing.Amount,
                        incoming.Amount,
                        run.Id,
                        runTimestampUtc));

                    existing.Amount = incoming.Amount;
                    changed = true;
                }

                if (existing.TransactionTimeUtc != incoming.TransactionTimeUtc)
                {
                    audits.Add(CreateUpdateAudit(
                        existing.TransactionId,
                        nameof(TransactionRecord.TransactionTimeUtc),
                        existing.TransactionTimeUtc,
                        incoming.TransactionTimeUtc,
                        run.Id,
                        runTimestampUtc));

                    existing.TransactionTimeUtc = incoming.TransactionTimeUtc;
                    changed = true;
                }

                if (existing.Status == TransactionStatus.Revoked)
                {
                    audits.Add(CreateUpdateAudit(
                        existing.TransactionId,
                        nameof(TransactionRecord.Status),
                        TransactionStatus.Revoked,
                        TransactionStatus.Active,
                        run.Id,
                        runTimestampUtc));

                    existing.Status = TransactionStatus.Active;
                    existing.RevokedAtUtc = null;
                    changed = true;
                }

                if (changed)
                {
                    existing.UpdatedAtUtc = runTimestampUtc;
                    updatedCount++;
                }
                else
                {
                    unchangedCount++;
                }
            }

            var toRevoke = await _dbContext.TransactionRecords
                .Where(x => x.Status == TransactionStatus.Active)
                .Where(x => x.TransactionTimeUtc >= mutableWindowStartUtc)
                .Where(x => !snapshotIds.Contains(x.TransactionId))
                .ToListAsync(cancellationToken);

            foreach (var transaction in toRevoke)
            {
                transaction.Status = TransactionStatus.Revoked;
                transaction.RevokedAtUtc = runTimestampUtc;
                transaction.UpdatedAtUtc = runTimestampUtc;

                audits.Add(new TransactionAudit
                {
                    TransactionId = transaction.TransactionId,
                    ChangeType = AuditChangeType.Revoked,
                    FieldName = nameof(TransactionRecord.Status),
                    OldValue = TransactionStatus.Active.ToString(),
                    NewValue = TransactionStatus.Revoked.ToString(),
                    DetectedAtUtc = runTimestampUtc,
                    RunId = run.Id
                });

                revokedCount++;
            }

            var toFinalize = await _dbContext.TransactionRecords
                .Where(x => x.Status != TransactionStatus.Finalized)
                .Where(x => x.TransactionTimeUtc < mutableWindowStartUtc)
                .ToListAsync(cancellationToken);

            foreach (var transaction in toFinalize)
            {
                var previousStatus = transaction.Status;
                transaction.Status = TransactionStatus.Finalized;
                transaction.FinalizedAtUtc = runTimestampUtc;
                transaction.UpdatedAtUtc = runTimestampUtc;

                audits.Add(new TransactionAudit
                {
                    TransactionId = transaction.TransactionId,
                    ChangeType = AuditChangeType.Finalized,
                    FieldName = nameof(TransactionRecord.Status),
                    OldValue = previousStatus.ToString(),
                    NewValue = TransactionStatus.Finalized.ToString(),
                    DetectedAtUtc = runTimestampUtc,
                    RunId = run.Id
                });

                finalizedCount++;
            }

            if (audits.Count > 0)
            {
                _dbContext.TransactionAudits.AddRange(audits);
            }

            run.SnapshotCount = normalizedSnapshot.Count;
            run.InsertedCount = insertedCount;
            run.UpdatedCount = updatedCount;
            run.RevokedCount = revokedCount;
            run.FinalizedCount = finalizedCount;
            run.UnchangedCount = unchangedCount;
            run.CompletedAtUtc = EnsureUtc(_dateTimeProvider.UtcNow);

            await _dbContext.SaveChangesAsync(cancellationToken);
            await dbTransaction.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Ingestion run completed. Inserted: {Inserted}, Updated: {Updated}, Revoked: {Revoked}, Finalized: {Finalized}, Unchanged: {Unchanged}, SkippedInvalid: {SkippedInvalid}",
                insertedCount,
                updatedCount,
                revokedCount,
                finalizedCount,
                unchangedCount,
                normalizationResult.SkippedInvalid);

            return new IngestionResult
            {
                RunId = run.Id,
                SnapshotCount = normalizedSnapshot.Count,
                Inserted = insertedCount,
                Updated = updatedCount,
                Revoked = revokedCount,
                Finalized = finalizedCount,
                Unchanged = unchangedCount,
                SkippedInvalid = normalizationResult.SkippedInvalid,
                ValidationMessages = normalizationResult.ValidationMessages
            };
        }
        catch
        {
            await dbTransaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private NormalizationResult NormalizeAndDeduplicate(IReadOnlyList<TransactionSnapshotDto> snapshot)
    {
        var deduplicated = new Dictionary<string, NormalizedSnapshotRow>(StringComparer.Ordinal);
        var validationMessages = new List<string>();
        var skippedInvalid = 0;

        for (var i = 0; i < snapshot.Count; i++)
        {
            var row = snapshot[i];

            if (row is null)
            {
                skippedInvalid++;
                continue;
            }

            if (string.IsNullOrWhiteSpace(row.TransactionId))
            {
                skippedInvalid++;
                validationMessages.Add($"Skipped row at index {i}: missing transactionId.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(row.LocationCode))
            {
                skippedInvalid++;
                validationMessages.Add($"Skipped transaction '{row.TransactionId}': missing locationCode.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(row.ProductName))
            {
                skippedInvalid++;
                validationMessages.Add($"Skipped transaction '{row.TransactionId}': missing productName.");
                continue;
            }

            if (row.Amount <= 0)
            {
                skippedInvalid++;
                validationMessages.Add($"Skipped transaction '{row.TransactionId}': invalid amount '{row.Amount}'.");
                continue;
            }

            if (!TryParseUtc(row.Timestamp, out var timestampUtc))
            {
                skippedInvalid++;
                validationMessages.Add($"Skipped transaction '{row.TransactionId}': invalid timestamp '{row.Timestamp}'.");
                continue;
            }

            var normalized = new NormalizedSnapshotRow(
                TransactionId: row.TransactionId.Trim(),
                CardLast4: CardDataHelper.GetLast4(row.CardNumber),
                CardHash: CardDataHelper.ComputeHmacSha256(row.CardNumber, _cardHashKey),
                LocationCode: row.LocationCode.Trim(),
                ProductName: row.ProductName.Trim(),
                Amount: row.Amount,
                TransactionTimeUtc: timestampUtc,
                SourceIndex: i);

            if (!deduplicated.TryGetValue(normalized.TransactionId, out var existing))
            {
                deduplicated[normalized.TransactionId] = normalized;
                continue;
            }

            var replace = normalized.TransactionTimeUtc > existing.TransactionTimeUtc
                || (normalized.TransactionTimeUtc == existing.TransactionTimeUtc && normalized.SourceIndex > existing.SourceIndex);

            if (replace)
            {
                deduplicated[normalized.TransactionId] = normalized;
            }

            validationMessages.Add(
                $"Duplicate transactionId '{normalized.TransactionId}' detected. Kept {(replace ? "later" : "earlier")} candidate per deduplication rule.");
        }

        var orderedRows = deduplicated.Values
            .OrderBy(x => x.SourceIndex)
            .ToList();

        return new NormalizationResult(orderedRows, skippedInvalid, validationMessages);
    }

    private static TransactionAudit CreateUpdateAudit(
        string transactionId,
        string fieldName,
        object? oldValue,
        object? newValue,
        int runId,
        DateTime detectedAtUtc)
    {
        return new TransactionAudit
        {
            TransactionId = transactionId,
            ChangeType = AuditChangeType.Update,
            FieldName = fieldName,
            OldValue = FormatAuditValue(oldValue),
            NewValue = FormatAuditValue(newValue),
            DetectedAtUtc = detectedAtUtc,
            RunId = runId
        };
    }

    private static bool TryParseUtc(string? input, out DateTime utcTimestamp)
    {
        if (!DateTimeOffset.TryParse(
                input,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            utcTimestamp = default;
            return false;
        }

        utcTimestamp = parsed.UtcDateTime;
        return true;
    }

    private static DateTime EnsureUtc(DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
    }

    private static byte[] GetCardHashKey(string? configuredKey)
    {
        if (string.IsNullOrWhiteSpace(configuredKey))
        {
            throw new InvalidOperationException("CardHashKey is not configured.");
        }

        return Convert.FromBase64String(configuredKey);
    }

    private static string? FormatAuditValue(object? value)
    {
        return value switch
        {
            null => null,
            DateTime dateTime => EnsureUtc(dateTime).ToString("O", CultureInfo.InvariantCulture),
            decimal number => number.ToString(CultureInfo.InvariantCulture),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture)
        };
    }

    private sealed record NormalizedSnapshotRow(
        string TransactionId,
        string? CardLast4,
        string? CardHash,
        string LocationCode,
        string ProductName,
        decimal Amount,
        DateTime TransactionTimeUtc,
        int SourceIndex);

    private sealed record NormalizationResult(
        IReadOnlyList<NormalizedSnapshotRow> Rows,
        int SkippedInvalid,
        IReadOnlyList<string> ValidationMessages);
}
