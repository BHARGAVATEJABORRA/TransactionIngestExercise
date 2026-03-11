using System.Text.Json;
using Microsoft.Extensions.Options;
using TransactionIngest.Models;

namespace TransactionIngest.Services;

public sealed class FileFeedService(
    IOptions<AppOptions> options) : ITransactionFeedService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly AppOptions _options = options.Value;

    public async Task<IReadOnlyList<TransactionSnapshotDto>> FetchSnapshotAsync(CancellationToken cancellationToken = default)
    {
        if (!string.Equals(_options.Feed.Mode, "File", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException($"Feed mode '{_options.Feed.Mode}' is not supported. Use 'File'.");
        }

        var path = ResolveSnapshotPath(_options.Feed.SnapshotFilePath);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Snapshot file not found: {path}");
        }

        await using var stream = File.OpenRead(path);
        var rows = await JsonSerializer.DeserializeAsync<List<TransactionSnapshotDto>>(
            stream,
            SerializerOptions,
            cancellationToken);

        return rows ?? [];
    }

    private static string ResolveSnapshotPath(string configuredPath)
    {
        if (Path.IsPathRooted(configuredPath))
        {
            return configuredPath;
        }

        var fromBaseDirectory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configuredPath));
        if (File.Exists(fromBaseDirectory))
        {
            return fromBaseDirectory;
        }

        var fromCurrentDirectory = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), configuredPath));
        if (File.Exists(fromCurrentDirectory))
        {
            return fromCurrentDirectory;
        }

        return fromBaseDirectory;
    }
}
