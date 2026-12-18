using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Jobs;
using CartService.Application.Interfaces.Metrics;
using CartService.Infrastructure.Behaviours;
using CartService.Infrastructure.Data;
using CartService.Infrastructure.DependencyInjection;
using CartService.Infrastructure.DomainEvents;
using CartService.Infrastructure.Jobs;
using CartService.Infrastructure.Messaging;
using CartService.Infrastructure.Messaging.Consumers;
using CartService.Infrastructure.Messaging.IntegrationEvents;
using CartService.Infrastructure.Observability;
using Hangfire;
using Hangfire.SqlServer;
using MassTransit;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using migApp.Shared.Behaviours;
using migApp.Shared.Caching;
using migApp.Shared.Domain.Primitives;
using migApp.Shared.Grpc;
using migApp.Shared.Messaging;
using migApp.Shared.Telemetry;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using RabbitMQ.Client;
using ZiggyCreatures.Caching.Fusion;

namespace CartService.Infrastructure.DependencyInjection;

public static class InfrastructureExtensions
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration) =>
        services
            .AddServices()
            .AddDatabase(configuration)
            .AddHangfire(configuration)
            .AddCache(configuration)
            .AddGrpcServices()
            .AddHealth(configuration)
            .AddMessaging()
            .AddIntegrationEventHandlers()
            .AddObservability(configuration)
            .AddBehaviours();

    private static IServiceCollection AddServices(this IServiceCollection services) =>
        services.AddScoped<IDomainEventsDispatcher, DomainEventsDispatcher>();

    private static IServiceCollection AddDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        string connectionString = configuration.GetConnectionString("Database")
            ?? throw new InvalidOperationException("Connection string 'Database' is missing");

        services.AddDbContext<AppDbContext>(options =>
            options.UseSqlServer(connectionString, sqlOptions =>
                sqlOptions.MigrationsHistoryTable("__EFMigrationsHistory", Schemas.CartWrite)));

        services.AddScoped<IAppDbContext>(provider => provider.GetRequiredService<AppDbContext>());

        return services;
    }

    private static IServiceCollection AddHangfire(this IServiceCollection services, IConfiguration configuration)
    {
        string connectionString = configuration.GetConnectionString("Database")
           ?? throw new InvalidOperationException("Connection string 'Database' is missing");

        services.AddHangfire(config => config
           .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
           .UseSimpleAssemblyNameTypeSerializer()
           .UseRecommendedSerializerSettings()
           .UseSqlServerStorage(connectionString, new SqlServerStorageOptions
           {
               SchemaName = Schemas.Hangfire,
               PrepareSchemaIfNecessary = true,
               UseRecommendedIsolationLevel = true,
               DisableGlobalLocks = true,
               CommandBatchMaxTimeout = TimeSpan.FromMinutes(5),
               SlidingInvisibilityTimeout = TimeSpan.FromMinutes(5),
               QueuePollInterval = TimeSpan.Zero
           }));

        services.AddHangfireServer();

        services.AddOptions<SuspendProductCartItemsOptions>()
            .Bind(configuration.GetSection(SuspendProductCartItemsOptions.SectionName))
            .Validate(
                o => o.BatchSize > 0,
                $"{nameof(SuspendProductCartItemsOptions.BatchSize)} must be greater than 0.")
            .Validate(
                o => o.MaxConcurrencyAttempts > 0,
                $"{nameof(SuspendProductCartItemsOptions.MaxConcurrencyAttempts)} must be greater than 0.")
            .ValidateOnStart();

        services.AddScoped<ISuspendProductCartItemsJob, SuspendProductCartItemsJob>();

        services.AddOptions<SuspendInventoryCartItemOptions>()
            .Bind(configuration.GetSection(SuspendInventoryCartItemOptions.SectionName))
            .Validate(
                o => o.BatchSize > 0,
                $"{nameof(SuspendInventoryCartItemOptions.BatchSize)} must be greater than 0.")
            .Validate(
                o => o.MaxConcurrencyAttempts > 0,
                $"{nameof(SuspendInventoryCartItemOptions.MaxConcurrencyAttempts)} must be greater than 0.")
            .ValidateOnStart();

        services.AddScoped<ISuspendInventoryCartItemJob, SuspendInventoryCartItemJob>();

        services.AddOptions<SyncCartItemsMarketOptions>()
            .Bind(configuration.GetSection(SyncCartItemsMarketOptions.SectionName))
            .Validate(
                o => o.BatchSize > 0,
                $"{nameof(SyncCartItemsMarketOptions.BatchSize)} must be greater than 0.")
            .Validate(
                o => o.MaxConcurrencyAttempts > 0,
                $"{nameof(SyncCartItemsMarketOptions.MaxConcurrencyAttempts)} must be greater than 0.")
            .ValidateOnStart();

        services.AddScoped<ISyncCartItemsMarketJob, SyncCartItemsMarketJob>();

        services.AddOptions<AnonymousCartsCleanupOptions>()
           .Bind(configuration.GetSection(AnonymousCartsCleanupOptions.SectionName))
           .Validate(
               o => Cronos.CronExpression.TryParse(o.CronExpression, Cronos.CronFormat.Standard, out _),
               $"{nameof(AnonymousCartsCleanupOptions.CronExpression)} must be a valid 5-field cron expression.")
           .Validate(o => o.RetentionPeriod > TimeSpan.Zero,
               $"{nameof(AnonymousCartsCleanupOptions.RetentionPeriod)} must be greater than 0.")
           .Validate(o => o.BatchSize > 0,
               $"{nameof(AnonymousCartsCleanupOptions.BatchSize)} must be greater than 0.")
           .Validate(o => o.BatchDelay >= TimeSpan.Zero,
                $"{nameof(AnonymousCartsCleanupOptions.BatchDelay)} must be greater than or equal to 0.")
           .ValidateOnStart();

        services.AddScoped<ICleanupAnonymousCartsJob, CleanupAnonymousCartsJob>();

        services.AddOptions<DeletedSnapshotsCleanupOptions>()
           .Bind(configuration.GetSection(DeletedSnapshotsCleanupOptions.SectionName))
           .Validate(
               o => Cronos.CronExpression.TryParse(o.CronExpression, Cronos.CronFormat.Standard, out _),
               $"{nameof(DeletedSnapshotsCleanupOptions.CronExpression)} must be a valid 5-field cron expression.")
           .Validate(o => o.RetentionPeriod > TimeSpan.Zero,
               $"{nameof(DeletedSnapshotsCleanupOptions.RetentionPeriod)} must be greater than 0.")
           .Validate(o => o.BatchSize > 0,
               $"{nameof(DeletedSnapshotsCleanupOptions.BatchSize)} must be greater than 0.")
           .Validate(o => o.BatchDelay >= TimeSpan.Zero,
                $"{nameof(AnonymousCartsCleanupOptions.BatchDelay)} must be greater than or equal to 0.")
           .ValidateOnStart();

        services.AddScoped<ICleanupDeletedSnapshotsJob, CleanupDeletedSnapshotsJob>();

        return services;
    }

    private static IServiceCollection AddCache(this IServiceCollection services, IConfiguration configuration)
    {
        var fusionCache = services
            .AddFusionCache()
            .WithOptions(options =>
            {
                options.DefaultEntryOptions = new FusionCacheEntryOptions
                {
                    Duration = TimeSpan.FromMinutes(5),
                    IsFailSafeEnabled = false,
                    AllowBackgroundDistributedCacheOperations = true,
                    AllowBackgroundBackplaneOperations = true,
                    SkipBackplaneNotifications = false,
                    JitterMaxDuration = TimeSpan.Zero,
                    FactorySoftTimeout = TimeSpan.FromMilliseconds(300),
                    FactoryHardTimeout = TimeSpan.FromSeconds(3)
                };
            })
            .WithSerializer(new JsonFusionCacheSerializer());

        if (configuration.GetValue("Cache:UseRedis", defaultValue: true))
        {
            var redisConnection = configuration.GetConnectionString("Redis")
                ?? throw new InvalidOperationException("Redis connection string is missing");

            services.AddStackExchangeRedisCache(options =>
            {
                options.Configuration = redisConnection;
                options.InstanceName = "CartService:";
            });

            fusionCache
                .WithDistributedCache(sp => sp.GetRequiredService<IDistributedCache>())
                .WithStackExchangeRedisBackplane(o => o.Configuration = redisConnection);
        }

        return services;
    }

    private static IServiceCollection AddGrpcServices(this IServiceCollection services)
    {
        services.AddGrpc(options => options.Interceptors.Add<GrpcExceptionInterceptor>());
        return services;
    }

    private static IServiceCollection AddHealth(this IServiceCollection services, IConfiguration configuration)
    {
        var databaseConnectionString = configuration.GetConnectionString("Database")
            ?? throw new InvalidOperationException("Connection string 'Database' is missing");

        var rabbitMq = configuration
            .GetSection(RabbitMqOptions.SectionName)
            .Get<RabbitMqOptions>()
                ?? throw new InvalidOperationException("RabbitMQ configuration is missing.");

        var healthChecks = services.AddGrpcHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy("Service is running"))
            .AddSqlServer(
                connectionString: databaseConnectionString,
                name: "mssql",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready"])
            .AddRabbitMQ(
                factory: async sp =>
                {
                    var factory = new ConnectionFactory()
                    {
                        HostName = rabbitMq.Host,
                        Port = rabbitMq.Port,
                        VirtualHost = rabbitMq.VirtualHost,
                        UserName = rabbitMq.Username,
                        Password = rabbitMq.Password
                    };
                    return await factory.CreateConnectionAsync();
                },
                name: "rabbitmq",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready"]);

        if (configuration.GetValue("Cache:UseRedis", defaultValue: true))
        {
            var redisConnectionString = configuration.GetConnectionString("Redis")
                ?? throw new InvalidOperationException("Redis connection string is missing");

            healthChecks.AddRedis(
                redisConnectionString: redisConnectionString,
                name: "redis",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready"]);
        }

        return services;
    }

    private static IServiceCollection AddMessaging(this IServiceCollection services)
    {
        services
           .AddOptions<RabbitMqOptions>()
           .BindConfiguration(RabbitMqOptions.SectionName)
           .Validate(
               options => !string.IsNullOrWhiteSpace(options.Host),
               "RabbitMQ:Host is required.")
           .Validate(
               options => options.Port > 0,
               "RabbitMQ:Port must be greater than zero.")
           .Validate(
               options => !string.IsNullOrWhiteSpace(options.Username),
               "RabbitMQ:Username is required.")
           .Validate(
               options => !string.IsNullOrWhiteSpace(options.Password),
               "RabbitMQ:Password is required.")
           .ValidateOnStart();

        services.AddMassTransit(x =>
        {
            x.SetEndpointNameFormatter(new KebabCaseEndpointNameFormatter("cart-service", false));

            x.AddConsumersFromNamespaceContaining<ConsumersAssemblyMarker>();

            x.AddEntityFrameworkOutbox<AppDbContext>(o =>
            {
                o.UseSqlServer();
                o.UseBusOutbox();
            });

            x.AddConfigureEndpointsCallback((context, name, cfg) =>
            {
                cfg.UseConcurrencyRetry();
                cfg.UseEntityFrameworkOutbox<AppDbContext>(context);
            });
            
            x.UsingRabbitMq((context, cfg) =>
            {
                var options = context
                    .GetRequiredService<IOptions<RabbitMqOptions>>()
                    .Value;

                cfg.Host(options.Host,
                    options.Port,
                    options.VirtualHost,
                    host =>
                    {
                        host.Username(options.Username);
                        host.Password(options.Password);
                    });

                cfg.ConfigureEndpoints(context);
            });
        });

        return services;
    }

    private static IServiceCollection AddIntegrationEventHandlers(this IServiceCollection services) =>
        services.Scan(scan => scan
            .FromAssemblies(typeof(IntegrationEventsAssemblyMarker).Assembly)
            .AddClasses(classes => classes.AssignableTo(typeof(IPreCommitDomainEventHandler<>)))
            .AsImplementedInterfaces()
            .WithScopedLifetime());

    private static IServiceCollection AddObservability(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        if (!configuration.GetValue("Observability:Enabled", defaultValue: true))
            return services;

        var otlpEndpoint = configuration["Otlp:Endpoint"]
            ?? throw new InvalidOperationException("OtlpEndpoint is not configured");

        services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService("CartService"))
            .UseOtlpExporter(OtlpExportProtocol.Grpc, new Uri(otlpEndpoint))
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation(opts =>
                    opts.Filter = ctx =>
                        !ctx.Request.Path.StartsWithSegments("/health"))
                .AddHttpClientInstrumentation()
                .AddFusionCacheInstrumentation()
                .AddSource(HandlerTelemetry.SourceName)
                .AddSource("MassTransit")
                .AddSource("CartService"))
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddFusionCacheInstrumentation()
                .AddRuntimeInstrumentation()
                .AddMeter(HandlerMetrics.MeterName)
                .AddMeter("MassTransit")
                .AddMeter(CartServiceMetrics.MeterName));

        services.AddSingleton<IHandlerMetrics, HandlerMetrics>();
        services.AddSingleton<ICartMetrics, CartServiceMetrics>();

        return services;
    }

    private static IServiceCollection AddBehaviours(this IServiceCollection services) =>
        services
            .AddTransient(typeof(IPipelineBehavior<,>), typeof(TracingBehaviour<,>))
            .AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>))
            .AddTransient(typeof(IPipelineBehavior<,>), typeof(ConcurrencyRetryBehavior<,>));
}