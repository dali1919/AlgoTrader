using AlgoTrader.Domain;
using AlgoTrader.HostV6;

namespace NativeProspective;

public sealed record ProspectiveRegistration(string ProtocolJson, string ProtocolCommit, string ModelArtifactId,
    NativeTechnicalModel Bundle, TradingCalendarSnapshot Calendar, DateTimeOffset RegisteredAt);
