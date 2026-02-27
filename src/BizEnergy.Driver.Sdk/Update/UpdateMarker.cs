namespace BizEnergy.Driver.Sdk.Update;

public sealed record UpdateMarker
{
    public string DeploymentId { get; init; } = "";
    public string PackageId { get; init; } = "";
    public string PreviousVersion { get; init; } = "";
    public string TargetVersion { get; init; } = "";
    public string BackupPath { get; init; } = "";
    public int RollbackAttempt { get; init; }
    public DateTimeOffset InstalledAt { get; init; }
}

public sealed record UpdateResult
{
    public string DeploymentId { get; init; } = "";
    public string Status { get; init; } = "";
    public string? ErrorMessage { get; init; }
    public DateTimeOffset CompletedAt { get; init; } = DateTimeOffset.UtcNow;
}
