using AudioLab.Core.Model;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>Follows the arrangement selection and discards uncommitted input when its clip goes away.</summary>
public sealed partial class ClipEditorPanel : IDisposable
{
    /// <summary>The current revision.</summary>
    [Parameter, EditorRequired]
    public ProjectDocument Document { get; set; } = null!;

    /// <summary>The current connection and editing actions.</summary>
    [Parameter, EditorRequired]
    public SessionActions Actions { get; set; } = null!;

    [Inject]
    private SessionSelection Selection { get; set; } = default!;

    /// <inheritdoc />
    protected override void OnInitialized() => Selection.Changed += Refresh;

    /// <inheritdoc />
    public void Dispose() => Selection.Changed -= Refresh;

    private void Refresh() => _ = InvokeAsync(StateHasChanged);
}
