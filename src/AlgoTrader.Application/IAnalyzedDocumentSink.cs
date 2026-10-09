using System.Security.Cryptography;
using System.Text;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Application;
public interface IAnalyzedDocumentSink
{
    Task SaveAsync(SourceDocument document, string modelVersion, string json, CancellationToken ct);
}
