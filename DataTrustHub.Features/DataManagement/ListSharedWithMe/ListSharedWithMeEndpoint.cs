using Carter;
using DataTrustHub.Features._Shared.Extensions;
using DataTrustHub.Features._Shared.Messaging;
using DataTrustHub.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DataTrustHub.Features.DataManagement.ListSharedWithMe;

// A data item shared with the requester. PolicyName is null for a personal item, OwnerEmail when the owner's
// account is gone; the times are UTC
public record SharedDataItemSummary(
    Guid ShareId,
    Guid DataItemId,
    string Name,
    long Size,
    string SecurityMarking,
    int? ClassificationPriority,
    string? PolicyName,
    string? OwnerEmail,
    DateTime SharedAt,
    DateTime? ExpiresAt);

public class ListSharedWithMeEndpoint : ICarterModule
{
    public void AddRoutes(IEndpointRouteBuilder app) =>
        app.MapGet(Constants.EndpointRoute, Handle)
           .WithTags(Constants.EndpointTag)
           .RequireAuthorization();

    private static async Task<IResult> Handle(
        IQueryHandler<ListSharedWithMeQuery, Result<IReadOnlyList<SharedDataItemSummary>>> handler,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var requesterId = httpContext.User.GetUserId();
        if (requesterId is null) return Results.Unauthorized();

        var result = await handler.Handle(new ListSharedWithMeQuery(requesterId.Value), cancellationToken);
        return result.ToHttpResult(Results.Ok);
    }
}
