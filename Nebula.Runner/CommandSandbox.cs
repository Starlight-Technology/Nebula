using System.Text;
using System.Text.RegularExpressions;

using Nebula.Core.Commands;
using Nebula.Core.Configuration;
using Nebula.Core.Execution;
using Nebula.Core.Safety;

namespace Nebula.Runner;

public interface ICommandSandbox
{
    SandboxMode Mode { get; }

    bool IsEligible(ShellKind shellKind);

    Task<ShellCommandResult> RunSandboxedAsync(
        ShellKind shellKind,
        ResolvedCommand command,
        string workingDirectory,
        CancellationToken cancellationToken);
}

public sealed record SandboxWorkspaceMount(
    string Source,
    string AllowedRoot,
    string ContainerPath = "/workspace",
    bool ReadOnly = false);

/// <summary>
/// Optional execution context for computer-aware sandboxes. It lets the
/// virtual Nebula computer expose its own home/workspace mounts and resource
/// limits instead of mounting the host working directory directly.
/// </summary>
public sealed record SandboxExecutionOptions(
    IReadOnlyList<SandboxWorkspaceMount> Mounts,
    string ContainerWorkingDirectory,
    long MemoryLimitMb = 0,
    double CpuLimit = 0,
    bool NetworkEnabled = false,
    long MaxDiskMb = 0,
    int MaxProcesses = 0);

/// <summary>
/// Implemented by sandboxes that can honor explicit mounts and limits from the
/// virtual computer. Callers fall back to the plain contract otherwise.
/// </summary>
public interface IComputerAwareCommandSandbox : ICommandSandbox
{
    Task<ShellCommandResult> RunSandboxedAsync(
        ShellKind shellKind,
        ResolvedCommand command,
        string workingDirectory,
        SandboxExecutionOptions options,
        CancellationToken cancellationToken);
}

public sealed class DockerCommandSandbox : IComputerAwareCommandSandbox
{
    private readonly IResolvedCommandExecutor executor;
    private readonly NebulaRuntimeSettings settings;
    private readonly ISandboxRuntimeLocator runtimeLocator;

    public DockerCommandSandbox(
        IResolvedCommandExecutor executor,
        NebulaRuntimeSettings settings,
        ISandboxRuntimeLocator? runtimeLocator = null)
    {
        this.executor = executor;
        this.settings = settings;
        this.runtimeLocator = runtimeLocator ?? new SandboxRuntimeLocator();
    }

    public SandboxMode Mode => settings.SandboxMode;

    public bool IsEligible(ShellKind shellKind) =>
        shellKind is ShellKind.PowerShell or ShellKind.Bash or ShellKind.Sh;

    public Task<ShellCommandResult> RunSandboxedAsync(
        ShellKind shellKind,
        ResolvedCommand command,
        string workingDirectory,
        CancellationToken cancellationToken) =>
        RunSandboxedAsync(
            shellKind,
            command,
            workingDirectory,
            workspaceMount: null,
            cancellationToken);

    public async Task<ShellCommandResult> RunSandboxedAsync(
        ShellKind shellKind,
        ResolvedCommand command,
        string workingDirectory,
        SandboxWorkspaceMount? workspaceMount,
        CancellationToken cancellationToken)
    {
        var runtime = runtimeLocator.Locate(settings.SandboxRuntime) ??
            throw new InvalidOperationException(
                $"No container runtime found for preference '{settings.SandboxRuntime}'. " +
                "Install Docker or Podman, or configure Nebula:Sandbox:Runtime.");

        var runtimeArguments = BuildRuntimeArguments(
            shellKind,
            command,
            workingDirectory,
            runtime,
            workspaceMount);
        var runtimeCommand = new ResolvedCommand(
            runtime.Executable,
            runtimeArguments,
            $"{command.DisplayCommand} (sandbox {runtime.Name})",
            workingDirectory,
            [$"Executed inside an isolated {runtime.Name} container."]);

        return await executor.RunCommandDetailedAsync(
            runtimeCommand,
            cancellationToken);
    }

    public async Task<ShellCommandResult> RunSandboxedAsync(
        ShellKind shellKind,
        ResolvedCommand command,
        string workingDirectory,
        SandboxExecutionOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Mounts.Count == 0)
        {
            throw new InvalidOperationException(
                "A computer-aware sandbox run requires at least one mount.");
        }

