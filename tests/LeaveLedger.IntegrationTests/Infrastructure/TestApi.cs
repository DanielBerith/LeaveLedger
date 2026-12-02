using System.Net;
using LeaveLedger.Application.Accruals;
using LeaveLedger.Application.Balances;
using LeaveLedger.Application.Employees;
using LeaveLedger.Application.Holidays;
using LeaveLedger.Application.LeaveTypes;
using LeaveLedger.Application.Requests;

namespace LeaveLedger.IntegrationTests.Infrastructure;

/// <summary>Typed calls to the API for arranging test data.</summary>
public sealed class TestApi(HttpClient client)
{
    /// <summary>A Monday three weeks after the test clock's today.</summary>
    public static readonly DateOnly Monday = new(2026, 4, 6);

    public static readonly DateOnly DefaultStartDate = new(2025, 6, 1);

    public HttpClient Client { get; } = client;

    public static string UniqueCode(string prefix) => $"{prefix}{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

    public async Task<EmployeeDto> CreateEmployeeAsync(DateOnly? startDate = null, string department = "Department A")
    {
        var number = UniqueCode("E");
        var request = new CreateEmployeeRequest(number, $"Employee {number}", $"{number.ToLowerInvariant()}@example.com", department, startDate ?? DefaultStartDate);
        return await (await Client.PostJsonAsync("/api/employees", request)).ReadAsync<EmployeeDto>(HttpStatusCode.Created);
    }

    public async Task<LeaveTypeDto> CreateLeaveTypeAsync(decimal rate = 5m, decimal? limit = null, int? expiryMonths = null, decimal? threshold = null)
    {
        var code = UniqueCode("T");
        var request = new CreateLeaveTypeRequest(code, $"Leave {code}", rate, limit, expiryMonths, threshold);
        return await (await Client.PostJsonAsync("/api/leave-types", request)).ReadAsync<LeaveTypeDto>(HttpStatusCode.Created);
    }

    public async Task<HolidayDto> CreateHolidayAsync(DateOnly date, string name = "Company Day") =>
        await (await Client.PostJsonAsync("/api/holidays", new HolidayRequest(date, name))).ReadAsync<HolidayDto>(HttpStatusCode.Created);

    public Task<HttpResponseMessage> PostRunAsync(int year, int month) =>
        Client.PostJsonAsync("/api/accruals/run", new RunAccrualRequest(year, month));

    public async Task<AccrualRunDto> RunAccrualAsync(int year, int month) =>
        await (await PostRunAsync(year, month)).ReadAsync<AccrualRunDto>(HttpStatusCode.Created);

    /// <summary>A new leave type and employee with two months accrued (January and February 2026).</summary>
    public async Task<(EmployeeDto Employee, LeaveTypeDto LeaveType)> EmployeeWithBalanceAsync(decimal rate = 5m, decimal? threshold = null)
    {
        var leaveType = await CreateLeaveTypeAsync(rate, threshold: threshold);
        var employee = await CreateEmployeeAsync();
        await RunAccrualAsync(2026, 1);
        await RunAccrualAsync(2026, 2);
        return (employee, leaveType);
    }

    public Task<HttpResponseMessage> PostRequestAsync(int employeeId, int leaveTypeId, DateOnly start, DateOnly end, string? reason = null) =>
        Client.PostJsonAsync("/api/leave-requests", new SubmitLeaveRequest(employeeId, leaveTypeId, start, end, reason));

    public async Task<LeaveRequestDto> SubmitAsync(int employeeId, int leaveTypeId, DateOnly start, DateOnly end, string? reason = null) =>
        await (await PostRequestAsync(employeeId, leaveTypeId, start, end, reason)).ReadAsync<LeaveRequestDto>(HttpStatusCode.Created);

    public Task<HttpResponseMessage> ApproveAsync(int requestId, string? comment = null) =>
        Client.PostJsonAsync($"/api/leave-requests/{requestId}/approve", new ApproveLeaveRequest(comment));

    public Task<HttpResponseMessage> RejectAsync(int requestId, string? reason) =>
        Client.PostJsonAsync($"/api/leave-requests/{requestId}/reject", new RejectLeaveRequest(reason));

    public Task<HttpResponseMessage> CancelAsync(int requestId, string? reason = null) =>
        Client.PostJsonAsync($"/api/leave-requests/{requestId}/cancel", new CancelLeaveRequest(reason));

    public async Task<LeaveRequestDto> ApprovedAsync(int employeeId, int leaveTypeId, DateOnly start, DateOnly end)
    {
        var request = await SubmitAsync(employeeId, leaveTypeId, start, end);
        return await (await ApproveAsync(request.Id)).ReadAsync<LeaveRequestDto>();
    }

    public Task<LeaveRequestDto> GetRequestAsync(int requestId) => Client.GetOkAsync<LeaveRequestDto>($"/api/leave-requests/{requestId}");

    public Task<EmployeeBalancesDto> BalancesAsync(int employeeId, int? year = null) =>
        Client.GetOkAsync<EmployeeBalancesDto>($"/api/employees/{employeeId}/balances{(year is null ? string.Empty : $"?year={year}")}");

    public async Task<LeaveBalanceDto> BalanceAsync(int employeeId, int leaveTypeId) =>
        Assert.Single((await BalancesAsync(employeeId)).Balances, b => b.LeaveTypeId == leaveTypeId);

    public Task<LedgerDto> LedgerAsync(int employeeId, string query = "") =>
        Client.GetOkAsync<LedgerDto>($"/api/employees/{employeeId}/ledger?{query}");
}
