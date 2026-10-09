namespace AlgoTrader.Quant;

public sealed record WalkForwardFold(int TrainStart, int TrainEnd, int TestStart, int TestEnd);
