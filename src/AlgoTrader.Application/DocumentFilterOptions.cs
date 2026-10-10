using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AlgoTrader.Domain;

namespace AlgoTrader.Application;

public sealed class DocumentFilterOptions
{
    public int ExplorationPercent { get; set; } = 2;
    public int MinimumCharacters { get; set; } = 250;
    public int MaximumCharacters { get; set; } = 12000;
    public int MinimumRelevantTerms { get; set; } = 2;
    public int MaximumDocumentsPerMonth { get; set; } = 10000;
    public string[] RelevantTerms { get; set; } = new[] { "inflation", "interest rate", "central bank", "federal reserve", "ecb", "earnings", "revenue", "guidance", "geopolitical", "sanction", "trade", "tariff", "bond", "yield", "currency", "oil", "energy", "supply chain", "unemployment", "economic", "recession", "market", "bank", "equity", "stock", "risk", "conflict", "military", "technology", "semiconductor", "ai", "chip", "growth", "debt", "liquidity", "rate hike", "rate cut", "export", "import", "gdp", "policy", "investment", "production" };
}
