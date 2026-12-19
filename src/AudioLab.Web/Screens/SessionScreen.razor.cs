using AudioLab.Core.Model;
using AudioLab.Web.Components;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>The session screen: top bar, arrangement, bottom panel and status bar, drawn from one document.</summary>
public sealed partial class SessionScreen : IDisposable
{
    private Timeline? _timeline;

    private ProjectId? _project;

    private void ChangeZoom(int step) => _timeline?.ChangeZoom(step);

    /// <summary>The document to draw.</summary>
    [Parameter, EditorRequired]
    public ProjectDocument Document { get; set; } = null!;

    /// <summary>The revision of <see cref="Document"/>.</summary>
    [Parameter]
    public long Revision { get; set; }

    /// <summary>What the screen can do to the project, and why not when it cannot.</summary>
    [Parameter, EditorRequired]
    public SessionActions Actions { get; set; } = null!;

    /// <summary>The colour of the connection state dot.</summary>
    [Parameter]
    public StatusDot Dot { get; set; } = StatusDot.Caution;

    /// <summary>The connection state in words.</summary>
    [Parameter]
    public string State { get; set; } = string.Empty;

    /// <summary>Opens the list of keyboard shortcuts.</summary>
    [Parameter]
    public EventCallback ShowHelp { get; set; }

    [Inject]
    private SessionSelection Selection { get; set; } = default!;

    [Inject]
    private TimelineZoom Zoom { get; set; } = default!;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (_project != Document.Id)
        {
            _project = Document.Id;
            Zoom.Reset(SessionExtent.LengthSeconds(Document));
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Selection.Changed -= OnSelectionChanged;
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        Selection.Changed += OnSelectionChanged;
    }

    private void OnSelectionChanged() => _ = InvokeAsync(StateHasChanged);
}
