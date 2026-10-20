using System.Text.Json;

namespace Argus.Tests;

public class BrandingTests
{
    private static readonly string WebRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Argus.Web"));

    [Theory]
    [InlineData("_Layout.cshtml")]
    [InlineData("_LoginLayout.cshtml")]
    public void Every_html_shell_includes_versioned_browser_and_touch_icons(string layout)
    {
        var markup = File.ReadAllText(Path.Combine(WebRoot, "Pages", "Shared", layout));
        Assert.Contains("<partial name=\"_BrandIcons\"", markup);
        var icons = File.ReadAllText(Path.Combine(WebRoot, "Pages", "Shared", "_BrandIcons.cshtml"));
        foreach (var path in new[] { "~/favicon.ico", "~/favicon-32x32.png", "~/favicon-16x16.png", "~/images/apple-touch-icon.png", "~/site.webmanifest" })
            Assert.Contains($"href=\"{path}\" asp-append-version=\"true\"", icons);
    }

    [Fact]
    public void Navigation_and_sign_in_use_peacock_art_instead_of_placeholder_mark()
    {
        var layout = File.ReadAllText(Path.Combine(WebRoot, "Pages", "Shared", "_Layout.cshtml"));
        var login = File.ReadAllText(Path.Combine(WebRoot, "Pages", "Login.cshtml"));
        Assert.Contains("~/images/brand/argus-peacock-128.png", layout);
        Assert.DoesNotContain("<span class=\"brand-mark\">A</span>", layout);
        Assert.Contains("~/images/brand/argus-peacock-primary-dark.webp", login);
        Assert.Contains("~/images/brand/argus-peacock-primary-dark.png", login);
        Assert.Contains("alt=\"Argus\"", login);
        Assert.DoesNotContain("<p class=\"eyebrow\">Argus</p>", login);
    }

    [Fact]
    public void Browser_icon_package_has_real_ico_png_and_installable_sizes()
    {
        var root = Path.Combine(WebRoot, "wwwroot");
        Assert.Equal(new byte[] { 0, 0, 1, 0 }, File.ReadAllBytes(Path.Combine(root, "favicon.ico"))[..4]);
        foreach (var path in new[] { "favicon-16x16.png", "favicon-32x32.png", "images/apple-touch-icon.png", "images/brand/argus-peacock-128.png", "images/brand/argus-peacock-192.png", "images/brand/argus-peacock-512.png" })
            Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, File.ReadAllBytes(Path.Combine(root, path))[..8]);
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "site.webmanifest")));
        Assert.Equal("Argus", manifest.RootElement.GetProperty("name").GetString());
        foreach (var icon in manifest.RootElement.GetProperty("icons").EnumerateArray())
            Assert.True(File.Exists(Path.Combine(root, icon.GetProperty("src").GetString()!)));
    }
}
