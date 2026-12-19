using System.Text.Json;
using AudioLab.Core.Api;
using AudioLab.Server.Configuration;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace AudioLab.Server;

/// <summary>In the Swarm executable the parent holds the sole writer of an otherwise unused stdin pipe (D107).</summary>
internal sealed class ChildLifetime(AudioLabOptions options, IHostApplicationLifetime lifetime, IServer server) : BackgroundService
{
    /// <inheritdoc />
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        if (options.Door.Kind == DoorKind.Swarm && !Console.IsInputRedirected)
        {
            throw new InvalidOperationException("The Swarm child requires a dedicated standard input pipe from its parent.");
        }
        return base.StartAsync(cancellationToken);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.Door.Kind == DoorKind.Swarm)
        {
            using CancellationTokenRegistration ready = lifetime.ApplicationStarted.Register(ReportPort);
            await WatchAsync(Console.OpenStandardInput(), lifetime.StopApplication, stoppingToken);
        }
    }

    private void ReportPort()
    {
        if (server.Features.Get<IServerAddressesFeature>()?.Addresses is { Count: 1 } addresses
            && Uri.TryCreate(addresses.Single(), UriKind.Absolute, out Uri? address)
            && address.Scheme == "http" && address.Host == "127.0.0.1" && address.Port > 0)
        {
            Console.WriteLine(JsonSerializer.Serialize(new ChildReady(address.Port), ApiJsonContext.Default.ChildReady));
        }
    }

    internal static async Task WatchAsync(Stream input, Action stop, CancellationToken stoppingToken)
    {
        // Console reads can block synchronously and ignore cancellation. Keep one background thread out of the
        // request pool and let normal host shutdown finish even if the parent still holds the write handle.
        Task read = Task.Factory.StartNew(() => Read(input), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        await read.WaitAsync(stoppingToken);
        if (!stoppingToken.IsCancellationRequested)
        {
            stop();
        }
    }

    private static void Read(Stream input)
    {
        try
        {
            // EOF means exit or loss of the parent. A byte also stops the child. There is no command protocol here.
            input.ReadByte();
        }
        catch (IOException)
        {
            // A broken pipe is the same loss of ownership as EOF.
        }
    }
}
