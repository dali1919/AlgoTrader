using System.Security.Cryptography;
using System.Text;
using AlgoTrader.Domain;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.Application;

public sealed record PipelineRunReport(int Searches, int Documents, int Extracted, int Skipped);
