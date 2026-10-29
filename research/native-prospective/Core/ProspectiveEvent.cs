namespace NativeProspective;

public sealed record ProspectiveEvent(long Sequence, string Kind, string Key, string Payload, string PreviousSha256, string Sha256);
