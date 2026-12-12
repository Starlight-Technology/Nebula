namespace Nebula.Core.Voice;

public sealed record NebulaVoiceOptions
{
    public bool Enabled { get; init; }

    public string Language { get; init; } = "pt-BR";

    public string? VoiceName { get; init; }

    public bool AllowExternalCalls { get; init; }

    public bool AutoSpeakResponses { get; init; }

    public int MaxUtteranceSeconds { get; init; } = 60;

    public string TextToSpeechCommand { get; init; } = "espeak-ng";

    public string SpeechToTextCommand { get; init; } = "whisper-cli";

    public string? SpeechToTextModelPath { get; init; }

    public int ProviderTimeoutSeconds { get; init; } = 30;

    public NebulaVoiceOptions Normalize()
    {
        return this with
        {
            Language = string.IsNullOrWhiteSpace(Language) ? "pt-BR" : Language.Trim(),
            VoiceName = string.IsNullOrWhiteSpace(VoiceName) ? null : VoiceName.Trim(),
            MaxUtteranceSeconds = Math.Clamp(MaxUtteranceSeconds, 1, 600),
            TextToSpeechCommand = string.IsNullOrWhiteSpace(TextToSpeechCommand)
                ? "espeak-ng"
                : TextToSpeechCommand.Trim(),
            SpeechToTextCommand = string.IsNullOrWhiteSpace(SpeechToTextCommand)
                ? "whisper-cli"
                : SpeechToTextCommand.Trim(),
            SpeechToTextModelPath = string.IsNullOrWhiteSpace(SpeechToTextModelPath)
                ? null
                : SpeechToTextModelPath.Trim(),
            ProviderTimeoutSeconds = Math.Clamp(ProviderTimeoutSeconds, 1, 300)
        };
    }
}

public enum VoiceSessionState
{
    Idle = 0,
    Listening = 1,
    Speaking = 2,
    Cancelled = 3,
    Failed = 4
}

public enum VoiceInputSource
{
    Text = 0,
    Speech = 1
}

public sealed record VoiceCapabilities(
    bool Enabled,
    bool SpeechToTextAvailable,
    bool TextToSpeechAvailable,
    bool ExternalCallsAllowed,
    string? SpeechToTextProvider,
    string? TextToSpeechProvider,
    string? FallbackReason);

public sealed record VoiceInputRequest(
    string? FallbackText = null,
    string? Transcript = null,
    ReadOnlyMemory<byte> Audio = default,
    string? Language = null);

public sealed record VoiceInputResult(
    bool Success,
    string Text,
    VoiceInputSource Source,
    bool UsedFallback,
    string? Message);

public sealed record VoiceOutputRequest(
    string Text,
    string? VoiceName = null,
    string? Language = null);

public sealed record VoiceOutputResult(
    bool Success,
    bool Spoken,
    bool FallbackToText,
    string? Message,
    ReadOnlyMemory<byte> Audio = default,
    string? ContentType = null);

public sealed record VoiceTranscription(
    bool Success,
    string? Text,
    string? Error);

public sealed record VoiceSynthesis(
    bool Success,
    ReadOnlyMemory<byte> Audio,
    string? ContentType,
    string? Error);

public interface ISpeechToTextProvider
{
    string Name { get; }

    bool IsLocal { get; }

    bool IsAvailable { get; }

    Task<VoiceTranscription> TranscribeAsync(
        ReadOnlyMemory<byte> audio,
        string? language,
        CancellationToken cancellationToken = default);
}

public interface ITextToSpeechProvider
{
    string Name { get; }

    bool IsLocal { get; }

    bool IsAvailable { get; }

    Task<VoiceSynthesis> SynthesizeAsync(
        string text,
        string? voiceName,
        string? language,
        CancellationToken cancellationToken = default);
}

public interface IVoiceInteractionService
{
    VoiceSessionState State { get; }

    VoiceCapabilities GetCapabilities();

    Task<VoiceInputResult> AcceptInputAsync(
        VoiceInputRequest request,
        CancellationToken cancellationToken = default);

    Task<VoiceOutputResult> SpeakAsync(
        VoiceOutputRequest request,
        CancellationToken cancellationToken = default);

    void Interrupt();
}
