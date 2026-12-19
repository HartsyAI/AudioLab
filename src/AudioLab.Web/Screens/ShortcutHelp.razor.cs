using AudioLab.Web.Services;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>Searchable keyboard reference drawn from the same registry as the editor.</summary>
public sealed partial class ShortcutHelp
{
    private bool _open = true;
    private string _query = string.Empty;

    /// <summary>Removes the reference once the browser has restored focus.</summary>
    [Parameter]
    public EventCallback OnClose { get; set; }

    private string Search => _query.Trim();

    private IEnumerable<IGrouping<string, Shortcut>> Groups => Shortcuts.All
        .Where(item => Matches(item.Name) || Matches(item.Display) || Matches(Heading(item.Scope)))
        .GroupBy(item => Heading(item.Scope))
        .OrderBy(group => group.Key == Heading(Shortcuts.Session) ? 0 : 1);

    private static string Heading(string scope) => scope switch
    {
        Shortcuts.Session => "Session",
        Shortcuts.Projects => "Projects",
        Shortcuts.PianoRoll => "Piano roll",
        Shortcuts.Media => "Media",
        Shortcuts.Effects => "Effects",
        Shortcuts.Drums => "Drums",
        Shortcuts.Controls => "Controls",
        Shortcuts.Automation => "Automation",
        Shortcuts.Markers => "Markers",
        Shortcuts.Lyrics => "Lyrics",
        _ => scope,
    };

    private bool Matches(string value) => value.Contains(Search, StringComparison.OrdinalIgnoreCase);

    private void ChangeOpen(bool open) => _open = open;

    private void Close() => ChangeOpen(false);
}
