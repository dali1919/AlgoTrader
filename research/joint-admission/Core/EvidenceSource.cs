namespace JointAdmission;

public sealed record EvidenceSource(string Path, string Sha256, DateTimeOffset ObservedAt, string[] RequiredText);
