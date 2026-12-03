using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using DataTrustHub.Features.Tests.DataManagement.Helpers;
using DataTrustHub.Features.Tests.Helpers;
using Xunit;

namespace DataTrustHub.Features.Tests.DataManagement;

// #3 AC7, the read rule D3'' through GET /data and GET /data/{id} (ADR-0015): the recipient of an active share of a
// personal data item sees it in the list (not as its owner, without the right to delete it) and opens it; once the
// share is revoked or expired, it is gone from both. The other share cases (another recipient, a classified or a
// deleted item) are held by DataItemTests and the read rule equivalence tests
public class SharedDataItemReadTests(ShareReadApiFactory factory) : IClassFixture<ShareReadApiFactory>
{
    private const string UploadEndpoint = "/data/upload";
    private const string ListEndpoint = "/data";
    private const string ItemEndpointPrefix = "/data/";
    private const string EmailDomain = "@shared-read.test";
    private const string FileName = "shared.txt";
    private const string FileContent = "shared content";
    private const string FileContentType = "text/plain";
    private const string FileFormField = "file";

    private static readonly TimeSpan OneHour = TimeSpan.FromHours(1);

    // --- AC7: an active share ---

    [Fact]
    public async Task ListDataItems_RecipientOfActiveShare_ContainsItemNotOwnedNotDeletable()
    {
        var (owner, recipient) = await OwnerAndRecipientAsync();
        var itemId = await UploadAsync(owner.Client);
        await factory.ShareAsync(itemId, recipient.Id, owner.Id, expiresAt: null);

        var items = await ListAsync(recipient.Client);

        var item = Assert.Single(items, entry => entry.Id == itemId);
        Assert.Equal((FileName, false, false), (item.Name, item.IsOwner, item.CanDelete));
    }

    [Fact]
    public async Task GetDataItem_RecipientOfActiveShare_Returns200WithContentNotOwnedNotDeletable()
    {
        var (owner, recipient) = await OwnerAndRecipientAsync();
        var itemId = await UploadAsync(owner.Client);
        await factory.ShareAsync(itemId, recipient.Id, owner.Id, expiresAt: null);

        var response = await recipient.Client.GetAsync(ItemEndpointPrefix + itemId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var item = (await response.Content.ReadFromJsonAsync<ItemResponse>())!;
        Assert.Equal((itemId, FileContent, false, false), (item.Id, Decode(item.Content), item.IsOwner, item.CanDelete));
    }

    // The owner still sees their own item as its owner after sharing it
    [Fact]
    public async Task ListDataItems_OwnerOfSharedItem_StillSeesItAsOwner()
    {
        var (owner, recipient) = await OwnerAndRecipientAsync();
        var itemId = await UploadAsync(owner.Client);
        await factory.ShareAsync(itemId, recipient.Id, owner.Id, expiresAt: null);

        var item = Assert.Single(await ListAsync(owner.Client), entry => entry.Id == itemId);

        Assert.Equal((true, true), (item.IsOwner, item.CanDelete));
    }

    // --- AC7: after revocation ---

    [Fact]
    public async Task ListDataItems_RecipientAfterRevocation_DoesNotContainItem()
    {
        var (owner, recipient) = await OwnerAndRecipientAsync();
        var itemId = await UploadAsync(owner.Client);
        var share = await factory.ShareAsync(itemId, recipient.Id, owner.Id, expiresAt: null);
        Assert.Contains(await ListAsync(recipient.Client), entry => entry.Id == itemId);

        await factory.RevokeAsync(share.Id);

        Assert.DoesNotContain(await ListAsync(recipient.Client), entry => entry.Id == itemId);
    }

    [Fact]
    public async Task GetDataItem_RecipientAfterRevocation_Returns404()
    {
        var (owner, recipient) = await OwnerAndRecipientAsync();
        var itemId = await UploadAsync(owner.Client);
        var share = await factory.ShareAsync(itemId, recipient.Id, owner.Id, expiresAt: null);

        await factory.RevokeAsync(share.Id);

        Assert.Equal(HttpStatusCode.NotFound, (await recipient.Client.GetAsync(ItemEndpointPrefix + itemId)).StatusCode);
    }

    // --- AC7: after expiry (ExpiresAt <= now) ---

    [Fact]
    public async Task ListDataItems_RecipientAfterExpiry_DoesNotContainItem()
    {
        var (owner, recipient) = await OwnerAndRecipientAsync();
        var itemId = await UploadAsync(owner.Client);
        await factory.ShareAsync(itemId, recipient.Id, owner.Id, factory.Clock.UtcNow + OneHour);
        Assert.Contains(await ListAsync(recipient.Client), entry => entry.Id == itemId);

        factory.Clock.Advance(OneHour);

        Assert.DoesNotContain(await ListAsync(recipient.Client), entry => entry.Id == itemId);
    }

    [Fact]
    public async Task GetDataItem_RecipientAfterExpiry_Returns404()
    {
        var (owner, recipient) = await OwnerAndRecipientAsync();
        var itemId = await UploadAsync(owner.Client);
        await factory.ShareAsync(itemId, recipient.Id, owner.Id, factory.Clock.UtcNow + OneHour);
        Assert.Equal(HttpStatusCode.OK, (await recipient.Client.GetAsync(ItemEndpointPrefix + itemId)).StatusCode);

        factory.Clock.Advance(OneHour);

        Assert.Equal(HttpStatusCode.NotFound, (await recipient.Client.GetAsync(ItemEndpointPrefix + itemId)).StatusCode);
    }

    // --- helpers ---

    private async Task<(TestUser Owner, TestUser Recipient)> OwnerAndRecipientAsync() => (await UserAsync(), await UserAsync());

    private async Task<TestUser> UserAsync()
    {
        var email = Guid.NewGuid().ToString("N") + EmailDomain;
        var client = await TestUsers.CreateClientAsync(factory, email);
        return new TestUser(await TestUsers.GetIdAsync(factory, email), client);
    }

    private static async Task<Guid> UploadAsync(HttpClient client)
    {
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(FileContent));
        file.Headers.ContentType = new MediaTypeHeaderValue(FileContentType);
        var form = new MultipartFormDataContent { { file, FileFormField, FileName } };

        var response = await client.PostAsync(UploadEndpoint, form);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<UploadResponse>())!.DataItemId;
    }

    private static async Task<List<ListEntry>> ListAsync(HttpClient client)
    {
        var response = await client.GetAsync(ListEndpoint);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<ListEntry>>())!;
    }

    private static string Decode(string? content) =>
        Encoding.UTF8.GetString(Convert.FromBase64String(content!));

    private sealed record TestUser(Guid Id, HttpClient Client);

    private sealed record UploadResponse(Guid DataItemId);

    private sealed record ListEntry(Guid Id, string Name, bool IsOwner, bool CanDelete);

    private sealed record ItemResponse(Guid Id, string Name, string? Content, bool IsOwner, bool CanDelete);
}
