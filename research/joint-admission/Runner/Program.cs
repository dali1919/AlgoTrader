using System.Text.Json;
using JointAdmission;
using ScopeStudy;

if (args.Length == 4 && args[0] == "validate")
{
    var rows = PreparedCorpus.Read(args[1], args[2], args[3]);
    Console.WriteLine(JsonSerializer.Serialize(new { Status = "PreparedCorpusValidated", Profile = rows[0].FundamentalProfile,
        Rows = rows.Length, Issuers = rows.Select(row => row.Symbol).Distinct().Count(), ModelFits = 0 }));
    return 0;
}

if (args.Length != 3)
{
    Console.Error.WriteLine("Expected: reviewed-policy.json expected-policy-sha256 new-output-directory");
    return 2;
}
try
{
    var report = AdmissionExport.Run(args[0], args[1], args[2]);
    Console.WriteLine(JsonSerializer.Serialize(report));
    return 0;
}
catch (Exception error) when (error is IOException or ArgumentException or JsonException or InvalidOperationException or KeyNotFoundException)
{
    Console.Error.WriteLine(error.GetType().Name + ": " + error.Message);
    return 1;
}
