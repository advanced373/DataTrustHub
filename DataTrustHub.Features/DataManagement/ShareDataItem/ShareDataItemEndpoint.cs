using Carter;
using DataTrustHub.Features._Shared.Extensions;
using DataTrustHub.Features._Shared.Messaging;
using DataTrustHub.Features._Shared.RateLimiting;
using DataTrustHub.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DataTrustHub.Features.DataManagement.ShareDataItem;

// ExpiresAt is in UTC; null for a share without an expiry date
public record ShareDataItemRequest(string? RecipientEmail, DateTime? ExpiresAt);

public record ShareDataItemResponse(Guid ShareId);

// Any authenticated user may call; the handler checks that the caller is the item's owner (S1).
// Rate limited per caller, because the recipient is named by email (ADR-0031, ADR-0025)
public class ShareDataItemEndpoint : ICarterModule
{
    public void AddRoutes(IEndpointRouteBuilder app) =>
        app.MapPost(Constants.EndpointRoute, Handle)
           .WithTags(Constants.EndpointTag)
           .RequireAuthorization()
           .RequireRateLimiting(RateLimitPolicies.UserLookup);

    // The email is optional here so that a missing one reaches the validator and gets its 400
    private static async Task<IResult> Handle(
        Guid id,
        ShareDataItemRequest request,
        ICommandHandler<ShareDataItemCommand, Result<Guid>> handler,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var userIdResult = httpContext.User.GetUserId();
        if (userIdResult is null) return Results.Unauthorized();

        var command = new ShareDataItemCommand(
            id, userIdResult.Value, request.RecipientEmail ?? string.Empty, ToUtc(request.ExpiresAt));
        var result = await handler.Handle(command, cancellationToken);
        return result.ToHttpResult(shareId => Results.Created(
            string.Format(Constants.ShareLocationFormat, id, shareId), new ShareDataItemResponse(shareId)));
    }

    // A date with an offset arrives as local time; one without an offset is taken as UTC, as the contract says
    private static DateTime? ToUtc(DateTime? expiresAt) => expiresAt?.Kind switch
    {
        DateTimeKind.Local => expiresAt.Value.ToUniversalTime(),
        DateTimeKind.Unspecified => DateTime.SpecifyKind(expiresAt.Value, DateTimeKind.Utc),
        _ => expiresAt
    };
}
