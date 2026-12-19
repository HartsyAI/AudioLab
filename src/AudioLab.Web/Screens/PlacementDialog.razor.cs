using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Components;
using AudioLab.Web.Services;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>Edits the arrangement mode and grid as one undo step, leaving unrelated project settings alone.</summary>
public sealed partial class PlacementDialog
{
    private static readonly SegmentItem[] _modes =
        [.. Enum.GetNames<EditMode>().Select(mode => new SegmentItem(mode, mode, Label: mode))];

    private static readonly SegmentItem[][] _grids =
        [.. GridRules.Values.Select(GridItem).Chunk(5)];

    private bool _open = true;
    private bool _busy;
    private EditMode? _mode;
    private string? _grid;
    private string? _error;

    /// <summary>The latest view, including changes received while the dialog is open.</summary>
    [Parameter, EditorRequired]
    public ProjectView View { get; set; } = null!;

    /// <summary>The project's commands and current edit permission.</summary>
    [Parameter, EditorRequired]
    public SessionActions Actions { get; set; } = null!;

    /// <summary>Removes the dialog after native focus restoration.</summary>
    [Parameter]
    public EventCallback OnClose { get; set; }

    private EditMode Mode => _mode ?? View.EditMode;

    private string Grid => _grid ?? View.Grid;

    private string Explanation => Mode switch
    {
        EditMode.Slip => "Place clips freely. Alt+Left and Alt+Right move clips by 10 ms.",
        EditMode.Shuffle => "Snap to the grid and close gaps when deleting clips.",
        _ => "Snap clips to the selected grid and leave gaps when deleting.",
    };

    private static SegmentItem GridItem(string id)
    {
        string label = id switch { "auto" => "Auto", "bar" => "Bar", _ => id };
        return new SegmentItem(id, $"Grid {label}", Label: label);
    }

    /// <summary>Stages a mode without changing the saved subdivision.</summary>
    internal void ChooseMode(string mode)
    {
        if (!_busy)
        {
            _mode = Enum.Parse<EditMode>(mode);
        }
    }

    /// <summary>Choosing a grid in Slip restores snapping. Shuffle retains its gap-closing behaviour.</summary>
    internal void ChooseGrid(string grid)
    {
        if (!_busy)
        {
            _grid = grid;
            if (Mode == EditMode.Slip)
            {
                _mode = EditMode.Grid;
            }
        }
    }

    /// <summary>Submits the changed fields together and leaves the dialog open on refusal.</summary>
    internal async Task ApplyAsync()
    {
        if (!_open || _busy || !Actions.CanEdit)
        {
            return;
        }
        if (Mode == View.EditMode && Grid == View.Grid)
        {
            _open = false;
            return;
        }
        _busy = true;
        try
        {
            EditResult result = await Actions.SetPlacement(Mode == View.EditMode ? null : Mode, Grid == View.Grid ? null : Grid);
            _open = !result.Succeeded;
            _error = result.Refusal;
        }
        finally
        {
            _busy = false;
        }
    }
}
