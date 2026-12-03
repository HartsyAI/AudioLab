using System.Reflection;
using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Web.Interop;
using AudioLab.Web.Pages;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.Extensions.DependencyInjection;

namespace AudioLab.Web.Tests;

/// <summary>The page's wires to the section and group menu: its keys reach the menu, and its edits reach the server as one command each.</summary>
/// <remarks>Each test fails when its wire is taken out of <see cref="SessionPage"/>: the key is not taken, or nothing is sent.</remarks>
public sealed class SessionPageArrangementTests
{
    /// <summary>S on the open page sends one section_add inside a gesture that is ended.</summary>
    [Fact]
    public async Task TheAddSectionKeySendsOneCommandFromThePage()
    {
        (RenderedMarkup render, SessionPage page, FakeProjectHub hub) = await OpenPageAsync(Song.Empty().With(Song.NewTrack("t1")));

        bool handled = await render.Dispatcher.InvokeAsync(() => Press(page, new KeyChord("s", false, false, false)));
        await render.RunAsync(() => Task.CompletedTask);

        Assert.True(handled);
        (string command, string _, string? gesture) = Assert.Single(hub.Sent);
        Assert.Equal("section_add", command);
        Assert.Contains($"end song {gesture}", hub.Calls);
        await render.DisposeServicesAsync();
    }

    /// <summary>G on the open page sends one group_create with the selected track.</summary>
    [Fact]
    public async Task TheNewGroupKeySendsOneCommandWithTheSelectedTrack()
    {
        (RenderedMarkup render, SessionPage page, FakeProjectHub hub) = await OpenPageAsync(Song.Empty().With(Song.NewTrack("t1")));
        SessionSelection selection = (SessionSelection)typeof(SessionPage)
            .GetProperty("Selection", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
        await render.RunAsync(() => selection.SelectTrack(TrackId.From("t1")));

        bool handled = await render.Dispatcher.InvokeAsync(() => Press(page, new KeyChord("g", false, false, false)));
        await render.RunAsync(() => Task.CompletedTask);

        Assert.True(handled);
        (string command, string json, string? _) = Assert.Single(hub.Sent);
        Assert.Equal("group_create", command);
        CreateGroup sent = Assert.IsType<CreateGroup>(CoreCommands.CreateRegistry().Parse(command, json).Command);
        Assert.Equal([TrackId.From("t1")], sent.Tracks);
        await render.DisposeServicesAsync();
    }

    private static bool Press(SessionPage page, KeyChord chord) =>
        (bool)typeof(SessionPage).GetMethod("Press", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, [chord])!;

    private static async Task<(RenderedMarkup Render, SessionPage Page, FakeProjectHub Hub)> OpenPageAsync(ProjectDocument document)
    {
        FakeProjectHub hub = new() { JoinDocument = ProjectJson.Write(document), Reply = new(true, false, 1, [], []) };
        HttpClient http = new() { BaseAddress = new Uri("http://example.test/") };
        RenderedMarkup render = await RenderedMarkup.StartAsync<SessionPage>(
            new Dictionary<string, object?> { ["Id"] = "song" },
            services =>
            {
                services.AddSingleton<IProjectHubFactory>(new FakeHubFactory(hub));
                services.AddSingleton<IAutomationModeRules, ScreenAutomationModes>();
                SessionServices.Add(services, http);
            });
        return (render, (SessionPage)render.Instance!, hub);
    }
}
