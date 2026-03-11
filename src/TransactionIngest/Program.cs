using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TransactionIngest.Data;
using TransactionIngest.Models;
using TransactionIngest.Services;
using TransactionIngest.Utilities;

var appSettingsFile = new[]
    {
        Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json"),
        Path.Combine(Directory.GetCurrentDirectory(), "src", "TransactionIngest", "appsettings.json"),
        Path.Combine(AppContext.BaseDirectory, "appsettings.json")
    }
    .FirstOrDefault(File.Exists)
    ?? throw new FileNotFoundException("Could not locate appsettings.json.");

var appSettingsDirectory = Path.GetDirectoryName(appSettingsFile)!;
Directory.SetCurrentDirectory(appSettingsDirectory);

var builder = Host.CreateApplicationBuilder(args);

builder.Configuration.Sources.Clear();
builder.Configuration
    .SetBasePath(appSettingsDirectory)
    .AddJsonFile(Path.GetFileName(appSettingsFile), optional: false, reloadOnChange: false)
    .AddEnvironmentVariables();

builder.Services.Configure<AppOptions>(builder.Configuration);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Missing configuration value: ConnectionStrings:DefaultConnection");

builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
builder.Services.AddSingleton<IDateTimeProvider, DateTimeProvider>();
builder.Services.AddScoped<ITransactionFeedService, FileFeedService>();
builder.Services.AddScoped<TransactionIngestionService>();

using var host = builder.Build();
using var scope = host.Services.CreateScope();
using var cancellationTokenSource = new CancellationTokenSource();

Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellationTokenSource.Cancel();
};

var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
await dbContext.Database.MigrateAsync(cancellationTokenSource.Token);

var ingestionService = scope.ServiceProvider.GetRequiredService<TransactionIngestionService>();
var result = await ingestionService.RunOnceAsync(cancellationTokenSource.Token);

Console.WriteLine("Ingestion run completed.");
Console.WriteLine($"RunId: {result.RunId}");
Console.WriteLine($"Snapshot Count: {result.SnapshotCount}");
Console.WriteLine($"Inserted: {result.Inserted}");
Console.WriteLine($"Updated: {result.Updated}");
Console.WriteLine($"Revoked: {result.Revoked}");
Console.WriteLine($"Finalized: {result.Finalized}");
Console.WriteLine($"Unchanged: {result.Unchanged}");
Console.WriteLine($"Skipped Invalid: {result.SkippedInvalid}");

if (result.ValidationMessages.Count > 0)
{
    Console.WriteLine("Validation notes:");
    foreach (var message in result.ValidationMessages)
    {
        Console.WriteLine($"- {message}");
    }
}
