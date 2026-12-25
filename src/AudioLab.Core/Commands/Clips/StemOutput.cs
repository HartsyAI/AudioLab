using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using AudioLab.Core.Model;

namespace AudioLab.Core.Commands;

/// <summary>A separated part or a combined backing track, stored as a whole media file.</summary>
/// <param name="Stem">The output name used for the clip's link to its source.</param>
/// <param name="Media">The media file containing that output.</param>
public readonly record struct StemOutput(
    [property: Description("The stem name.")]
    [property: AllowedValues("vocals", "drums", "bass", "other", "guitar", "piano", "instrumental",
        "ac_guitar", "e_guitar", "wind", "pitched_perc", "keys", "sitar", "sfx", "strings")]
    string Stem,
    [property: Description("The separated media file.")]
    MediaId Media);
