using LeaveLedger.Application.Abstractions;
using LeaveLedger.Application.Common;
using LeaveLedger.Application.Employees;
using LeaveLedger.Application.Holidays;
using LeaveLedger.Application.LeaveTypes;
using LeaveLedger.Domain.Accounts;
using LeaveLedger.Domain.Employees;
using LeaveLedger.Domain.Holidays;
using LeaveLedger.Domain.LeaveTypes;
using LeaveLedger.Domain.Requests;
using Microsoft.EntityFrameworkCore;

namespace LeaveLedger.Application.Requests;

public sealed class LeaveRequestService(
    IAppDbContext db,
    LeaveRequestEvaluator evaluator,
    TimeProvider timeProvider,
    ICurrentUser currentUser)
{
    public const string EntityName = "Leave request";

    public async Task<PagedResult<LeaveRequestDto>> ListAsync(LeaveRequestQuery query, CancellationToken cancellationToken)
    {
        LeaveRequestValidator.Validate(query).ThrowIfInvalid();

        var requests = db.LeaveRequests.AsNoTracking();
        if (query.EmployeeId is { } employeeId)
        {
            requests = requests.Where(r => r.EmployeeId == employeeId);
        }

        if (query.LeaveTypeId is { } leaveTypeId)
        {
            requests = requests.Where(r => r.LeaveTypeId == leaveTypeId);
        }

        if (query.Status is { } status)
        {
            requests = requests.Where(r => r.Status == status);
        }

        if (query.From is { } from)
        {
            requests = requests.Where(r => r.EndDate >= from);
        }

        if (query.To is { } to)
        {
            requests = requests.Where(r => r.StartDate <= to);
        }

        var rows =
            from request in requests
            join employee in db.Employees on request.EmployeeId equals employee.Id
            join leaveType in db.LeaveTypes on request.LeaveTypeId equals leaveType.Id
            orderby request.StartDate descending, request.Id descending
            select new { Request = request, employee.EmployeeNumber, leaveType.Code };
        return await rows.ToPagedResultAsync(
            query,
            row => LeaveRequestDto.From(row.Request, row.EmployeeNumber, row.Code),
            cancellationToken);
    }

    public async Task<LeaveRequestDto> GetAsync(int id, CancellationToken cancellationToken) =>
        await ToDtoAsync(await db.LeaveRequests.AsNoTracking().FindRequiredAsync(id, EntityName, cancellationToken), cancellationToken);

    /// <summary>Counts the working days and runs every check without submitting anything.</summary>
    public async Task<LeaveQuoteDto> QuoteAsync(LeaveQuoteQuery query, CancellationToken cancellationToken)
    {
        LeaveRequestValidator.Validate(query).ThrowIfInvalid();

        var check = await CheckAsync(query.EmployeeId!.Value, query.LeaveTypeId!.Value, query.StartDate!.Value, query.EndDate!.Value, cancellationToken);
        return new LeaveQuoteDto(
            check.Employee.Id,
            check.LeaveType.Id,
            check.StartDate,
            check.EndDate,
            check.Days.CalendarDays,
            check.Result.WorkingDays,
            check.Days.WeekendDays,
            check.Days.Holidays.Select(h => new HolidayInRangeDto(h.Date, h.Name)).ToList(),
            check.Account?.Balance ?? 0m,
            check.Account?.PendingDays ?? 0m,
            check.Account?.Available ?? 0m,
            check.Result.Allowed,
            check.Result.Problems);
    }

    /// <summary>Submits a request and holds its days. Fails with every problem found when it is not allowed.</summary>
    public async Task<LeaveRequestDto> SubmitAsync(SubmitLeaveRequest request, CancellationToken cancellationToken)
    {
        LeaveRequestValidator.Validate(request).ThrowIfInvalid();

        var check = await CheckAsync(request.EmployeeId!.Value, request.LeaveTypeId!.Value, request.StartDate!.Value, request.EndDate!.Value, cancellationToken);
        if (!check.Result.Allowed)
        {
            throw new LeaveRequestRejectedException(check.Result.Problems);
        }

        // The balance check passed, so the employee has an account for this leave type.
        var account = check.Account!;
        account.Reserve(check.Result.WorkingDays);
        var leaveRequest = new LeaveRequest(
            check.Employee.Id,
            check.LeaveType.Id,
            check.StartDate,
            check.EndDate,
            check.Result.WorkingDays,
            request.Reason,
            currentUser.Name,
            timeProvider.GetUtcNow());
        db.LeaveRequests.Add(leaveRequest);
        await db.SaveChangesAsync(cancellationToken);
        return LeaveRequestDto.From(leaveRequest, check.Employee.EmployeeNumber, check.LeaveType.Code);
    }

    public async Task<LeaveRequestDto> ApproveAsync(int id, ApproveLeaveRequest? request, CancellationToken cancellationToken)
    {
        request ??= new ApproveLeaveRequest(null);
        LeaveRequestValidator.Validate(request).ThrowIfInvalid();

        var leaveRequest = await db.LeaveRequests.FindRequiredAsync(id, EntityName, cancellationToken);
        var (account, leaveType) = await AccountForAsync(leaveRequest, cancellationToken);
        var now = timeProvider.GetUtcNow();
        leaveRequest.Approve(currentUser.Name, request.Comment, now);
        account.Take(leaveRequest.Id, leaveRequest.WorkingDays, leaveRequest.StartDate, leaveType.Rules, now);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(leaveRequest, cancellationToken);
    }

    public async Task<LeaveRequestDto> RejectAsync(int id, RejectLeaveRequest request, CancellationToken cancellationToken)
    {
        LeaveRequestValidator.Validate(request).ThrowIfInvalid();

        var leaveRequest = await db.LeaveRequests.FindRequiredAsync(id, EntityName, cancellationToken);
        var (account, _) = await AccountForAsync(leaveRequest, cancellationToken);
        leaveRequest.Reject(currentUser.Name, request.Reason!, timeProvider.GetUtcNow());
        account.Release(leaveRequest.WorkingDays);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(leaveRequest, cancellationToken);
    }

    /// <summary>Cancels a request: pending days are released and approved days are put back on the balance.</summary>
    public async Task<LeaveRequestDto> CancelAsync(int id, CancelLeaveRequest? request, CancellationToken cancellationToken)
    {
        request ??= new CancelLeaveRequest(null);
        LeaveRequestValidator.Validate(request).ThrowIfInvalid();

        var leaveRequest = await db.LeaveRequests.FindRequiredAsync(id, EntityName, cancellationToken);
        var (account, _) = await AccountForAsync(leaveRequest, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var previous = leaveRequest.Cancel(currentUser.Name, request.Reason, timeProvider.Today(), now);
        if (previous == LeaveRequestStatus.Approved)
        {
            account.Restore(leaveRequest.Id, leaveRequest.WorkingDays, leaveRequest.StartDate, now);
        }
        else
        {
            account.Release(leaveRequest.WorkingDays);
        }

        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(leaveRequest, cancellationToken);
    }

    private async Task<RequestCheck> CheckAsync(int employeeId, int leaveTypeId, DateOnly startDate, DateOnly endDate, CancellationToken cancellationToken)
    {
        var employee = await db.Employees.AsNoTracking().FindRequiredAsync(employeeId, EmployeeService.EntityName, cancellationToken);
        var leaveType = await db.LeaveTypes.AsNoTracking().FindRequiredAsync(leaveTypeId, LeaveTypeService.EntityName, cancellationToken);
        var account = await db.LeaveAccounts
            .FirstOrDefaultAsync(a => a.EmployeeId == employeeId && a.LeaveTypeId == leaveTypeId, cancellationToken);
        var calendar = await HolidayService.CalendarForAsync(db, startDate, endDate, cancellationToken);
        var days = calendar.Breakdown(startDate, endDate);
        var openRequests = await db.LeaveRequests.AsNoTracking()
            .Where(r => r.EmployeeId == employeeId
                && (r.Status == LeaveRequestStatus.Submitted || r.Status == LeaveRequestStatus.Approved)
                && r.StartDate <= endDate
                && r.EndDate >= startDate)
            .Select(r => new OpenRequest(r.Id, r.StartDate, r.EndDate, r.Status))
            .ToListAsync(cancellationToken);

        var result = evaluator.Evaluate(new LeaveRequestCheckInput(
            employee.IsActive,
            employee.StartDate,
            leaveType.IsActive,
            leaveType.Code,
            startDate,
            endDate,
            days,
            account?.Available ?? 0m,
            openRequests));
        return new RequestCheck(employee, leaveType, account, startDate, endDate, days, result);
    }

    private async Task<(LeaveAccount Account, LeaveType LeaveType)> AccountForAsync(LeaveRequest request, CancellationToken cancellationToken)
    {
        var account = await db.LeaveAccounts
            .SingleAsync(a => a.EmployeeId == request.EmployeeId && a.LeaveTypeId == request.LeaveTypeId, cancellationToken);
        var leaveType = await db.LeaveTypes.AsNoTracking().SingleAsync(t => t.Id == request.LeaveTypeId, cancellationToken);
        return (account, leaveType);
    }

    private async Task<LeaveRequestDto> ToDtoAsync(LeaveRequest request, CancellationToken cancellationToken)
    {
        var employeeNumber = await db.Employees.Where(e => e.Id == request.EmployeeId).Select(e => e.EmployeeNumber).SingleAsync(cancellationToken);
        var leaveTypeCode = await db.LeaveTypes.Where(t => t.Id == request.LeaveTypeId).Select(t => t.Code).SingleAsync(cancellationToken);
        return LeaveRequestDto.From(request, employeeNumber, leaveTypeCode);
    }

    private sealed record RequestCheck(
        Employee Employee,
        LeaveType LeaveType,
        LeaveAccount? Account,
        DateOnly StartDate,
        DateOnly EndDate,
        DayBreakdown Days,
        LeaveRequestCheckResult Result);
}
