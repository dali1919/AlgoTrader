namespace AlgoTrader.Infrastructure;

internal sealed class MarketAdjustedCloseSchema(string connectionString)
{
    private readonly SemaphoreSlim _initializationGate = new(1, 1);
    private bool _initialized;

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await _initializationGate.WaitAsync(cancellationToken);
        try
        {
            if (!_initialized)
            {
                // Null means unavailable. Do not infer an adjusted quote from an existing Close.
                await SqliteDataModelMigration.ApplyAsync(connectionString, "market-adjusted-close", 1,
                    """
                    ALTER TABLE MarketBars ADD COLUMN AdjustedClose REAL NULL
                        CHECK(AdjustedClose IS NULL OR (AdjustedClose > 0 AND AdjustedClose <= 1.7976931348623157e308));
                    ALTER TABLE MarketBars ADD COLUMN AdjustedCloseBasis TEXT NULL
                        CHECK((AdjustedClose IS NULL AND AdjustedCloseBasis IS NULL)
                            OR (AdjustedClose IS NOT NULL AND AdjustedCloseBasis IS NOT NULL
                                AND AdjustedCloseBasis IN ('SplitAdjusted','SplitAndDividendAdjusted')));
                    """, cancellationToken);
                _initialized = true;
            }
        }
        finally
        {
            _initializationGate.Release();
        }
    }
}
