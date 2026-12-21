using DataTrustHub.Domain.Auditing;
using DataTrustHub.Domain.ReadModels.DataItems;
using DataTrustHub.Features.DataManagement.GetDataItem;
using DataTrustHub.Features.Tests.Auditing.Helpers;
using DataTrustHub.SharedKernel;
using Microsoft.Extensions.Logging;
using Xunit;
using static DataTrustHub.Features.Tests.Auditing.Helpers.DataAccessAuditSetup;

namespace DataTrustHub.Features.Tests.Auditing;

// #216 AC5-AC7 on the GetDataItem handler with a fake read side: the content is loaded only after a permit, nothing
// is returned when the attributes cannot be loaded, and access lost between the decision and the content is a
// denied read recorded as DataItem.NotFound
public sealed class GetDataItemDecisionOrderTests
{
    private const string DatabaseDown = "The database is down.";
    private const string AuditStoreDown = "The audit store is down.";
    private const string ItemName = "decision.txt";
    private const string PersonalMarking = "UNCLASSIFIED";
    private const string AttributesStep = "attributes";
    private const string ContentStep = "content";
    private const string AuditStep = "audit";
    private const long Size = 24;

    private static readonly Guid ItemId = Guid.NewGuid();
    private static readonly Guid RequesterId = Guid.NewGuid();
    private static readonly Guid OrganizationId = Guid.NewGuid();

    private readonly List<string> steps = [];
    private readonly FakeAuditLog auditLog = new();
    private readonly CapturingLoggerProvider logs = new();
    private readonly FakeDataItemQueries queries;

    public GetDataItemDecisionOrderTests() => queries = new FakeDataItemQueries(steps);

    public static TheoryData<string> DenialReasons => new(DenialReasonCodes);

    // --- AC5 ---

    [Fact]
    public async Task Handle_Permitted_DecidesThenLoadsTheContentThenAudits()
    {
        queries.Attributes = OwnedByRequester();
        queries.Readable = ReadableItem();

        var result = await HandleAsync();

        Assert.Equal(Base64Content, result.Value.Content);
        Assert.Equal([AttributesStep, ContentStep, AuditStep], steps);
    }

    // The fake would hand out the content, so only the decision keeps it back
    [Theory]
    [MemberData(nameof(DenialReasons))]
    public async Task Handle_Denied_NeverLoadsTheContentAndRecordsTheReason(string reason)
    {
        queries.Attributes = DeniedFor(reason);
        queries.Readable = ReadableItem();

        var result = await HandleAsync();

        Assert.Equal(DataItemNotFoundCode, result.Error.Code);
        Assert.Equal([AttributesStep, AuditStep], steps);
        var record = Assert.Single(auditLog.Appended);
        Assert.Equal((AuditOutcome.Denied, (string?)reason), (record.Outcome, record.ErrorCode));
    }

    [Fact]
    public async Task Handle_MissingItem_NeverLoadsTheContentAndLeavesNoRecord()
    {
        queries.Readable = ReadableItem();

        var result = await HandleAsync();

        Assert.Equal(DataItemNotFoundCode, result.Error.Code);
        Assert.Equal([AttributesStep], steps);
    }

    // --- AC6 ---

    [Fact]
    public async Task Handle_AttributesCannotBeLoaded_FailsWithoutLoadingTheContent()
    {
        var failure = new InvalidOperationException(DatabaseDown);
        queries.ThrowOnAttributes = failure;
        queries.Readable = ReadableItem();

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(HandleAsync);

        Assert.Same(failure, thrown);
        Assert.DoesNotContain(ContentStep, steps);
    }

    [Fact]
    public async Task Handle_AccessLostAfterTheDecision_ReturnsNotFoundAndRecordsOneDeniedRead()
    {
        queries.Attributes = OwnedByRequester() with { OrganizationId = OrganizationId };

        var result = await HandleAsync();

        Assert.True(result.IsFailure);
        Assert.Equal((ErrorType.NotFound, DataItemNotFoundCode), (result.Error.Type, result.Error.Code));
        Assert.Contains(ContentStep, steps);
        var record = Assert.Single(auditLog.Appended);
        Assert.Equal(
            (DownloadAction, (Guid?)RequesterId, (Guid?)ItemId, (Guid?)OrganizationId, AuditOutcome.Denied, (string?)DataItemNotFoundCode),
            (record.Action, record.ActorUserId, record.TargetId, record.OrganizationId, record.Outcome, record.ErrorCode));
    }

