using System.Text;

using Nebula.Core.Voice;
using Nebula.Services.Voice;

namespace Nebula.Agent.Test.Voice;

public sealed class VoiceInteractionServiceTest
{
    [Fact]
    public async Task disabled_voice_falls_back_to_text()
    {
        var service = CreateService(new NebulaVoiceOptions { Enabled = false });

        var capabilities = service.GetCapabilities();
        var result = await service.AcceptInputAsync(
            new VoiceInputRequest(FallbackText: "texto digitado"));

        Assert.False(capabilities.Enabled);
        Assert.False(capabilities.SpeechToTextAvailable);
        Assert.True(result.Success);
        Assert.Equal("texto digitado", result.Text);
        Assert.Equal(VoiceInputSource.Text, result.Source);
        Assert.True(result.UsedFallback);
    }

    [Fact]
    public async Task enabled_voice_without_provider_reports_fallback_reason()
    {
        var service = CreateService(new NebulaVoiceOptions { Enabled = true });

        var capabilities = service.GetCapabilities();
        var result = await service.AcceptInputAsync(
            new VoiceInputRequest(FallbackText: "texto digitado"));

        Assert.True(capabilities.Enabled);
        Assert.False(capabilities.SpeechToTextAvailable);
        Assert.Contains("nenhum provedor", capabilities.FallbackReason);
        Assert.True(result.UsedFallback);
        Assert.Equal("texto digitado", result.Text);
    }

    [Fact]
    public async Task local_speech_to_text_transcribes_audio_without_external_calls()
    {
        var provider = new FakeSpeechToTextProvider(
            "local",
            isLocal: true,
            new VoiceTranscription(true, "ola nebula", null));
        var service = CreateService(
            new NebulaVoiceOptions { Enabled = true },
            speechToTextProviders: [provider]);

        var capabilities = service.GetCapabilities();
        var result = await service.AcceptInputAsync(
            new VoiceInputRequest(Audio: new byte[] { 1, 2, 3 }));

        Assert.True(capabilities.SpeechToTextAvailable);
        Assert.Equal("local", capabilities.SpeechToTextProvider);
        Assert.True(result.Success);
        Assert.False(result.UsedFallback);
        Assert.Equal(VoiceInputSource.Speech, result.Source);
        Assert.Equal("ola nebula", result.Text);
        Assert.Equal("pt-BR", provider.LastLanguage);
    }

    [Fact]
    public async Task external_provider_is_ignored_without_opt_in()
    {
        var provider = new FakeSpeechToTextProvider(
            "cloud",
            isLocal: false,
            new VoiceTranscription(true, "nao deveria ser usada", null));
        var service = CreateService(
            new NebulaVoiceOptions { Enabled = true, AllowExternalCalls = false },
            speechToTextProviders: [provider]);

        var capabilities = service.GetCapabilities();
        var result = await service.AcceptInputAsync(
            new VoiceInputRequest(
                FallbackText: "texto digitado",
                Audio: new byte[] { 1, 2, 3 }));

        Assert.False(capabilities.SpeechToTextAvailable);
        Assert.Contains("provedores externos", capabilities.FallbackReason);
        Assert.Equal(0, provider.Calls);
        Assert.Equal("texto digitado", result.Text);
        Assert.Equal(VoiceInputSource.Text, result.Source);
    }

    [Fact]
    public async Task interrupt_cancels_active_speech_and_preserves_text_fallback()
    {
        var provider = new BlockingTextToSpeechProvider();
        var service = CreateService(
            new NebulaVoiceOptions { Enabled = true },
            textToSpeechProviders: [provider]);

        var speaking = service.SpeakAsync(new VoiceOutputRequest("ola"));
        await provider.Started.Task;
        service.Interrupt();
        var result = await speaking;

        Assert.False(result.Spoken);
        Assert.True(result.FallbackToText);
        Assert.Contains("interrompida", result.Message);
        Assert.Equal(VoiceSessionState.Cancelled, service.State);
    }


