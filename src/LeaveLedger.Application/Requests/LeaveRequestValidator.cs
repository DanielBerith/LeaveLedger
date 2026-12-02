using LeaveLedger.Application.Common;
using LeaveLedger.Application.Holidays;
using LeaveLedger.Domain.Requests;

namespace LeaveLedger.Application.Requests;

public static class LeaveRequestValidator
{
    public static ValidationResult Validate(SubmitLeaveRequest request) => new ValidationBuilder()
        .Range(request.EmployeeId, request.LeaveTypeId, request.StartDate, request.EndDate)
        .Optional(request.Reason, "reason", LeaveRequest.ReasonMaxLength)
        .Build();

    public static ValidationResult Validate(LeaveQuoteQuery query) => new ValidationBuilder()
        .Range(query.EmployeeId, query.LeaveTypeId, query.StartDate, query.EndDate)
        .Build();

    public static ValidationResult Validate(ApproveLeaveRequest request) => new ValidationBuilder()
        .Optional(request.Comment, "comment", LeaveRequest.CommentMaxLength)
        .Build();

    public static ValidationResult Validate(RejectLeaveRequest request) => new ValidationBuilder()
        .Required(request.Reason, "reason", LeaveRequest.CommentMaxLength)
        .Build();

    public static ValidationResult Validate(CancelLeaveRequest request) => new ValidationBuilder()
        .Optional(request.Reason, "reason", LeaveRequest.CommentMaxLength)
        .Build();

    public static ValidationResult Validate(LeaveRequestQuery query) => new ValidationBuilder()
        .Id(query.EmployeeId, "employeeId", required: false)
        .Id(query.LeaveTypeId, "leaveTypeId", required: false)
        .Defined(query.Status, "status")
        .Date(query.From, "from")
        .Date(query.To, "to")
        .DateRange(query.From, query.To, "to", "from")
        .Paging(query)
        .Build();

    private static ValidationBuilder Range(this ValidationBuilder builder, int? employeeId, int? leaveTypeId, DateOnly? startDate, DateOnly? endDate) => builder
        .Id(employeeId, "employeeId")
        .Id(leaveTypeId, "leaveTypeId")
        .Required(startDate, "startDate")
        .Required(endDate, "endDate")
        .Date(startDate, "startDate")
        .Date(endDate, "endDate")
        .DateRange(startDate, endDate, "endDate", "startDate")
        .Span(startDate, endDate, "endDate");
}
