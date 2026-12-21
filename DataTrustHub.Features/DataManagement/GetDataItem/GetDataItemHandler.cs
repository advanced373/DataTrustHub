using DataTrustHub.Domain.Access;
using DataTrustHub.Domain.Auditing;
using DataTrustHub.Domain.ReadModels.DataItems;
using DataTrustHub.Features._Shared.Auditing;
using DataTrustHub.Features._Shared.Messaging;
using DataTrustHub.SharedKernel;
using Microsoft.Extensions.Logging;

namespace DataTrustHub.Features.DataManagement.GetDataItem;

public record GetDataItemQuery(Guid DataItemId, Guid RequesterId);

// GET /data/{id} returns the content, so it is the download: every download and every denied read leaves an
// audit record (ADR-0016 point 2). The record is appended before the content is returned and a failed audit
// write propagates, so no content leaves without its record (fail closed). A denied read whose record
// cannot be written is logged and still answers 404, so a failing audit store does not reveal existence
public class GetDataItemHandler(
    IDataItemQueries dataItemQueries,
    IAuditLog auditLog,
    ILogger<GetDataItemHandler> logger)
    : IQueryHandler<GetDataItemQuery, Result<GetDataItemResponse>>
{
    private readonly IDataItemQueries _dataItemQueries = dataItemQueries;
    private readonly IAuditLog _auditLog = auditLog;
    private readonly ILogger<GetDataItemHandler> _logger = logger;

    // Asks for the access decision before any content is loaded (ADR-0032). An item the requester may not read
    // answers 404 like a missing one, so its existence is not revealed; a missing row is not an access and
    // leaves no record
    public async Task<Result<GetDataItemResponse>> Handle(
        GetDataItemQuery query,
        CancellationToken cancellationToken)
    {
        var attributes = await _dataItemQueries.FindAccessAttributesAsync(
            query.DataItemId, query.RequesterId, cancellationToken);
        if (attributes is null) return Result.Failure<GetDataItemResponse>(Errors.DataItemNotFound);

        var decision = AccessDecisionPoint.Decide(ToAccessRequest(query.RequesterId, attributes));
        if (decision.DenialReason is string denialReason)
            return await DenyAsync(query, attributes.OrganizationId, denialReason, cancellationToken);

        return await LoadPermittedAsync(query, attributes.OrganizationId, cancellationToken);
    }

    // Loading the content applies the read rule again in the database, so access lost since the decision still
    // returns nothing; no decision explains it, so the record holds the "not found" code
    private async Task<Result<GetDataItemResponse>> LoadPermittedAsync(
        GetDataItemQuery query,
        Guid? organizationId,
        CancellationToken cancellationToken)
    {
        var readable = await _dataItemQueries.FindReadableAsync(
            query.DataItemId, query.RequesterId, cancellationToken);
        if (readable is null)
            return await DenyAsync(query, organizationId, Errors.DataItemNotFound.Code, cancellationToken);

        await AppendAsync(query, readable.OrganizationId, AuditOutcome.Succeeded, null, cancellationToken);
        return Result.Success(ToResponse(readable));
    }

    // The reason goes to the audit trail only; the caller always gets the same "not found"
    private async Task<Result<GetDataItemResponse>> DenyAsync(
        GetDataItemQuery query,
        Guid? organizationId,
        string reasonCode,
        CancellationToken cancellationToken)
    {
        await AppendDeniedSafelyAsync(query, organizationId, reasonCode, cancellationToken);
        return Result.Failure<GetDataItemResponse>(Errors.DataItemNotFound);
    }

    private static AccessRequest ToAccessRequest(Guid requesterId, DataItemAccessAttributes attributes)
    {
        AccessClearance[] clearances =
            attributes is { PolicyId: Guid policyId, RequesterClearancePriority: int priority }
                ? [new AccessClearance(policyId, priority)]
                : [];
        AccessShare[] shares = attributes.HasUnrevokedShare ? [new AccessShare(attributes.ShareExpiresAt)] : [];

        return new AccessRequest(
            new AccessSubject(requesterId, clearances, shares),
            AccessAction.Read,
            new AccessResource(
                attributes.OwnerUserId, attributes.PolicyId, attributes.ClassificationPriority, attributes.IsDeleted),
            new AccessContext(attributes.ReadAt));
    }

    private static GetDataItemResponse ToResponse(ReadableDataItem item) =>
        new(
            item.Id,
            item.Name,
            item.Size,
            item.SecurityMarking,
            item.Content,
            item.ClassificationPriority,
            item.PolicyName,
            item.IsOwner,
            item.CanDelete);

    // No content leaves on the denied path, so a failed audit write is logged and the answer stays 404
    // (ADR-0011). A cancelled request is not swallowed. The exception itself is not logged: its message may
    // quote the record's values
    private async Task AppendDeniedSafelyAsync(
        GetDataItemQuery query,
        Guid? organizationId,
        string reasonCode,
        CancellationToken cancellationToken)
    {
        try
        {
            await AppendAsync(query, organizationId, AuditOutcome.Denied, reasonCode, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(
                Constants.DeniedAuditWriteFailedMessage,
                Constants.DownloadAction,
                AuditOutcome.Denied,
                query.DataItemId,
                query.RequesterId,
                exception.GetType().Name);
        }
    }

    private Task AppendAsync(
        GetDataItemQuery query,
        Guid? organizationId,
        AuditOutcome outcome,
        string? errorCode,
        CancellationToken cancellationToken)
    {
        var record = AuditRecord.Create(
            DateTime.UtcNow,
            query.RequesterId,
            Constants.DownloadAction,
            AuditTargetTypes.DataItem,
            query.DataItemId,
            organizationId,
            outcome,
            errorCode);

        return _auditLog.AppendAsync(record, cancellationToken);
    }
}
