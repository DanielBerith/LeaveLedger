using System.Collections.Concurrent;
using LeaveLedger.Application.Abstractions;
using LeaveLedger.Domain.Accounts;
using LeaveLedger.Domain.Common;
using LeaveLedger.Domain.Requests;

namespace LeaveLedger.IntegrationTests.Infrastructure;

/// <summary>Stands in for the future event subscribers and remembers what was dispatched.</summary>
public sealed class RecordingEventHandler :
    IDomainEventHandler<LeaveRequestSubmitted>,
    IDomainEventHandler<LeaveRequestApproved>,
    IDomainEventHandler<LeaveBalanceLow>
{
    private readonly ConcurrentQueue<IDomainEvent> _events = new();

    public IReadOnlyList<T> Received<T>()
        where T : IDomainEvent =>
        _events.OfType<T>().ToList();

    public Task HandleAsync(LeaveRequestSubmitted domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    public Task HandleAsync(LeaveRequestApproved domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    public Task HandleAsync(LeaveBalanceLow domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    private Task Record(IDomainEvent domainEvent)
    {
        _events.Enqueue(domainEvent);
        return Task.CompletedTask;
    }
}
