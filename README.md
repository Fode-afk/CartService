# CartService

A shopping cart microservice for the **MigApp** marketplace, built with .NET 10.

CartService manages authenticated and anonymous shopping carts, synchronizes product availability with Catalog and Inventory services, and exposes its functionality through gRPC.

## Features

- Shopping cart management: add, update, remove, and clear items.
- Anonymous shopping carts and guest cart merging after authentication.
- Automatic item suspension and restoration based on product visibility, market availability, and inventory changes.
- Local read models (snapshots) synchronized through integration events.
- Two-level caching with in-memory L1 and Redis L2, including cache invalidation.
- Optimistic concurrency control to prevent lost updates.
- Reliable message publishing using the transactional Outbox pattern.
- Background processing with Hangfire.
- Automated cleanup of anonymous carts and expired snapshots.

## Tech Stack

| Area               | Technology                                                    |
| ------------------ | ------------------------------------------------------------- |
| Platform           | .NET 10, ASP.NET Core                                         |
| API                | gRPC                                                          |
| Architecture       | DDD, CQRS, MediatR, Result Pattern                            |
| Database           | Microsoft SQL Server, Entity Framework Core                   |
| Messaging          | MassTransit, RabbitMQ, EF Core Outbox/Inbox                   |
| Caching            | FusionCache, Redis                                            |
| Background Jobs    | Hangfire                                                      |
| Validation         | FluentValidation                                              |
| Observability      | OpenTelemetry                                                 |
| Testing            | xUnit, FluentAssertions, NSubstitute, Testcontainers, Respawn |
| CI/CD              | GitHub Actions                                                |
| Container Registry | GitHub Container Registry (GHCR)                              |
| Code Quality       | SonarQube Cloud, CodeQL                                       |

## Architecture

The solution follows a layered architecture with clear separation of responsibilities.

```text
CartService.Api
    gRPC endpoints and exception mapping

CartService.Application
    Commands, queries, validators and integration event handlers

CartService.Domain
    Cart aggregate, entities, snapshots and domain events

CartService.Infrastructure
    EF Core, MassTransit consumers, caching,
    Hangfire jobs and infrastructure behaviors
```

### Command Pipeline

```text
Tracing -> Validation -> ConcurrencyRetry -> Handler
```

`ConcurrencyRetryBehavior` handles optimistic concurrency conflicts caused by `DbUpdateConcurrencyException`.

It retries a command up to three times and returns `Cart.Conflict` if all attempts fail.

Message consumer retries are handled separately by MassTransit.

### Domain Events

Domain events are dispatched before and after database commits through `AppDbContext.SaveChangesAsync`.

Events implementing `ICartCacheInvalidatingEvent` trigger cache eviction after a successful commit.

## Domain Model

### Main Entities

- **Cart** — a buyer's shopping cart, containing a market, an anonymity flag, up to 100 distinct items, and a version used for optimistic concurrency.
- **CartItem** — a product variant with a requested quantity and zero or more suspension reasons.
- **SuspensionReason** — describes why an item is unavailable:
  - `MarketUnavailable`
  - `OutOfStock`
  - `Unpublished`

### Snapshots

CartService maintains local snapshots of external data:

- `ProductSnapshot`
- `ProductVariantSnapshot`
- `ProductVariantInventorySnapshot`

Snapshots are versioned and protected against stale messages and entity resurrection through tombstones.

Deleted snapshots are hidden by a global EF Core query filter and can be purged after their retention period.

### Business Rules

- A new item cannot have zero quantity or exceed available stock.
- Decreasing an item's quantity is always allowed, even if current stock is lower than the cart quantity.
- Suspended items cannot be modified but can be removed.
- Changing an item's quantity to zero removes it.
- Removing a non-existent item is idempotent and succeeds.

## gRPC API

The service exposes the `cart.v1` gRPC contract.

| Method                       | Description                                              |
| ---------------------------- | -------------------------------------------------------- |
| `AddCartItem`                | Adds an item and creates an anonymous cart if necessary. |
| `ChangeCartItemQuantity`     | Changes quantity; zero removes the item.                 |
| `RemoveCartItem`             | Removes an item.                                         |
| `RemoveUnavailableCartItems` | Removes all suspended items.                             |
| `ClearCart`                  | Removes all cart items.                                  |
| `GetCart`                    | Retrieves the current cart.                              |

Every method returns a `CartResponse` containing the current cart state.

### Error Handling

Failures are mapped to gRPC `RpcException` responses.

| Error Type            | gRPC Status Code       |
| --------------------- | ---------------------- |
| `NotFound`            | `NotFound`             |
| `InvalidArgument`     | `InvalidArgument`      |
| `FailedPrecondition`  | `FailedPrecondition`   |
| `Aborted`             | `Aborted`              |
| `Unavailable`         | `Unavailable`          |
| `Internal` and others | `Internal` / `Unknown` |

Additional error information is returned through gRPC trailers:

- `error-code` — machine-readable error code.
- `error-details-bin` — JSON containing additional error details.
- `validation-errors-bin` — JSON containing validation failures.

Clients should rely on error codes rather than human-readable message text.

