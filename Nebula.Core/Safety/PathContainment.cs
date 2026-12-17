namespace Nebula.Core.Safety;

/// <summary>
/// Autoridade unica para verificacao de contencao de paths no workspace.
/// Resolve symlinks em cada componente (fail-closed) antes de testar <c>..</c>.
/// </summary>
public static class PathContainment
{
    private const int MaxSymlinkDepth = 8;

    public static bool IsUnder(string candidate, string root)
    {
        if (string.IsNullOrWhiteSpace(candidate) || string.IsNullOrWhiteSpace(root))
        {
            return false;
        }

        try
        {
            var fullCandidate = ResolvePath(candidate);
            var fullRoot = ResolvePath(root);
            var relative = Path.GetRelativePath(fullRoot, fullCandidate);
            return relative != ".." &&
                   !relative.StartsWith(
                       $"..{Path.DirectorySeparatorChar}",
                       StringComparison.Ordinal) &&
                   !Path.IsPathRooted(relative);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Resolves symlinks in each path component. Never throws: on error returns
    /// <see cref="Path.GetFullPath(string)"/> for informational callers.
    /// Security-sensitive containment uses the strict resolver and fails closed.
    /// </summary>
    public static string GetRealPath(string path)
    {
        try
        {
            return ResolvePath(path);
        }
        catch (Exception)
        {
            return Path.GetFullPath(path);
        }
    }

    private static string ResolvePath(string path)
    {
        var current = Path.GetFullPath(path);
        for (var depth = 0; depth <= MaxSymlinkDepth; depth++)
        {
            var pathRoot = Path.GetPathRoot(current)
                ?? throw new IOException("Path has no root.");
            var segments = current[pathRoot.Length..].Split(
                [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                StringSplitOptions.RemoveEmptyEntries);
            var prefix = pathRoot;
            var replacedLink = false;

            for (var index = 0; index < segments.Length; index++)
            {
                prefix = Path.Combine(prefix, segments[index]);
                FileSystemInfo info = Directory.Exists(prefix)
                    ? new DirectoryInfo(prefix)
                    : new FileInfo(prefix);
                var linkTarget = GetLinkTargetIfPresent(info);
                if (string.IsNullOrEmpty(linkTarget))
                {
                    continue;
                }

                var parent = Path.GetDirectoryName(prefix) ?? pathRoot;
                current = Path.GetFullPath(Path.IsPathRooted(linkTarget)
                    ? linkTarget
                    : Path.Combine(parent, linkTarget));
                for (var remaining = index + 1; remaining < segments.Length; remaining++)
                {
                    current = Path.Combine(current, segments[remaining]);
                }

                current = Path.GetFullPath(current);
                replacedLink = true;
                break;
            }

            if (!replacedLink)
            {
                return current;
            }
        }

        throw new IOException($"Path contains more than {MaxSymlinkDepth} symbolic links.");
    }

    private static string? GetLinkTargetIfPresent(FileSystemInfo info)
    {
        try
        {
            return info.LinkTarget;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }
}
