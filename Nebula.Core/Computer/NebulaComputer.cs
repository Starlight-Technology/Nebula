namespace Nebula.Core.Computer;

/// <summary>
/// Defines how much of the host the Nebula computer may reach. Profiles are
/// explicit and conservative; the agent never receives unrestricted host access.
/// </summary>
public enum NebulaComputerProfile
{
    ReadOnly = 0,
    IsolatedLab = 1,
    AuthorizedWorkspace = 2,
    ExternalOperation = 3
}

public sealed record NebulaComputerCapabilities(
    bool CanReadHostWorkspace,
    bool CanWriteHostWorkspace,
    bool CanExecute,
    bool NetworkEnabled,
    bool RequiresApproval)
{
    public static NebulaComputerCapabilities For(NebulaComputerProfile profile) => profile switch
    {
        NebulaComputerProfile.ReadOnly => new(
            CanReadHostWorkspace: true,
            CanWriteHostWorkspace: false,
            CanExecute: false,
            NetworkEnabled: false,
            RequiresApproval: false),
        NebulaComputerProfile.IsolatedLab => new(
            CanReadHostWorkspace: false,
            CanWriteHostWorkspace: false,
            CanExecute: true,
            NetworkEnabled: false,
            RequiresApproval: false),
        NebulaComputerProfile.AuthorizedWorkspace => new(
            CanReadHostWorkspace: true,
            CanWriteHostWorkspace: true,
            CanExecute: true,
            NetworkEnabled: false,
            RequiresApproval: true),
        NebulaComputerProfile.ExternalOperation => new(
            CanReadHostWorkspace: true,
            CanWriteHostWorkspace: true,
            CanExecute: true,
            NetworkEnabled: true,
            RequiresApproval: true),
        _ => new(
            CanReadHostWorkspace: false,
            CanWriteHostWorkspace: false,
            CanExecute: false,
            NetworkEnabled: false,
            RequiresApproval: true)
    };
}

public sealed record NebulaComputerMount(
    string HostPath,
    string ContainerPath,
    bool ReadOnly);

public sealed record NebulaComputerLimits(
    long MaxDiskMb,
    long MaxMemoryMb,
    double MaxCpuPercent,
    int MaxProcesses)
{
    public static NebulaComputerLimits DefaultFor(NebulaComputerProfile profile) => profile switch
    {
        NebulaComputerProfile.ReadOnly => new(0, 0, 0, 0),
        NebulaComputerProfile.IsolatedLab => new(2048, 2048, 50, 32),
        NebulaComputerProfile.AuthorizedWorkspace => new(4096, 4096, 75, 64),
        NebulaComputerProfile.ExternalOperation => new(8192, 8192, 100, 128),
        _ => new(0, 0, 0, 0)
    };
}

/// <summary>
/// A durable virtual computer owned by one user. It always has its own home
/// inside the configured computer root; host mounts are explicit and bounded.
/// </summary>
public sealed record NebulaComputer(
    Guid Id,
    string UserId,
    NebulaComputerProfile Profile,
    string HomeRoot,
    string ProjectsRoot,
    string TempRoot,
    string ConfigRoot,
    string? HostWorkspaceRoot,
    IReadOnlyList<NebulaComputerMount> Mounts,
    NebulaComputerCapabilities Capabilities,
    NebulaComputerLimits Limits,
    DateTimeOffset CreatedAt)
{
    public bool IsReadOnly => Profile == NebulaComputerProfile.ReadOnly;

    public bool CanUseNetwork => Capabilities.NetworkEnabled;
}

public interface INebulaComputerService
{
    Task<NebulaComputer> GetOrCreateAsync(
        string userId,
        string? hostWorkspaceRoot = null,
        NebulaComputerProfile? profile = null,
        CancellationToken cancellationToken = default);

    bool IsInsideComputer(NebulaComputer computer, string candidatePath);

    string ResolveInsideComputer(NebulaComputer computer, string relativePath);

    Task DeleteAsync(
        string userId,
        CancellationToken cancellationToken = default);
}
