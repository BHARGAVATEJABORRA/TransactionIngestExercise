namespace TransactionIngest.Entities;

public sealed class IngestionRun
{
    public int Id { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public int SnapshotCount { get; set; }
    public int InsertedCount { get; set; }
    public int UpdatedCount { get; set; }
    public int RevokedCount { get; set; }
    public int FinalizedCount { get; set; }
    public int UnchangedCount { get; set; }
}