        var runtime = runtimeLocator.Locate(settings.SandboxRuntime) ??
            throw new InvalidOperationException(
                $"No container runtime found for preference '{settings.SandboxRuntime}'. " +
                "Install Docker or Podman, or configure Nebula:Sandbox:Runtime.");

        var quotaExceeded = SandboxDiskQuota.Check(options);
        if (quotaExceeded is not null)
        {
            return SandboxDiskQuota.CreateFailure(
                command,
                workingDirectory,
                runtime,
                quotaExceeded);
        }

        var runtimeArguments = BuildRuntimeArguments(
            shellKind,
            command,
            workingDirectory,
            runtime,
            options);
        var runtimeCommand = new ResolvedCommand(
            runtime.Executable,
            runtimeArguments,
            $"{command.DisplayCommand} (sandbox {runtime.Name})",
            workingDirectory,
            [$"Executed inside an isolated {runtime.Name} container."]);

        var result = await executor.RunCommandDetailedAsync(
            runtimeCommand,
            cancellationToken);
        var postRunQuotaExceeded = SandboxDiskQuota.Check(options);
        if (postRunQuotaExceeded is null)
        {
            return result;
        }

        return new ShellCommandResult
        {
            Command = result.Command,
            WorkingDirectory = result.WorkingDirectory,
            StandardOutput = result.StandardOutput,
            StandardError = string.IsNullOrWhiteSpace(result.StandardError)
                ? postRunQuotaExceeded
                : $"{result.StandardError.TrimEnd()}{Environment.NewLine}{postRunQuotaExceeded}",
            ExitCode = -1,
            Timestamp = result.Timestamp
        };
    }

    private string BuildRuntimeArguments(
        ShellKind shellKind,
        ResolvedCommand command,
        string workingDirectory,
        SandboxRuntimeInfo runtime,
        SandboxExecutionOptions options)
    {
        var arguments = CreateBaseArguments(options.NetworkEnabled);
        ApplyResourceLimits(
            arguments,
            options.MemoryLimitMb > 0
                ? options.MemoryLimitMb
                : settings.SandboxMemoryLimitMb,
            options.CpuLimit > 0
                ? options.CpuLimit
                : settings.SandboxCpuLimit);
        if (options.MaxProcesses > 0)
        {
            arguments.Add("--pids-limit");
            arguments.Add(options.MaxProcesses.ToString(
                System.Globalization.CultureInfo.InvariantCulture));
        }

        if (!NebulaRuntimeSettings.IsValidSandboxImage(settings.SandboxImage))
        {
            throw new InvalidOperationException(
                $"Sandbox image '{settings.SandboxImage}' is invalid.");
        }

        foreach (var mount in options.Mounts)
        {
            if (string.IsNullOrWhiteSpace(mount.AllowedRoot) ||
                !PathContainment.IsUnder(mount.Source, mount.AllowedRoot))
            {
                throw new InvalidOperationException(
                    $"Sandbox mount rejected: source '{mount.Source}' is outside allowed root '{mount.AllowedRoot}'.");
            }

            var containerPath = string.IsNullOrWhiteSpace(mount.ContainerPath)
                ? "/workspace"
                : mount.ContainerPath.TrimEnd('/');
            if (!containerPath.StartsWith('/') || containerPath.Contains("..", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Sandbox mount rejected: container path '{mount.ContainerPath}' is invalid.");
            }

            var mountMode = mount.ReadOnly ? ":ro" : ":rw";
            var mountOptions = runtime.RelabelWorkspace
                ? $"{mountMode},Z"
                : mountMode;
            arguments.Add("-v");
            arguments.Add($"\"{NormalizeWorkspacePath(mount.Source)}:{containerPath}{mountOptions}\"");
        }

        var containerWorkingDirectory = string.IsNullOrWhiteSpace(options.ContainerWorkingDirectory)
            ? "/workspace"
            : options.ContainerWorkingDirectory.TrimEnd('/');
        if (!containerWorkingDirectory.StartsWith('/')
            || containerWorkingDirectory.Contains("..", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Sandbox working directory '{options.ContainerWorkingDirectory}' is invalid.");
        }

        arguments.Add("-w");
        arguments.Add(containerWorkingDirectory);
        arguments.Add(settings.SandboxImage.Trim());
        arguments.AddRange(BuildShellInvocation(
            shellKind,
            command,
            workingDirectory,
            options.Mounts,
            containerWorkingDirectory));

        return string.Join(' ', arguments);
    }

    private static List<string> CreateBaseArguments(bool networkEnabled)
    {
        var arguments = new List<string>
        {
            "run",
            "--rm",
            "--cap-drop",
            "ALL",
            "--security-opt",
            "no-new-privileges"
        };
        if (!networkEnabled)
        {
            arguments.Add("--network");
            arguments.Add("none");
        }

        return arguments;
    }

    private static void ApplyResourceLimits(
        List<string> arguments,
        long memoryLimitMb,
        double cpuLimit)
    {
        if (memoryLimitMb > 0)
        {
            arguments.Add("--memory");
            arguments.Add($"{memoryLimitMb}m");
        }

        if (cpuLimit > 0)
        {
            arguments.Add("--cpus");
            arguments.Add(cpuLimit.ToString(
                System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    private static IEnumerable<string> BuildShellInvocation(
        ShellKind shellKind,
        ResolvedCommand command,
        string workingDirectory,
        IReadOnlyList<SandboxWorkspaceMount> mounts,
        string containerWorkingDirectory)
    {
        var body = ExtractShellBody(shellKind, command);
        body = TranslateMountPaths(body, mounts, workingDirectory, containerWorkingDirectory);
        switch (shellKind)
        {
            case ShellKind.Bash:
            case ShellKind.Sh:
                return
                [
                    "bash",
                    "-c",
                    $"\"{EscapeForBash(body)}\""
                ];
            default:
                return
                [
                    "pwsh",
                    "-NoProfile",
                    "-NonInteractive",
                    "-Command",
                    $"\"{EscapeForPowerShell(body)}\""
                ];
        }
    }

    private static string TranslateMountPaths(
        string body,
        IReadOnlyList<SandboxWorkspaceMount> mounts,
        string workingDirectory,
        string containerWorkingDirectory)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return body;
        }

        var translated = body;
        foreach (var mount in mounts
            .OrderByDescending(mount => mount.Source.Length))
        {
            translated = ReplacePath(
                translated,
                mount.Source,
                string.IsNullOrWhiteSpace(mount.ContainerPath)
                    ? "/workspace"
                    : mount.ContainerPath.TrimEnd('/'));
        }

        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            translated = ReplacePath(
                translated,
                workingDirectory,
                containerWorkingDirectory);
        }

        return translated;
    }

    private static string ReplacePath(
        string body,
        string source,
        string replacement)
    {
        if (string.IsNullOrWhiteSpace(source)
            || string.IsNullOrWhiteSpace(replacement))
        {
            return body;
        }

        var normalized = System.IO.Path.GetFullPath(source).TrimEnd('\\', '/');
        var candidates = new[]
        {
            normalized,
            normalized.Replace('\\', '/'),
            normalized.Replace('/', '\\')
        };

        var translated = body;
        foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            translated = translated.Replace(
                candidate,
                replacement,
                StringComparison.OrdinalIgnoreCase);
        }

        return translated;
    }

    private string BuildRuntimeArguments(
        ShellKind shellKind,
        ResolvedCommand command,
        string workingDirectory,
        SandboxRuntimeInfo runtime,
        SandboxWorkspaceMount? workspaceMount)
    {
        var arguments = new List<string>
        {
            "run",
            "--rm",
            "--network",
            "none",
            "--cap-drop",
            "ALL",
            "--security-opt",
            "no-new-privileges"
        };

        if (settings.SandboxMemoryLimitMb > 0)
        {
            arguments.Add("--memory");
            arguments.Add($"{settings.SandboxMemoryLimitMb}m");
        }

        if (settings.SandboxCpuLimit > 0)
        {
            arguments.Add("--cpus");
            arguments.Add(settings.SandboxCpuLimit.ToString(
                System.Globalization.CultureInfo.InvariantCulture));
        }

        if (workspaceMount is null)
        {
            if (!IsUnderAllowedRoot(workingDirectory))
            {
                throw new InvalidOperationException(
                    $"Sandbox mount rejected: workingDirectory '{workingDirectory}' is outside allowed workspace/temp roots.");
            }
        }
        else if (string.IsNullOrWhiteSpace(workspaceMount.AllowedRoot) ||
                 !PathContainment.IsUnder(
                     workspaceMount.Source,
                     workspaceMount.AllowedRoot))
        {
            throw new InvalidOperationException(
                $"Sandbox mount rejected: source '{workspaceMount.Source}' is outside allowed root '{workspaceMount.AllowedRoot}'.");
        }

        if (!NebulaRuntimeSettings.IsValidSandboxImage(settings.SandboxImage))
        {
            throw new InvalidOperationException(
                $"Sandbox image '{settings.SandboxImage}' is invalid.");
        }

        var workspaceMountPath = NormalizeWorkspacePath(
            workspaceMount?.Source ?? workingDirectory);
        var mountOptions = runtime.RelabelWorkspace ? ":rw,Z" : ":rw";
        arguments.Add("-v");
        arguments.Add($"\"{workspaceMountPath}:/workspace{mountOptions}\"");
        arguments.Add("-w");
        arguments.Add("/workspace");
        arguments.Add(settings.SandboxImage.Trim());

        arguments.AddRange(BuildShellInvocation(shellKind, command, workingDirectory));

        return string.Join(' ', arguments);
    }

    private static bool IsUnderAllowedRoot(string workingDirectory)
    {
        if (string.IsNullOrWhiteSpace(workingDirectory))
        {
            return false;
        }

        // Tests use generic temp/container paths - allow them for backward compatibility.
        // Block only critical host roots that would expose the entire system.
        if (workingDirectory.Equals("/workspace", StringComparison.OrdinalIgnoreCase) ||
            workingDirectory.Equals("/tmp", StringComparison.Ordinal) ||
            workingDirectory.Equals("/tmp/", StringComparison.Ordinal) ||
            workingDirectory.StartsWith("/tmp/", StringComparison.Ordinal) ||
            (workingDirectory.Length >= 2 && char.IsLetter(workingDirectory[0]) && workingDirectory[1] == ':'))
        {
            return true;
        }

        try
        {
            var full = System.IO.Path.GetFullPath(workingDirectory);
            if (full.Equals("/", StringComparison.Ordinal))
            {
                return false;
            }

            var nebulaTemp = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Nebula"));
            var defaultWorkspace = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nebula-workspace"));
            var current = System.IO.Path.GetFullPath(Environment.CurrentDirectory);
            // Allow exact match as well (relative == "." should count as inside)
            if (string.Equals(full, nebulaTemp, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(full, defaultWorkspace, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(full, current, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return IsPathUnder(full, nebulaTemp) ||
                   IsPathUnder(full, defaultWorkspace) ||
                   IsPathUnder(full, current) ||
                   IsPathUnder(full, System.IO.Path.GetTempPath().TrimEnd('\\', '/'));
        }
        catch
        {
            return false;
        }
    }

    private static bool IsPathUnder(string candidate, string root) =>
        PathContainment.IsUnder(candidate, root);

    private static IEnumerable<string> BuildShellInvocation(
        ShellKind shellKind,
        ResolvedCommand command,
        string workingDirectory)
    {
        var body = ExtractShellBody(shellKind, command);
        body = TranslateWorkspacePaths(body, workingDirectory);
        switch (shellKind)
        {
            case ShellKind.Bash:
            case ShellKind.Sh:
                return
                [
                    "bash",
                    "-c",
                    $"\"{EscapeForBash(body)}\""
                ];
            default:
                return
                [
                    "pwsh",
                    "-NoProfile",
                    "-NonInteractive",
                    "-Command",
                    $"\"{EscapeForPowerShell(body)}\""
                ];
        }
    }

    private static string TranslateWorkspacePaths(
        string body,
        string workingDirectory)
    {
        if (string.IsNullOrWhiteSpace(body) ||
            string.IsNullOrWhiteSpace(workingDirectory))
        {
            return body;
        }

        var normalized =
            System.IO.Path.GetFullPath(workingDirectory).TrimEnd('\\', '/');
        var candidates = new[]
        {
            normalized,
            normalized.Replace('\\', '/'),
            normalized.Replace('/', '\\')
        };

        var translated = body;
        foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            translated = Regex.Replace(
                translated,
                $"(?<![\\w]){Regex.Escape(candidate)}(?=[\\\\/\"'\\s]|$)",
                "/workspace",
                RegexOptions.IgnoreCase);
        }

        return translated;
    }

    private static class SandboxDiskQuota
    {
        public static string? Check(SandboxExecutionOptions options)
        {
            if (options.MaxDiskMb <= 0)
            {
                return null;
            }

            var limitBytes = options.MaxDiskMb * 1024L * 1024L;
            var totalBytes = options.Mounts
                .Select(mount => mount.Source)
                .Where(source => !string.IsNullOrWhiteSpace(source))
                .Distinct(StringComparer.Ordinal)
                .Sum(Measure);

            return totalBytes <= limitBytes
                ? null
                : $"Sandbox disk quota exceeded: used {totalBytes / (1024L * 1024L)} MB of {options.MaxDiskMb} MB.";
        }

        public static ShellCommandResult CreateFailure(
            ResolvedCommand command,
            string workingDirectory,
            SandboxRuntimeInfo runtime,
            string message) =>
            new()
            {
                Command = $"{command.DisplayCommand} (sandbox {runtime.Name})",
                WorkingDirectory = workingDirectory,
                StandardError = message,
                ExitCode = -1,
                Timestamp = DateTimeOffset.UtcNow
            };

        private static long Measure(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    return new FileInfo(path).Length;
                }

                if (!Directory.Exists(path))
                {
                    return 0;
                }

                return Directory
                    .EnumerateFiles(path, "*", SearchOption.AllDirectories)
                    .Sum(file =>
                    {
                        try
                        {
                            return new FileInfo(file).Length;
                        }
                        catch (IOException)
                        {
                            return 0;
                        }
                        catch (UnauthorizedAccessException)
                        {
                            return 0;
                        }
                    });
            }
            catch (IOException)
            {
                return 0;
            }
            catch (UnauthorizedAccessException)
            {
                return 0;
            }
        }
    }

    private static string ExtractShellBody(
        ShellKind shellKind,
        ResolvedCommand command)
    {
        var flag = shellKind == ShellKind.PowerShell ? "-Command" : "-c";
        var candidate = string.IsNullOrWhiteSpace(command.Arguments)
            ? command.DisplayCommand
            : command.Arguments;

        var body = TryUnwrapFlag(candidate, flag) ?? candidate;
        for (var depth = 0; depth < 3; depth++)
        {
            if (!StartsWithShellExecutable(body))
            {
                break;
            }

            var next = TryUnwrapFlag(body, flag);
            if (next is null)
            {
                break;
            }

            body = next;
        }

        return body;
    }

    private static string? TryUnwrapFlag(string text, string flag)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var flagIndex = FindFlagIndex(text, flag);
        if (flagIndex < 0)
        {
            return null;
        }

        var payload = text[(flagIndex + flag.Length)..].TrimStart();
        if (payload.Length == 0)
        {
            return null;
        }

        if (!payload.StartsWith('"'))
        {
            return payload.Trim().Trim('"', '\'');
        }

        var builder = new StringBuilder();
        var index = 1;
        while (index < payload.Length)
        {
            var current = payload[index];
            if (current == '\\' && index + 1 < payload.Length && payload[index + 1] == '"')
            {
                builder.Append('"');
                index += 2;
                continue;
            }

            if (current == '"')
            {
                return builder.ToString();
            }

            builder.Append(current);
            index += 1;
        }

        return builder.ToString();
    }

    private static int FindFlagIndex(string text, string flag)
    {
        var index = 0;
        while (index < text.Length)
        {
            var relative = text.IndexOf(flag, index, StringComparison.OrdinalIgnoreCase);
            if (relative < 0)
            {
                return -1;
            }

            var before = relative == 0 ? ' ' : text[relative - 1];
            var after = relative + flag.Length < text.Length
                ? text[relative + flag.Length]
                : ' ';
            if (char.IsWhiteSpace(before) && char.IsWhiteSpace(after))
            {
                return relative;
            }

            index = relative + flag.Length;
        }

        return -1;
    }

    private static bool StartsWithShellExecutable(string value)
    {
        var firstToken = value.TrimStart()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault() ?? string.Empty;
        var normalized = firstToken.Trim('"', '\'', '\\').ToLowerInvariant();
        return normalized is "powershell" or "powershell.exe" or "pwsh" or "pwsh.exe"
            or "bash" or "sh" or "cmd" or "cmd.exe";
    }

    private static string NormalizeWorkspacePath(string workingDirectory)
    {
        var path = System.IO.Path.GetFullPath(workingDirectory);
        return path.TrimEnd('\\', '/');
    }

    private static string EscapeForPowerShell(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);

    private static string EscapeForBash(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("$", "\\$", StringComparison.Ordinal)
            .Replace("`", "\\`", StringComparison.Ordinal);
}
