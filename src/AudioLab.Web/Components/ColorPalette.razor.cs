using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Components;

/// <summary>The project palette with a visible and announced selection, shared by tracks and clips.</summary>
public sealed partial class ColorPalette
{
    private static readonly string[] _names =
        ["Rose", "Coral", "Orange", "Gold", "Lime", "Green", "Teal", "Cyan", "Blue", "Violet", "Purple", "Pink"];

    [Inject]
    private TrackColorMap Colors { get; set; } = default!;

    /// <summary>Names the set of swatches.</summary>
    [Parameter, EditorRequired]
    public string Label { get; set; } = string.Empty;

    /// <summary>The zero-based swatch index, or no selection when inheriting a colour.</summary>
    [Parameter]
    public int? Value { get; set; }

    /// <summary>Raised with the chosen index.</summary>
    [Parameter]
    public EventCallback<int> ValueChanged { get; set; }

    /// <summary>Whether choices are temporarily unavailable.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>The reason choices are unavailable.</summary>
    [Parameter]
    public string? DisabledReason { get; set; }
}