    [Fact]
    public async Task unavailable_local_tts_falls_back_to_text()
    {
        var provider = new EspeakTextToSpeechProvider(
            new NebulaVoiceOptions
            {
                Enabled = true,
                TextToSpeechCommand = "/definitely/missing/espeak-ng"
            });
        var service = CreateService(
            new NebulaVoiceOptions { Enabled = true },
            textToSpeechProviders: [provider]);

        var capabilities = service.GetCapabilities();
        var result = await service.SpeakAsync(new VoiceOutputRequest("ola"));

        Assert.False(provider.IsAvailable);
        Assert.False(capabilities.TextToSpeechAvailable);
        Assert.True(result.FallbackToText);
        Assert.False(result.Spoken);
    }

    [Fact]
    public async Task espeak_provider_synthesizes_when_the_command_is_available()
    {
        var provider = new EspeakTextToSpeechProvider(
            new NebulaVoiceOptions { Enabled = true, Language = "pt-BR" });
        if (!provider.IsAvailable)
        {
            return;
        }

        var result = await provider.SynthesizeAsync("Ola, Nebula.", null, "pt-BR");

        Assert.True(result.Success, result.Error);
        Assert.Equal("audio/wav", result.ContentType);
        Assert.True(result.Audio.Length > 44);
    }


    [Fact]
    public void whisper_provider_is_unavailable_without_command_and_model()
    {
        var provider = new WhisperCppSpeechToTextProvider(
            new NebulaVoiceOptions
            {
                Enabled = true,
                SpeechToTextCommand = "/definitely/missing/whisper-cli",
                SpeechToTextModelPath = "/definitely/missing/model.bin"
            });

        Assert.False(provider.IsAvailable);
    }

    [Fact]
    public async Task whisper_provider_transcribes_with_a_local_command()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = Path.Combine(
            Path.GetTempPath(),
            "nebula-stt-test",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var modelPath = Path.Combine(root, "model.bin");
        var commandPath = Path.Combine(root, "whisper-cli");
        try
        {
            await File.WriteAllTextAsync(modelPath, "model");
            await File.WriteAllTextAsync(
                commandPath,
                """
                #!/bin/sh
                out=""
                while [ $# -gt 0 ]; do
                  if [ "$1" = "-of" ]; then
                    out="$2"
                    shift 2
                  else
                    shift
                  fi
                done
                printf 'ola do whisper' > "${out}.txt"
                """);
            File.SetUnixFileMode(
                commandPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var provider = new WhisperCppSpeechToTextProvider(
                new NebulaVoiceOptions
                {
                    Enabled = true,
                    SpeechToTextCommand = commandPath,
                    SpeechToTextModelPath = modelPath,
                    ProviderTimeoutSeconds = 10
                });

            Assert.True(provider.IsAvailable);
            var result = await provider.TranscribeAsync(
                Encoding.UTF8.GetBytes("RIFF....WAVE"),
                "pt-BR");

            Assert.True(result.Success, result.Error);
            Assert.Equal("ola do whisper", result.Text);
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (Exception)
            {
            }
        }
    }

    private static VoiceInteractionService CreateService(
        NebulaVoiceOptions options,
        IReadOnlyList<ISpeechToTextProvider>? speechToTextProviders = null,
        IReadOnlyList<ITextToSpeechProvider>? textToSpeechProviders = null)
    {
        return new VoiceInteractionService(
            options,
            speechToTextProviders ?? [],
            textToSpeechProviders ?? []);
    }

    private sealed class FakeSpeechToTextProvider(
        string name,
        bool isLocal,
        VoiceTranscription response) : ISpeechToTextProvider
    {
        public string Name { get; } = name;

        public bool IsLocal { get; } = isLocal;

        public bool IsAvailable => true;

        public int Calls { get; private set; }

        public string? LastLanguage { get; private set; }

        public Task<VoiceTranscription> TranscribeAsync(
            ReadOnlyMemory<byte> audio,
            string? language,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            LastLanguage = language;
            return Task.FromResult(response);
        }
    }

    private sealed class BlockingTextToSpeechProvider : ITextToSpeechProvider
    {
        public string Name => "blocking";

        public bool IsLocal => true;

        public bool IsAvailable => true;

        public TaskCompletionSource Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<VoiceSynthesis> SynthesizeAsync(
            string text,
            string? voiceName,
            string? language,
            CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new VoiceSynthesis(true, new byte[] { 1 }, "audio/wav", null);
        }
    }
}
