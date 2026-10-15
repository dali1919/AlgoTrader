using AlgoTrader.Application.Ports;

namespace AlgoTrader.Persistence;

public sealed record DocumentVerificationScope(IDocumentSourceReader Sources, IAnalysisInputVerifier Verifier);
