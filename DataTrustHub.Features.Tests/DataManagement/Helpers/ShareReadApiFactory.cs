using DataTrustHub.Domain.Abstractions;
using DataTrustHub.Domain.Shares;
using DataTrustHub.Features.Tests.Helpers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DataTrustHub.Features.Tests.DataManagement.Helpers;

// The real host (in-memory database) whose clock is a TestClock the test moves, so the read side's now (D3'') can
// pass a share's expiry. No use case creates shares yet (#3, later steps), so the test stores
// them through the host's own repositories and unit of work, as those use cases will
public sealed class ShareReadApiFactory : ApiFactory
{
    public TestClock Clock { get; } = new();

    internal async Task<Share> ShareAsync(Guid dataItemId, Guid recipientUserId, Guid sharedByUserId, DateTime? expiresAt)
    {
        var share = Share.Create(dataItemId, recipientUserId, sharedByUserId, Clock.UtcNow, expiresAt).Value;
        using var scope = Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IShareRepository>().Add(share);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(default);
        return share;
    }

    internal async Task RevokeAsync(Guid shareId)
    {
        using var scope = Services.CreateScope();
        var shares = scope.ServiceProvider.GetRequiredService<IShareRepository>();
        var share = (await shares.GetByIdAsync(shareId, default))!;
        share.Revoke(Clock.UtcNow);
        await shares.UpdateAsync(share, default);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(default);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
        });
    }
}
