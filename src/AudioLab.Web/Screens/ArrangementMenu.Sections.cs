using System.Globalization;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Components;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>Section tools keep their target while the playhead moves and preview the same span the server will apply.</summary>
public sealed partial class ArrangementMenu
{
    private const string EditSection = "section.edit";
    private const string BuildSections = "section.build";
    private const string NameClips = "section.nameClips";

    private static readonly SegmentItem[] _sectionProperties =
    [
        new("move", "Move section", Label: "Move"),
        new("start", "Trim start", Label: "Start"),
        new("end", "Trim end", Label: "End"),
        new("colour", "Section colour", Label: "Colour"),
    ];

    private string? _sectionTool;
    private SectionId? _targetSection;
    private string _property = "move";
    private string _seconds = string.Empty;
    private int _sectionColor;
    private string? _sectionError;

    [Inject]
    private TrackColorMap Colors { get; set; } = default!;

    private Section? TargetSection => Document.Sections.FirstOrDefault(section => section.Id == _targetSection);

    private string SectionTitle => _sectionTool switch
    {
        BuildSections => "Sections from markers",
        NameClips => "Name clips after sections",
        _ => $"Edit section {TargetSection?.Name}",
    };

    private string SectionDescription => _sectionTool switch
    {
        BuildSections => "Replace all existing sections with sections derived from the project markers. You can undo this in one step.",
        NameClips => "Replace the names of audio and MIDI clips that start inside a section. Clips outside sections keep their names.",
        _ => "Move keeps the length. Start and End adjust one edge. Each section stops at its neighbours.",
    };

    private string SectionConfirm => _sectionTool switch
    {
        BuildSections => "Replace sections",
        NameClips => "Rename clips",
        _ => _property == "colour" ? "Set colour" : "Apply timing",
    };

    private SectionEdit Edge => _property switch
    {
        "start" => SectionEdit.Start,
        "end" => SectionEdit.End,
        _ => SectionEdit.Move,
    };

    private double? Seconds => double.TryParse(_seconds, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
        && value is >= 0 and <= ProjectLimits.MaxSeconds ? value : null;

    private SectionSpan? Preview => TargetSection is { } target && Seconds is { } time
        ? SectionRules.Constrain(Document.Sections, target.Id, time, time, Edge)
        : null;

    private string? SectionBlock => !Actions.CanEdit || _busy ? Actions.Reason ?? "Editing is unavailable." : _sectionTool switch
    {
        BuildSections when Document.Markers.Count == 0 => "Add markers first.",
        NameClips when Document.Sections.Count == 0 => "Add sections first.",
        EditSection when TargetSection is null => "The section no longer exists.",
        EditSection when _property != "colour" && (Preview is null or { End: > ProjectLimits.MaxSeconds }) =>
            "Enter a position in seconds within the project limits.",
        _ => null,
    };

    private void BeginSectionTool(string tool)
    {
        if (_busy || _sectionTool is not null || (tool == EditSection && CurrentSection is null))
        {
            return;
        }
        _sectionTool = tool;
        _targetSection = tool == EditSection ? CurrentSection?.Id : null;
        SectionPropertyChanged("move");
        if (TargetSection is { } section)
        {
            _sectionColor = Colors.Nearest(section.Color) - 1;
        }
    }

    private void SectionPropertyChanged(string property)
    {
        _property = property;
        _sectionError = null;
        if (TargetSection is { } section)
        {
            _seconds = (Edge == SectionEdit.End ? section.End : section.Start).ToString("R", CultureInfo.InvariantCulture);
        }
    }

    private void SectionOpenChanged(bool open)
    {
        if (!open)
        {
            _sectionTool = null;
            _targetSection = null;
        }
    }

    /// <summary>Sends one confirmed edit, addressed by id even when playback has entered another section.</summary>
    internal async Task ApplySectionAsync()
    {
        if (_sectionTool is not { } tool || SectionBlock is not null)
        {
            return;
        }
        _busy = true;
        try
        {
            EditResult result = await (tool switch
            {
                BuildSections => Actions.Sections.FromMarkers(),
                NameClips => Actions.Sections.NameClips(),
                _ when _property == "colour" => Actions.Sections.Color(_targetSection!.Value, Colors.Values[_sectionColor]),
                _ => Actions.Sections.Span(_targetSection!.Value, Edge, Seconds!.Value),
            });
            _sectionError = result.Refusal;
            if (result.Succeeded)
            {
                SectionOpenChanged(false);
            }
        }
        finally
        {
            _busy = false;
        }
    }
}
