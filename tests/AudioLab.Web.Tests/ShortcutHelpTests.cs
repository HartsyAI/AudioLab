using AudioLab.Web.Screens;
using AudioLab.Web.Services;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Tests;

/// <summary>Checks the shortcut reference against the live registry.</summary>
public sealed class ShortcutHelpTests
{
    /// <summary>A new registered command appears automatically, with its platform-specific chord and scope.</summary>
    [Fact]
    public async Task ShowsEveryRegisteredCommandAndFiltersByPanelCommandAndKey()
    {
        using HttpClient http = new() { BaseAddress = new Uri("http://localhost/") };
        RenderedMarkup help = await RenderedMarkup.StartAsync<ShortcutHelp>(
            new Dictionary<string, object?>(), services => SessionServices.Add(services, http));
        foreach (Shortcut shortcut in Shortcuts.All)
        {
            Assert.Contains(shortcut.Name, help.Texts);
            Assert.Contains(shortcut.Display, help.Texts);
        }
        int before = help.Texts.Count;
        await help.RaiseAsync("oninput", new ChangeEventArgs { Value = " Piano ROLL " });
        Assert.Contains(Shortcuts.RollCopy.Name, help.Texts.Skip(before));
        Assert.DoesNotContain(Shortcuts.Undo.Name, help.Texts.Skip(before));
        before = help.Texts.Count;
        await help.RaiseAsync("oninput", new ChangeEventArgs { Value = Shortcuts.Undo.Display });
        Assert.Contains(Shortcuts.Undo.Name, help.Texts.Skip(before));
        before = help.Texts.Count;
        await help.RaiseAsync("oninput", new ChangeEventArgs { Value = "Rename track" });
        Assert.Contains(Shortcuts.RenameTrack.Display, help.Texts.Skip(before));
        await help.RaiseAsync("oninput", new ChangeEventArgs { Value = "never a command" });
        Assert.Contains(help.Markup, markup => markup.Contains("No matching shortcuts.", StringComparison.Ordinal));
        await help.DisposeServicesAsync();
    }
}
