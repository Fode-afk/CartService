using CartService.Domain.DomainEvents;
using CartService.Domain.Primitives;
using FluentAssertions;
using migApp.Shared.Domain.Primitives;

namespace CartService.UnitTests.Architecture;

public class DomainEventsTests
{
    private static readonly HashSet<Type> NotInvalidatingCache = [];

    public static IEnumerable<Type> AllEventTypes() =>
        typeof(CartClearedDomainEvent).Assembly
            .GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false }
                        && typeof(IDomainEvent).IsAssignableFrom(t));

    public static IEnumerable<object[]> AllEvents() => AllEventTypes().Select(t => new object[] { t });

    [Fact]
    public void DomainEvents_ShouldBeFoundInDomainAssembly()
    {
        // Arrange & Act & Assert
        AllEventTypes().Should().HaveCountGreaterThan(5);
    }

    [Fact]
    public void EveryDomainEvent_ShouldInvalidateCartCache_UnlessExplicitlyExcluded()
    {
        // Act
        var missing = AllEventTypes()
            .Where(t => !NotInvalidatingCache.Contains(t))
            .Where(t => !typeof(ICartCacheInvalidatingEvent).IsAssignableFrom(t))
            .Select(t => t.Name)
            .ToList();

        // Assert
        missing.Should().BeEmpty();
    }

    [Fact]
    public void ExcludedEvents_ShouldStillExist()
    {
        // Arrange & Act & Assert
        NotInvalidatingCache.Should().OnlyContain(t => AllEventTypes().Contains(t));
    }
}
