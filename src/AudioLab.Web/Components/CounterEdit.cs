using System.Globalization;
using AudioLab.Web.Session;

namespace AudioLab.Web.Components;

/// <summary>How a counter cell is edited: a click swaps it for typing, and a cell with a <see cref="Range"/> also drags and steps.</summary>
/// <remarks>The owner keeps one instance while nothing it holds changes, so the counter's cells compare equal between redraws.</remarks>
public sealed class CounterEdit
{
    /// <summary>What the cell sets, as a screen reader says it, such as Tempo.</summary>
    public required string Name { get; init; }

    /// <summary>Why a typed text cannot be sent, in one sentence, or null when it can.</summary>
    public required Func<string, string?> Check { get; init; }

    /// <summary>Sends a typed text that <see cref="Check"/> accepted.</summary>
    public required Func<string, Task> Commit { get; init; }

    /// <summary>Whether the cell does nothing now; it stays focusable and says why.</summary>
    public bool Disabled { get; init; }

    /// <summary>Why the cell does nothing now.</summary>
    public string? Reason { get; init; }

    /// <summary>The bounds and step of a number cell, which a vertical drag and the arrow keys move; null for a cell that is only typed.</summary>
    public NumberRange? Range { get; init; }

    /// <summary>The number the cell shows, when it has a <see cref="Range"/>.</summary>
    public double Number { get; init; }

    /// <summary>Writes a number as the cell shows it, for a drag in progress.</summary>
    public Func<double, string> Format { get; init; } = value => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Sends a number the cell was dragged or stepped to.</summary>
    public Func<double, Task> Send { get; init; } = _ => Task.CompletedTask;
}
