using System.Net;
using AudioLab.Core.Api;
using AudioLab.Core.Model;
using AudioLab.Web.Interop;
using AudioLab.Web.Screens;
using AudioLab.Web.Services;
using Microsoft.Extensions.DependencyInjection;

namespace AudioLab.Web.Tests;

/// <summary>Checks how the export dialog handles a failed or interrupted render.</summary>
public sealed class ExportDialogTests
{
    /// <summary>Closing the project aborts the active download. A repeated submit never starts a second render.</summary>
    [Fact]
    public async Task LeavingTheProjectCancelsTheOnlyPendingRender()
    {
        using HttpClient http = new() { BaseAddress = new Uri("http://localhost/") };
        PendingDownload download = new();
        RenderedMarkup dialog = await RenderedMarkup.StartAsync<ExportDialog>(
            new Dictionary<string, object?> { ["Project"] = ProjectId.From("song") },
            services =>
            {
                SessionServices.Add(services, http);
                services.AddSingleton<IExportDownload>(download);
            });

        Task pending = dialog.RaiseAsync("onsubmit", EventArgs.Empty);
        await download.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await dialog.RaiseAsync("onsubmit", EventArgs.Empty);
        await dialog.RunAsync(dialog.Component<ExportDialog>().Dispose);
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(download.Token.IsCancellationRequested);
        Assert.Equal(1, download.Count);
        await dialog.DisposeServicesAsync();
    }

    /// <summary>A refusal reaches the user and releases the pending request so the same project can be retried.</summary>
    [Fact]
    public async Task ARefusedExportShowsTheReasonAndCanBeRetried()
    {
        using HttpClient http = new() { BaseAddress = new Uri("http://localhost/") };
        BusyDownload download = new();
        ProjectId project = ProjectId.From("song");
        RenderedMarkup dialog = await RenderedMarkup.StartAsync<ExportDialog>(
            new Dictionary<string, object?> { ["Project"] = project },
            services =>
            {
                SessionServices.Add(services, http);
                services.AddSingleton<IExportDownload>(download);
            });

        await dialog.RaiseAsync("onsubmit", EventArgs.Empty);
        Assert.Contains("Another mix is rendering.", dialog.Texts);
        await dialog.RaiseAsync("onsubmit", EventArgs.Empty);
        Assert.Equal([project, project], download.Projects);
        await dialog.DisposeServicesAsync();
    }

    private sealed class PendingDownload : IExportDownload
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationToken Token { get; private set; }

        public int Count { get; private set; }

        public Task SaveAsync(ProjectId project, bool stems, ExportRequest request, CancellationToken cancellationToken)
        {
            Count++;
            Token = cancellationToken;
            Started.TrySetResult();
            return Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }

    private sealed class BusyDownload : IExportDownload
    {
        public List<ProjectId> Projects { get; } = [];

        public Task SaveAsync(ProjectId project, bool stems, ExportRequest request, CancellationToken cancellationToken)
        {
            Projects.Add(project);
            throw new ApiException(HttpStatusCode.TooManyRequests, "Another mix is rendering.");
        }
    }
}
