using System.Globalization;
using System.Runtime.InteropServices.JavaScript;

namespace AudioLab.Web.Interop;

/// <summary>Browser output selection. Discovery never asks for microphone access.</summary>
public sealed partial class AudioHost : IAudioOutputs
{
    private int _bufferFrames;

    bool IAudioOutputs.CanRoute
    {
        get
        {
            if (!Available)
            {
                return false;
            }
            using JSObject type = Global("AudioContext");
            using JSObject prototype = type.GetPropertyAsJSObject("prototype")!;
            return prototype.HasProperty("setSinkId");
        }
    }

    bool IAudioOutputs.CanPrompt
    {
        get
        {
            using JSObject navigator = Global("navigator");
            using JSObject? devices = navigator.GetPropertyAsJSObject("mediaDevices");
            return devices?.HasProperty("selectAudioOutput") == true;
        }
    }

    async Task<IReadOnlyList<AudioOutput>> IAudioOutputs.ListAsync()
    {
        try
        {
            using JSObject devices = await EnumerateDevices();
            List<AudioOutput> results = [];
            int count = devices.GetPropertyAsInt32("length");
            for (int index = 0; index < count; index++)
            {
                using JSObject item = devices.GetPropertyAsJSObject(index.ToString(CultureInfo.InvariantCulture))!;
                if (item.GetPropertyAsString("kind") == "audiooutput" && ReadOutput(item, results.Count + 1) is { } device)
                {
                    results.Add(device);
                }
            }
            return results;
        }
        catch (JSException)
        {
            throw new AudioHostException("Could not list audio outputs. Check the site's speaker permission.");
        }
    }

    async Task<AudioOutput> IAudioOutputs.PromptAsync()
    {
        try
        {
            using JSObject item = await SelectAudioOutput();
            return ReadOutput(item, 1) ?? AudioOutput.Default;
        }
        catch (JSException)
        {
            throw new AudioHostException("No output selected. Check the site's speaker permission or choose another output.");
        }
    }

    async Task IAudioOutputs.RouteAsync(string id)
    {
        JSObject context = _context ?? throw new AudioHostException("Start the audio engine and try again.");
        try
        {
            await SetSinkId(context, id);
            if (!ReferenceEquals(context, _context))
            {
                throw new AudioHostException("The audio engine closed while changing outputs.");
            }
            BufferMilliseconds = ((_bufferFrames * 1000.0) / SampleRate) + (LatencySeconds * 1000);
        }
        catch (JSException)
        {
            throw new AudioHostException("Could not switch audio outputs. Check the device and the site's speaker permission.");
        }
    }

    private static AudioOutput? ReadOutput(JSObject item, int number)
    {
        string? id = item.GetPropertyAsString("deviceId");
        string? label = item.GetPropertyAsString("label");
        return string.IsNullOrEmpty(id) || id == "default"
            ? null
            : new AudioOutput(id, string.IsNullOrWhiteSpace(label) ? $"Output {number}" : label);
    }

    [JSImport("globalThis.navigator.mediaDevices.enumerateDevices")]
    [return: JSMarshalAs<JSType.Promise<JSType.Object>>]
    private static partial Task<JSObject> EnumerateDevices();

    [JSImport("globalThis.navigator.mediaDevices.selectAudioOutput")]
    [return: JSMarshalAs<JSType.Promise<JSType.Object>>]
    private static partial Task<JSObject> SelectAudioOutput();

    [JSImport("globalThis.AudioContext.prototype.setSinkId.call")]
    [return: JSMarshalAs<JSType.Promise<JSType.Void>>]
    private static partial Task SetSinkId(JSObject context, string id);
}
