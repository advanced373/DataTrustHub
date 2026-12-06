using FluentValidation;

namespace DataTrustHub.Features.DataManagement.ListDataItemShares;

internal class ListDataItemSharesValidator : AbstractValidator<ListDataItemSharesQuery>
{
    public ListDataItemSharesValidator()
    {
        RuleFor(x => x.DataItemId).NotEmpty();
        RuleFor(x => x.RequesterId).NotEmpty();
    }
}
