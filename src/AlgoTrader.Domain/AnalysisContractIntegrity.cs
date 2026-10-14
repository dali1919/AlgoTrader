namespace AlgoTrader.Domain;

public static class AnalysisContractIntegrity
{
    public static AnalysisContext Canonicalize(AnalysisContext context) => context;
    public static AgentResultEnvelope Canonicalize(AgentResultEnvelope result) => result;
}
