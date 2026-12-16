using CartService.Infrastructure.Data;
using CartService.Infrastructure.Messaging.Consumers;
using CartService.Infrastructure.Messaging; 
using MassTransit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using migApp.Shared.Telemetry;

namespace CartService.FunctionalTests;

internal sealed class CartApiFactory(string connectionString, TimeProvider time) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.UseSetting("ConnectionStrings:Database", connectionString);
        builder.UseSetting("Cache:UseRedis", "false");
        builder.UseSetting("Observability:Enabled", "false");
        builder.UseSetting("Observability:OtlpExporterEnabled", "false");

        builder.UseSetting("RabbitMQ:Host", "localhost");
        builder.UseSetting("RabbitMQ:Port", "5672");
        builder.UseSetting("RabbitMQ:VirtualHost", "/");
        builder.UseSetting("RabbitMQ:Username", "guest");
        builder.UseSetting("RabbitMQ:Password", "guest");

        builder.ConfigureTestServices(services =>
        {  
            services.RemoveAll<TimeProvider>();
            services.AddSingleton(time);

            services.AddMassTransitTestHarness();

            services.TryAddSingleton<IHandlerMetrics, NoOpHandlerMetrics>();

            foreach (var d in services.Where(d =>
                d.ImplementationType?.Name == "BackgroundJobServerHostedService").ToList())
                services.Remove(d);
        });
    }
}