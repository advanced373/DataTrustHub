using Carter;
using DataTrustHub.Features._Shared.Extensions;
using DataTrustHub.Features._Shared.Messaging;
using DataTrustHub.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DataTrustHub.Features.DataManagement.ListDataItemShares;

// An active share of the item. RecipientEmail is null when the recipient's account is gone; the times are UTC
public record DataItemShareSummary(Guid ShareId, string? RecipientEmail, DateTime SharedAt, DateTime? ExpiresAt);

// Any authenticated user may call; the handler checks that the caller may revoke the item's shares (S1)
public class ListDataItemSharesEndpoint : ICarterModule
{
    public void AddRoutes(IEndpointRouteBuilder app) =>
        app.MapGet(Constants.EndpointRoute, Handle)
           .WithTags(Constants.EndpointTag)
           .RequireAuthorization();

    private static async Task<IResult> Handle(
        Guid id,
        IQueryHandler<ListDataItemSharesQuery, Result<IReadOnlyList<DataItemShareSummary>>> handler,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var requesterId = httpContext.User.GetUserId();
        if (requesterId is null) return Results.Unauthorized();

        var result = await handler.Handle(new ListDataItemSharesQuery(id, requesterId.Value), cancellationToken);
        return result.ToHttpResult(Results.Ok);
    }
}
