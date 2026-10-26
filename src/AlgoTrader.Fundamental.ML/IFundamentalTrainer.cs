namespace AlgoTrader.Fundamental.ML;

public interface IFundamentalTrainer
{
    FundamentalModelArtifact Train(FundamentalTrainingRow[] training, FundamentalTrainingRow[] calibration,
        FundamentalTrainingOptions options, DateTimeOffset calibrationStart, DateTimeOffset testStart);
}
