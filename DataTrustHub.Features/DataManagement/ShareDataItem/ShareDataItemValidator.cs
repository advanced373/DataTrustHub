using DataTrustHub.Domain.Users;
using FluentValidation;

namespace DataTrustHub.Features.DataManagement.ShareDataItem;

internal class ShareDataItemValidator : AbstractValidator<ShareDataItemCommand>
{
    public ShareDataItemValidator()
    {
        RuleFor(x => x.DataItemId).NotEmpty();
        RuleFor(x => x.RequesterId).NotEmpty();

        // Format and length apply to the normalized address, so surrounding whitespace alone is not invalid (U7)
        RuleFor(x => x.RecipientEmail)
            .NotEmpty()
            .DependentRules(() =>
                RuleFor(x => EmailAddress.From(x.RecipientEmail).Value)
                    .EmailAddress()
                    .OverridePropertyName(nameof(ShareDataItemCommand.RecipientEmail))
                    .MaximumLength(Constants.MaxEmailLength));
    }
}
