using CartService.Application.Features.Commands.MergeCart;
using CartService.Domain.Errors;
using FluentAssertions;
using FluentValidation.TestHelper;

namespace CartService.UnitTests.Application.Features.Commands.MergeCart;

public class MergeCartCommandValidatorTests
{
    private readonly MergeCartCommandValidator _validator = new();

    [Fact]
    public void Validate_WhenCommandIsValid_ShouldHaveNoErrors()
    {
        // Arrange
        var command = new MergeCartCommand(Guid.NewGuid(), Guid.NewGuid());

        // Act
        var result = _validator.TestValidate(command);

        // Assert
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Validate_WhenAnonymousBuyerIdIsEmpty_ShouldHaveInvalidIdError()
    {
        // Arrange
        var command = new MergeCartCommand(Guid.Empty, Guid.NewGuid());

        // Act
        var result = _validator.TestValidate(command);

        // Assert
        result.ShouldHaveValidationErrorFor(x => x.AnonymousBuyerId).WithErrorCode(CartErrorCodes.InvalidId);
        result.ShouldNotHaveValidationErrorFor(x => x.UserId);
    }

    [Fact]
    public void Validate_WhenUserIdIsEmpty_ShouldHaveInvalidIdError()
    {
        // Arrange
        var command = new MergeCartCommand(Guid.NewGuid(), Guid.Empty);

        // Act
        var result = _validator.TestValidate(command);

        // Assert
        result.ShouldHaveValidationErrorFor(x => x.UserId).WithErrorCode(CartErrorCodes.InvalidId);
        result.ShouldNotHaveValidationErrorFor(x => x.AnonymousBuyerId);
    }

    [Fact]
    public void Validate_WhenBothIdsAreEmpty_ShouldReportEachOfThem()
    {
        // Arrange
        var command = new MergeCartCommand(Guid.Empty, Guid.Empty);

        // Act
        var result = _validator.TestValidate(command);

        // Assert
        result.Errors.Should().HaveCount(2);
    }
}