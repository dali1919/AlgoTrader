using NativeFundamental;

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
