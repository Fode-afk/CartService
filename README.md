# Cart Service

Shopping cart microservice for the **MigApp** marketplace. It stores buyer carts (including anonymous ones), keeps item availability in sync with catalog and inventory data, and exposes cart state over gRPC.

## Features

- Add, change quantity, remove items, clear the cart, and remove unavailable items.
- Anonymous carts and merging a guest cart into a user's cart after login.
- Automatic suspension and restoration of items when a product's markets, visibility or stock change.
- Local read models (snapshots) of catalog and inventory data, updated from other services' events.
- Two-level cart cache (in-memory L1 + Redis L2) invalidated by domain events.
- Background jobs: cleanup of stale anonymous carts and deleted snapshots, bulk item synchronization.

## Tech stack

| Area | Technology |
|---|---|
| Platform | .NET, ASP.NET Core |
| API | gRPC (`cart.v1`) |
| Architecture | DDD, CQRS, MediatR, Result pattern |
| Storage | SQL Server, EF Core |
| Messaging | MassTransit, RabbitMQ, EF Outbox/Inbox |
| Caching | FusionCache (L1 + Redis L2 + backplane) |
| Background jobs | Hangfire |
| Validation | FluentValidation |
| Observability | OpenTelemetry |
| Testing | xUnit, FluentAssertions, NSubstitute, Testcontainers, Respawn |

## Architecture

```
CartService.Api             gRPC server, Result -> RpcException mapping
CartService.Application     commands, queries, validators, integration event handlers
CartService.Domain          Cart aggregate, CartItem, snapshots, domain events
CartService.Infrastructure  EF Core, MassTransit consumers, cache, Hangfire jobs, behaviors
```

### Command pipeline

```
Tracing -> Validation -> ConcurrencyRetry -> Handler
```

`ConcurrencyRetryBehavior` retries a command on `DbUpdateConcurrencyException` (optimistic concurrency on the cart `Version`) and returns `Cart.Conflict` after three failed attempts. For message consumers, retries are handled by MassTransit.

### Domain events

Events are dispatched as pre-commit and post-commit from `AppDbContext.SaveChangesAsync`. Events marked with `ICartCacheInvalidatingEvent` evict the buyer's cached cart after the commit.

## Domain model

- **Cart**: a buyer's cart with a market, an anonymity flag, up to 100 distinct items and a `Version` for optimistic concurrency.
- **CartItem**: a product variant with quantity. It can be suspended for one or more reasons and is available only when it has none.
- **SuspensionReason**: `MarketUnavailable`, `OutOfStock`, `Unpublished`.
- **Snapshots**: `ProductSnapshot`, `ProductVariantSnapshot`, `ProductVariantInventorySnapshot`. They are versioned, protected from resurrection by late messages (tombstones) and hidden by a global query filter once deleted.

### Business rules

- A new item cannot have zero quantity or exceed available stock.
- Decreasing quantity is always allowed, even if stock dropped below the cart quantity.
- A suspended item cannot be modified but can be removed.
- `ChangeCartItemQuantity` with quantity `0` removes the item.
- Removing a non-existent item via `RemoveCartItem` succeeds (idempotent).

## gRPC API

Contract: [`cart.proto`](<path/to/cart.proto>), package `cart.v1`.

| Method | Description |
|---|---|
| `AddCartItem` | Add an item (creates an anonymous cart if none exists) |
| `ChangeCartItemQuantity` | Change quantity; `0` removes the item |
| `RemoveCartItem` | Remove an item |
| `RemoveUnavailableCartItems` | Remove all suspended items |
| `ClearCart` | Remove all items |
| `GetCart` | Get the cart |

Every method returns a `CartResponse` with the current cart state.

### Errors

Failures are returned as `RpcException`:

- `Status.Detail` and the `error-code` trailer carry the error code (for example `Cart.NotFound`).
- `error-details-bin` (JSON) carries error data, such as `max` for `CartItem.MaxQuantityReached`.
- `validation-errors-bin` (JSON) carries validation failures.

| ErrorType | gRPC StatusCode |
|---|---|
| `NotFound` | `NotFound` |
| `InvalidArgument` | `InvalidArgument` |
| `FailedPrecondition` | `FailedPrecondition` |
| `Aborted` (version conflict) | `Aborted` |
| `Unavailable` | `Unavailable` |
| `Internal` and others | `Internal` / `Unknown` |

Clients should rely on `error-code`, not on message text.

> Authentication is handled by the API Gateway. The service trusts `buyer_id` from the request body and must only be reachable from the internal network.

## Integration

### Consumed events

| Source | Effect |
|---|---|
| User created | Create the cart or clear the anonymous flag |
| User market changed | Update cart market, suspend/restore items |
| Product created / visibility / markets / deleted | Update `ProductSnapshot`, trigger item synchronization |
| Product variant created / deleted | Update `ProductVariantSnapshot` |
| Inventory updated / deleted | Update `ProductVariantInventorySnapshot`, trigger item suspension |

Handlers are idempotent: snapshot versions reject stale and duplicate messages, and a delete arriving before a create produces a tombstone.

### Published messages

Internal recalculation requests (`SuspendProductCartItemsRequested`, `SuspendInventoryCartItemRequested`, `SyncCartItemsMarketRequested`) are published through the EF Outbox in the same transaction as the state change.

## Background jobs

| Job | Purpose |
|---|---|
| `CleanupAnonymousCartsJob` | Deletes anonymous carts inactive longer than the retention period |
| `CleanupDeletedSnapshotsJob` | Purges expired snapshot tombstones |
| `SyncCartItemsMarketJob` | Re-evaluates item availability after a product's markets change |
| `SuspendProductCartItemsJob` | Suspends/restores items when product visibility changes or the product is deleted |
| `SuspendInventoryCartItemJob` | Suspends/restores items when stock runs out or returns |

Per-product and per-variant jobs use a custom Hangfire filter to prevent concurrent runs for the same argument.

## Getting started

### Prerequisites

- .NET SDK `<version>`
- SQL Server
- RabbitMQ
- Redis
- Docker (for running tests)

### Configuration

| Key | Description |
|---|---|
| `ConnectionStrings:Database` | SQL Server connection string |
| `ConnectionStrings:Redis` | Redis connection string |
| `Cache:UseRedis` | Defaults to `true`; set `false` only for tests/local runs |
| `RabbitMQ:Host/Port/VirtualHost/Username/Password` | Broker settings |
| `AnonymousCartsCleanup:*` | Cron, retention period, batch size |

### Run

```bash
dotnet run --project src/CartService.Api
```

## Testing

```bash
dotnet test
```

| Level | What it covers |
|---|---|
| Unit | Domain model, validators, mappers, behaviors, dispatcher |
| Integration | Handlers, consumers' commands and jobs against real SQL Server (Testcontainers) |
| Functional | Full gRPC API in-process with `WebApplicationFactory`, MassTransit test harness, fake clock |

Integration and functional tests start SQL Server in Docker; broker and Redis are replaced in functional tests.

## License

<License>