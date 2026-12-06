using DataTrustHub.Models;
using DataTrustHub.Services.Api;
using DataTrustHub.Services.Session;
using Microsoft.AspNetCore.Mvc;

namespace DataTrustHub.Controllers;

// The owner's sharing page of one data item, and the items shared with the signed-in user (ADR-0015).
// The API decides who may share: it answers 404 to anyone but the item's owner
[Route(ShareRoutes.Root)]
public class SharesController(IDataApiClient dataApi, IUserSessionService userSession)
    : ApiControllerBase(userSession)
{
    [HttpGet(ShareRoutes.SharedWithMe)]
    public async Task<IActionResult> SharedWithMe(CancellationToken cancellationToken) =>
        await ListViewAsync(await dataApi.ListSharedWithMeAsync(cancellationToken));

    [HttpGet(ShareRoutes.Share)]
    public async Task<IActionResult> Share(Guid id, CancellationToken cancellationToken) =>
        await ShareViewAsync(id, new ShareDataItemViewModel(), cancellationToken);

    // A refusal, such as an invalid recipient or an existing share, is shown on the form with the entered
    // values and the API's own message (ADR-0031); an item the caller may not share goes back to the data list
    [HttpPost(ShareRoutes.Share)]
    public async Task<IActionResult> Share(Guid id, ShareDataItemViewModel model, CancellationToken cancellationToken)
    {
        Task<IActionResult> ShowForm() => ShareViewAsync(id, model, cancellationToken);
        if (!ModelState.IsValid) return await ShowForm();

        var recipientEmail = model.RecipientEmail.Trim();
        var result = await dataApi.ShareAsync(id, recipientEmail, model.ExpiresAt, cancellationToken);
        if (result.IsNotFound) return await BackToDataListAsync(result);
        if (result.IsUnauthorized) return await SessionExpiredAsync();
        if (!result.IsSuccess)
        {
            AddApiErrors(result);
            return await ShowForm();
        }

        var message = string.Format(Messages.FileShared, recipientEmail);
        return RedirectWithSuccess(message, nameof(Share), ControllerNames.Shares, new { id });
    }

    // A share already revoked or unknown answers 404; its message is shown on the sharing page
    [HttpPost(ShareRoutes.Revoke)]
    public async Task<IActionResult> Revoke(Guid id, Guid shareId, CancellationToken cancellationToken)
    {
        var result = await dataApi.RevokeShareAsync(id, shareId, cancellationToken);
        return await RedirectWithOutcomeAsync(
            result, Messages.ShareRevoked, nameof(Share), ControllerNames.Shares, new { id });
    }

    // The page shows the item's active shares; a failed load, such as the API's 404 for an item the caller
    // does not own, goes back to the data list
    private async Task<IActionResult> ShareViewAsync(
        Guid id, ShareDataItemViewModel model, CancellationToken cancellationToken)
    {
        var shares = await dataApi.ListSharesAsync(id, cancellationToken);
        if (!shares.IsSuccess) return await BackToDataListAsync(shares);

        var name = await DataItemNameAsync(id, cancellationToken);
        if (!name.IsSuccess) return await BackToDataListAsync(name);

        model.DataItemId = id;
        model.DataItemName = name.Value!;
        model.Shares = shares.Value!;
        return View(nameof(Share), model);
    }

    // The item's name, found in the data list: the API reads one item only together with its content
    private async Task<ApiResult<string>> DataItemNameAsync(Guid id, CancellationToken cancellationToken)
    {
        var items = await dataApi.ListAsync(cancellationToken);
        if (!items.IsSuccess) return items.Map(_ => string.Empty);

        var item = items.Value!.FirstOrDefault(candidate => candidate.Id == id);
        return item is null
            ? ApiResult<string>.NotFound(Messages.FileNotFound)
            : ApiResult<string>.Success(item.Name);
    }

    // The outcome is shown as an alert above the data list
    private Task<IActionResult> BackToDataListAsync<T>(ApiResult<T> failure) =>
        RedirectWithOutcomeAsync(failure, string.Empty, nameof(DataController.Index), ControllerNames.Data);
}
