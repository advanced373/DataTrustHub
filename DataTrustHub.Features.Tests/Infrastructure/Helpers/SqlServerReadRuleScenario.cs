using DataTrustHub.Features.Tests.DataManagement.Helpers;
using DataTrustHub.Infrastructure.Persistance;
using Microsoft.EntityFrameworkCore;

namespace DataTrustHub.Features.Tests.Infrastructure.Helpers;

// The read rule scenario (#99) in a throwaway SQL Server LocalDB database built by the migrations, so the SQL form
// of the read rule runs on the provider and schema production gets. Where LocalDB is missing nothing is created and
// the tests using it are skipped (LocalDbFact, LocalDbTheory)
public sealed class SqlServerReadRuleScenario : ReadRuleScenario
{
    public string Database { get; } = LocalDb.NewDatabaseName();

    public override DContext CreateContext() => LocalDb.Context(Database);

    public override async Task DisposeAsync()
    {
        try
        {
            await base.DisposeAsync();
        }
        finally
        {
            if (LocalDb.IsAvailable) LocalDb.Drop(Database);
        }
    }

    protected override Task<bool> OpenAsync() => Task.FromResult(LocalDb.IsAvailable);

    protected override Task CreateSchemaAsync(DContext db) => db.Database.MigrateAsync();
}
