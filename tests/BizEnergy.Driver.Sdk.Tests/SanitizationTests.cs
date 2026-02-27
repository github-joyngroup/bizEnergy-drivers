namespace BizEnergy.Driver.Sdk.Tests;

/// <summary>
/// Tests that verify the codebase doesn't contain prohibited content.
/// These tests scan source files for patterns that should never appear in the public repo.
/// </summary>
public class SanitizationTests
{
    private static readonly string RepoRoot = FindRepoRoot();

    private static string FindRepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "BizEnergy.Drivers.sln")))
            dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException("Could not find repo root");
    }

    private static IEnumerable<string> GetSourceFiles()
    {
        var extensions = new[] { ".cs", ".csproj", ".json", ".yml", ".yaml", ".md", ".sh", ".ps1", ".xml", ".props" };
        return Directory.EnumerateFiles(RepoRoot, "*.*", SearchOption.AllDirectories)
            .Where(f => extensions.Any(ext => f.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar))
            .Where(f => !Path.GetFileName(f).StartsWith("sanitize-check"))
            .Where(f => !Path.GetFileName(f).Equals("SanitizationTests.cs", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void NoHardcodedApiKeys()
    {
        AssertNoPattern(@"sk-[a-zA-Z0-9]{20,}", "API key pattern detected");
    }

    [Fact]
    public void NoEoChargerAddresses()
    {
        AssertNoPattern(@"EC99F467|EC99FBB6|EC9A0DDB|126BF82F|126BC2A1", "EO charger address detected");
    }

    [Fact]
    public void NoEoProtocolClasses()
    {
        AssertNoPattern(@"EoProtocol|EoPacket|EoStatusDecoder|EoHub|EoDriver", "EO protocol class reference detected");
    }

    [Fact]
    public void NoEoRegisterAddresses()
    {
        AssertNoPattern(@"0x810F|0x8101|DEADDEAD", "EO register address or magic value detected");
    }

    [Fact]
    public void NoInternalCompanyUrls()
    {
        AssertNoPattern(@"infosistema\.com|joyngroup", "Internal company URL detected");
    }

    [Fact]
    public void NoConnectionStrings()
    {
        AssertNoPattern(@"Host=.*Password=", "Connection string detected");
    }

    [Fact]
    public void NoPrivateKeys()
    {
        AssertNoPattern(@"BEGIN (RSA |EC )?PRIVATE KEY", "Private key content detected");
    }

    [Fact]
    public void NoWindowsUserPaths()
    {
        var pattern = @"C:\\Users\\[a-zA-Z]";
        foreach (var file in GetSourceFiles())
        {
            var content = File.ReadAllText(file);
            var matches = System.Text.RegularExpressions.Regex.Matches(content, pattern);
            Assert.True(matches.Count == 0,
                $"Windows user path found in {Path.GetRelativePath(RepoRoot, file)}");
        }
    }

    private void AssertNoPattern(string pattern, string message)
    {
        foreach (var file in GetSourceFiles())
        {
            var content = File.ReadAllText(file);
            var matches = System.Text.RegularExpressions.Regex.Matches(content, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            Assert.True(matches.Count == 0,
                $"{message} in {Path.GetRelativePath(RepoRoot, file)}: {(matches.Count > 0 ? matches[0].Value : "")}");
        }
    }
}
