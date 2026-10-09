using System.IO.Compression;
using System.Text;
using System.Text.Json;
using AlgoTrader.Application;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Prediction;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

sealed class FakeExtractor : IAiExtractor
{
    public int Calls
    {
        get; private set;
    }

    public Task<(string Json, decimal ActualCostUsd)> ExtractAsync(SourceDocument doc, CancellationToken ct)
    {
        Calls++;
        return Task.FromResult(("{\"observations\":[]}", 0.001m));
    }
}
