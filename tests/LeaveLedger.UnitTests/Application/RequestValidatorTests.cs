using LeaveLedger.Application.Accruals;
using LeaveLedger.Application.Audit;
using LeaveLedger.Application.Balances;
using LeaveLedger.Application.Common;
using LeaveLedger.Application.Employees;
using LeaveLedger.Application.Holidays;
using LeaveLedger.Application.LeaveTypes;
using LeaveLedger.Application.Requests;
using LeaveLedger.Domain.Accounts;
using LeaveLedger.Domain.Accruals;
using LeaveLedger.Domain.Requests;

namespace LeaveLedger.UnitTests.Application;

public class EmployeeValidatorTests
{
    private static readonly DateOnly LatestStart = new(2027, 3, 16);

    private static CreateEmployeeRequest Valid() =>
        new("E-100", "Employee 100", "user100@example.com", "Department A", new DateOnly(2026, 1, 5));

    [Fact]
    public void A_complete_request_is_valid()
    {
        Assert.True(EmployeeValidator.Validate(Valid(), LatestStart).IsValid);
    }

    [Fact]
    public void Every_missing_field_is_reported()
    {
        var result = EmployeeValidator.Validate(new CreateEmployeeRequest(null, " ", null, "", null), LatestStart);

        Assert.Equal(["department", "displayName", "email", "employeeNumber", "startDate"], result.Errors.Keys.Order());
    }

    [Theory]
    [InlineData("E 100")]
    [InlineData("E_100")]
    [InlineData("E/100")]
    public void Employee_number_allows_letters_digits_and_dashes(string number)
    {
        var result = EmployeeValidator.Validate(Valid() with { EmployeeNumber = number }, LatestStart);

        Assert.Equal(["Can only contain letters, digits and dashes."], result.Errors["employeeNumber"]);
    }

    [Theory]
    [InlineData("user")]
    [InlineData("user@localhost")]
    [InlineData("Employee <user@example.com>")]
    public void Email_must_be_a_plain_address(string email)
    {
        Assert.Contains("email", EmployeeValidator.Validate(Valid() with { Email = email }, LatestStart).Errors.Keys);
    }

    [Fact]
    public void Start_date_cannot_be_too_far_ahead()
    {
        var result = EmployeeValidator.Validate(Valid() with { StartDate = LatestStart.AddDays(1) }, LatestStart);

        Assert.Equal(["Must be on or before 2027-03-16."], result.Errors["startDate"]);
        Assert.True(EmployeeValidator.Validate(Valid() with { StartDate = LatestStart }, LatestStart).IsValid);
    }

    [Fact]
    public void Start_date_must_be_within_the_supported_years()
    {
        var result = EmployeeValidator.Validate(Valid() with { StartDate = new DateOnly(1999, 12, 31) }, LatestStart);

        Assert.Equal(["Must be between 2000-01-01 and 2100-12-31."], result.Errors["startDate"]);
    }

    [Fact]
    public void Update_checks_name_email_and_department()
    {
        var result = EmployeeValidator.Validate(new UpdateEmployeeRequest(null, "bad", new string('d', 101)));

        Assert.Equal(["department", "displayName", "email"], result.Errors.Keys.Order());
    }

    [Fact]
    public void Query_checks_the_start_date_range_and_paging()
    {
        var result = EmployeeValidator.Validate(new EmployeeQuery(StartedFrom: new DateOnly(2026, 2, 1), StartedTo: new DateOnly(2026, 1, 1), Page: 0));

        Assert.Equal(["page", "startedTo"], result.Errors.Keys.Order());
    }
}

public class LeaveTypeValidatorTests
{
    private static CreateLeaveTypeRequest Valid() => new("ANNUAL", "Annual leave", 1.75m, 5m, 3, 2m);

    [Fact]
    public void A_complete_request_is_valid()
    {
        Assert.True(LeaveTypeValidator.Validate(Valid()).IsValid);
        Assert.True(LeaveTypeValidator.Validate(new CreateLeaveTypeRequest("SICK", "Sick leave", 1m, null, null, null)).IsValid);
    }

    [Fact]
    public void Code_name_and_rate_are_required()
    {
        var result = LeaveTypeValidator.Validate(new CreateLeaveTypeRequest(null, null, null, null, null, null));

        Assert.Equal(["code", "monthlyAccrualRate", "name"], result.Errors.Keys.Order());
    }

    [Theory]
    [InlineData("A")]
    [InlineData("AN NUAL")]
    [InlineData("ANNUAL!")]
    public void Code_pattern_is_enforced(string code)
    {
        Assert.Contains("code", LeaveTypeValidator.Validate(Valid() with { Code = code }).Errors.Keys);
    }

