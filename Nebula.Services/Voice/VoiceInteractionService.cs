using Nebula.Core.Voice;

namespace Nebula.Services.Voice;

public sealed class VoiceInteractionService : IVoiceInteractionService
{
    private readonly NebulaVoiceOptions options;
    private readonly IReadOnlyList<ISpeechToTextProvider> speechToTextProviders;
    private readonly IReadOnlyList<ITextToSpeechProvider> textToSpeechProviders;
    private readonly object gate = new();
    private CancellationTokenSource? activeSession;
    private VoiceSessionState state = VoiceSessionState.Idle;

    public VoiceInteractionService(
        NebulaVoiceOptions options,
        IEnumerable<ISpeechToTextProvider> speechToTextProviders,
        IEnumerable<ITextToSpeechProvider> textToSpeechProviders)
    {
        this.options = options.Normalize();
        this.speechToTextProviders = speechToTextProviders.ToList();
        this.textToSpeechProviders = textToSpeechProviders.ToList();
    }

    public VoiceSessionState State
    {
        get
        {
            lock (gate)
            {
                return state;
            }
        }
    }

    public VoiceCapabilities GetCapabilities()
    {
        var speechToText = SelectSpeechToTextProvider();
        var textToSpeech = SelectTextToSpeechProvider();
        var externalBlocked =
            !options.AllowExternalCalls &&
            (speechToTextProviders.Any(provider => provider.IsAvailable && !provider.IsLocal) ||
             textToSpeechProviders.Any(provider => provider.IsAvailable && !provider.IsLocal));

        var reason = !options.Enabled
            ? "voz desativada; usando texto"
            : speechToText is null && textToSpeech is null
                ? externalBlocked
                    ? "provedores externos exigem AllowExternalCalls; usando texto"
                    : "nenhum provedor de voz configurado; usando texto"
                : speechToText is null
                    ? "STT indisponivel; usando texto"
                    : textToSpeech is null
                        ? "TTS indisponivel; usando texto"
                        : null;

        return new VoiceCapabilities(
            options.Enabled,
            speechToText is not null,
            textToSpeech is not null,
            options.AllowExternalCalls,
            speechToText?.Name,
            textToSpeech?.Name,
            reason);
    }

    public async Task<VoiceInputResult> AcceptInputAsync(
        VoiceInputRequest request,
        CancellationToken cancellationToken = default)
    {
        var capabilities = GetCapabilities();
        var fallbackText = NormalizeText(request.FallbackText);
        var transcript = NormalizeText(request.Transcript);

        if (!request.Audio.IsEmpty && capabilities.SpeechToTextAvailable)
        {
            var provider = SelectSpeechToTextProvider()!;
            var session = BeginSession(VoiceSessionState.Listening, cancellationToken);
            try
            {
                var language = NormalizeText(request.Language);
                var result = await provider.TranscribeAsync(
                    request.Audio,
                    language.Length == 0 ? options.Language : language,
                    session.Token);
                if (result.Success && !string.IsNullOrWhiteSpace(result.Text))
                {
                    return new VoiceInputResult(
                        true,
                        result.Text.Trim(),
                        VoiceInputSource.Speech,
                        false,
                        null);
                }

                return FallbackInput(
                    fallbackText,
                    transcript,
                    result.Error ?? "STT nao retornou transcricao");
            }
            catch (OperationCanceledException)
            {
                lock (gate)
                {
                    state = VoiceSessionState.Cancelled;
                }

                return new VoiceInputResult(
                    false,
                    fallbackText,
                    VoiceInputSource.Text,
                    true,
                    "captura de voz cancelada");
            }
            catch (Exception ex)
            {
                lock (gate)
                {
                    state = VoiceSessionState.Failed;
                }

                return FallbackInput(fallbackText, transcript, ex.Message);
            }
            finally
            {
                EndSession(session);
            }
        }

        if (transcript.Length > 0)
        {
            return new VoiceInputResult(
                true,
                transcript,
                VoiceInputSource.Speech,
                true,
                capabilities.FallbackReason);
        }

        return fallbackText.Length > 0
            ? new VoiceInputResult(
                true,
                fallbackText,
                VoiceInputSource.Text,
                true,
                capabilities.FallbackReason)
            : new VoiceInputResult(
                false,
                string.Empty,
                VoiceInputSource.Text,
                true,
                capabilities.FallbackReason ?? "nenhuma entrada de voz ou texto");
    }

