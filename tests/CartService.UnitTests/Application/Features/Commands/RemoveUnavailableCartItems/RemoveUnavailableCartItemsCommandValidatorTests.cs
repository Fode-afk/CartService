using CartService.Application.Features.Commands.RemoveUnavailableCartItems;
using CartService.Domain.Errors;
using FluentValidation.TestHelper;

namespace CartService.UnitTests.Application.Features.Commands.RemoveUnavailableCartItems;

public class RemoveUnavailableCartItemsCommandValidatorTests
{
    private readonly RemoveUnavailableCartItemsCommandValidator _validator = new();

    [Fact]
    public void Validate_WhenBuyerIdIsValid_ShouldHaveNoErrors()
    {
        // Arrange
        var command = new RemoveUnavailableCartItemsCommand(Guid.NewGuid());

        // Act
        var result = _validator.TestValidate(command);

        // Assert
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Validate_WhenBuyerIdIsEmpty_ShouldHaveInvalidIdError()
    {
        // Arrange
        var command = new RemoveUnavailableCartItemsCommand(Guid.Empty);

        // Act
        var result = _validator.TestValidate(command);

        // Assert
        result.ShouldHaveValidationErrorFor(x => x.BuyerId).WithErrorCode(CartErrorCodes.InvalidId);
    }
}