    [Theory]
    [InlineData("0", "Must be greater than 0.")]
    [InlineData("10.5", "Must be at most 10.")]
    [InlineData("1.255", "Can have at most 2 decimals.")]
    public void Rate_is_checked(string rate, string message)
    {
        var result = LeaveTypeValidator.Validate(Valid() with { MonthlyAccrualRate = decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture) });

        Assert.Equal([message], result.Errors["monthlyAccrualRate"]);
    }

    [Fact]
    public void Limit_and_threshold_may_be_zero_but_not_negative()
    {
        Assert.True(LeaveTypeValidator.Validate(Valid() with { CarryOverLimit = 0m, CarryOverExpiryMonths = null, LowBalanceThreshold = 0m }).IsValid);

        var result = LeaveTypeValidator.Validate(Valid() with { CarryOverLimit = -1m, LowBalanceThreshold = -1m });

        Assert.Equal(["carryOverLimit", "lowBalanceThreshold"], result.Errors.Keys.Order());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void Expiry_months_are_limited(int months)
    {
        Assert.Contains("carryOverExpiryMonths", LeaveTypeValidator.Validate(Valid() with { CarryOverExpiryMonths = months }).Errors.Keys);
    }

    [Fact]
    public void Expiry_needs_a_carry_over_limit_above_zero()
    {
        var result = LeaveTypeValidator.Validate(Valid() with { CarryOverLimit = 0m, CarryOverExpiryMonths = 3 });

        Assert.Equal(["Needs a carry-over limit above zero."], result.Errors["carryOverExpiryMonths"]);
    }

    [Fact]
    public void Update_uses_the_same_rules()
    {
        var result = LeaveTypeValidator.Validate(new UpdateLeaveTypeRequest(" ", 0m, 400m, 3, null));

        Assert.Equal(["carryOverLimit", "monthlyAccrualRate", "name"], result.Errors.Keys.Order());
    }
}

public class HolidayValidatorTests
{
    [Fact]
    public void Holiday_needs_a_date_and_a_name()
    {
        var result = HolidayValidator.Validate(new HolidayRequest(null, null));

        Assert.Equal(["date", "name"], result.Errors.Keys.Order());
    }

    [Fact]
    public void Holiday_name_is_limited()
    {
        var result = HolidayValidator.Validate(new HolidayRequest(new DateOnly(2026, 12, 25), new string('x', 101)));

        Assert.Equal(["Must be at most 100 characters."], result.Errors["name"]);
    }

    [Fact]
    public void Query_checks_year_and_range()
    {
        var result = HolidayValidator.Validate(new HolidayQuery(Year: 1990, From: new DateOnly(2026, 5, 1), To: new DateOnly(2026, 4, 1)));

        Assert.Equal(["to", "year"], result.Errors.Keys.Order());
    }

    [Fact]
    public void Working_days_query_needs_both_dates()
    {
        Assert.Equal(["from", "to"], HolidayValidator.Validate(new WorkingDaysQuery()).Errors.Keys.Order());
    }

    [Fact]
    public void Working_days_query_is_limited_to_366_days()
    {
        var start = new DateOnly(2026, 1, 1);

        Assert.True(HolidayValidator.Validate(new WorkingDaysQuery(start, start.AddDays(365))).IsValid);
        Assert.Equal(
            ["The range can cover at most 366 days."],
            HolidayValidator.Validate(new WorkingDaysQuery(start, start.AddDays(366))).Errors["to"]);
    }
}

public class LeaveRequestValidatorTests
{
    private static readonly DateOnly Monday = new(2026, 4, 6);

    private static SubmitLeaveRequest Valid() => new(1, 2, Monday, Monday.AddDays(4), "Family visit");

    [Fact]
    public void A_complete_request_is_valid()
    {
        Assert.True(LeaveRequestValidator.Validate(Valid()).IsValid);
    }

    [Fact]
    public void Employee_leave_type_and_dates_are_required()
    {
        var result = LeaveRequestValidator.Validate(new SubmitLeaveRequest(null, 0, null, null, null));

        Assert.Equal(["employeeId", "endDate", "leaveTypeId", "startDate"], result.Errors.Keys.Order());
        Assert.Equal(["Must be a positive number."], result.Errors["leaveTypeId"]);
    }

    [Fact]
    public void End_date_cannot_be_before_the_start()
    {
        var result = LeaveRequestValidator.Validate(Valid() with { EndDate = Monday.AddDays(-1) });

        Assert.Equal(["Must be on or after startDate."], result.Errors["endDate"]);
    }

