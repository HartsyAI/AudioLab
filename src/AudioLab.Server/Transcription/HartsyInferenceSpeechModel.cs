using AudioLab.Core.Transcription;
using AudioLab.Engine;
using HartsyInference.Audio.Cache;
using HartsyInference.Audio.Pipelines;
using HartsyInference.Core.Configuration;
using HartsyInference.Engine;
using HartsyInference.Engine.Dispatch;
using HartsyInference.Engine.Registry;
using HartsyInference.Engine.Requests;
using HartsyInference.Engine.Services;

namespace AudioLab.Server.Transcription;

/// <summary>One speech model, served by HartsyInference's Whisper pipeline on the machine's GPU when there is one (D98).</summary>
/// <remarks>
/// The model is read from its folder under <see cref="TranscriptionOptions.ModelsRoot"/>, the folder the registry entry names, and never
/// downloaded here; the engine is given that same folder. It is opened on the first window and stays resident until an idle release or shutdown. The
/// text comes back without times, so each window's text is one segment spanning the audio the window was given. Only one native call runs
/// at a time: a call still running after its caller gave up holds the model, and a later call waits for it, inside its own model timeout.
/// </remarks>
public sealed class HartsyInferenceSpeechModel : ISpeechModel, IAsyncDisposable
{
    private const string NotInstalled = "The speech model is not installed.";
    private const string CouldNotOpen = "The speech model could not be opened.";
    private const string Failed = "The speech model failed.";
    private const string Busy = "The speech model is busy; it will be asked again.";
    private static readonly TimeSpan _disposeWait = TimeSpan.FromSeconds(1);

    private readonly TranscriptionOptions _options;
    private readonly SpeechModelEntry _entry;
    private readonly ILogger<HartsyInferenceSpeechModel> _logger;
    private readonly Func<float[], AudioRequest, string>? _native;
    private volatile bool _stopped;
    private readonly SemaphoreSlim _busy = new(1, 1);
    private readonly SpeechGpuAdmission? _admission;
    private VramLease? _reservation;
    private InferenceEngine? _engine;
    private ITranscriberLease? _lease;

    /// <summary>Creates the adapter for one registry entry.</summary>
    public HartsyInferenceSpeechModel(TranscriptionOptions options, SpeechModelEntry entry, ILogger<HartsyInferenceSpeechModel> logger)
        : this(options, entry, logger, native: null)
    {
    }

    /// <summary>Creates the adapter with the native call given, so a test can stand in for the engine.</summary>
    internal HartsyInferenceSpeechModel(
        TranscriptionOptions options,
        SpeechModelEntry entry,
        ILogger<HartsyInferenceSpeechModel> logger,
        Func<float[], AudioRequest, string>? native,
        SpeechGpuAdmission? admission = null)
    {
        _options = options;
        _entry = entry;
        _logger = logger;
        _native = native;
        _admission = admission;
    }

    /// <inheritdoc />
    public string ModelId => _entry.Id;

    /// <inheritdoc />
    public bool IsBusy => _busy.CurrentCount == 0;

    /// <summary>The folder the entry's model lives in, under the models root.</summary>
    public static string ModelFolder(TranscriptionOptions options, SpeechModelEntry entry)
    {
        return Path.Combine(options.ModelsRoot ?? string.Empty, "Audio", "stt", entry.Folder);
    }

    /// <summary>Whether the folder of a registry entry holds every file the adapter needs. A model that is not installed is not registered,
    /// so it cannot be chosen (D98).</summary>
    public static bool IsInstalled(TranscriptionOptions options, SpeechModelEntry entry)
    {
        if (string.IsNullOrWhiteSpace(options.ModelsRoot))
        {
            return false;
        }
        string folder = ModelFolder(options, entry);
        // The engine attempts to fetch even optional files before it tolerates their absence.
        return WhisperPipeline.ModelFiles.All(file => File.Exists(Path.Combine(folder, file.Name)));
    }

