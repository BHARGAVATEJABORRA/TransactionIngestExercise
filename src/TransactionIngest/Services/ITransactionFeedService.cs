using TransactionIngest.Models;

namespace TransactionIngest.Services;

public interface ITransactionFeedService
{
    Task<IReadOnlyList<TransactionSnapshotDto>> FetchSnapshotAsync(CancellationToken cancellationToken = default);
}
