using TransactionIngest.Enums;

namespace TransactionIngest.Entities;

public sealed class TransactionAudit
{
    public int Id { get; set; }
    public string TransactionId { get; set; } = string.Empty;
    public AuditChangeType ChangeType { get; set; }
    public string? FieldName { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public DateTime DetectedAtUtc { get; set; }
    public int? RunId { get; set; }
}
