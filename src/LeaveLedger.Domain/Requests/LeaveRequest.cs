using LeaveLedger.Domain.Common;

namespace LeaveLedger.Domain.Requests;

public enum LeaveRequestStatus
{
    Submitted,
    Approved,
    Rejected,
    Cancelled,
}

public sealed class LeaveRequest : AggregateRoot
{
    public const int ReasonMaxLength = 500;
    public const int CommentMaxLength = 500;
    public const int ActorMaxLength = 100;

    public static readonly StatusTransitions<LeaveRequestStatus> Transitions = new StatusTransitions<LeaveRequestStatus>("Leave request")
        .Allow(LeaveRequestStatus.Submitted, LeaveRequestStatus.Approved, LeaveRequestStatus.Rejected, LeaveRequestStatus.Cancelled)
        .Allow(LeaveRequestStatus.Approved, LeaveRequestStatus.Cancelled);

    private LeaveRequest()
    {
    }

    /// <summary>Creates a submitted request. The checks against balance and other requests happen before this.</summary>
    public LeaveRequest(
        int employeeId,
        int leaveTypeId,
        DateOnly startDate,
        DateOnly endDate,
        decimal workingDays,
        string? reason,
        string submittedBy,
        DateTimeOffset now)
    {
        if (endDate < startDate)
        {
            throw new BusinessRuleException("invalid_dates", "The end date cannot be before the start date.");
        }

        EmployeeId = employeeId;
        LeaveTypeId = leaveTypeId;
        StartDate = startDate;
        EndDate = endDate;
        WorkingDays = Guard.PositiveDays(workingDays, "Working days");
        Reason = Guard.OptionalText(reason, "Reason", ReasonMaxLength);
        SubmittedBy = Actor(submittedBy);
        SubmittedAt = now;
        Status = LeaveRequestStatus.Submitted;

        Raise(() => new LeaveRequestSubmitted(Id, employeeId, leaveTypeId, startDate, endDate, workingDays, now));
    }

    public int EmployeeId { get; private set; }

    public int LeaveTypeId { get; private set; }

    public DateOnly StartDate { get; private set; }

    public DateOnly EndDate { get; private set; }

    /// <summary>Working days in the range, without weekends and holidays, fixed when the request is submitted.</summary>
    public decimal WorkingDays { get; private set; }

    public string? Reason { get; private set; }

    public LeaveRequestStatus Status { get; private set; }

    public string SubmittedBy { get; private set; } = string.Empty;

    public DateTimeOffset SubmittedAt { get; private set; }

    public string? DecidedBy { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public string? DecisionComment { get; private set; }

    public string? CancelledBy { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public string? CancellationReason { get; private set; }

    /// <summary>Submitted and approved requests hold days and block overlapping requests.</summary>
    public bool IsOpen => Status is LeaveRequestStatus.Submitted or LeaveRequestStatus.Approved;

    public IReadOnlyList<LeaveRequestStatus> AllowedTransitions => Transitions.AllowedFrom(Status);

    public bool Overlaps(DateOnly startDate, DateOnly endDate) => StartDate <= endDate && startDate <= EndDate;

    public void Approve(string approvedBy, string? comment, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, LeaveRequestStatus.Approved);
        Decide(LeaveRequestStatus.Approved, approvedBy, Guard.OptionalText(comment, "Comment", CommentMaxLength), now);

        var (id, by) = (Id, DecidedBy!);
        Raise(() => new LeaveRequestApproved(id, EmployeeId, LeaveTypeId, StartDate, EndDate, WorkingDays, by, now));
    }

    public void Reject(string rejectedBy, string reason, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, LeaveRequestStatus.Rejected);
        Decide(LeaveRequestStatus.Rejected, rejectedBy, Guard.Text(reason, "Reason", CommentMaxLength), now);
    }

    /// <summary>
    /// Cancels the request and returns the status it had, so the caller knows whether to release
    /// pending days or restore taken ones. Approved leave can only be cancelled before it starts.
    /// </summary>
    public LeaveRequestStatus Cancel(string cancelledBy, string? reason, DateOnly today, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, LeaveRequestStatus.Cancelled);
        if (Status == LeaveRequestStatus.Approved && StartDate <= today)
        {
            throw new BusinessRuleException(
                "leave_already_started",
                $"Approved leave starting on {StartDate:yyyy-MM-dd} has already started and cannot be cancelled.");
        }

        var previous = Status;
        CancellationReason = Guard.OptionalText(reason, "Reason", CommentMaxLength);
        CancelledBy = Actor(cancelledBy);
        CancelledAt = now;
        Status = LeaveRequestStatus.Cancelled;
        return previous;
    }

    private void Decide(LeaveRequestStatus outcome, string by, string? comment, DateTimeOffset now)
    {
        DecidedBy = Actor(by);
        DecidedAt = now;
        DecisionComment = comment;
        Status = outcome;
    }

    private static string Actor(string name) => Guard.Text(name, "Actor", ActorMaxLength);
}
