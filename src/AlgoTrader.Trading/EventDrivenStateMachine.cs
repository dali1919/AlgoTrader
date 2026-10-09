using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Trading;

public sealed class EventDrivenStateMachine(double exitThreshold = 0.7, double reentryThreshold = 0.3, double reentryStep = 0.25)
{
    public PositionState Advance(string symbol, PositionState? previous, double risk, DateTimeOffset now)
    {
        if (!double.IsFinite(risk) || risk < 0 || risk > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(risk));
        }

        if (exitThreshold <= reentryThreshold || exitThreshold > 1 || reentryThreshold < 0 || reentryStep <= 0 || reentryStep > 1)
        {
            throw new ArgumentException("Invalid thresholds");
        }

        if (previous is not null && now <= previous.UpdatedAt)
        {
            throw new ArgumentException("State updates must be strictly chronological");
        }

        var state = previous ?? new(symbol, PositionPhase.Invested, 1, DateTimeOffset.MinValue);
        if (risk >= exitThreshold)
        {
            return new(symbol, PositionPhase.Defensive, 0, now);
        }

        if (state.Phase == PositionPhase.Defensive && risk > reentryThreshold)
        {
            return state with
            {
                UpdatedAt = now
            };
        }

        if (state.Phase == PositionPhase.Defensive)
        {
            return new(symbol, PositionPhase.Reentry, reentryStep, now);
        }

        if (state.Phase == PositionPhase.Reentry)
        {
            if (risk > reentryThreshold)
            {
                return state with
                {
                    UpdatedAt = now
                };
            }

            var exposure = Math.Min(1, state.TargetExposure + reentryStep);
            return new(symbol, exposure >= 1 ? PositionPhase.Invested : PositionPhase.Reentry, exposure, now);
        }

        return state with
        {
            UpdatedAt = now
        };
    }
}
