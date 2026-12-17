using CartService.Infrastructure.Data;
using CartService.Infrastructure.DomainEvents;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Respawn;
using Respawn.Graph;
using Testcontainers.MsSql;
using Xunit;

namespace CartService.Tests.Infrastructure;

public sealed class SqlServerFixture : IAsyncLifetime
{
    private readonly MsSqlContainer _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    private Respawner _respawner = null!;

    public string ConnectionString => _container.GetConnectionString();

    internal AppDbContext CreateContext(params IInterceptor[] interceptors) =>
        CreateContext(new NoOpDomainEventsDispatcher(), interceptors);

    internal AppDbContext CreateContext(IDomainEventsDispatcher dispatcher, params IInterceptor[] interceptors)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(_container.GetConnectionString())
            .AddInterceptors(interceptors)
            .Options;

        return new AppDbContext(options, dispatcher);
    }

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        await using (var context = CreateContext())
            await context.Database.MigrateAsync();

        await using var connection = new SqlConnection(_container.GetConnectionString());
        await connection.OpenAsync();

        _respawner = await Respawner.CreateAsync(connection, new RespawnerOptions
        {
            DbAdapter = DbAdapter.SqlServer,
            TablesToIgnore = [new Table(Schemas.CartWrite, "__EFMigrationsHistory")]
        });
    }

    public async Task ResetAsync()
    {
        await using var connection = new SqlConnection(_container.GetConnectionString());
        await connection.OpenAsync();
        await _respawner.ResetAsync(connection);
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}