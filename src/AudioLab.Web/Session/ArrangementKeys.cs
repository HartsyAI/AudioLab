using AudioLab.Web.Interop;

namespace AudioLab.Web.Session;

/// <summary>The hook between the page key listener and the section and group menus: the menus set a handler while they are shown.</summary>
public sealed class ArrangementKeys
{
    /// <summary>Runs the command of a key chord and says whether it took it; null while no menus are shown.</summary>
    public Func<KeyChord, bool>? Handler { get; set; }

    /// <summary>Receives selection commands while the range tool is open.</summary>
    public Func<KeyChord, bool>? RangeHandler { get; set; }

    /// <summary>Offers a key chord to the range tool and the menus.</summary>
    public bool Handle(KeyChord chord) => RangeHandler?.Invoke(chord) == true || Handler?.Invoke(chord) == true;
}
