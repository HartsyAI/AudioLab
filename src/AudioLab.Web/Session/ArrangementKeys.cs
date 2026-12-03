using AudioLab.Web.Interop;

namespace AudioLab.Web.Session;

/// <summary>The hook between the page key listener and the section and group menus: the menus set a handler while they are shown.</summary>
public sealed class ArrangementKeys
{
    /// <summary>Runs the command of a key chord and says whether it took it; null while no menus are shown.</summary>
    public Func<KeyChord, bool>? Handler { get; set; }

    /// <summary>Offers a key chord to the menus and says whether they took it.</summary>
    public bool Handle(KeyChord chord) => Handler?.Invoke(chord) ?? false;
}
