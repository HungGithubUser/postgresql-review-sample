using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Orders.Tests;

/// <summary>The whole service as Program.cs builds it, with one stand-in replaced.</summary>
public sealed class ServiceHost(Action<IServiceCollection> replace) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.ConfigureTestServices(replace);

    /// <summary>Starts the service and gives it some time. Returns true when it stopped by itself.</summary>
    public async Task<bool> StopsByItselfWithinAsync(TimeSpan time)
    {
        var stopping = Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        try { await Task.Delay(time, stopping); return false; }
        catch (OperationCanceledException) { return true; }
    }
}
