using CartService.Tests.Infrastructure;
using Grpc.Net.Client;
using Microsoft.Extensions.Time.Testing;
using CartGrpc = CartService.Api.Grpc.V1.Protos.CartService;

namespace CartService.FunctionalTests;

public sealed class ApiFixture : IAsyncLifetime
{
    public SqlServerFixture Db { get; } = new();
    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
    public CartGrpc.CartServiceClient Client { get; private set; } = null!;

    private CartApiFactory _factory = null!;
    private GrpcChannel _channel = null!;

    public IServiceProvider Services => _factory.Services;

    public async ValueTask InitializeAsync()
    {
        await Db.InitializeAsync();

        _factory = new CartApiFactory(Db.ConnectionString, Time);
        var http = _factory.CreateDefaultClient(new ResponseVersionHandler());
        _channel = GrpcChannel.ForAddress(http.BaseAddress!, new GrpcChannelOptions { HttpClient = http });
        Client = new CartGrpc.CartServiceClient(_channel);
    }

    public async ValueTask DisposeAsync()
    {
        _channel.Dispose();
        await _factory.DisposeAsync();
        await Db.DisposeAsync();
    }

    private sealed class ResponseVersionHandler : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            var response = await base.SendAsync(request, ct);
            response.Version = request.Version;
            return response;
        }
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "Api";
}