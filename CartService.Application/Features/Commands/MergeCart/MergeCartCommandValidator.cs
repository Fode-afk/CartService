using CartService.Domain.Errors;
using FluentValidation;

namespace CartService.Application.Features.Commands.MergeCart;

public sealed class MergeCartCommandValidator : AbstractValidator<MergeCartCommand>
{
    public MergeCartCommandValidator()
    {
        RuleFor(x => x.AnonymousBuyerId)
           .NotEmpty().WithErrorCode(CartErrorCodes.InvalidId);

        RuleFor(x => x.UserId)
            .NotEmpty().WithErrorCode(CartErrorCodes.InvalidId);
    }
}
