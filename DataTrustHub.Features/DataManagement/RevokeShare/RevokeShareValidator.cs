using FluentValidation;

namespace DataTrustHub.Features.DataManagement.RevokeShare;

internal class RevokeShareValidator : AbstractValidator<RevokeShareCommand>
{
    public RevokeShareValidator()
    {
        RuleFor(x => x.DataItemId).NotEmpty();
        RuleFor(x => x.ShareId).NotEmpty();
        RuleFor(x => x.RequesterId).NotEmpty();
    }
}
