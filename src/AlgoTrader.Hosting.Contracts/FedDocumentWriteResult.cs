using AlgoTrader.Application;

namespace AlgoTrader.HostV6;

public sealed record FedDocumentWriteResult(string Id, bool Inserted, bool Changed, string ContentHash);
