using CartService.Api.Grpc.V1;
using CartService.Application.DependencyInjection;
using CartService.Infrastructure.DependencyInjection;
using migApp.Shared.Logging;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseMigAppSerilog("CartService");

builder.Services
    .AddApplication()
    .AddInfrastructure(builder.Configuration);

var app = builder.Build();

//await app.MigrateDatabaseAsync();
//await app.SeedDatabaseAsync();

if (!app.Environment.IsEnvironment("Testing"))
{
    app.RegisterRecurringJobs();
}

app.UseSerilogRequestLogging();

app.UseHttpsRedirection();

app.MapGrpcService<GrpcServer>();
app.MapGrpcHealthChecksService();

app.Run();