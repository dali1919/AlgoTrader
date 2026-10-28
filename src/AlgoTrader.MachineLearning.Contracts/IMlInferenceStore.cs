namespace AlgoTrader.MachineLearning;

public interface IMlInferenceStore
{
    Task<MlInferenceRecord?> ReadAsync(string requestId, CancellationToken cancellationToken);
    Task<MlInferenceRecord> SaveAsync(MlInferenceRecord record, CancellationToken cancellationToken);
}
