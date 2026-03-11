namespace TransactionIngest.Models;

public sealed class AppOptions
{
    public FeedOptions Feed { get; set; } = new();
}

public sealed class FeedOptions
{
    public string Mode { get; set; } = "File";
    public string ApiUrl { get; set; } = string.Empty;
    public string SnapshotFilePath { get; set; } = "MockData/transactions-snapshot.json";
    public string CardHashKey { get; set; } = string.Empty;
}
