namespace NativeWalkForward;

public sealed record WalkForwardSettings(string Id, string[] Symbols, DateTimeOffset EvaluationStart,
    DateTimeOffset EvaluationCutoff, int RefitMonths, int CalibrationYears, string[] Algorithms, StudyHorizon[] Horizons);
