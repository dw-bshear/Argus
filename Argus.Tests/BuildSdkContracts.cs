namespace Argus.Tests;

public class BuildSdkContracts
{
    [Fact]
    public void Ci_installs_the_repository_pinned_sdk()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../"));
        var workflow = File.ReadAllText(Path.Combine(root, ".github/workflows/dotnet.yml"));
        Assert.Contains("global-json-file: global.json", workflow);
        Assert.DoesNotContain("dotnet-version: 9.0.x", workflow);
    }
}
