namespace LeaveLedger.Domain.Common;

public interface IDomainEvent
{
    DateTimeOffset OccurredAt { get; }
}
