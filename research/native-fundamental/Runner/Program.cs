using NativeFundamental;

if (args.Length == 6 && args[0] == "--medium-long")
{
    if (Directory.Exists(args[4]))
    {
        throw new IOException("A new multi-horizon output root is required.");
    }
    Directory.CreateDirectory(args[4]);
    foreach (var horizon in new[] { "Medium", "Long" })
    {
        await CorporateStudy.RunAsync(args[1], args[2], args[3], Path.Combine(args[4], horizon), args[5], horizon);
    }
    return;
}
if (args.Length == 3 && args[0] == "--verify")
{
    await StudyReplay.VerifyAsync(args[1], args[2]);
    return;
}
if (args.Length != 5)
{
    throw new ArgumentException("Expected: registered-protocol.json readonly-native-baseline-results readonly-sec-directory new-output protocol-commit");
}
await CorporateStudy.RunAsync(args[0], args[1], args[2], args[3], args[4]);
