namespace DataTrustHub.Services.Api;

public interface IDataApiClient
{
    // policyId and levelPriority classify the file; both null keeps it personal
    Task<ApiResult<Guid>> UploadAsync(
        IFormFile file, Guid? policyId, int? levelPriority, CancellationToken cancellationToken);

    Task<ApiResult<ClassificationOptionsResponse>> GetClassificationOptionsAsync(CancellationToken cancellationToken);

    // Own items plus those the user's clearances allow
    Task<ApiResult<IReadOnlyList<DataItemResponse>>> ListAsync(CancellationToken cancellationToken);

    Task<ApiResult<DataItemContentResponse>> GetContentAsync(Guid id, CancellationToken cancellationToken);

    Task<ApiResult<bool>> DeleteAsync(Guid id, CancellationToken cancellationToken);

    // expiresAt is in UTC; null shares the item without an expiry date
    Task<ApiResult<Guid>> ShareAsync(
        Guid id, string recipientEmail, DateTime? expiresAt, CancellationToken cancellationToken);

    Task<ApiResult<bool>> RevokeShareAsync(Guid id, Guid shareId, CancellationToken cancellationToken);

    // The active shares of one of the user's own items
    Task<ApiResult<IReadOnlyList<ShareResponse>>> ListSharesAsync(Guid id, CancellationToken cancellationToken);

    // The items shared with the user through an active share
    Task<ApiResult<IReadOnlyList<SharedDataItemResponse>>> ListSharedWithMeAsync(CancellationToken cancellationToken);
}

internal sealed class DataApiClient(HttpClient httpClient) : IDataApiClient
{
    public async Task<ApiResult<Guid>> UploadAsync(
        IFormFile file, Guid? policyId, int? levelPriority, CancellationToken cancellationToken)
    {
        await using var fileStream = file.OpenReadStream();
        using var content = new MultipartFormDataContent
        {
            { new StreamContent(fileStream), Constants.UploadFormField, file.FileName }
        };
        if (policyId is not null && levelPriority is not null)
        {
            content.Add(new StringContent(policyId.Value.ToString()), Constants.PolicyFormField);
            content.Add(new StringContent(levelPriority.Value.ToString()), Constants.LevelFormField);
        }

        var result = await ApiRequest.SendAsync<DataItemCreatedResponse>(
            token => httpClient.PostAsync(ApiRoutes.UploadData, content, token),
            cancellationToken);

        return result.Map(response => response.DataItemId);
    }

    public Task<ApiResult<ClassificationOptionsResponse>> GetClassificationOptionsAsync(
        CancellationToken cancellationToken) =>
        ApiRequest.SendAsync<ClassificationOptionsResponse>(
            token => httpClient.GetAsync(ApiRoutes.ClassificationOptions, token), cancellationToken);

    public Task<ApiResult<IReadOnlyList<DataItemResponse>>> ListAsync(CancellationToken cancellationToken) =>
        ApiRequest.SendAsync<IReadOnlyList<DataItemResponse>>(
            token => httpClient.GetAsync(ApiRoutes.DataItems, token), cancellationToken);

    public Task<ApiResult<DataItemContentResponse>> GetContentAsync(Guid id, CancellationToken cancellationToken) =>
        ApiRequest.SendAsync<DataItemContentResponse>(
            token => httpClient.GetAsync(string.Format(ApiRoutes.DataItemById, id), token), cancellationToken);

    public Task<ApiResult<bool>> DeleteAsync(Guid id, CancellationToken cancellationToken) =>
        ApiRequest.SendWithoutContentAsync(
            token => httpClient.DeleteAsync(string.Format(ApiRoutes.DataItemById, id), token), cancellationToken);

    public async Task<ApiResult<Guid>> ShareAsync(
        Guid id, string recipientEmail, DateTime? expiresAt, CancellationToken cancellationToken)
    {
        var request = new ShareDataItemRequest(recipientEmail, expiresAt);
        var result = await ApiRequest.SendAsync<ShareCreatedResponse>(
            token => httpClient.PostAsJsonAsync(string.Format(ApiRoutes.DataItemShares, id), request, token),
            cancellationToken);

        // Sharing is limited per caller (ADR-0031); every other refusal carries the API's own description
        return result.IsTooManyRequests
            ? ApiResult<Guid>.Failure(Messages.TooManyShareAttempts)
            : result.Map(response => response.ShareId);
    }

    public Task<ApiResult<bool>> RevokeShareAsync(Guid id, Guid shareId, CancellationToken cancellationToken) =>
        ApiRequest.SendWithoutContentAsync(
            token => httpClient.DeleteAsync(string.Format(ApiRoutes.DataItemShare, id, shareId), token),
            cancellationToken);

    public Task<ApiResult<IReadOnlyList<ShareResponse>>> ListSharesAsync(Guid id, CancellationToken cancellationToken) =>
        ApiRequest.SendAsync<IReadOnlyList<ShareResponse>>(
            token => httpClient.GetAsync(string.Format(ApiRoutes.DataItemShares, id), token), cancellationToken);

    public Task<ApiResult<IReadOnlyList<SharedDataItemResponse>>> ListSharedWithMeAsync(
        CancellationToken cancellationToken) =>
        ApiRequest.SendAsync<IReadOnlyList<SharedDataItemResponse>>(
            token => httpClient.GetAsync(ApiRoutes.SharedWithMe, token), cancellationToken);
}
