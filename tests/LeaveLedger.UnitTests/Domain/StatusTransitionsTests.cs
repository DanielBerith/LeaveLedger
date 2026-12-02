using LeaveLedger.Domain.Common;
using LeaveLedger.Domain.Requests;

namespace LeaveLedger.UnitTests.Domain;

public class StatusTransitionsTests
{
    public static TheoryData<LeaveRequestStatus, LeaveRequestStatus, bool> RequestTransitionMatrix()
    {
        var allowed = new HashSet<(LeaveRequestStatus, LeaveRequestStatus)>
        {
            (LeaveRequestStatus.Submitted, LeaveRequestStatus.Approved),
            (LeaveRequestStatus.Submitted, LeaveRequestStatus.Rejected),
            (LeaveRequestStatus.Submitted, LeaveRequestStatus.Cancelled),
            (LeaveRequestStatus.Approved, LeaveRequestStatus.Cancelled),
        };

        var data = new TheoryData<LeaveRequestStatus, LeaveRequestStatus, bool>();
        foreach (var from in Enum.GetValues<LeaveRequestStatus>())
        {
            foreach (var to in Enum.GetValues<LeaveRequestStatus>())
            {
                data.Add(from, to, allowed.Contains((from, to)));
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(RequestTransitionMatrix))]
    public void Request_transitions_follow_the_lifecycle(LeaveRequestStatus from, LeaveRequestStatus to, bool expected)
    {
        Assert.Equal(expected, LeaveRequest.Transitions.CanTransition(from, to));
    }

    [Theory]
    [InlineData(LeaveRequestStatus.Rejected)]
    [InlineData(LeaveRequestStatus.Cancelled)]
    public void Rejected_and_cancelled_are_final(LeaveRequestStatus status)
    {
        Assert.True(LeaveRequest.Transitions.IsFinal(status));
        Assert.Empty(LeaveRequest.Transitions.AllowedFrom(status));
    }

    [Fact]
    public void Allowed_targets_are_listed_in_enum_order()
    {
        Assert.Equal(
            [LeaveRequestStatus.Approved, LeaveRequestStatus.Rejected, LeaveRequestStatus.Cancelled],
            LeaveRequest.Transitions.AllowedFrom(LeaveRequestStatus.Submitted));
    }

    [Fact]
    public void Ensure_can_transition_throws_with_both_statuses()
    {
        var exception = Assert.Throws<InvalidStatusTransitionException>(
            () => LeaveRequest.Transitions.EnsureCanTransition(LeaveRequestStatus.Rejected, LeaveRequestStatus.Approved));

        Assert.Equal("Leave request", exception.EntityName);
        Assert.Equal(("Rejected", "Approved"), (exception.From, exception.To));
        Assert.Equal("invalid_status_transition", exception.Code);
        Assert.Equal("Leave request cannot move from Rejected to Approved.", exception.Message);
    }

    [Fact]
    public void Allowing_the_same_source_twice_merges_the_targets()
    {
        var transitions = new StatusTransitions<LeaveRequestStatus>("Test")
            .Allow(LeaveRequestStatus.Submitted, LeaveRequestStatus.Approved)
            .Allow(LeaveRequestStatus.Submitted, LeaveRequestStatus.Rejected);

        Assert.Equal([LeaveRequestStatus.Approved, LeaveRequestStatus.Rejected], transitions.AllowedFrom(LeaveRequestStatus.Submitted));
    }

    [Fact]
    public void A_status_without_rules_allows_nothing()
    {
        var transitions = new StatusTransitions<LeaveRequestStatus>("Test");

        Assert.False(transitions.CanTransition(LeaveRequestStatus.Submitted, LeaveRequestStatus.Approved));
        Assert.True(transitions.IsFinal(LeaveRequestStatus.Submitted));
    }
}