    // --- AC7: a denied read whose audit write fails ---

    [Fact]
    public async Task Handle_AccessLostAndTheAuditWriteFails_StillReturnsNotFoundAndLogsIt()
    {
        queries.Attributes = OwnedByRequester();
        auditLog.ThrowOnAppend = new InvalidOperationException(AuditStoreDown);

        var result = await HandleAsync();

        Assert.Equal(DataItemNotFoundCode, result.Error.Code);
        Assert.Single(logs.Entries, entry => entry.Level == LogLevel.Error);
    }

    [Theory]
    [MemberData(nameof(DenialReasons))]
    public async Task Handle_DeniedAndTheAuditWriteFails_LogsNeitherTheReasonNorTheExceptionMessage(string reason)
    {
        queries.Attributes = DeniedFor(reason);
        auditLog.ThrowOnAppend = new InvalidOperationException(AuditStoreDown);

        var result = await HandleAsync();

        Assert.Equal(DataItemNotFoundCode, result.Error.Code);
        var entry = Assert.Single(logs.Entries, e => e.Level == LogLevel.Error);
        Assert.Null(entry.Exception);
        Assert.DoesNotContain(reason, entry.Message);
        Assert.DoesNotContain(AuditStoreDown, entry.Message);
    }

    // --- helpers ---

    private Task<Result<GetDataItemResponse>> HandleAsync() =>
        new GetDataItemHandler(
                queries,
                new StepAuditLog(auditLog, steps),
                LoggerFactory.Create(builder => builder.AddProvider(logs)).CreateLogger<GetDataItemHandler>())
            .Handle(new GetDataItemQuery(ItemId, RequesterId), CancellationToken.None);

    private static DataItemAccessAttributes OwnedByRequester() =>
        new(
            RequesterId, PolicyId: null, ClassificationPriority: null, IsDeleted: false, OrganizationId: null,
            RequesterClearancePriority: null, HasUnrevokedShare: false, ShareExpiresAt: null, ReadAt: DateTime.UtcNow);

    private static DataItemAccessAttributes DeniedFor(string reason)
    {
        var classified = OwnedByRequester() with { PolicyId = Guid.NewGuid(), ClassificationPriority = Confidential };
        return reason switch
        {
            ItemDeletedCode => OwnedByRequester() with { IsDeleted = true },
            NoClearanceCode => classified,
            LevelTooLowCode => classified with { RequesterClearancePriority = DataAccessAuditSetup.Internal },
            NotOwnerOrRecipientCode => OwnedByRequester() with { OwnerUserId = Guid.NewGuid() },
            _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null)
        };
    }

    private static ReadableDataItem ReadableItem() =>
        new(ItemId, ItemName, Size, PersonalMarking, Base64Content, null, null, null, IsOwner: true, CanDelete: true);

    private sealed class StepAuditLog(FakeAuditLog inner, List<string> steps) : IAuditLog
    {
        public Task AppendAsync(AuditRecord record, CancellationToken cancellationToken)
        {
            steps.Add(AuditStep);
            return inner.AppendAsync(record, cancellationToken);
        }
    }

    // Answers what the test sets, whatever the read rule says, and keeps the order of the calls
    private sealed class FakeDataItemQueries(List<string> steps) : IDataItemQueries
    {
        internal DataItemAccessAttributes? Attributes { get; set; }
        internal ReadableDataItem? Readable { get; set; }
        internal Exception? ThrowOnAttributes { get; set; }

        public Task<DataItemAccessAttributes?> FindAccessAttributesAsync(
            Guid dataItemId, Guid requesterId, CancellationToken cancellationToken)
        {
            steps.Add(AttributesStep);
            return ThrowOnAttributes is null ? Task.FromResult(Attributes) : throw ThrowOnAttributes;
        }

        public Task<ReadableDataItem?> FindReadableAsync(
            Guid dataItemId, Guid requesterId, CancellationToken cancellationToken)
        {
            steps.Add(ContentStep);
            return Task.FromResult(Readable);
        }

        public Task<IReadOnlyList<DataItemListEntry>> ListReadableAsync(
            Guid requesterId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
