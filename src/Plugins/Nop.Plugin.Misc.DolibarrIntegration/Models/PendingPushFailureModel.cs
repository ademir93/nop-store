namespace Nop.Plugin.Misc.DolibarrIntegration.Models;

/// <summary>
/// Represents a single row parked as failed, for display on the admin configuration screen
/// </summary>
public record PendingPushFailureModel
{
    public int OrderId { get; set; }

    public int ProductId { get; set; }

    public int AttemptCount { get; set; }

    public string LastAttemptOn { get; set; }

    public string LastError { get; set; }
}
