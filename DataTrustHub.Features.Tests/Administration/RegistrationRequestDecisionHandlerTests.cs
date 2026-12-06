using DataTrustHub.Domain.Abstractions;
using DataTrustHub.Features._Shared.Registration;
using DataTrustHub.Features.Administration.ApproveRegistrationRequest;
using DataTrustHub.Features.Administration.RejectRegistrationRequest;
using DataTrustHub.Features.Tests.Administration.Helpers;
using DataTrustHub.Features.Tests.Authentication.Helpers;
using DataTrustHub.Features.Tests.Helpers;
using DataTrustHub.SharedKernel;
using Microsoft.Extensions.Options;
using Xunit;

namespace DataTrustHub.Features.Tests.Administration;

// #172 API 2 AC3, AC4 and AC5 on the approve and reject handlers, with fakes and a frozen clock: approve stages
// the user and the removal of the request and saves once; a refusal stages nothing and commits nothing.
// #180 AC2 and AC5a: the applicant is notified only after the single save, without the request's token
public class RegistrationRequestDecisionHandlerTests
{
    private const string Email = "Decision.Requester@Example.com";
    private const string NormalizedEmail = "decision.requester@example.com";
    private const int LifetimeDays = 14;

    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(LifetimeDays);
    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);

    private readonly FakeUserRepository _users = new();
    private readonly FakeRegistrationRequestRepository _registrationRequests = new();
    private readonly CountingUnitOfWork _unitOfWork = new();
    private readonly TestClock _clock = new();
    private readonly FakeRegistrationNotifier _notifier;

    public RegistrationRequestDecisionHandlerTests() =>
        _notifier = new FakeRegistrationNotifier(() => _unitOfWork.SaveChangesCalls);

    // --- AC3: approve a pending request ---

    [Fact]
    public async Task Approve_PendingRequest_ReturnsTheIdOfTheAddedUser()
    {
        var request = _registrationRequests.Seed(Email, _clock.UtcNow);

        var result = await ApproveAsync(request.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(Assert.Single(_users.Added).Id, result.Value);
    }

    [Fact]
    public async Task Approve_PendingRequest_AddsAUserWithTheRequestsEmailAndHashAndRoleUser()
    {
        var request = _registrationRequests.Seed(Email, _clock.UtcNow);

        await ApproveAsync(request.Id);

        var user = Assert.Single(_users.Added);
        Assert.Equal((NormalizedEmail, request.HashedPassword, UserRoles.User), (user.Email, user.HashedPassword, user.Role));
    }

    [Fact]
    public async Task Approve_PendingRequest_RemovesTheRequestAndSavesOnce()
    {
        var request = _registrationRequests.Seed(Email, _clock.UtcNow);

        await ApproveAsync(request.Id);

        Assert.Same(request, Assert.Single(_registrationRequests.Removed));
        Assert.Equal(1, _unitOfWork.SaveChangesCalls);
    }

    [Fact]
    public async Task Approve_RequestExactlyTheLifetimeOld_Succeeds()
    {
        var request = _registrationRequests.Seed(Email, _clock.UtcNow - Lifetime);

        Assert.True((await ApproveAsync(request.Id)).IsSuccess);
    }

    // #180 AC2: the approval email goes to the request's email, once, after the save
    [Fact]
    public async Task Approve_PendingRequest_NotifiesTheApplicantOnceAfterTheSave()
    {
        var request = _registrationRequests.Seed(Email, _clock.UtcNow);

        await ApproveAsync(request.Id);

        var notification = Assert.Single(_notifier.Notifications);
        Assert.Equal((FakeRegistrationNotifier.Decision.Approved, request.Email, 1),
            (notification.Decision, notification.Email, notification.CommitsBefore));
    }

    // #180 AC5a: the saved approval is emailed even if the client disconnects
    [Fact]
    public async Task Approve_PendingRequest_NotifiesWithoutTheRequestsToken()
    {
        var request = _registrationRequests.Seed(Email, _clock.UtcNow);
        using var requestAborted = new CancellationTokenSource();

        await ApproveAsync(request.Id, cancellationToken: requestAborted.Token);

        Assert.False(Assert.Single(_notifier.Notifications).Token.CanBeCanceled);
    }

    // --- AC4: approve refused ---

    [Fact]
    public async Task Approve_UnknownId_FailsWithNotFoundWithoutCommit()
    {
        var result = await ApproveAsync(Guid.NewGuid());

        AssertApproveRefused(result, ErrorType.NotFound,
            AdminErrorCodes.RegistrationRequestNotFound, AdminErrorMessages.RegistrationRequestNotFound);
    }

    [Fact]
    public async Task Approve_ExpiredRequest_FailsWithNotFoundWithoutCommit()
    {
        var request = _registrationRequests.Seed(Email, _clock.UtcNow - Lifetime - OneSecond);

        var result = await ApproveAsync(request.Id);

        AssertApproveRefused(result, ErrorType.NotFound,
            AdminErrorCodes.RegistrationRequestNotFound, AdminErrorMessages.RegistrationRequestNotFound);
    }

    [Fact]
    public async Task Approve_EmailAlreadyHasAnAccount_FailsWithEmailAlreadyInUseWithoutCommit()
    {
        var request = _registrationRequests.Seed(Email, _clock.UtcNow);
        _users.Seed(Email);

        var result = await ApproveAsync(request.Id);

        AssertApproveRefused(result, ErrorType.Conflict, AuthErrorCodes.EmailAlreadyInUse, AuthErrorMessages.EmailAlreadyInUse);
    }

    // U1 under concurrency: another account for the email was saved first, so the unique index refuses this save
    [Fact]
    public async Task Approve_UniqueIndexViolationOnSave_FailsWithEmailAlreadyInUse()
    {
        var request = _registrationRequests.Seed(Email, _clock.UtcNow);
        var unitOfWork = new UniqueViolationUnitOfWork();

        var result = await ApproveAsync(request.Id, unitOfWork);

        Assert.True(result.IsFailure);
        Assert.Equal((ErrorType.Conflict, AuthErrorCodes.EmailAlreadyInUse), (result.Error.Type, result.Error.Code));
        Assert.Equal(1, unitOfWork.SaveChangesCalls);
        Assert.Empty(_notifier.Notifications);
    }

    // Only a unique-index violation is the conflict; any other save failure is not turned into it (#121)
    [Fact]
    public async Task Approve_OtherSaveFailure_IsNotTurnedIntoAConflict()
    {
        var request = _registrationRequests.Seed(Email, _clock.UtcNow);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ApproveAsync(request.Id, new FailingUnitOfWork()));

        Assert.Equal(FailingUnitOfWork.FailureMessage, exception.Message);
        Assert.Empty(_notifier.Notifications);
    }

    // --- AC5: reject ---

    [Fact]
    public async Task Reject_PendingRequest_RemovesItAndSavesOnce()
    {
        var request = _registrationRequests.Seed(Email, _clock.UtcNow);

        var result = await RejectAsync(request.Id);

        Assert.True(result.IsSuccess);
        Assert.Same(request, Assert.Single(_registrationRequests.Removed));
        Assert.Equal(1, _unitOfWork.SaveChangesCalls);
    }

    // #180 AC2: the rejection email goes to the request's email, once, after the save
    [Fact]
    public async Task Reject_PendingRequest_NotifiesTheApplicantOnceAfterTheSave()
    {
        var request = _registrationRequests.Seed(Email, _clock.UtcNow);

        await RejectAsync(request.Id);

        var notification = Assert.Single(_notifier.Notifications);
        Assert.Equal((FakeRegistrationNotifier.Decision.Rejected, request.Email, 1),
            (notification.Decision, notification.Email, notification.CommitsBefore));
    }

    // #180 AC5a: the saved rejection is emailed even if the client disconnects
    [Fact]
    public async Task Reject_PendingRequest_NotifiesWithoutTheRequestsToken()
    {
        var request = _registrationRequests.Seed(Email, _clock.UtcNow);
        using var requestAborted = new CancellationTokenSource();

        await RejectAsync(request.Id, requestAborted.Token);

        Assert.False(Assert.Single(_notifier.Notifications).Token.CanBeCanceled);
    }

    [Fact]
    public async Task Reject_PendingRequest_AddsNoUser()
    {
        var request = _registrationRequests.Seed(Email, _clock.UtcNow);

        await RejectAsync(request.Id);

        Assert.Empty(_users.Added);
    }

    [Fact]
    public async Task Reject_ExpiredRequest_RemovesItToo()
    {
        var request = _registrationRequests.Seed(Email, _clock.UtcNow - Lifetime - OneSecond);

        var result = await RejectAsync(request.Id);

        Assert.True(result.IsSuccess);
        Assert.Same(request, Assert.Single(_registrationRequests.Removed));
    }

    // #180 AC2: rejecting an expired request succeeds (ADR-0026), so the applicant gets the rejection email too
    [Fact]
    public async Task Reject_ExpiredRequest_NotifiesTheApplicantOnceAfterTheSave()
    {
        var request = _registrationRequests.Seed(Email, _clock.UtcNow - Lifetime - OneSecond);

        await RejectAsync(request.Id);

        var notification = Assert.Single(_notifier.Notifications);
        Assert.Equal((FakeRegistrationNotifier.Decision.Rejected, request.Email, 1),
            (notification.Decision, notification.Email, notification.CommitsBefore));
    }

    [Fact]
    public async Task Reject_UnknownId_FailsWithNotFoundWithoutCommit()
    {
        var result = await RejectAsync(Guid.NewGuid());

        Assert.True(result.IsFailure);
        Assert.Equal(
            (ErrorType.NotFound, AdminErrorCodes.RegistrationRequestNotFound, AdminErrorMessages.RegistrationRequestNotFound),
            (result.Error.Type, result.Error.Code, result.Error.Description));
        Assert.Empty(_registrationRequests.Removed);
        Assert.Equal(0, _unitOfWork.SaveChangesCalls);
        Assert.Empty(_notifier.Notifications);
    }

    // --- helpers ---

    private Task<Result<Guid>> ApproveAsync(
        Guid requestId, IUnitOfWork? unitOfWork = null, CancellationToken cancellationToken = default) =>
        new ApproveRegistrationRequestHandler(
            _registrationRequests, _users, unitOfWork ?? _unitOfWork,
            Options.Create(new RegistrationOptions { PendingRequestLifetimeDays = LifetimeDays }), _clock, _notifier)
        .Handle(new ApproveRegistrationRequestCommand(requestId), cancellationToken);

    private Task<Result<Guid>> RejectAsync(Guid requestId, CancellationToken cancellationToken = default) =>
        new RejectRegistrationRequestHandler(_registrationRequests, _unitOfWork, _notifier)
            .Handle(new RejectRegistrationRequestCommand(requestId), cancellationToken);

    private void AssertApproveRefused(Result<Guid> result, ErrorType type, string code, string message)
    {
        Assert.True(result.IsFailure);
        Assert.Equal((type, code, message), (result.Error.Type, result.Error.Code, result.Error.Description));
        Assert.Empty(_users.Added);
        Assert.Empty(_registrationRequests.Removed);
        Assert.Equal(0, _unitOfWork.SaveChangesCalls);
        Assert.Empty(_notifier.Notifications);
    }
}