> **Security note:** Authentication is handled by the API Gateway. CartService trusts the `buyer_id` supplied in requests and must only be accessible through trusted internal infrastructure.

## Integration

### Consumed Events

| Source Event                        | Effect                                                                   |
| ----------------------------------- | ------------------------------------------------------------------------ |
| User created                        | Creates the user's cart or converts an anonymous cart.                   |
| User market changed                 | Updates the cart market and re-evaluates item availability.              |
| Product created / updated / deleted | Updates `ProductSnapshot` and triggers item synchronization.             |
| Product variant created / deleted   | Updates `ProductVariantSnapshot`.                                        |
| Inventory updated / deleted         | Updates inventory snapshots and triggers item suspension or restoration. |

Event handlers are designed to be idempotent.

Snapshot versions reject stale and duplicate messages. Tombstones prevent deleted entities from being recreated by late-arriving events.

### Published Messages

Internal recalculation requests are published through the EF Core Outbox in the same transaction as the corresponding state change.

Examples:

- `SuspendProductCartItemsRequested`
- `SuspendInventoryCartItemRequested`
- `SyncCartItemsMarketRequested`

## Background Jobs

| Job                           | Purpose                                                                  |
| ----------------------------- | ------------------------------------------------------------------------ |
| `CleanupAnonymousCartsJob`    | Removes anonymous carts inactive beyond the retention period.            |
| `CleanupDeletedSnapshotsJob`  | Purges expired snapshot tombstones.                                      |
| `SyncCartItemsMarketJob`      | Re-evaluates availability after product market changes.                  |
| `SuspendProductCartItemsJob`  | Suspends or restores items after product visibility changes or deletion. |
| `SuspendInventoryCartItemJob` | Suspends or restores items when inventory changes.                       |

Per-product and per-variant jobs use a custom Hangfire filter to prevent concurrent execution for the same argument.

## Getting Started

### Prerequisites

- .NET 10 SDK
- Microsoft SQL Server
- RabbitMQ
- Redis
- Docker (required for integration and functional tests)

### Configuration

The service uses configuration from ASP.NET Core configuration providers.

| Configuration Key            | Description                                |
| ---------------------------- | ------------------------------------------ |
| `ConnectionStrings:Database` | SQL Server connection string.              |
| `ConnectionStrings:Redis`    | Redis connection string.                   |
| `Cache:UseRedis`             | Enables Redis caching; defaults to `true`. |
| `RabbitMQ:Host`              | RabbitMQ host.                             |
| `RabbitMQ:Port`              | RabbitMQ port.                             |
| `RabbitMQ:VirtualHost`       | RabbitMQ virtual host.                     |
| `RabbitMQ:Username`          | RabbitMQ username.                         |
| `RabbitMQ:Password`          | RabbitMQ password.                         |
| `AnonymousCartsCleanup:*`    | Anonymous cart cleanup job settings.       |

For local development, provide configuration through user secrets or environment variables.

Do not commit passwords, tokens, or production connection strings to source control.

### Run Locally

From the repository root:

```bash
dotnet restore
dotnet build
dotnet run --project CartService.Api/CartService.Api.csproj
```

Make sure the required infrastructure services are available and the application is configured before starting it.

## Docker Image

Published images are available through GitHub Container Registry.

**Image:** `ghcr.io/fode-afk/cartservice`

Pull the latest image:

```bash
docker pull ghcr.io/fode-afk/cartservice:latest
```

Pull a specific release:

```bash
docker pull ghcr.io/fode-afk/cartservice:1.0.1
```

Available version tags include:

- `latest`
- `1.0.1`
- `v1.0.1`

The image exposes:

- `8080` — HTTP
- `8081` — additional ASP.NET Core endpoint

The container runs as a non-root user.

> The Docker image requires application configuration and access to its infrastructure dependencies before it can be used.

## Database Migrations

Production database migrations are managed separately from application startup using an EF Core Migration Bundle.

This keeps schema changes explicit and allows migrations to be executed as a separate deployment step before rolling out a new application version.

## Testing

Run the complete test suite from the repository root:

```bash
dotnet test
```

| Test Level        | Coverage                                                                        |
| ----------------- | ------------------------------------------------------------------------------- |
| Unit Tests        | Domain model, validators, mappers, behaviors and dispatching logic.             |
| Integration Tests | Application handlers, message consumers and background jobs against SQL Server. |
| Functional Tests  | gRPC API, MassTransit test harness and end-to-end application behavior.         |

Integration and functional tests use SQL Server through Testcontainers. External messaging and caching dependencies are replaced where appropriate in functional tests.

## CI/CD

GitHub Actions automates the build, testing and Docker image publishing process.

### Continuous Integration

- Restore and build the solution.
- Run unit, integration and functional tests.
- Generate code coverage reports.
- Analyze code with SonarQube Cloud.
- Run CodeQL security analysis.
- Build the Docker image.

### Continuous Delivery

On pushes to `main` and published GitHub Releases:

- Build the production Docker image.
- Publish the image to GitHub Container Registry.
- Generate version-specific image tags.

## License

This project is licensed under the MIT License. See the [LICENSE](LICENSE) file for details.
