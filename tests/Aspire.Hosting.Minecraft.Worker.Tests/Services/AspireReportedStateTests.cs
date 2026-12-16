using System.Net;
using System.Net.Sockets;
using Aspire.Hosting.Minecraft.Worker.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Aspire.Hosting.Minecraft.Worker.Tests.Services;

/// <summary>
/// Aspire's local proxy keeps accepting TCP connections after the container behind it stops,
/// so the state reported by the AppHost must be able to overrule a successful TCP probe.
/// </summary>
public class AspireReportedStateTests : IDisposable
{
    private const string Prefix = "ASPIRE_RESOURCE_REPORTEDSTATECACHE";
    private readonly TcpListener _proxy = new(IPAddress.Loopback, 0);

    public AspireReportedStateTests()
    {
        _proxy.Start();
        Environment.SetEnvironmentVariable($"{Prefix}_TYPE", "Redis");
        Environment.SetEnvironmentVariable($"{Prefix}_HOST", "127.0.0.1");
        Environment.SetEnvironmentVariable($"{Prefix}_PORT", ((IPEndPoint)_proxy.LocalEndpoint).Port.ToString());
    }

    [Fact]
    public async Task TcpResource_FollowsStateReportedByAppHost_WhileProxyStillAccepts()
    {
        using var services = new ServiceCollection().AddHttpClient().BuildServiceProvider();
        var monitor = new AspireResourceMonitor(
            NullLogger<AspireResourceMonitor>.Instance, services.GetRequiredService<IHttpClientFactory>());
        monitor.DiscoverResources();

        Assert.Equal(ResourceStatus.Healthy, await PollAsync());

        monitor.ReportState("ReportedStateCache", isUp: false);
        Assert.Equal(ResourceStatus.Unhealthy, await PollAsync());

        monitor.ReportState("ReportedStateCache", isUp: true);
        Assert.Equal(ResourceStatus.Healthy, await PollAsync());

        async Task<ResourceStatus> PollAsync()
        {
            await monitor.PollHealthAsync();
            return monitor.Resources["reportedstatecache"].Status;
        }
    }

    public void Dispose()
    {
        _proxy.Stop();
        foreach (var suffix in new[] { "TYPE", "HOST", "PORT" })
            Environment.SetEnvironmentVariable($"{Prefix}_{suffix}", null);
    }
}