    [Fact]
    public void A_request_covers_at_most_366_days()
    {
        Assert.Contains("endDate", LeaveRequestValidator.Validate(Valid() with { EndDate = Monday.AddDays(366) }).Errors.Keys);
    }

    [Fact]
    public void Reason_is_limited()
    {
        Assert.Contains("reason", LeaveRequestValidator.Validate(Valid() with { Reason = new string('r', 501) }).Errors.Keys);
    }

    [Fact]
    public void Quote_uses_the_same_checks_as_submit()
    {
        var result = LeaveRequestValidator.Validate(new LeaveQuoteQuery(EmployeeId: -1, LeaveTypeId: 2, StartDate: Monday, EndDate: Monday.AddDays(-2)));

        Assert.Equal(["employeeId", "endDate"], result.Errors.Keys.Order());
    }

    [Fact]
    public void Reject_needs_a_reason_and_comments_are_limited()
    {
        Assert.Equal(["reason"], LeaveRequestValidator.Validate(new RejectLeaveRequest(" ")).Errors.Keys);
        Assert.Equal(["comment"], LeaveRequestValidator.Validate(new ApproveLeaveRequest(new string('c', 501))).Errors.Keys);
        Assert.Equal(["reason"], LeaveRequestValidator.Validate(new CancelLeaveRequest(new string('c', 501))).Errors.Keys);
        Assert.True(LeaveRequestValidator.Validate(new CancelLeaveRequest(null)).IsValid);
    }

    [Fact]
    public void Query_checks_ids_status_dates_and_paging()
    {
        var result = LeaveRequestValidator.Validate(new LeaveRequestQuery(
            EmployeeId: 0,
            LeaveTypeId: -2,
            Status: (LeaveRequestStatus)42,
            From: Monday,
            To: Monday.AddDays(-1),
            PageSize: 101));

        Assert.Equal(["employeeId", "leaveTypeId", "pageSize", "status", "to"], result.Errors.Keys.Order());
    }
}

public class BalanceAccrualAndAuditQueryTests
{
    [Fact]
    public void Balance_year_is_limited()
    {
        Assert.Equal(["year"], BalanceService.Validate(new BalanceQuery(1999)).Errors.Keys);
        Assert.True(BalanceService.Validate(new BalanceQuery()).IsValid);
    }

    [Fact]
    public void Ledger_query_checks_its_fields()
    {
        var result = BalanceService.Validate(new LedgerQuery(
            LeaveTypeId: 0,
            Kind: (LedgerEntryKind)9,
            From: new DateOnly(2026, 3, 1),
            To: new DateOnly(2026, 2, 1),
            Page: 0));

        Assert.Equal(["kind", "leaveTypeId", "page", "to"], result.Errors.Keys.Order());
    }

    [Fact]
    public void Accrual_run_takes_both_year_and_month_or_neither()
    {
        Assert.True(AccrualService.Validate(new RunAccrualRequest(null, null)).IsValid);
        Assert.True(AccrualService.Validate(new RunAccrualRequest(2026, 2)).IsValid);
        Assert.Equal(["Required when month is given."], AccrualService.Validate(new RunAccrualRequest(null, 2)).Errors["year"]);
        Assert.Equal(["Required when year is given."], AccrualService.Validate(new RunAccrualRequest(2026, null)).Errors["month"]);
    }

    [Fact]
    public void Accrual_run_checks_the_ranges()
    {
        var result = AccrualService.Validate(new RunAccrualRequest(1999, 13));

        Assert.Equal(["month", "year"], result.Errors.Keys.Order());
    }

    [Fact]
    public void Accrual_run_query_checks_year_trigger_and_paging()
    {
        var result = AccrualService.Validate(new AccrualRunQuery(Year: 2200, Trigger: (AccrualTrigger)5, PageSize: 0));

        Assert.Equal(["pageSize", "trigger", "year"], result.Errors.Keys.Order());
    }

    [Fact]
    public void Audit_query_checks_its_date_range_and_paging()
    {
        var result = AuditService.Validate(new AuditQuery(From: new DateOnly(2026, 3, 2), To: new DateOnly(2026, 3, 1), PageSize: 500));

        Assert.Equal(["pageSize", "to"], result.Errors.Keys.Order());
    }

    [Fact]
    public void Date_rule_accepts_the_bounds()
    {
        var result = new ValidationBuilder()
            .Date(DateRules.Earliest, "from")
            .Date(DateRules.Latest, "to")
            .Date(DateRules.Latest.AddDays(1), "after")
            .Build();

        Assert.Equal(["after"], result.Errors.Keys);
    }
}
