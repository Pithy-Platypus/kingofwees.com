using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace KingOfWees.Server.Tests.Api;

// Home asks for the status and the spots at once. With the driver's default (no minimum) only the connection the
// readiness probe keeps busy outlives ten idle minutes, and the second read opened a new one on the request path:
// 317–482 ms instead of 16–58 (docs/patterns/hosting.md → Database connections).
public sealed class MongoConnectionPoolTests
{
    [Fact]
    public async Task The_pool_keeps_enough_connections_open_for_a_page_s_reads_at_once()
    {
        await using var factory = new KingApiFactory();

        var settings = factory.Services.GetRequiredService<IMongoClient>().Settings;

        Assert.Equal(3, settings.MinConnectionPoolSize);
    }
}
