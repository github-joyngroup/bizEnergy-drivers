using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace BizEnergy.Driver.Sdk.Update;

public class UpdateAgent
{
    private readonly string _baseDir;
    private readonly ILogger _logger;
    private readonly HttpClient _httpClient;
    private readonly Action<int> _exitProcess;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    private string MarkerPath => Path.Combine(_baseDir, "update-marker.json");
    private string ResultPath => Path.Combine(_baseDir, "update-result.json");
    private string DefaultBackupPath => Path.Combine(_baseDir, ".update-backup");

    public UpdateAgent(string baseDir, ILogger logger, HttpClient? httpClient = null, Action<int>? exitProcess = null)
    {
        _baseDir = baseDir;
        _logger = logger;
        _httpClient = httpClient ?? new HttpClient();
        _exitProcess = exitProcess ?? (code => Environment.Exit(code));
    }

    public UpdateMarker? DetectPendingUpdate()
    {
        if (!File.Exists(MarkerPath))
            return null;

        try
        {
            var json = File.ReadAllText(MarkerPath);
            return JsonSerializer.Deserialize<UpdateMarker>(json, JsonOptions);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to read update marker at {Path}", MarkerPath);
            return null;
        }
    }

    public UpdateResult? ReadDeferredResult()
    {
        if (!File.Exists(ResultPath))
            return null;

        try
        {
            var json = File.ReadAllText(ResultPath);
            return JsonSerializer.Deserialize<UpdateResult>(json, JsonOptions);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to read update result at {Path}", ResultPath);
            return null;
        }
    }

    public void DeleteDeferredResult()
    {
        if (File.Exists(ResultPath))
            File.Delete(ResultPath);
    }

    public Task ConfirmUpdateSuccessAsync(UpdateMarker marker)
    {
        _logger.LogInformation("Update to {Version} succeeded (deployment {Id})", marker.TargetVersion, marker.DeploymentId);

        WriteResult(new UpdateResult
        {
            DeploymentId = marker.DeploymentId,
            Status = "Succeeded"
        });

        DeleteMarker();
        DeleteBackup(marker.BackupPath);
        return Task.CompletedTask;
    }

    public Task RollbackAsync(UpdateMarker marker)
    {
        if (marker.RollbackAttempt > 0)
        {
            _logger.LogError("Rollback already attempted for deployment {Id} — reporting Failed to prevent loop", marker.DeploymentId);
            WriteResult(new UpdateResult
            {
                DeploymentId = marker.DeploymentId,
                Status = "Failed",
                ErrorMessage = "Rollback already attempted; preventing infinite restart loop"
            });
            DeleteMarker();
            return Task.CompletedTask;
        }

        _logger.LogWarning("Rolling back deployment {Id} — restoring from {Backup}", marker.DeploymentId, marker.BackupPath);

        try
        {
            RestoreBackup(marker.BackupPath);

            // Write marker with incremented attempt so next restart knows rollback happened
            var updatedMarker = marker with { RollbackAttempt = marker.RollbackAttempt + 1 };
            WriteMarker(updatedMarker);

            WriteResult(new UpdateResult
            {
                DeploymentId = marker.DeploymentId,
                Status = "RolledBack",
                ErrorMessage = "InitializeAsync failed after update; restored previous version"
            });

            DeleteMarker();
            DeleteBackup(marker.BackupPath);

            _logger.LogInformation("Rollback complete — exiting for systemd restart");
            _exitProcess(0);
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Rollback failed for deployment {Id}", marker.DeploymentId);
            WriteResult(new UpdateResult
            {
                DeploymentId = marker.DeploymentId,
                Status = "Failed",
                ErrorMessage = $"Rollback failed: {ex.Message}"
            });
            DeleteMarker();
        }

        return Task.CompletedTask;
    }

