using CartService.Application.Features.Commands.RemoveCartItem;
using CartService.Domain.Errors;
using FluentAssertions;
using FluentValidation.TestHelper;

namespace CartService.UnitTests.Application.Features.Commands.RemoveCartItem;

public class RemoveCartItemCommandValidatorTests
{
    private readonly RemoveCartItemCommandValidator _validator = new();

    [Fact]
    public void Validate_WhenCommandIsValid_ShouldHaveNoErrors()
    {
        // Arrange
        var command = new RemoveCartItemCommand(Guid.NewGuid(), Guid.NewGuid());

        // Act
        var result = _validator.TestValidate(command);

        // Assert
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Validate_WhenBuyerIdIsEmpty_ShouldHaveInvalidIdError()
    {
        // Arrange
        var command = new RemoveCartItemCommand(Guid.Empty, Guid.NewGuid());

        // Act
        var result = _validator.TestValidate(command);

        // Assert
        result.ShouldHaveValidationErrorFor(x => x.BuyerId).WithErrorCode(CartErrorCodes.InvalidId);
        result.ShouldNotHaveValidationErrorFor(x => x.VariantId);
    }

    [Fact]
    public void Validate_WhenVariantIdIsEmpty_ShouldHaveInvalidIdError()
    {
        // Arrange
        var command = new RemoveCartItemCommand(Guid.NewGuid(), Guid.Empty);

        // Act
        var result = _validator.TestValidate(command);

        // Assert
        result.ShouldHaveValidationErrorFor(x => x.VariantId).WithErrorCode(CartErrorCodes.InvalidId);
        result.ShouldNotHaveValidationErrorFor(x => x.BuyerId);
    }

    [Fact]
    public void Validate_WhenBothIdsAreEmpty_ShouldReportEachOfThem()
    {
        // Arrange
        var command = new RemoveCartItemCommand(Guid.Empty, Guid.Empty);

        // Act
        var result = _validator.TestValidate(command);

        // Assert
        result.Errors.Should().HaveCount(2);
    }
}