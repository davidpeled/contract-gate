using System.Diagnostics;
using System.Text.RegularExpressions;

namespace ContractGate.Infrastructure.Files;

/// <summary>Read-only view over files: the working tree or a git revision.</summary>
public interface IFileTree
{
    string Label { get; }
    Task<string?> ReadAsync(string path, CancellationToken ct = default);
    Task<IReadOnlyList<string>> ListAsync(string directory, CancellationToken ct = default);
}

public sealed class LocalFileTree(string? root = null) : IFileTree
{
    private readonly string _root = Path.GetFullPath(root ?? Directory.GetCurrentDirectory());
    public string Label => "working tree";

    public async Task<string?> ReadAsync(string path, CancellationToken ct = default)
    {
        var full = Path.Combine(_root, path);
        return File.Exists(full) ? await File.ReadAllTextAsync(full, ct).ConfigureAwait(false) : null;
    }

    public Task<IReadOnlyList<string>> ListAsync(string directory, CancellationToken ct = default)
    {
        var full = Path.Combine(_root, directory);
        IReadOnlyList<string> files = Directory.Exists(full)
            ? Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(_root, f).Replace('\\', '/'))
                .OrderBy(f => f, StringComparer.Ordinal).ToList()
            : [];
        return Task.FromResult(files);
    }
}

/// <summary>Reads files at a git revision such as origin/main, without a checkout.</summary>
public sealed class GitFileTree(string gitRef, string? workingDirectory = null) : IFileTree
{
    public string Ref { get; } = gitRef;
    public string Label => $"git {Ref}";

    private async Task<string?> GitAsync(CancellationToken ct, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = workingDirectory ?? Directory.GetCurrentDirectory() };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var stdout = await p.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
        await p.WaitForExitAsync(ct).ConfigureAwait(false);
        return p.ExitCode == 0 ? stdout : null;
    }

    private static string GitPath(string p)
    {
        var t = p.Replace('\\', '/');
        return t.StartsWith("./", StringComparison.Ordinal) ? t[2..] : t;
    }

    public Task<string?> ReadAsync(string path, CancellationToken ct = default) => GitAsync(ct, "show", $"{Ref}:{GitPath(path)}");

    public async Task<IReadOnlyList<string>> ListAsync(string directory, CancellationToken ct = default)
    {
        var output = await GitAsync(ct, "ls-tree", "-r", "--name-only", Ref, "--", GitPath(directory)).ConfigureAwait(false);
        return (output ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries).OrderBy(f => f, StringComparer.Ordinal).ToList();
    }
}

public static partial class Locations
{
    /// <summary>"git:&lt;ref&gt;:&lt;path&gt;" reads from a git revision; anything else is a local path.</summary>
    public static (IFileTree Tree, string Path) Resolve(string location, string? cwd = null)
    {
        var m = GitLocation().Match(location);
        return m.Success ? (new GitFileTree(m.Groups[1].Value, cwd), m.Groups[2].Value) : (new LocalFileTree(cwd), location);
    }

    [GeneratedRegex("^git:([^:]+):(.*)$")]
    private static partial Regex GitLocation();
}
