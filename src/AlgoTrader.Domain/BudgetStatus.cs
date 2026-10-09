namespace AlgoTrader.Domain;

public record BudgetStatus(decimal MonthlyLimitUsd, decimal DailyLimitUsd, decimal SpentMonthUsd, decimal ReservedMonthUsd, decimal SpentDayUsd, decimal ReservedDayUsd);
