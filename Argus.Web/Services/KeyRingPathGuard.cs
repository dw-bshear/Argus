namespace Argus.Web.Services;
public static class KeyRingPathGuard
{
    public static string Validate(string path, string contentRoot)
    {
        var full = ResolveAncestors(path);
        var root = ResolveAncestors(contentRoot);
        if (Inside(full, root)) throw new ArgumentException("The persistent keyring must be outside the app publish directory.");
        for (var parent = new DirectoryInfo(root); parent is not null; parent = parent.Parent)
            if (Directory.Exists(Path.Combine(parent.FullName, ".git")) || File.Exists(Path.Combine(parent.FullName, ".git"))) {
                if (Inside(full, parent.FullName)) throw new ArgumentException("The persistent keyring must be outside the source repository.");
                break;
            }
        return full;
    }
    private static string ResolveAncestors(string path)
    {
        var full = Path.GetFullPath(path);
        var resolved = Path.GetPathRoot(full)!;
        foreach (var segment in full[resolved.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)) {
            resolved = Path.Combine(resolved, segment);
            var directory = new DirectoryInfo(resolved);
            if (directory.LinkTarget is not null) resolved = directory.ResolveLinkTarget(true)?.FullName ?? throw new ArgumentException("The keyring path contains an unresolved link.");
        }
        return resolved;
    }
    private static bool Inside(string candidate, string root)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(candidate.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), comparison) || candidate.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, comparison);
    }
}