    internal static bool UsesCheckedFolder(TranscriptionOptions options, SpeechModelEntry entry, string audioCache)
    {
        if (!entry.Id.StartsWith("whisper:", StringComparison.Ordinal))
        {
            return false;
        }
        string variant = entry.Id["whisper:".Length..];
        string repository = variant == "turbo" ? "large-v3-turbo" : variant;
        string target = Path.Combine(audioCache, "stt", $"openai--whisper-{repository}");
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(Path.GetFullPath(ModelFolder(options, entry)), Path.GetFullPath(target), comparison);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SpeechSegment>> TranscribeAsync(SpeechWindow window, CancellationToken cancellationToken)
    {
        if (!IsInstalled(_options, _entry))
        {
            throw new SpeechModelException(NotInstalled, retryable: false);
        }
        float[] samples = window.Samples.ToArray();
        if (samples.Length == 0)
        {
            return [];
        }
        AudioRequest request = new()
        {
            Audio = new AudioClip { Data = [], Format = "wav" },
            Language = window.Options?.Language ?? _entry.Language,
            Translate = window.Options?.Translate ?? false,
        };
        // Own the model before looking up a cached lease. Release must never land between that lookup and native dispatch.
        await _busy.WaitAsync(cancellationToken);
        Task<string> spoken;
        try
        {
            ObjectDisposedException.ThrowIf(_stopped, this);
            Func<float[], AudioRequest, string> call = await LeaseCallAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            // The caller can stop waiting. Only the native task can return its lease.
            spoken = Task.Run(() =>
            {
                try
                {
                    return call(samples, request);
                }
                finally
                {
                    _busy.Release();
                }
            });
        }
        catch
        {
            _busy.Release();
            throw;
        }
        string text;
        try
        {
            text = await spoken.WaitAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            TranscriptionLog.ModelCallFailed(_logger, exception);
            throw Map(exception);
        }
        string spokenText = text.Trim();
        if (spokenText.Length == 0)
        {
            return [];
        }
        double seconds = samples.Length / (double)TranscriptionWindows.SampleRate;
        return [new SpeechSegment(0, seconds, spokenText, SpeechKind.Speech)];
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _stopped = true;
        if (!await _busy.WaitAsync(_disposeWait))
        {
            TranscriptionLog.ModelStillBusy(_logger);
            return;
        }
        try
        {
            Unload();
        }
        finally
        {
            _busy.Release();
        }
    }

    // Only a child GPU reservation names a device. Never wait for an active call or evict a CPU model.
    internal bool TryReleaseIdle(string device)
    {
        if (!_busy.Wait(0))
        {
            return false;
        }
        try
        {
            if (_stopped || _reservation is not { } lease || !string.Equals(lease.Request.Device, device, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            Unload();
            return true;
        }
        catch
        {
            // A partially disposed native lease cannot be reused. Keep its reservation until shutdown.
            _stopped = true;
            throw;
        }
        finally
        {
            _busy.Release();
        }
    }

    private void Unload()
    {
        _lease?.Dispose();
        _lease = null;
        _engine?.Dispose();
        _engine = null;
        _reservation?.Dispose();
        _reservation = null;
    }

    private static SpeechModelException Map(Exception exception)
    {
        return exception is QueueFullException
            ? new SpeechModelException(Busy, retryable: true, exception)
            : new SpeechModelException(Failed, retryable: false, exception);
    }

    private async Task<Func<float[], AudioRequest, string>> LeaseCallAsync(CancellationToken cancellationToken)
    {
        if (_lease is { } existing)
        {
            return (samples, request) => existing.Transcribe(samples, TranscriptionWindows.SampleRate, request);
        }
        if (_native is not null && (_admission is null || _reservation is not null))
        {
            return _native;
        }
        try
        {
            VramLease? reservation = _admission is null ? null : await _admission.AcquireAsync(_entry, _options.Device, cancellationToken);
            InferenceEngine? engine = null;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_native is not null)
                {
                    reservation?.MarkLoaded();
                    _reservation = reservation;
                    return _native;
                }
                KnobStore.Set(EngineKnobs.ModelsRoot, _options.ModelsRoot!);
                // The engine resolves its own cache root once, and a configured override can take precedence over ModelsRoot.
                if (!UsesCheckedFolder(_options, _entry, AudioModelCache.CacheRoot) || !IsInstalled(_options, _entry))
                {
                    throw new SpeechModelException(CouldNotOpen, retryable: false);
                }
                engine = new InferenceEngine(_options.Device);
                // The engine is given the folder the entry names, the same one IsInstalled checked.
                ModelSpec spec = ModelResolver.Resolve(_entry.Id, ModelFolder(_options, _entry), Modality.Transcribe);
                ITranscriberLease lease = await engine.Transcribe.OpenTranscriberAsync(spec, cancellationToken);
                reservation?.MarkLoaded();
                _reservation = reservation;
                _engine = engine;
                _lease = lease;
                return (samples, request) => lease.Transcribe(samples, TranscriptionWindows.SampleRate, request);
            }
            catch
            {
                // A failed or cancelled open leaves nothing behind: the next call opens again, with an engine of its own.
                engine?.Dispose();
                reservation?.Dispose();
                throw;
            }
        }
        catch (VramRefusal refusal)
        {
            throw new SpeechModelException(refusal.Message, retryable: false, refusal);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not SpeechModelException)
        {
            TranscriptionLog.ModelOpenFailed(_logger, exception);
            throw new SpeechModelException(CouldNotOpen, retryable: false, exception);
        }
    }
}
