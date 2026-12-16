using CartService.Application.Features.Commands.AddCartItem;
using CartService.Domain.Errors;
using FluentAssertions;
using FluentValidation.TestHelper;

namespace CartService.UnitTests.Application.Features.Commands.AddCartItem;

public class AddCartItemCommandValidatorTests
{
    private readonly AddCartItemCommandValidator _validator = new();

    private static AddCartItemCommand ValidCommand() =>
        new(BuyerId: Guid.NewGuid(), VariantId: Guid.NewGuid(), Quantity: 1, Market: "DE");

    [Fact]
    public void Validate_WhenCommandIsValid_ShouldHaveNoErrors()
    {
        // Arrange
        var command = ValidCommand();

        // Act
        var result = _validator.TestValidate(command);

        // Assert
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Validate_WhenBuyerIdIsEmpty_ShouldHaveInvalidIdError()
    {
        // Arrange
        var command = ValidCommand() with { BuyerId = Guid.Empty };

        // Act
        var result = _validator.TestValidate(command);

        // Assert
        result.ShouldHaveValidationErrorFor(x => x.BuyerId)
            .WithErrorCode(CartErrorCodes.InvalidId);
    }

    [Fact]
    public void Validate_WhenVariantIdIsEmpty_ShouldHaveInvalidIdError()
    {
        // Arrange
        var command = ValidCommand() with { VariantId = Guid.Empty };

        // Act
        var result = _validator.TestValidate(command);

        // Assert
        result.ShouldHaveValidationErrorFor(x => x.VariantId)
            .WithErrorCode(CartErrorCodes.InvalidId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void Validate_WhenQuantityIsNotPositive_ShouldHaveInvalidQuantityError(int quantity)
    {
        // Arrange
        var command = ValidCommand() with { Quantity = quantity };

        // Act
        var result = _validator.TestValidate(command);

        // Assert
        result.ShouldHaveValidationErrorFor(x => x.Quantity)
            .WithErrorCode(CartItemErrorCodes.InvalidQuantity);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    [InlineData(int.MaxValue)]
    public void Validate_WhenQuantityIsPositive_ShouldNotHaveQuantityError(int quantity)
    {
        // Arrange
        var command = ValidCommand() with { Quantity = quantity };

        // Act
        var result = _validator.TestValidate(command);

        // Assert
        result.ShouldNotHaveValidationErrorFor(x => x.Quantity);
    }

    [Fact]
    public void Validate_WhenSeveralFieldsAreInvalid_ShouldReportEachOfThem()
    {
        // Arrange
        var command = new AddCartItemCommand(Guid.Empty, Guid.Empty, 0, "DE");

        // Act
        var result = _validator.TestValidate(command);

        // Assert
        result.Errors.Should().HaveCount(3);
    }
}