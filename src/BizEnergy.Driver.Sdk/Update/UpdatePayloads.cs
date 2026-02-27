namespace BizEnergy.Driver.Sdk.Update;

public sealed record PrepareUpdateParams
{
    public string DeploymentId { get; init; } = "";
    public string PackageId { get; init; } = "";
    public string TargetVersion { get; init; } = "";
    public string DownloadUrl { get; init; } = "";
    public string Sha256Hash { get; init; } = "";
    public long FileSizeBytes { get; init; }
}

public sealed record UpdateStatusReport
{
    public string DeploymentId { get; init; } = "";
    public string Status { get; init; } = "";
    public string? ErrorMessage { get; init; }
}
