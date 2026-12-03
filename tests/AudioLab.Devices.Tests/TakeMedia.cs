using System.Diagnostics.CodeAnalysis;
using AudioLab.Audio;
using AudioLab.Core.Model;

namespace AudioLab.Devices.Tests;

/// <summary>A media source that serves one take under the media id the clip plays.</summary>
internal sealed class TakeMedia(MediaId id, PcmAudio audio) : IMediaSource
{
    public bool TryGet(MediaId requested, [NotNullWhen(true)] out PcmAudio? found)
    {
        if (requested == id)
        {
            found = audio;
            return true;
        }

        found = null;
        return false;
    }
}
