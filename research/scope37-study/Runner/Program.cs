using ScopeStudy;

if (args.Length == 4 && args[0] == "point")
{
    await PointReturnStudy.RunAsync(args[1], args[2], args[3]);
    return;
}
if (args.Length == 5 && args[0] == "relative")
{
    await RelativeTargetExport.RunAsync(args[1], args[2], args[3], args[4]);
    return;
}
if (args.Length == 3 && args[0] == "features")
{
    await FeatureExport.RunAsync(args[1], args[2]);
    return;
}
if (args.Length == 5 && args[0] == "study")
{
    await StudyRunner.RunAsync(args[1], args[2], args[3], args[4]);
    return;
}
throw new ArgumentException("Expected features source-segments.json new-output.jsonl");
