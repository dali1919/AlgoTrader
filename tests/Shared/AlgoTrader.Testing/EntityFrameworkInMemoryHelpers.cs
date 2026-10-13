using Microsoft.EntityFrameworkCore;

namespace AlgoTrader.Testing;

public static class EntityFrameworkInMemoryHelpers
{
    public static DbContextOptions<T> CreateInMemoryOptions<T>(string dbName) where T : DbContext
    {
        return new DbContextOptionsBuilder<T>().UseInMemoryDatabase(dbName).Options;
    }
}
