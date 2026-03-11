namespace TransactionIngest.Models;

public sealed class IngestionResult
{
    public int RunId { get; init; }
    public int SnapshotCount { get; init; }
    public int Inserted { get; init; }
    public int Updated { get; init; }
    public int Revoked { get; init; }
    public int Finalized { get; init; }
    public int Unchanged { get; init; }
    public int SkippedInvalid { get; init; }
    public IReadOnlyList<string> ValidationMessages { get; init; } = Array.Empty<string>();
}
