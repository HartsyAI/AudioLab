using AudioLab.Web.Interop;

namespace AudioLab.Web.Tests;

/// <summary>A pointer tracker that a test moves and releases by hand, for a drag on a control without a browser.</summary>
internal sealed class DrivenPointer : IPointerTracker
{
    private Action<double, double>? _move;

    private Action<double, double>? _end;

    /// <inheritdoc />
    public bool Shift => false;

    /// <inheritdoc />
    public void Begin(Action<double, double> move, Action<double, double> end, Action cancel)
    {
        (_move, _end) = (move, end);
    }

    /// <inheritdoc />
    public void Stop()
    {
        (_move, _end) = (null, null);
    }

    /// <summary>Moves the pointer to a place on the page, as a drag does.</summary>
    public void Move(double x, double y) => _move?.Invoke(x, y);

    /// <summary>Lets go of the pointer at a place on the page.</summary>
    public void Release(double x, double y) => _end?.Invoke(x, y);
}
