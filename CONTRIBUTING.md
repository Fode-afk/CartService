# Contributing to CartService

Thank you for your interest in contributing to CartService!

Contributions of all kinds are welcome, including bug fixes, improvements, documentation updates, tests, and feature proposals.

Before contributing, please read our [Code of Conduct](CODE_OF_CONDUCT.md).

## Getting Started

1. Fork the repository.
2. Clone your fork:
   ```bash
   git clone https://github.com/<your-username>/CartService.git
   cd CartService
   ```
3. Add the upstream repository:
   ```bash
   git remote add upstream https://github.com/Fode-afk/CartService.git
   ```
4. Make sure you have the required prerequisites:
   - .NET 10 SDK
   - Microsoft SQL Server
   - RabbitMQ
   - Redis
   - Docker (for integration and functional tests)

For additional setup and configuration details, see the [README](README.md).

## Development Workflow

CartService follows a Git Flow-inspired branching strategy.

| Branch | Purpose |
|---|---|
| `main` | Stable, released versions |
| `develop` | Integration branch for upcoming changes |
| `feature/*` | New features |
| `fix/*` | Bug fixes |
| `docs/*` | Documentation changes |
| `release/*` | Release preparation |
| `hotfix/*` | Urgent production fixes |

### Creating a Branch

Create feature and fix branches from `develop`:

```bash
git checkout develop
git pull upstream develop
git checkout -b feature/your-feature-name
```

Use an appropriate prefix for your contribution:

- `feature/` — new functionality.
- `fix/` — bug fixes.
- `docs/` — documentation changes.

## Making Changes

Please follow these guidelines when contributing:

- Keep changes focused and avoid unrelated modifications.
- Follow the existing architecture and coding conventions.
- Prefer clear, descriptive names.
- Keep business logic in the appropriate application or domain layer.
- Add or update tests when changing application behavior.
- Avoid introducing unnecessary dependencies.
- Do not commit secrets, credentials, connection strings, or local configuration files.
- Update documentation when changing public APIs, configuration, or application behavior.

## Code Style

- Follow standard C# and .NET naming conventions.
- Use nullable reference types appropriately.
- Prefer asynchronous APIs for I/O operations.
- Pass `CancellationToken` through asynchronous application operations where applicable.
- Use dependency injection instead of manually constructing infrastructure dependencies.
- Keep domain logic independent of infrastructure concerns.
- Use the existing Result pattern and error handling conventions.

## Testing

Before submitting a pull request, run the relevant tests.

Run the complete test suite from the solution root:

```bash
dotnet test
```

CartService uses three testing levels:

| Test Level | Purpose |
|---|---|
| Unit Tests | Domain logic, validators, behaviors, and other isolated components. |
| Integration Tests | Application handlers, consumers, and jobs interacting with infrastructure. |
| Functional Tests | gRPC API and application behavior through the hosting pipeline. |

Integration and functional tests use Docker-based SQL Server Testcontainers.

Make sure all relevant tests pass before submitting your changes.

## Commit Messages

Use clear and descriptive commit messages.

We recommend the Conventional Commits format:

```text
<type>: <description>
```

Common types:

| Type | Purpose |
|---|---|
| `feat` | New functionality |
| `fix` | Bug fix |
| `docs` | Documentation changes |
| `test` | Adding or updating tests |
| `refactor` | Code restructuring without behavior changes |
| `perf` | Performance improvements |
| `build` | Build system or dependency changes |
| `ci` | CI/CD changes |
| `chore` | Maintenance tasks |

Examples:

```text
feat: add cart item quantity validation
fix: handle concurrent cart updates
docs: improve project README
test: cover anonymous cart cleanup
ci: add Docker image publishing workflow
```

## Pull Requests

1. Push your branch to your fork.
2. Open a pull request against the `develop` branch.
3. Provide a clear description of the problem and proposed solution.
4. Reference related issues when applicable.
5. Include relevant test coverage.
6. Ensure that all required CI checks pass.

For larger changes, consider opening an issue first to discuss the proposed approach.

Pull requests should be focused, reasonably sized, and ready for review.

## Reporting Bugs and Requesting Features

- Use GitHub Issues to report bugs or propose enhancements.
- Search existing issues before creating a new one.
- Include steps to reproduce bugs, expected behavior, and actual behavior.
- For feature requests, explain the use case and expected benefits.

## Questions

If you have questions or need clarification, open a GitHub Issue or start a discussion in the repository.

Thank you for helping improve CartService!
