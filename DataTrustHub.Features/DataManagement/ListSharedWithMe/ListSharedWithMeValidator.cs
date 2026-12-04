using FluentValidation;

namespace DataTrustHub.Features.DataManagement.ListSharedWithMe;

internal class ListSharedWithMeValidator : AbstractValidator<ListSharedWithMeQuery>
{
    public ListSharedWithMeValidator()
    {
        RuleFor(x => x.RequesterId).NotEmpty();
    }
}
