using System.Net.Http.Json;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Aspire.Hosting.Minecraft;

/// <summary>
/// Reports the state Aspire knows for each monitored resource to the Minecraft worker.
/// The worker cannot detect a stopped container with a TCP probe, because Aspire's local
/// proxy keeps accepting connections on the resource's port.
/// </summary>
internal sealed class ResourceStateReporter(
    MinecraftServerResource server,
    ResourceNotificationService notifications,
    ILogger<ResourceStateReporter> logger) : BackgroundService
{
    // Re-sent periodically so a restarted worker catches up.
    private static readonly TimeSpan ReportInterval = TimeSpan.FromSeconds(3);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (server.WorkerBuilder is not { } worker)
            return;

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        var endpoint = new EndpointReference(worker.Resource, "http");
        using var timer = new PeriodicTimer(ReportInterval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                if (!endpoint.IsAllocated)
                    continue;

                var states = new Dictionary<string, bool>();
                foreach (var name in server.MonitoredResourceNames)
                {
                    if (notifications.TryGetCurrentState(name, out var current))
                        states[name] = IsUp(current.Snapshot);
                }

                try
                {
                    using var response = await http.PostAsJsonAsync($"{endpoint.Url}/resource-states", states, stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    // Expected until the worker is listening; the next tick retries.
                    logger.LogDebug(ex, "Could not report resource states to the Minecraft worker");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    internal static bool IsUp(CustomResourceSnapshot snapshot) =>
        snapshot.State?.Text == KnownResourceStates.Running
        && snapshot.HealthStatus != HealthStatus.Unhealthy;
}