    public async Task<VoiceOutputResult> SpeakAsync(
        VoiceOutputRequest request,
        CancellationToken cancellationToken = default)
    {
        var text = NormalizeText(request.Text);
        if (text.Length == 0)
        {
            return new VoiceOutputResult(false, false, true, "texto vazio");
        }

        var capabilities = GetCapabilities();
        var provider = SelectTextToSpeechProvider();
        if (provider is null)
        {
            return new VoiceOutputResult(
                true,
                false,
                true,
                capabilities.FallbackReason ?? "TTS indisponivel; usando texto");
        }

        var session = BeginSession(VoiceSessionState.Speaking, cancellationToken);
        try
        {
            var voiceName = NormalizeText(request.VoiceName);
            var language = NormalizeText(request.Language);
            var result = await provider.SynthesizeAsync(
                text,
                voiceName.Length == 0 ? options.VoiceName : voiceName,
                language.Length == 0 ? options.Language : language,
                session.Token);
            return result.Success && !result.Audio.IsEmpty
                ? new VoiceOutputResult(
                    true,
                    true,
                    false,
                    null,
                    result.Audio,
                    result.ContentType)
                : new VoiceOutputResult(
                    false,
                    false,
                    true,
                    result.Error ?? "TTS nao retornou audio");
        }
        catch (OperationCanceledException)
        {
            lock (gate)
            {
                state = VoiceSessionState.Cancelled;
            }

            return new VoiceOutputResult(false, false, true, "fala interrompida");
        }
        catch (Exception ex)
        {
            lock (gate)
            {
                state = VoiceSessionState.Failed;
            }

            return new VoiceOutputResult(false, false, true, ex.Message);
        }
        finally
        {
            EndSession(session);
        }
    }

    public void Interrupt()
    {
        lock (gate)
        {
            activeSession?.Cancel();
            state = VoiceSessionState.Cancelled;
        }
    }

    private VoiceInputResult FallbackInput(
        string fallbackText,
        string transcript,
        string message)
    {
        if (transcript.Length > 0)
        {
            return new VoiceInputResult(
                true,
                transcript,
                VoiceInputSource.Speech,
                true,
                message);
        }

        return fallbackText.Length > 0
            ? new VoiceInputResult(
                true,
                fallbackText,
                VoiceInputSource.Text,
                true,
                message)
            : new VoiceInputResult(
                false,
                string.Empty,
                VoiceInputSource.Text,
                true,
                message);
    }

    private ISpeechToTextProvider? SelectSpeechToTextProvider()
    {
        if (!options.Enabled)
        {
            return null;
        }

        return speechToTextProviders.FirstOrDefault(
                   provider => provider.IsAvailable && provider.IsLocal)
            ?? (options.AllowExternalCalls
                ? speechToTextProviders.FirstOrDefault(
                    provider => provider.IsAvailable && !provider.IsLocal)
                : null);
    }

    private ITextToSpeechProvider? SelectTextToSpeechProvider()
    {
        if (!options.Enabled)
        {
            return null;
        }

        return textToSpeechProviders.FirstOrDefault(
                   provider => provider.IsAvailable && provider.IsLocal)
            ?? (options.AllowExternalCalls
                ? textToSpeechProviders.FirstOrDefault(
                    provider => provider.IsAvailable && !provider.IsLocal)
                : null);
    }

    private CancellationTokenSource BeginSession(
        VoiceSessionState nextState,
        CancellationToken cancellationToken)
    {
        lock (gate)
        {
            activeSession?.Cancel();
            var session = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);
            activeSession = session;
            state = nextState;
            return session;
        }
    }

    private void EndSession(CancellationTokenSource session)
    {
        lock (gate)
        {
            if (ReferenceEquals(activeSession, session))
            {
                activeSession = null;
                if (state is VoiceSessionState.Listening or VoiceSessionState.Speaking)
                {
                    state = VoiceSessionState.Idle;
                }
            }
        }

        session.Dispose();
    }

    private static string NormalizeText(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
    }
}
