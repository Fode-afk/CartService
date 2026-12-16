using CartService.Application.Features.Queries.GetCart;
using CartService.Domain.Errors;
using FluentValidation.TestHelper;

namespace CartService.UnitTests.Application.Features.Queries.GetCart;

public class GetCartQueryValidatorTests
{
    private readonly GetCartQueryValidator _validator = new();

    [Fact]
    public void Validate_WhenBuyerIdIsValid_ShouldHaveNoErrors()
    {
        // Arrange
        var query = new GetCartQuery(Guid.NewGuid());

        // Act
        var result = _validator.TestValidate(query);

        // Assert
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Validate_WhenBuyerIdIsEmpty_ShouldHaveInvalidIdError()
    {
        // Arrange
        var query = new GetCartQuery(Guid.Empty);

        // Act
        var result = _validator.TestValidate(query);
           
        // Assert
        result.ShouldHaveValidationErrorFor(x => x.BuyerId).WithErrorCode(CartErrorCodes.InvalidId);
    }
}