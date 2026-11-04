using System.Text.Json;
using JointAdmission;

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
