using LeaveLedger.Domain.Common;
using LeaveLedger.Domain.Employees;
using LeaveLedger.Domain.Holidays;
using LeaveLedger.Domain.LeaveTypes;
using static LeaveLedger.UnitTests.TestData;

namespace LeaveLedger.UnitTests.Domain;

public class EmployeeTests
{
    [Fact]
    public void New_employee_is_active_with_normalised_details()
    {
        var employee = new Employee(" e-100 ", " Employee 100 ", " User100@Example.com ", " Department A ", new DateOnly(2026, 2, 1));

        Assert.Equal(("E-100", "Employee 100", "user100@example.com", "Department A"), (employee.EmployeeNumber, employee.DisplayName, employee.Email, employee.Department));
        Assert.Equal(new DateOnly(2026, 2, 1), employee.StartDate);
        Assert.True(employee.IsActive);
    }

    [Fact]
    public void Has_started_from_the_start_date()
    {
        var employee = Employee(startDate: Today);

        Assert.False(employee.HasStartedBy(Today.AddDays(-1)));
        Assert.True(employee.HasStartedBy(Today));
    }

    [Theory]
    [InlineData("", "Employee", "user@example.com", "Department A", "required")]
    [InlineData("E1", " ", "user@example.com", "Department A", "required")]
    [InlineData("E1", "Employee", "user@example.com", "", "required")]
    [InlineData("E123456789012345678901", "Employee", "user@example.com", "Department A", "too_long")]
    public void Details_are_checked(string number, string name, string email, string department, string code)
    {
        var exception = Assert.Throws<BusinessRuleException>(() => new Employee(number, name, email, department, Today));

        Assert.Equal(code, exception.Code);
    }

    [Fact]
    public void Update_changes_contact_details_but_not_the_number()
    {
        var employee = Employee();

        employee.UpdateDetails("Employee 999", "USER999@example.com", "Department B");

        Assert.Equal(("E001", "Employee 999", "user999@example.com", "Department B"), (employee.EmployeeNumber, employee.DisplayName, employee.Email, employee.Department));
    }

    [Fact]
    public void Deactivating_twice_is_refused()
    {
        var employee = Employee(active: false);

        Assert.Equal("employee_already_inactive", Assert.Throws<BusinessRuleException>(employee.Deactivate).Code);
    }

    [Fact]
    public void Activating_an_active_employee_is_refused()
    {
        var employee = Employee();

        Assert.Equal("employee_already_active", Assert.Throws<BusinessRuleException>(employee.Activate).Code);
        employee.Deactivate();
        employee.Activate();
        Assert.True(employee.IsActive);
    }
}

public class LeaveTypeTests
{
    [Fact]
    public void New_leave_type_is_active_with_an_upper_case_code()
    {
        var leaveType = new LeaveType(" annual ", " Annual leave ", Settings(rate: 1.75m, limit: 5m, expiryMonths: 3));

        Assert.Equal(("ANNUAL", "Annual leave", true), (leaveType.Code, leaveType.Name, leaveType.IsActive));
        Assert.Equal(1.75m, leaveType.Rules.MonthlyAccrualRate);
    }

    [Fact]
    public void Invalid_rules_are_refused_on_create()
    {
        Assert.Throws<BusinessRuleException>(() => new LeaveType("ANNUAL", "Annual leave", Settings(rate: 0m)));
    }

    [Fact]
    public void Update_replaces_name_and_rules()
    {
        var leaveType = LeaveType();

        leaveType.Update("Renamed", Settings(rate: 2m, limit: 10m, threshold: 1m));

        Assert.Equal("Renamed", leaveType.Name);
        Assert.Equal(new AccrualSettings(2m, 10m, null, 1m), leaveType.Rules.ToSettings());
    }

    [Fact]
    public void Failed_update_leaves_the_leave_type_unchanged()
    {
        var leaveType = LeaveType();

        Assert.Throws<BusinessRuleException>(() => leaveType.Update("Renamed", Settings(rate: 50m)));

        Assert.Equal("Leave type 1", leaveType.Name);
        Assert.Equal(1.5m, leaveType.Rules.MonthlyAccrualRate);
    }

    [Fact]
    public void Active_flag_cannot_be_set_twice()
    {
        var leaveType = LeaveType();

        Assert.Equal("leave_type_already_active", Assert.Throws<BusinessRuleException>(leaveType.Activate).Code);
        leaveType.Deactivate();
        Assert.Equal("leave_type_already_inactive", Assert.Throws<BusinessRuleException>(leaveType.Deactivate).Code);
    }
}

public class PublicHolidayTests
{
    [Fact]
    public void Holiday_keeps_a_trimmed_name()
    {
        var holiday = new PublicHoliday(new DateOnly(2026, 12, 25), "  Christmas Day ");

        Assert.Equal("Christmas Day", holiday.Name);
        Assert.False(holiday.FallsOnWeekend);
    }

    [Fact]
    public void Holiday_on_a_saturday_is_flagged()
    {
        Assert.True(new PublicHoliday(new DateOnly(2026, 12, 26), "Day after Christmas").FallsOnWeekend);
    }

    [Fact]
    public void Holiday_can_be_moved_and_renamed()
    {
        var holiday = new PublicHoliday(new DateOnly(2026, 4, 8), "Company Day");

        holiday.Change(new DateOnly(2026, 4, 9), "Company Day (moved)");

        Assert.Equal((new DateOnly(2026, 4, 9), "Company Day (moved)"), (holiday.Date, holiday.Name));
    }

    [Fact]
    public void Holiday_needs_a_name()
    {
        Assert.Throws<BusinessRuleException>(() => new PublicHoliday(Today, " "));
        Assert.Throws<BusinessRuleException>(() => new PublicHoliday(Today, new string('x', PublicHoliday.NameMaxLength + 1)));
    }
}

public class LeaveDaysTests
{
    [Theory]
    [InlineData("1.005", "1.01")]
    [InlineData("1.004", "1")]
    [InlineData("-0.125", "-0.13")]
    public void Rounds_half_away_from_zero(string value, string expected)
    {
        var parsed = decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), LeaveDays.Round(parsed));
    }

    [Theory]
    [InlineData("2", "2")]
    [InlineData("2.5", "2.5")]
    [InlineData("0.25", "0.25")]
    [InlineData("-3.10", "-3.1")]
    public void Formats_without_trailing_zeros(string value, string expected)
    {
        Assert.Equal(expected, LeaveDays.Format(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Positive_days_must_be_above_zero_with_two_decimals()
    {
        Assert.Equal(1.25m, Guard.PositiveDays(1.25m, "Days"));
        Assert.Equal("invalid_days", Assert.Throws<BusinessRuleException>(() => Guard.PositiveDays(0m, "Days")).Code);
        Assert.Equal("invalid_days", Assert.Throws<BusinessRuleException>(() => Guard.PositiveDays(1.255m, "Days")).Code);
    }

    [Fact]
    public void Optional_text_turns_blank_into_null()
    {
        Assert.Null(Guard.OptionalText("  ", "Reason", 10));
        Assert.Equal("Trip", Guard.OptionalText(" Trip ", "Reason", 10));
        Assert.Equal("too_long", Assert.Throws<BusinessRuleException>(() => Guard.OptionalText("12345678901", "Reason", 10)).Code);
    }
}
