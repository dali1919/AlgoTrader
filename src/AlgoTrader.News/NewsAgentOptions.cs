namespace AlgoTrader.News;

public sealed record NewsAgentOptions(int MaximumDocuments = 16, int MaximumPassages = 16, int PassageCharacters = 4000, string PromptVersion = "strict-evidence-v1");
