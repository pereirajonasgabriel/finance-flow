namespace FinanceFlow.UnitTests.Application;

/// <summary>A clock that always returns the same instant, so tests can assert timestamps.</summary>
internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
