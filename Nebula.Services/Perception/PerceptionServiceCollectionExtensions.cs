using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Nebula.Core.Perception;

namespace Nebula.Services.Perception;

public static class PerceptionServiceCollectionExtensions
{
    public static IServiceCollection AddNebulaPerception(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var options = new NebulaPerceptionOptions
        {
            Enabled = ReadBool(
                configuration,
                "Enabled",
                "NEBULA_PERCEPTION_ENABLED"),
            OcrCommand = ReadString(
                configuration,
                "OcrCommand",
                "NEBULA_PERCEPTION_OCR_COMMAND") ?? "tesseract",
            OcrLanguage = ReadString(
                configuration,
                "OcrLanguage",
                "NEBULA_PERCEPTION_OCR_LANGUAGE") ?? "por+eng",
            TimeoutSeconds = ReadInt(
                configuration,
                "TimeoutSeconds",
                "NEBULA_PERCEPTION_TIMEOUT_SECONDS",
                30),
            MaxFileBytes = ReadInt(
                configuration,
                "MaxFileBytes",
                "NEBULA_PERCEPTION_MAX_FILE_BYTES",
                10 * 1024 * 1024),
            MaxExtractedCharacters = ReadInt(
                configuration,
                "MaxExtractedCharacters",
                "NEBULA_PERCEPTION_MAX_EXTRACTED_CHARACTERS",
                20_000),
            MaxRelatedFiles = ReadInt(
                configuration,
                "MaxRelatedFiles",
                "NEBULA_PERCEPTION_MAX_RELATED_FILES",
                5)
        }.Normalize();

        services.AddSingleton(options);
        services.AddScoped<INebulaPerceptionService, NebulaPerceptionService>();
        return services;
    }

    private static string? ReadString(
        IConfiguration configuration,
        string key,
        string environmentVariable)
    {
        var value = configuration[$"Nebula:Perception:{key}"];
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
        return !bool.TryParse(value, out var parsed) || parsed;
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
