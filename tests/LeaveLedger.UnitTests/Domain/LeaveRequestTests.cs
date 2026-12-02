using LeaveLedger.Domain.Common;
using LeaveLedger.Domain.Requests;
using static LeaveLedger.UnitTests.TestData;

namespace LeaveLedger.UnitTests.Domain;

public class LeaveRequestTests
{
    [Fact]
    public void New_request_is_submitted()
    {
        var request = new LeaveRequest(3, 4, NextMonday, NextMonday.AddDays(4), 5m, "  Family visit ", "employee3", Now);

        Assert.Equal(LeaveRequestStatus.Submitted, request.Status);
        Assert.Equal((3, 4, NextMonday, NextMonday.AddDays(4), 5m), (request.EmployeeId, request.LeaveTypeId, request.StartDate, request.EndDate, request.WorkingDays));
        Assert.Equal(("Family visit", "employee3", Now), (request.Reason, request.SubmittedBy, request.SubmittedAt));
        Assert.True(request.IsOpen);
    }

    [Fact]
    public void Submitted_event_carries_the_id_given_on_save()
    {
        var request = new LeaveRequest(3, 4, NextMonday, NextMonday, 1m, null, "employee3", Now);
        request.WithId(77);

        var submitted = Assert.IsType<LeaveRequestSubmitted>(Assert.Single(request.DequeueDomainEvents()));

        Assert.Equal(new LeaveRequestSubmitted(77, 3, 4, NextMonday, NextMonday, 1m, Now), submitted);
    }

    [Fact]
    public void End_before_start_is_refused()
    {
        var exception = Assert.Throws<BusinessRuleException>(() => new LeaveRequest(1, 1, NextMonday, NextMonday.AddDays(-1), 1m, null, "employee1", Now));

        Assert.Equal("invalid_dates", exception.Code);
    }

    [Fact]
    public void A_request_needs_working_days()
    {
        Assert.Equal("invalid_days", Assert.Throws<BusinessRuleException>(() => Request(days: 0m)).Code);
    }

    [Fact]
    public void Reason_is_limited()
    {
        var reason = new string('x', LeaveRequest.ReasonMaxLength + 1);

        Assert.Throws<BusinessRuleException>(() => new LeaveRequest(1, 1, NextMonday, NextMonday, 1m, reason, "employee1", Now));
    }

    [Fact]
    public void Approving_records_the_decision_and_raises_an_event()
    {
        var request = Request(id: 5, days: 2m);
        request.ClearDomainEvents();

        request.Approve("approver1", " Enjoy ", Now.AddHours(1));

        Assert.Equal(LeaveRequestStatus.Approved, request.Status);
        Assert.Equal(("approver1", Now.AddHours(1), "Enjoy"), (request.DecidedBy, request.DecidedAt, request.DecisionComment));
        var approved = Assert.IsType<LeaveRequestApproved>(Assert.Single(request.DequeueDomainEvents()));
        Assert.Equal(new LeaveRequestApproved(5, 1, 1, NextMonday, NextMonday.AddDays(1), 2m, "approver1", Now.AddHours(1)), approved);
    }

    [Fact]
    public void Approving_twice_is_an_invalid_transition()
    {
        var request = Request();
        request.Approve("approver1", null, Now);

        Assert.Throws<InvalidStatusTransitionException>(() => request.Approve("approver1", null, Now));
    }

    [Fact]
    public void Rejecting_needs_a_reason()
    {
        var request = Request();

        Assert.Equal("required", Assert.Throws<BusinessRuleException>(() => request.Reject("approver1", " ", Now)).Code);
        Assert.Equal(LeaveRequestStatus.Submitted, request.Status);
    }

    [Fact]
    public void Rejecting_records_the_reason_without_an_event()
    {
        var request = Request();
        request.ClearDomainEvents();

        request.Reject("approver1", "Team is short that week", Now);

        Assert.Equal((LeaveRequestStatus.Rejected, "Team is short that week"), (request.Status, request.DecisionComment));
        Assert.False(request.IsOpen);
        Assert.False(request.HasDomainEvents);
    }

    [Fact]
    public void Cancelling_a_submitted_request_reports_it_was_pending()
    {
        var request = Request();

        var previous = request.Cancel("employee1", "Plans changed", Today, Now);

        Assert.Equal(LeaveRequestStatus.Submitted, previous);
        Assert.Equal((LeaveRequestStatus.Cancelled, "employee1", Now, "Plans changed"), (request.Status, request.CancelledBy, request.CancelledAt, request.CancellationReason));
    }

    [Fact]
    public void Approved_leave_can_be_cancelled_before_it_starts()
    {
        var request = Request(start: Today.AddDays(1));
        request.Approve("approver1", null, Now);

        Assert.Equal(LeaveRequestStatus.Approved, request.Cancel("employee1", null, Today, Now));
        Assert.Null(request.CancellationReason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Approved_leave_that_has_started_cannot_be_cancelled(int startOffset)
    {
        var request = Request(start: Today.AddDays(startOffset), end: Today.AddDays(2));
        request.Approve("approver1", null, Now);

        var exception = Assert.Throws<BusinessRuleException>(() => request.Cancel("employee1", null, Today, Now));

        Assert.Equal("leave_already_started", exception.Code);
        Assert.Equal(LeaveRequestStatus.Approved, request.Status);
    }

    [Fact]
    public void Submitted_leave_in_the_past_can_still_be_cancelled()
    {
        var request = Request(start: Today.AddDays(-10), end: Today.AddDays(-9));

        Assert.Equal(LeaveRequestStatus.Submitted, request.Cancel("employee1", null, Today, Now));
    }

    [Fact]
    public void Rejected_requests_cannot_be_cancelled()
    {
        var request = Request();
        request.Reject("approver1", "No", Now);

        Assert.Throws<InvalidStatusTransitionException>(() => request.Cancel("employee1", null, Today, Now));
    }

    [Fact]
    public void Allowed_transitions_follow_the_status()
    {
        var request = Request(start: Today.AddDays(5));
        Assert.Equal([LeaveRequestStatus.Approved, LeaveRequestStatus.Rejected, LeaveRequestStatus.Cancelled], request.AllowedTransitions);

        request.Approve("approver1", null, Now);
        Assert.Equal([LeaveRequestStatus.Cancelled], request.AllowedTransitions);

        request.Cancel("employee1", null, Today, Now);
        Assert.Empty(request.AllowedTransitions);
    }

    [Theory]
    [InlineData(-3, -1, false)]
    [InlineData(-3, 0, true)]
    [InlineData(1, 1, true)]
    [InlineData(4, 9, true)]
    [InlineData(5, 9, false)]
    [InlineData(-2, 8, true)]
    public void Overlap_includes_touching_days(int startOffset, int endOffset, bool expected)
    {
        var request = Request(start: NextMonday, end: NextMonday.AddDays(4), days: 5m);

        Assert.Equal(expected, request.Overlaps(NextMonday.AddDays(startOffset), NextMonday.AddDays(endOffset)));
    }
}
