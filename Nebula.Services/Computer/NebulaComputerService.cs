using System.Security.Cryptography;
using System.Text;

using Nebula.Core.Computer;
using Nebula.Core.Safety;

namespace Nebula.Services.Computer;

/// <summary>
/// Creates and validates the per-user virtual computer. The computer always has
/// its own home/projects/temp/config folders under a bounded root; host folders
/// are only exposed through explicit, profile-driven mounts.
/// </summary>
public sealed class NebulaComputerService(
    NebulaComputerOptions options,
    TimeProvider? timeProvider = null) : INebulaComputerService
{
    private static readonly string[] ReservedUserNames = [".", ".."];

    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly string rootPath = ValidateRoot(options.ResolveRootPath());

    public Task<NebulaComputer> GetOrCreateAsync(
        string userId,
        string? hostWorkspaceRoot = null,
        NebulaComputerProfile? profile = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var effectiveProfile = profile ?? options.DefaultProfile;
        var normalizedUser = NormalizeUserId(userId);
        var userRoot = Path.Combine(rootPath, $"user-{StableHash(normalizedUser, 16)}");

        var homeRoot = Path.Combine(userRoot, "home");
        var projectsRoot = Path.Combine(homeRoot, "projects");
        var tempRoot = Path.Combine(userRoot, "tmp");
        var configRoot = Path.Combine(userRoot, "config");

        Directory.CreateDirectory(homeRoot);
        Directory.CreateDirectory(projectsRoot);
        Directory.CreateDirectory(tempRoot);
        Directory.CreateDirectory(configRoot);

        EnsureContained(homeRoot);
        EnsureContained(projectsRoot);
        EnsureContained(tempRoot);
        EnsureContained(configRoot);

        var capabilities = NebulaComputerCapabilities.For(effectiveProfile);
        var mounts = new List<NebulaComputerMount>
        {
            new(homeRoot, "/home/nebula", ReadOnly: false)
        };

        string? mountedWorkspace = null;
        if (!string.IsNullOrWhiteSpace(hostWorkspaceRoot)
            && effectiveProfile != NebulaComputerProfile.IsolatedLab
            && capabilities.CanReadHostWorkspace)
        {
            var workspace = Path.GetFullPath(hostWorkspaceRoot);
            if (Directory.Exists(workspace))
            {
                mountedWorkspace = workspace;
                mounts.Add(new NebulaComputerMount(
                    workspace,
                    "/workspace",
                    ReadOnly: !capabilities.CanWriteHostWorkspace));
            }
            else if (!options.AllowExternalWorkspaceMounts)
            {
                throw new DirectoryNotFoundException(
                    $"Host workspace '{workspace}' does not exist and external mounts are disabled.");
            }
        }

        var computer = new NebulaComputer(
            StableGuid(normalizedUser),
            normalizedUser,
            effectiveProfile,
            homeRoot,
            projectsRoot,
            tempRoot,
            configRoot,
            mountedWorkspace,
            mounts,
            capabilities,
            NebulaComputerLimits.DefaultFor(effectiveProfile),
            clock.GetUtcNow());

        return Task.FromResult(computer);
    }

    public bool IsInsideComputer(NebulaComputer computer, string candidatePath)
    {
        ArgumentNullException.ThrowIfNull(computer);
        return PathContainment.IsUnder(candidatePath, computer.HomeRoot);
    }

    public string ResolveInsideComputer(NebulaComputer computer, string relativePath)
    {
        ArgumentNullException.ThrowIfNull(computer);
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            throw new ArgumentException("A relative path is required.", nameof(relativePath));
        }

        if (relativePath.Any(char.IsControl))
        {
            throw new ArgumentException("The path contains control characters.", nameof(relativePath));
        }

        if (Path.IsPathRooted(relativePath))
        {
            throw new ArgumentException("Only relative paths are allowed inside the Nebula computer.", nameof(relativePath));
        }

        var resolved = Path.GetFullPath(Path.Combine(computer.HomeRoot, relativePath));
        if (!IsInsideComputer(computer, resolved))
        {
            throw new UnauthorizedAccessException(
                "The path escapes the Nebula computer home.");
        }

        return resolved;
    }

    public Task DeleteAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var normalizedUser = NormalizeUserId(userId);
        var userRoot = Path.Combine(rootPath, $"user-{StableHash(normalizedUser, 16)}");
        if (Directory.Exists(userRoot) && PathContainment.IsUnder(userRoot, rootPath))
        {
            Directory.Delete(userRoot, recursive: true);
        }

        return Task.CompletedTask;
    }

    private void EnsureContained(string path)
    {
        if (!PathContainment.IsUnder(path, rootPath))
        {
            throw new UnauthorizedAccessException(
                "The Nebula computer path escapes the configured root.");
        }
    }

    private static string NormalizeUserId(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new ArgumentException("A user id is required.", nameof(userId));
        }

        var trimmed = userId.Trim();
        if (trimmed.Length > 128 || ReservedUserNames.Contains(trimmed))
        {
            throw new ArgumentException("The user id is invalid.", nameof(userId));
        }

        return trimmed;
    }

    private static string ValidateRoot(string root)
    {
        var fullRoot = Path.GetFullPath(root);
        var pathRoot = Path.GetPathRoot(fullRoot);
        if (string.IsNullOrWhiteSpace(pathRoot)
            || string.Equals(
                fullRoot.TrimEnd(Path.DirectorySeparatorChar),
                pathRoot.TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "The Nebula computer root cannot be a filesystem root.");
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile)
            && string.Equals(
                fullRoot.TrimEnd(Path.DirectorySeparatorChar),
                Path.GetFullPath(userProfile).TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "The Nebula computer root cannot be the user home directory.");
        }

        return fullRoot;
    }

    private static string StableHash(string value, int length)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes)[..length].ToLowerInvariant();
    }

    private static Guid StableGuid(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return new Guid(bytes[..16]);
    }
}