    public async Task ExecuteUpdateAsync(
        PrepareUpdateParams updateParams,
        string currentVersion,
        string apiKey,
        Action<string>? onStatusChange = null)
    {
        var backupPath = DefaultBackupPath;

        try
        {
            // Phase 1: Download
            onStatusChange?.Invoke("Downloading");
            _logger.LogInformation("Downloading update package from {Url}", updateParams.DownloadUrl);

            var tempZipPath = Path.Combine(_baseDir, $"update-{updateParams.PackageId}.zip");
            await DownloadPackageAsync(updateParams.DownloadUrl, apiKey, tempZipPath);

            // Phase 2: Verify SHA256
            var actualHash = await ComputeSha256Async(tempZipPath);
            if (!string.Equals(actualHash, updateParams.Sha256Hash, StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogError("SHA256 mismatch: expected {Expected}, got {Actual}", updateParams.Sha256Hash, actualHash);
                onStatusChange?.Invoke("Failed");
                WriteResult(new UpdateResult
                {
                    DeploymentId = updateParams.DeploymentId,
                    Status = "Failed",
                    ErrorMessage = $"SHA256 mismatch: expected {updateParams.Sha256Hash}, got {actualHash}"
                });
                CleanupTempFile(tempZipPath);
                return;
            }

            _logger.LogInformation("SHA256 verified: {Hash}", actualHash);

            // Phase 3: Backup current binaries
            onStatusChange?.Invoke("Installing");
            _logger.LogInformation("Backing up current binaries to {Backup}", backupPath);
            CreateBackup(backupPath);

            // Phase 4: Extract new binaries
            _logger.LogInformation("Extracting update package");
            ExtractPackage(tempZipPath, _baseDir);
            CleanupTempFile(tempZipPath);

            // Phase 5: Write marker + exit for restart
            var marker = new UpdateMarker
            {
                DeploymentId = updateParams.DeploymentId,
                PackageId = updateParams.PackageId,
                PreviousVersion = currentVersion,
                TargetVersion = updateParams.TargetVersion,
                BackupPath = backupPath,
                RollbackAttempt = 0,
                InstalledAt = DateTimeOffset.UtcNow
            };
            WriteMarker(marker);

            onStatusChange?.Invoke("Restarting");
            _logger.LogInformation("Update installed — exiting for systemd restart");
            _exitProcess(0);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Update execution failed for deployment {Id}", updateParams.DeploymentId);
            onStatusChange?.Invoke("Failed");
            WriteResult(new UpdateResult
            {
                DeploymentId = updateParams.DeploymentId,
                Status = "Failed",
                ErrorMessage = ex.Message
            });
        }
    }

    private async Task DownloadPackageAsync(string url, string apiKey, string destinationPath)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("X-Api-Key", apiKey);

        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        await using var fileStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
        await response.Content.CopyToAsync(fileStream);
    }

    internal static async Task<string> ComputeSha256Async(string filePath)
    {
        using var sha256 = SHA256.Create();
        await using var stream = File.OpenRead(filePath);
        var hash = await sha256.ComputeHashAsync(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    internal void CreateBackup(string backupPath)
    {
        if (Directory.Exists(backupPath))
            Directory.Delete(backupPath, true);

        Directory.CreateDirectory(backupPath);

        foreach (var file in Directory.GetFiles(_baseDir))
        {
            var fileName = Path.GetFileName(file);
            if (fileName == "update-marker.json" || fileName == "update-result.json" ||
                fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                continue;
            File.Copy(file, Path.Combine(backupPath, fileName), true);
        }

        // Copy subdirectories (except backup dir itself and temp files)
        foreach (var dir in Directory.GetDirectories(_baseDir))
        {
            var dirName = Path.GetFileName(dir);
            if (dirName == ".update-backup" || dirName.StartsWith("update-"))
                continue;
            CopyDirectory(dir, Path.Combine(backupPath, dirName));
        }
    }

    internal void RestoreBackup(string backupPath)
    {
        if (!Directory.Exists(backupPath))
            throw new DirectoryNotFoundException($"Backup directory not found: {backupPath}");

        // Restore files from backup
        foreach (var file in Directory.GetFiles(backupPath))
        {
            var destPath = Path.Combine(_baseDir, Path.GetFileName(file));
            File.Copy(file, destPath, true);
        }

        foreach (var dir in Directory.GetDirectories(backupPath))
        {
            var destPath = Path.Combine(_baseDir, Path.GetFileName(dir));
            if (Directory.Exists(destPath))
                Directory.Delete(destPath, true);
            CopyDirectory(dir, destPath);
        }
    }

    internal void ExtractPackage(string zipPath, string targetDir)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
                continue;

            var destPath = Path.Combine(targetDir, entry.FullName);
            var destDir = Path.GetDirectoryName(destPath)!;
            if (!Directory.Exists(destDir))
                Directory.CreateDirectory(destDir);

            entry.ExtractToFile(destPath, overwrite: true);
        }
    }

    private void WriteMarker(UpdateMarker marker)
    {
        var json = JsonSerializer.Serialize(marker, JsonOptions);
        File.WriteAllText(MarkerPath, json);
    }

    private void DeleteMarker()
    {
        if (File.Exists(MarkerPath))
            File.Delete(MarkerPath);
    }

    private void WriteResult(UpdateResult result)
    {
        var json = JsonSerializer.Serialize(result, JsonOptions);
        File.WriteAllText(ResultPath, json);
    }

    private void DeleteBackup(string backupPath)
    {
        if (Directory.Exists(backupPath))
        {
            try { Directory.Delete(backupPath, true); }
            catch (Exception ex) { _logger.LogWarning(ex, "Failed to clean up backup at {Path}", backupPath); }
        }
    }

    private static void CleanupTempFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* best effort */ }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
        foreach (var dir in Directory.GetDirectories(source))
            CopyDirectory(dir, Path.Combine(destination, Path.GetFileName(dir)));
    }
}
