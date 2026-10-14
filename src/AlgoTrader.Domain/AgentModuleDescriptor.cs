namespace AlgoTrader.Domain;

public sealed record AgentModuleDescriptor(string Name, string Contract, string PayloadSchema, bool Enabled);
