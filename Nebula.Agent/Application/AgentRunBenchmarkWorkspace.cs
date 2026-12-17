using System.Text;

using Nebula.Core.Learning;
using Nebula.Core.Safety;

namespace Nebula.Agent.Application;

/// <summary>
/// Materializes benchmark fixtures in a fresh temporary directory. It does not
/// start a process or an agent run. Dispose the returned workspace to remove it.
/// </summary>
public static class AgentRunBenchmarkWorkspace
{
    private const int MaximumFixtureFiles = 32;
    private const int MaximumFixtureBytes = 512 * 1024;

    public static async Task<TemporaryBenchmarkWorkspace> CreateAsync(
        string temporaryRoot,
        IReadOnlyList<AgentRunBenchmarkFixture> fixtures,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fixtures);
        if (string.IsNullOrWhiteSpace(temporaryRoot) || !Directory.Exists(temporaryRoot))
        {
            throw new ArgumentException("Temporary root must be an existing directory.", nameof(temporaryRoot));
        }

        if (fixtures.Count is 0 or > MaximumFixtureFiles)
        {
            throw new ArgumentException($"Fixture count must be between 1 and {MaximumFixtureFiles}.", nameof(fixtures));
        }

        var root = Path.GetFullPath(temporaryRoot);
        var workspacePath = Path.Combine(root, $"nebula-benchmark-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workspacePath);
        var workspace = new TemporaryBenchmarkWorkspace(
            workspacePath,
            root,
            PathContainment.GetRealPath(workspacePath));
        try
        {
            var paths = new HashSet<string>(OperatingSystem.IsWindows()
                ? StringComparer.OrdinalIgnoreCase
                : StringComparer.Ordinal);
            var totalBytes = 0;
            foreach (var fixture in fixtures)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ArgumentNullException.ThrowIfNull(fixture);
                if (!IsSafeRelativePath(fixture.RelativePath))
                {
                    throw new ArgumentException("Fixture paths must be relative and stay inside the temporary workspace.", nameof(fixtures));
                }

                var relativePath = fixture.RelativePath
                    .Replace('/', Path.DirectorySeparatorChar)
                    .Replace('\\', Path.DirectorySeparatorChar);
                var destination = Path.GetFullPath(relativePath, workspacePath);
                if (!PathContainment.IsUnder(destination, workspacePath))
                {
                    throw new ArgumentException("Fixture path escapes the temporary workspace.", nameof(fixtures));
                }

                var normalizedPath = Path.GetRelativePath(workspacePath, destination);
                if (!paths.Add(normalizedPath))
                {
                    throw new ArgumentException($"Duplicate fixture path: {fixture.RelativePath}.", nameof(fixtures));
                }

                if (fixture.Content is null)
                {
                    throw new ArgumentException("Fixture content cannot be null.", nameof(fixtures));
                }

                var content = Encoding.UTF8.GetBytes(fixture.Content);
                totalBytes = checked(totalBytes + content.Length);
                if (totalBytes > MaximumFixtureBytes)
                {
                    throw new ArgumentException("Fixture contents exceed the 512 KiB limit.", nameof(fixtures));
                }

                var parent = Path.GetDirectoryName(destination)!;
                Directory.CreateDirectory(parent);
                if (!PathContainment.IsUnder(destination, workspacePath))
                {
                    throw new InvalidOperationException("Fixture destination resolves outside the temporary workspace.");
                }

                await using var stream = new FileStream(
                    destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    4096, FileOptions.Asynchronous | FileOptions.WriteThrough);
                await stream.WriteAsync(content, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            return workspace;
        }
        catch
        {
            await workspace.DisposeAsync();
            throw;
        }
    }

    private static bool IsSafeRelativePath(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        !Path.IsPathRooted(path) &&
        path[0] != '/' &&
        path[0] != '\\' &&
        !(path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':') &&
        !path.Split('/', '\\').Any(segment => segment == "..");
}

public sealed class TemporaryBenchmarkWorkspace(
    string path,
    string temporaryRoot,
    string expectedRealPath) : IAsyncDisposable
{
    public string RootPath { get; } = path;

    public ValueTask DisposeAsync()
    {
        if (!Directory.Exists(RootPath))
        {
            return ValueTask.CompletedTask;
        }

        if (!PathContainment.IsUnder(expectedRealPath, temporaryRoot) ||
            !string.Equals(PathContainment.GetRealPath(RootPath), expectedRealPath,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ||
            string.Equals(PathContainment.GetRealPath(RootPath), PathContainment.GetRealPath(temporaryRoot),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Temporary benchmark workspace no longer resolves to its isolated child path.");
        }

        Directory.Delete(RootPath, recursive: true);
        return ValueTask.CompletedTask;
    }
}
