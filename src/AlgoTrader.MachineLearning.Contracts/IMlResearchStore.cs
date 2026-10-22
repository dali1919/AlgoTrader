namespace AlgoTrader.MachineLearning;

public interface IMlResearchStore
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task SaveFeaturesAsync(MlFeatureSnapshot snapshot, CancellationToken cancellationToken = default);
    Task<MlFeatureSnapshot?> ReadFeaturesAsync(string id, DateTimeOffset knowledgeCutoff, CancellationToken cancellationToken = default);
    Task StageCandidateAsync(MlModelArtifact artifact, DateTimeOffset asOf, CancellationToken cancellationToken = default);
    Task<MlModelArtifact?> ReadArtifactAsync(string id, CancellationToken cancellationToken = default);
    Task<MlRegistryState> ReadRegistryAsync(CancellationToken cancellationToken = default);
    Task PromoteAsync(MlPromotionDecision decision, string? expectedCurrentId, DateTimeOffset asOf, CancellationToken cancellationToken = default);
    Task RollbackAsync(string expectedCurrentId, DateTimeOffset asOf, CancellationToken cancellationToken = default);
}
