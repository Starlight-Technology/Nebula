namespace Nebula.Core.Computer;

/// <summary>
/// Configuration for the virtual Nebula computer. The root defaults to a
/// dedicated folder under the system temp directory; it must never be the host
/// root or a user home directory.
/// </summary>
public sealed record NebulaComputerOptions
{
    public bool Enabled { get; init; }

    public string? RootPath { get; init; }

    public bool AllowExternalWorkspaceMounts { get; init; }

    public NebulaComputerProfile DefaultProfile { get; init; } = NebulaComputerProfile.IsolatedLab;

    public string ResolveRootPath() => string.IsNullOrWhiteSpace(RootPath)
        ? Path.Combine(Path.GetTempPath(), "nebula-computer")
        : Path.GetFullPath(RootPath);

    public static NebulaComputerOptions FromConfiguration(Func<string, string?> get)
    {
        ArgumentNullException.ThrowIfNull(get);
        var enabled = get("Nebula:Computer:Enabled");
        var rootPath = get("Nebula:Computer:RootPath");
        var allowExternal = get("Nebula:Computer:AllowExternalWorkspaceMounts");
        var defaultProfile = get("Nebula:Computer:DefaultProfile");

        return new NebulaComputerOptions
        {
            Enabled = bool.TryParse(enabled, out var isEnabled) && isEnabled,
            RootPath = string.IsNullOrWhiteSpace(rootPath) ? null : rootPath,
            AllowExternalWorkspaceMounts = bool.TryParse(allowExternal, out var allow)
                && allow,
            DefaultProfile = Enum.TryParse<NebulaComputerProfile>(
                defaultProfile,
                ignoreCase: true,
                out var profile)
                && Enum.IsDefined(profile)
                ? profile
                : NebulaComputerProfile.IsolatedLab
        };
    }
}
