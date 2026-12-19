using System.Globalization;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Session;

namespace AudioLab.Web.Media;

/// <summary>The exact clip and audio file shown in the replacement confirmation.</summary>
public sealed record MediaReplacement(ProjectId Project, AudioClip Clip, MediaSummary File)
{
    /// <summary>Resolve both selections again before sending. A changed clip needs a new preview.</summary>
    public static (MediaReplacement? Plan, string? Reason) Choose(
        ProjectDocument document, ClipId? selected, IReadOnlyList<MediaSummary> files, string? fileId)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(files);
        if (selected is not { } id || LyricsTiming.Find(document, id) is not { } audio)
        {
            return (null, "Select an audio clip in the arrangement.");
        }
        if (fileId is null || files.FirstOrDefault(candidate => candidate.Id == fileId) is not { } file)
        {
            return (null, "Select a replacement file in the media list.");
        }
        if (file.Id == audio.Clip.Media.Value)
        {
            return (null, "The clip already uses this file.");
        }
        return (new MediaReplacement(document.Id, audio.Clip, file), null);
    }

    /// <summary>Use the command's own trim and fade rules to describe the resulting clip.</summary>
    public string Describe()
    {
        AudioClip after = ClipRules.ReplaceMedia(Clip, MediaId.From(File.Id), File.Duration);
        double length = ClipRules.VisibleLength(after);
        string timing = string.Create(CultureInfo.InvariantCulture,
            $"The clip will start at {after.Start:0.######} s and play {length:0.######} s from offset {after.Offset:0.######} s.");
        string lyrics = Clip.Meta?.Lyrics is null ? string.Empty : " This clears lyrics on the clip and any vocal stems that follow them.";
        return $"Replace the audio in “{Clip.Name}” with “{File.Name}”? {timing}{lyrics} The original file stays in the library.";
    }
}
