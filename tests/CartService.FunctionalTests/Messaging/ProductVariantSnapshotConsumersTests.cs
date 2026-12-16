using CartService.Domain.Errors;
using FluentAssertions;
using FluentAssertions.Execution;
using Grpc.Core;
using migApp.Shared.Dtos.ProductVariant;
using migApp.Shared.Messaging.IntegrationEvents.ProductVariants;

namespace CartService.FunctionalTests.Messaging;

[Collection(ApiCollection.Name)]
public class ProductVariantSnapshotConsumersTests(ApiFixture api) : MessagingTestBase(api)
{
    private Task Created(Guid variantId, Guid productId, long version) =>
        PublishAndWaitAsync(
            new ProductVariantCreatedIntegrationEvent(
                variantId, 
                productId, 
                "",
                new DimensionsDto(0, 0, 0, ""),
                new WeightDto(0, ""),
                "",
                false,
                [],
                version),
            m => m.ProductVariantId == variantId);

    private Task Deleted(Guid variantId, long version) =>
        PublishAndWaitAsync(
            new ProductVariantDeletedIntegrationEvent(variantId, Guid.Empty, version),
            m => m.ProductVariantId == variantId);

    //[Fact]
    //public async Task VariantCreated_ShouldStoreSnapshotWithFieldsFromMessage()
    //{
    //    // Arrange
    //    var variantId = Guid.NewGuid();
    //    var productId = Guid.NewGuid();
    //
    //    // Act
    //    await Created(variantId, productId, version: 3);
    //
    //    // Assert
    //    await EventuallyAsync(async () =>
    //    {
    //        var snapshot = (await VariantSnapshotsAsync(variantId)).Should().ContainSingle().Subject;
    //        using var _ = new AssertionScope();
    //        snapshot.ProductId.Should().Be(productId);
    //        snapshot.Version.Should().Be(3);
    //        snapshot.IsDeleted.Should().BeFalse();
    //    });
    //}
    //
    //[Fact]
    //public async Task VariantCreated_ShouldMakeVariantAvailableForAddCartItem()
    //{
    //    // Arrange
    //    var catalog = await SeedCatalogAsync(withVariant: false);
    //    var buyer = Guid.NewGuid();
    //    var before = await FailureOf(Client.AddCartItemAsync(Add(buyer, catalog.VariantId)));
    //    before.ShouldBe(StatusCode.NotFound, ProductVariantSnapshotErrors.NotFound());
    //
    //    // Act
    //    await Created(catalog.VariantId, catalog.ProductId, version: 1);
    //
    //    // Assert
    //    await EventuallyAsync(async () =>
    //    {
    //        var response = await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 2));
    //        response.Items.Should().ContainSingle().Which.ProductId.Should().Be(catalog.ProductId.ToString());
    //    });
    //}
    //
    //[Fact]
    //public async Task VariantCreated_WhenDeliveredTwice_ShouldKeepSingleSnapshot()
    //{
    //    // Arrange
    //    var variantId = Guid.NewGuid();
    //    var productId = Guid.NewGuid();
    //
    //    // Act
    //    await Created(variantId, productId, 1);
    //    await Created(variantId, productId, 1);
    //
    //    // Assert
    //    await EventuallyAsync(async () =>
    //        (await VariantSnapshotsAsync(variantId)).Should().ContainSingle());
    //}
    //
    //[Fact]
    //public async Task VariantCreated_ForSeveralVariantsOfOneProduct_ShouldStoreEachSeparately()
    //{
    //    // Arrange
    //    var productId = Guid.NewGuid();
    //    var first = Guid.NewGuid();
    //    var second = Guid.NewGuid();
    //
    //    // Act
    //    await Created(first, productId, 1);
    //    await Created(second, productId, 1);
    //
    //    // Assert
    //    await EventuallyAsync(async () =>
    //    {
    //        (await VariantSnapshotsAsync(first)).Should().ContainSingle().Which.ProductId.Should().Be(productId);
    //        (await VariantSnapshotsAsync(second)).Should().ContainSingle().Which.ProductId.Should().Be(productId);
    //    });
    //}
    //
    //[Fact]
    //public async Task VariantDeleted_ShouldMarkSnapshotDeletedWithCurrentTime()
    //{
    //    // Arrange
    //    var catalog = await SeedCatalogAsync();
    //
    //    // Act
    //    await Deleted(catalog.VariantId, version: 6);
    //
    //    // Assert
    //    await EventuallyAsync(async () =>
    //    {
    //        var snapshot = (await VariantSnapshotsAsync(catalog.VariantId)).Should().ContainSingle().Subject;
    //        using var _ = new AssertionScope();
    //        snapshot.IsDeleted.Should().BeTrue();
    //        snapshot.DeletedAt.Should().Be(Time.GetUtcNow());
    //        snapshot.Version.Should().Be(6);
    //        snapshot.ProductId.Should().Be(catalog.ProductId);
    //    });
    //}
    //
    //[Fact]
    //public async Task VariantDeleted_ShouldMakeVariantUnavailableForAddCartItem()
    //{
    //    // Arrange
    //    var catalog = await SeedCatalogAsync();
    //    await Client.AddCartItemAsync(Add(Guid.NewGuid(), catalog.VariantId));
    //
    //    // Act
    //    await Deleted(catalog.VariantId, 6);
    //
    //    // Assert
    //    await EventuallyAsync(async () =>
    //    {
    //        var failure = await FailureOf(Client.AddCartItemAsync(Add(Guid.NewGuid(), catalog.VariantId)));
    //        failure.ShouldBe(StatusCode.NotFound, ProductVariantSnapshotErrors.NotFound());
    //    });
    //}
    //
    //[Fact]
    //public async Task VariantDeleted_ShouldNotChangeItemsAlreadyInCarts()
    //{
    //    // Arrange
    //    var catalog = await SeedCatalogAsync();
    //    var buyer = Guid.NewGuid();
    //    await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 2));
    //
    //    // Act
    //    await Deleted(catalog.VariantId, 6);
    //
    //    // Assert
    //    await EventuallyAsync(async () =>
    //        (await VariantSnapshotsAsync(catalog.VariantId)).Single().IsDeleted.Should().BeTrue());
    //    (await Client.GetCartAsync(Get(buyer))).Items.Should().ContainSingle().Which.IsAvailable.Should().BeTrue();
    //}
    //
    //[Fact]
    //public async Task VariantDeleted_WhenVersionIsOlderThanSnapshot_ShouldBeIgnored()
    //{
    //    // Arrange
    //    var catalog = await SeedCatalogAsync();
    //
    //    // Act
    //    await Deleted(catalog.VariantId, version: 3);
    //
    //    // Assert
    //    var response = await Client.AddCartItemAsync(Add(Guid.NewGuid(), catalog.VariantId));
    //    using var _ = new AssertionScope();
    //    response.Items.Should().ContainSingle();
    //    (await VariantSnapshotsAsync(catalog.VariantId)).Single().IsDeleted.Should().BeFalse();
    //}
    //
    //[Fact]
    //public async Task VariantDeleted_WhenDeliveredTwice_ShouldDeleteOnce()
    //{
    //    // Arrange
    //    var catalog = await SeedCatalogAsync();
    //
    //    // Act
    //    await Deleted(catalog.VariantId, 6);
    //    await EventuallyAsync(async () =>
    //        (await VariantSnapshotsAsync(catalog.VariantId)).Single().IsDeleted.Should().BeTrue());
    //    var deletedAt = (await VariantSnapshotsAsync(catalog.VariantId)).Single().DeletedAt;
    //
    //    Time.Advance(TimeSpan.FromMinutes(1));
    //    await Deleted(catalog.VariantId, 6);
    //
    //    // Assert
    //    (await VariantSnapshotsAsync(catalog.VariantId)).Single().DeletedAt.Should().Be(deletedAt);
    //}
    //
    //[Fact]
    //public async Task VariantDeleted_ArrivingBeforeCreated_ShouldKeepVariantDeleted()
    //{
    //    // Arrange
    //    var catalog = await SeedCatalogAsync(withVariant: false);
    //
    //    // Act
    //    await Deleted(catalog.VariantId, version: 7);
    //    await Created(catalog.VariantId, catalog.ProductId, version: 1);
    //
    //    // Assert
    //    await EventuallyAsync(async () =>
    //    {
    //        var snapshot = (await VariantSnapshotsAsync(catalog.VariantId)).Should().ContainSingle().Subject;
    //        snapshot.IsDeleted.Should().BeTrue();
    //    });
    //
    //    var failure = await FailureOf(Client.AddCartItemAsync(Add(Guid.NewGuid(), catalog.VariantId)));
    //    failure.ShouldBe(StatusCode.NotFound, ProductVariantSnapshotErrors.NotFound());
    //}
    //
    //[Fact]
    //public async Task VariantCreatedThenDeleted_ShouldEndDeleted()
    //{
    //    // Arrange
    //    var catalog = await SeedCatalogAsync(withVariant: false);
    //
    //    // Act
    //    await Created(catalog.VariantId, catalog.ProductId, 1);
    //    await Deleted(catalog.VariantId, 2);
    //
    //    // Assert
    //    await EventuallyAsync(async () =>
    //        (await VariantSnapshotsAsync(catalog.VariantId)).Should().ContainSingle().Which.IsDeleted.Should().BeTrue());
    //}
    //
    //[Fact]
    //public async Task VariantDeleted_ShouldNotAffectOtherVariants()
    //{
    //    // Arrange
    //    var deleted = await SeedCatalogAsync();
    //    var kept = await SeedCatalogAsync();
    //
    //    // Act
    //    await Deleted(deleted.VariantId, 6);
    //
    //    // Assert
    //    await EventuallyAsync(async () =>
    //        (await VariantSnapshotsAsync(deleted.VariantId)).Single().IsDeleted.Should().BeTrue());
    //    (await VariantSnapshotsAsync(kept.VariantId)).Single().IsDeleted.Should().BeFalse();
    //}
}