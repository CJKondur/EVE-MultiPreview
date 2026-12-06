using System.IO;

namespace EveMultiPreview.Tests;

/// <summary>Locates files in the source tree, so tests can read XAML, string
/// catalogs and spec data without copying them into the output folder.</summary>
public static class RepoPaths
{
    public static string Root { get; } = FindRoot();

    public static string File(params string[] parts) =>
        Path.Combine(new[] { Root }.Concat(parts).ToArray());

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(Path.Combine(dir.FullName, "EveMultiPreview.csproj")))
            dir = dir.Parent;
        return dir?.FullName
            ?? throw new InvalidOperationException("Repo root (EveMultiPreview.csproj) not found above " + AppContext.BaseDirectory);
    }
}
