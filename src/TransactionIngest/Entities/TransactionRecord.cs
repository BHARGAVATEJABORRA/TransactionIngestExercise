using TransactionIngest.Enums;

namespace TransactionIngest.Entities;

public sealed class TransactionRecord
{
    public int Id { get; set; }
    public string TransactionId { get; set; } = string.Empty;
    public string? CardLast4 { get; set; }
    public string? CardHash { get; set; }
    public string LocationCode { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTime TransactionTimeUtc { get; set; }
    public TransactionStatus Status { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
    public DateTime? FinalizedAtUtc { get; set; }
}
