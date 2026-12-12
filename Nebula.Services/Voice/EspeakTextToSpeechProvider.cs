using System.Diagnostics;
using System.Text;

using Nebula.Core.Voice;

namespace Nebula.Services.Voice;

public sealed class EspeakTextToSpeechProvider : ITextToSpeechProvider
{
    private const int MaxTextLength = 8_000;
    private const int MaxAudioBytes = 10 * 1024 * 1024;
    private readonly NebulaVoiceOptions options;
    private readonly Lazy<bool> available;

    public EspeakTextToSpeechProvider(NebulaVoiceOptions options)
    {
        this.options = options.Normalize();
        available = new Lazy<bool>(() => IsCommandAvailable(this.options.TextToSpeechCommand));
    }

    public string Name => "espeak-ng";

    public bool IsLocal => true;

    public bool IsAvailable => available.Value;

    public async Task<VoiceSynthesis> SynthesizeAsync(
        string text,
        string? voiceName,
        string? language,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new VoiceSynthesis(false, default, null, "texto vazio");
        }

        if (!IsAvailable)
        {
            return new VoiceSynthesis(
                false,
                default,
                null,
                $"comando TTS nao encontrado: {options.TextToSpeechCommand}");
        }

        var spoken = text.Trim();
        if (spoken.Length > MaxTextLength)
        {
            spoken = spoken[..MaxTextLength];
        }

        var voice = string.IsNullOrWhiteSpace(voiceName)
            ? NormalizeEspeakVoice(language) ?? NormalizeEspeakVoice(options.Language) ?? "pt-br"
            : voiceName.Trim();
        var startInfo = new ProcessStartInfo(options.TextToSpeechCommand)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        startInfo.ArgumentList.Add("-v");
        startInfo.ArgumentList.Add(voice);
        startInfo.ArgumentList.Add("--stdout");
        startInfo.ArgumentList.Add("--stdin");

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
                return new VoiceSynthesis(false, default, null, "nao foi possivel iniciar o TTS");
            }
        }
        catch (Exception ex)
        {
            return new VoiceSynthesis(false, default, null, ex.Message);
        }

        try
        {
            var errorTask = process.StandardError.ReadToEndAsync(linked.Token);
            await process.StandardInput.WriteAsync(spoken.AsMemory(), linked.Token);
            process.StandardInput.Close();

            await using var audio = new MemoryStream();
            var buffer = new byte[16 * 1024];
            while (true)
            {
                var read = await process.StandardOutput.BaseStream.ReadAsync(
                    buffer.AsMemory(),
                    linked.Token);
                if (read == 0)
                {
                    break;
                }

                if (audio.Length + read > MaxAudioBytes)
                {
                    TryKill(process);
                    return new VoiceSynthesis(
                        false,
                        default,
                        null,
                        "TTS excedeu o limite de audio");
                }

                await audio.WriteAsync(buffer.AsMemory(0, read), linked.Token);
            }

            var error = await errorTask;
            await process.WaitForExitAsync(linked.Token);
            if (process.ExitCode != 0 || audio.Length == 0)
            {
                return new VoiceSynthesis(
                    false,
                    default,
                    null,
                    string.IsNullOrWhiteSpace(error)
                        ? $"TTS terminou com codigo {process.ExitCode}"
                        : error.Trim());
            }

            return new VoiceSynthesis(
                true,
                audio.ToArray(),
                "audio/wav",
                null);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            return new VoiceSynthesis(false, default, null, "sintese de voz cancelada");
        }
        catch (Exception ex)
        {
            TryKill(process);
            return new VoiceSynthesis(false, default, null, ex.Message);
        }
    }

    private static string? NormalizeEspeakVoice(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return null;
        }

        var normalized = language.Trim().ToLowerInvariant();
        return normalized.Length == 0 ? null : normalized.Replace('_', '-');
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
}
