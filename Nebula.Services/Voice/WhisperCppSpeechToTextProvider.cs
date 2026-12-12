using System.Diagnostics;
using System.Text;

using Nebula.Core.Voice;

namespace Nebula.Services.Voice;

public sealed class WhisperCppSpeechToTextProvider : ISpeechToTextProvider
{
    private const int MaxAudioBytes = 25 * 1024 * 1024;
    private const int MaxTextLength = 100_000;
    private readonly NebulaVoiceOptions options;
    private readonly Lazy<string?> command;

    public WhisperCppSpeechToTextProvider(NebulaVoiceOptions options)
    {
        this.options = options.Normalize();
        command = new Lazy<string?>(ResolveCommand);
    }

    public string Name => "whisper.cpp";

    public bool IsLocal => true;

    public bool IsAvailable =>
        command.Value is not null &&
        !string.IsNullOrWhiteSpace(options.SpeechToTextModelPath) &&
        File.Exists(options.SpeechToTextModelPath);

    public async Task<VoiceTranscription> TranscribeAsync(
        ReadOnlyMemory<byte> audio,
        string? language,
        CancellationToken cancellationToken = default)
    {
        if (audio.IsEmpty)
        {
            return new VoiceTranscription(false, null, "audio vazio");
        }

        if (audio.Length > MaxAudioBytes)
        {
            return new VoiceTranscription(false, null, "audio excede o limite");
        }

        if (!IsAvailable || command.Value is null || options.SpeechToTextModelPath is null)
        {
            return new VoiceTranscription(false, null, "whisper.cpp nao configurado");
        }

        var root = Path.Combine(
            Path.GetTempPath(),
            "nebula-stt",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var inputPath = Path.Combine(root, "input.wav");
        var outputPrefix = Path.Combine(root, "transcript");
        try
        {
            await File.WriteAllBytesAsync(inputPath, audio.ToArray(), cancellationToken);
            var startInfo = new ProcessStartInfo(command.Value)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("-m");
            startInfo.ArgumentList.Add(options.SpeechToTextModelPath);
            startInfo.ArgumentList.Add("-f");
            startInfo.ArgumentList.Add(inputPath);
            startInfo.ArgumentList.Add("-otxt");
            startInfo.ArgumentList.Add("-of");
            startInfo.ArgumentList.Add(outputPrefix);
            startInfo.ArgumentList.Add("-nt");
            var spokenLanguage = NormalizeWhisperLanguage(language, options.Language);
            if (spokenLanguage is not null)
            {
                startInfo.ArgumentList.Add("-l");
                startInfo.ArgumentList.Add(spokenLanguage);
            }

            using var timeout = new CancellationTokenSource(
                TimeSpan.FromSeconds(options.ProviderTimeoutSeconds));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                timeout.Token);
            using var process = new Process { StartInfo = startInfo };
            try
            {
                if (!process.Start())
                {
                    return new VoiceTranscription(false, null, "nao foi possivel iniciar o STT");
                }
            }
            catch (Exception ex)
            {
                return new VoiceTranscription(false, null, ex.Message);
            }

            try
            {
                var stdout = process.StandardOutput.ReadToEndAsync(linked.Token);
                var stderr = process.StandardError.ReadToEndAsync(linked.Token);
                await process.WaitForExitAsync(linked.Token);
                var output = await stdout;
                var error = await stderr;
                if (process.ExitCode != 0)
                {
                    return new VoiceTranscription(
                        false,
                        null,
                        string.IsNullOrWhiteSpace(error)
                            ? $"STT terminou com codigo {process.ExitCode}"
                            : error.Trim());
                }

                var text = await ReadTranscriptAsync(outputPrefix, output, linked.Token);
                if (string.IsNullOrWhiteSpace(text))
                {
                    return new VoiceTranscription(false, null, "STT nao retornou texto");
                }

                return new VoiceTranscription(true, text.Trim(), null);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                return new VoiceTranscription(false, null, "transcricao cancelada");
            }
            catch (Exception ex)
            {
                TryKill(process);
                return new VoiceTranscription(false, null, ex.Message);
            }
        }
        catch (OperationCanceledException)
        {
            return new VoiceTranscription(false, null, "transcricao cancelada");
        }
        catch (Exception ex)
        {
            return new VoiceTranscription(false, null, ex.Message);
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static async Task<string> ReadTranscriptAsync(
        string outputPrefix,
        string stdout,
        CancellationToken cancellationToken)
    {
        var textPath = outputPrefix + ".txt";
        if (File.Exists(textPath))
        {
            var text = await File.ReadAllTextAsync(textPath, Encoding.UTF8, cancellationToken);
            return Truncate(text);
        }

        return Truncate(stdout);
    }

    private static string Truncate(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= MaxTextLength
            ? trimmed
            : trimmed[..MaxTextLength];
    }

    private static string? NormalizeWhisperLanguage(string? requested, string fallback)
    {
        var value = string.IsNullOrWhiteSpace(requested) ? fallback : requested;
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = value.Trim().ToLowerInvariant().Replace('_', '-');
        var separator = normalized.IndexOf('-');
        return separator > 0 ? normalized[..separator] : normalized;
    }

    private string? ResolveCommand()
    {
        foreach (var candidate in CommandCandidates())
        {
            if (IsCommandAvailable(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private IEnumerable<string> CommandCandidates()
    {
        yield return options.SpeechToTextCommand;
        if (string.Equals(
                options.SpeechToTextCommand,
                "whisper-cli",
                StringComparison.OrdinalIgnoreCase))
        {
            yield return "whisper";
            yield return "main";
        }
    }

    private static bool IsCommandAvailable(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return false;
        }

        if (Path.IsPathRooted(command))
        {
            return File.Exists(command);
        }

        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var candidates = OperatingSystem.IsWindows()
            ? new[] { command, command + ".exe", command + ".cmd", command + ".bat" }
            : new[] { command };
        foreach (var directory in path.Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            foreach (var candidate in candidates)
            {
                try
                {
                    if (File.Exists(Path.Combine(directory, candidate)))
                    {
                        return true;
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        return false;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception)
        {
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception)
        {
        }
    }
}
