using AlgoTrader.Technical.ML;

namespace AlgoTrader.HostV6;

public sealed record NativeTechnicalModel(NativeTechnicalTrainingRequest Request, TechnicalTrendModelSet ModelSet,
    NativeTechnicalInput[] TrainingInputs, DateTimeOffset RecordedAt,
    string PredictiveValidation = "NotEstablished", string Usage = "ResearchOnly");
