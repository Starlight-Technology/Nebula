using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Nebula.Core.Voice;

namespace Nebula.Services.Voice;

public static class VoiceServiceCollectionExtensions
{
    public static IServiceCollection AddNebulaVoice(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var options = new NebulaVoiceOptions
        {
            Enabled = ReadBool(
                configuration,
                "Enabled",
                "NEBULA_VOICE_ENABLED"),
            Language = ReadString(
                configuration,
                "Language",
                "NEBULA_VOICE_LANGUAGE") ?? "pt-BR",
            VoiceName = ReadString(
                configuration,
                "VoiceName",
                "NEBULA_VOICE_NAME"),
            AllowExternalCalls = ReadBool(
                configuration,
                "AllowExternalCalls",
                "NEBULA_VOICE_ALLOW_EXTERNAL_CALLS"),
            AutoSpeakResponses = ReadBool(
                configuration,
                "AutoSpeakResponses",
                "NEBULA_VOICE_AUTO_SPEAK"),
            MaxUtteranceSeconds = ReadInt(
                configuration,
                "MaxUtteranceSeconds",
                "NEBULA_VOICE_MAX_UTTERANCE_SECONDS",
                60),
            TextToSpeechCommand = ReadString(
                configuration,
                "TextToSpeechCommand",
                "NEBULA_VOICE_TTS_COMMAND") ?? "espeak-ng",
            SpeechToTextCommand = ReadString(
                configuration,
                "SpeechToTextCommand",
                "NEBULA_VOICE_STT_COMMAND") ?? "whisper-cli",
            SpeechToTextModelPath = ReadString(
                configuration,
                "SpeechToTextModelPath",
                "NEBULA_VOICE_STT_MODEL"),
            ProviderTimeoutSeconds = ReadInt(
                configuration,
                "ProviderTimeoutSeconds",
                "NEBULA_VOICE_PROVIDER_TIMEOUT_SECONDS",
                30)
        }.Normalize();

        services.AddSingleton(options);
        services.AddSingleton<ISpeechToTextProvider, WhisperCppSpeechToTextProvider>();
        services.AddSingleton<ITextToSpeechProvider, EspeakTextToSpeechProvider>();
        services.AddSingleton<IVoiceInteractionService, VoiceInteractionService>();
        return services;
    }

    private static string? ReadString(
        IConfiguration configuration,
        string key,
        string environmentVariable)
    {
        var value = configuration[$"Nebula:Voice:{key}"];
        return string.IsNullOrWhiteSpace(value)
            ? Environment.GetEnvironmentVariable(environmentVariable)
            : value;
    }

    private static bool ReadBool(
        IConfiguration configuration,
        string key,
        string environmentVariable)
    {
        var value = ReadString(configuration, key, environmentVariable);
        return bool.TryParse(value, out var parsed) && parsed;
    }

    private static int ReadInt(
        IConfiguration configuration,
        string key,
        string environmentVariable,
        int fallback)
    {
        var value = ReadString(configuration, key, environmentVariable);
        return int.TryParse(value, out var parsed) ? parsed : fallback;
    }
}
