using System.Net;
using LeaveLedger.Application.Common;
using LeaveLedger.Domain.Accounts;
using LeaveLedger.Domain.Requests;
using LeaveLedger.Infrastructure.Persistence;
using LeaveLedger.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LeaveLedger.IntegrationTests;

public class DomainEventDispatchTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api("approver9");

    [Fact]
    public async Task Submitting_dispatches_the_new_request_id()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();

        var request = await _api.SubmitAsync(employee.Id, leaveType.Id, TestApi.Monday, TestApi.Monday.AddDays(1));

        var submitted = Assert.Single(factory.Events.Received<LeaveRequestSubmitted>(), e => e.RequestId == request.Id);
        Assert.Equal((employee.Id, leaveType.Id, 2m, TestApi.Monday), (submitted.EmployeeId, submitted.LeaveTypeId, submitted.WorkingDays, submitted.StartDate));
    }

    [Fact]
    public async Task Approving_dispatches_the_approver()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();

        var approved = await _api.ApprovedAsync(employee.Id, leaveType.Id, TestApi.Monday.AddDays(7), TestApi.Monday.AddDays(7));

        var dispatched = Assert.Single(factory.Events.Received<LeaveRequestApproved>(), e => e.RequestId == approved.Id);
        Assert.Equal(("approver9", 1m), (dispatched.ApprovedBy, dispatched.WorkingDays));
    }

    [Fact]
    public async Task Falling_below_the_threshold_dispatches_balance_low()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync(rate: 2m, threshold: 3m);

        await _api.ApprovedAsync(employee.Id, leaveType.Id, TestApi.Monday, TestApi.Monday.AddDays(1));

        var low = Assert.Single(factory.Events.Received<LeaveBalanceLow>(), e => e.EmployeeId == employee.Id);
        Assert.Equal((leaveType.Id, 2m, 3m), (low.LeaveTypeId, low.Balance, low.Threshold));
    }

    [Fact]
    public async Task Year_end_forfeit_can_dispatch_balance_low()
    {
        var leaveType = await _api.CreateLeaveTypeAsync(rate: 3m, limit: 1m, threshold: 2m);
        var employee = await _api.CreateEmployeeAsync(new DateOnly(2024, 1, 1));

        await _api.RunAccrualAsync(2025, 12);

        var low = Assert.Single(factory.Events.Received<LeaveBalanceLow>(), e => e.EmployeeId == employee.Id && e.LeaveTypeId == leaveType.Id);
        Assert.Equal(1m, low.Balance);
    }

    [Fact]
    public async Task Refused_submission_dispatches_nothing()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync(rate: 1m);

        await (await _api.PostRequestAsync(employee.Id, leaveType.Id, TestApi.Monday, TestApi.Monday.AddDays(4))).ShouldHaveStatusAsync(HttpStatusCode.UnprocessableEntity);

        Assert.DoesNotContain(factory.Events.Received<LeaveRequestSubmitted>(), e => e.EmployeeId == employee.Id);
    }
}

public class ConcurrencyTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    private static Task<LeaveAccount> AccountAsync(AppDbContext db, int employeeId, int leaveTypeId) =>
        db.LeaveAccounts.SingleAsync(a => a.EmployeeId == employeeId && a.LeaveTypeId == leaveTypeId);

    [Fact]
    public async Task Two_requests_cannot_spend_the_same_days()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync(rate: 2m);
        await using var firstScope = factory.Services.CreateAsyncScope();
        await using var secondScope = factory.Services.CreateAsyncScope();
        var first = firstScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var second = secondScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var firstCopy = await AccountAsync(first, employee.Id, leaveType.Id);
        var secondCopy = await AccountAsync(second, employee.Id, leaveType.Id);

        firstCopy.Reserve(4m);
        await first.SaveChangesAsync();
        secondCopy.Reserve(4m);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => second.SaveChangesAsync());
        Assert.Equal(4m, (await _api.BalanceAsync(employee.Id, leaveType.Id)).Pending);
    }

    [Fact]
    public async Task Every_update_increases_the_version()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();
        var before = await factory.WithDbContextAsync(db => db.LeaveAccounts.Where(a => a.EmployeeId == employee.Id && a.LeaveTypeId == leaveType.Id).Select(a => a.Version).SingleAsync());

        await _api.SubmitAsync(employee.Id, leaveType.Id, TestApi.Monday, TestApi.Monday);

        var after = await factory.WithDbContextAsync(db => db.LeaveAccounts.Where(a => a.EmployeeId == employee.Id && a.LeaveTypeId == leaveType.Id).Select(a => a.Version).SingleAsync());
        Assert.Equal(before + 1, after);
    }

    [Fact]
    public async Task An_employee_has_one_account_per_leave_type()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.LeaveAccounts.Add(new LeaveAccount(employee.Id, leaveType.Id));

        await Assert.ThrowsAsync<ConflictException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Two_runs_cannot_accrue_the_same_month_at_once()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();
        await using var firstScope = factory.Services.CreateAsyncScope();
        await using var secondScope = factory.Services.CreateAsyncScope();
        var first = firstScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var second = secondScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var firstCopy = await AccountAsync(first, employee.Id, leaveType.Id);
        var secondCopy = await AccountAsync(second, employee.Id, leaveType.Id);
        var march = new LeaveLedger.Domain.Common.YearMonth(2026, 3);

        firstCopy.Accrue(march, 1m, factory.Time.GetUtcNow());
        await first.SaveChangesAsync();
        secondCopy.Accrue(march, 1m, factory.Time.GetUtcNow());

        await Assert.ThrowsAnyAsync<ConflictException>(() => second.SaveChangesAsync());
        Assert.Equal(11m, (await _api.BalanceAsync(employee.Id, leaveType.Id)).Balance);
    }
}
