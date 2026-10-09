namespace AlgoTrader.Domain;
public record ResearchMission(string Name, string Query, int MaxResults = 5);
public record WebHit(string Title, string Url, string? Description);
public record SourceDocument(string Id,string Mission,string Title,string Url,string Text,DateTimeOffset FirstSeenAt,string Sha256);
public record Observation(string Topic,string Direction,string Evidence,string Interpretation);
public record SignalRecord(string Id,string DocumentId,string Model,string Json,DateTimeOffset CreatedAt);
public record BudgetStatus(decimal MonthlyLimitUsd,decimal DailyLimitUsd,decimal SpentMonthUsd,decimal ReservedMonthUsd,decimal SpentDayUsd,decimal ReservedDayUsd);
