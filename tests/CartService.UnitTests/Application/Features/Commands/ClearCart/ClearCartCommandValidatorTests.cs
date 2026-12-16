using CartService.Application.Features.Commands.ClearCart;
using CartService.Domain.Errors;
using FluentValidation.TestHelper;

namespace CartService.UnitTests.Application.Features.Commands.ClearCart;

public class ClearCartCommandValidatorTests
{
    private readonly ClearCartCommandValidator _validator = new();

    [Fact]
    public void Validate_WhenBuyerIdIsValid_ShouldHaveNoErrors()
    {
        // Arrange
        var command = new ClearCartCommand(Guid.NewGuid());

        // Act
        var result = _validator.TestValidate(command);

        // Assert
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Validate_WhenBuyerIdIsEmpty_ShouldHaveInvalidIdError()
    {
        // Arrange
        var command = new ClearCartCommand(Guid.Empty);
        
        // Act  
        var result = _validator.TestValidate(command);

        // Assert
        result.ShouldHaveValidationErrorFor(x => x.BuyerId).WithErrorCode(CartErrorCodes.InvalidId);
    }
}