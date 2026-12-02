using LeaveLedger.Domain.Common;
using LeaveLedger.Domain.LeaveTypes;
using static LeaveLedger.UnitTests.TestData;

namespace LeaveLedger.UnitTests.Domain;

public class AccrualRulesTests
{
    private static readonly YearMonth March = new(2026, 3);

    [Fact]
    public void Valid_settings_are_kept()
    {
        var settings = new AccrualSettings(1.75m, 5m, 3, 2m);

        Assert.Equal(settings, AccrualRules.Create(settings).ToSettings());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("10.01")]
    [InlineData("1.234")]
    public void Monthly_rate_must_be_positive_small_and_in_hundredths(string rate)
    {
        var exception = Assert.Throws<BusinessRuleException>(() => Rules(rate: decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture)));

        Assert.Equal("invalid_leave_type", exception.Code);
    }

    [Theory]
    [InlineData("-0.5")]
    [InlineData("366.01")]
    [InlineData("2.555")]
    public void Carry_over_limit_must_be_a_sensible_number_of_days(string limit)
    {
        Assert.Throws<BusinessRuleException>(() => Rules(limit: decimal.Parse(limit, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void Expiry_must_be_between_one_and_twelve_months(int months)
    {
        Assert.Throws<BusinessRuleException>(() => Rules(limit: 5m, expiryMonths: months));
    }

    [Fact]
    public void Expiry_needs_something_to_carry_over()
    {
        var exception = Assert.Throws<BusinessRuleException>(() => Rules(limit: 0m, expiryMonths: 3));

        Assert.Contains("nothing carries over", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Expiry_is_allowed_with_unlimited_carry_over()
    {
        Assert.Equal(6, Rules(limit: null, expiryMonths: 6).CarryOverExpiryMonths);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("400")]
    [InlineData("0.001")]
    public void Low_balance_threshold_must_be_a_sensible_number_of_days(string threshold)
    {
        Assert.Throws<BusinessRuleException>(() => Rules(threshold: decimal.Parse(threshold, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Employees_who_started_before_the_month_get_the_full_rate()
    {
        Assert.Equal(1.5m, Rules(rate: 1.5m).AccrualFor(March, new DateOnly(2020, 5, 17)));
    }

    [Fact]
    public void Employees_who_started_on_the_first_get_the_full_rate()
    {
        Assert.Equal(1.5m, Rules(rate: 1.5m).AccrualFor(March, March.FirstDay));
    }

    [Theory]
    [InlineData(16, "0.77")]
    [InlineData(31, "0.05")]
    [InlineData(2, "1.45")]
    public void Employees_who_started_during_the_month_get_a_share_by_calendar_days(int startDay, string expected)
    {
        var days = Rules(rate: 1.5m).AccrualFor(March, new DateOnly(2026, 3, startDay));

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), days);
    }

    [Fact]
    public void Share_uses_the_length_of_the_month()
    {
        Assert.Equal(1m, Rules(rate: 2m).AccrualFor(new YearMonth(2026, 2), new DateOnly(2026, 2, 15)));
        Assert.Equal(1.03m, Rules(rate: 2m).AccrualFor(new YearMonth(2028, 2), new DateOnly(2028, 2, 15)));
    }

    [Fact]
    public void Employees_who_start_after_the_month_get_nothing()
    {
        Assert.Equal(0m, Rules().AccrualFor(March, new DateOnly(2026, 4, 1)));
    }

    [Fact]
    public void Balance_within_the_limit_carries_over_in_full()
    {
        var outcome = Rules(limit: 5m).CarryOver(2025, 4.5m);

        Assert.Equal(new CarryOverOutcome(4.5m, 0m, null), outcome);
    }

    [Fact]
    public void Balance_above_the_limit_is_forfeited()
    {
        var outcome = Rules(limit: 5m, expiryMonths: 3).CarryOver(2025, 12.25m);

        Assert.Equal(new CarryOverOutcome(5m, 7.25m, new DateOnly(2026, 3, 31)), outcome);
    }

    [Fact]
    public void Without_a_limit_everything_carries_over()
    {
        Assert.Equal(new CarryOverOutcome(40m, 0m, null), Rules(limit: null).CarryOver(2025, 40m));
    }

    [Fact]
    public void A_zero_limit_forfeits_everything()
    {
        Assert.Equal(new CarryOverOutcome(0m, 6m, null), Rules(limit: 0m).CarryOver(2025, 6m));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-2")]
    public void An_empty_or_negative_balance_carries_nothing(string balance)
    {
        var outcome = Rules(limit: 5m, expiryMonths: 3).CarryOver(2025, decimal.Parse(balance, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(new CarryOverOutcome(0m, 0m, null), outcome);
    }

    [Fact]
    public void Expiry_date_is_the_end_of_the_month_in_the_next_year()
    {
        Assert.Equal(new DateOnly(2027, 2, 28), Rules(limit: 5m, expiryMonths: 2).CarryOver(2026, 1m).ExpiresOn);
        Assert.Equal(new DateOnly(2027, 12, 31), Rules(limit: 5m, expiryMonths: 12).CarryOver(2026, 1m).ExpiresOn);
    }

    [Theory]
    [InlineData("5", "0", "10", "5")]
    [InlineData("5", "2", "10", "3")]
    [InlineData("5", "6", "10", "0")]
    [InlineData("5", "0", "3", "3")]
    [InlineData("5", "0", "-1", "0")]
    [InlineData("5", "-2", "10", "5")]
    public void Expiring_days_are_the_unused_carry_over_up_to_the_balance(string carried, string used, string balance, string expected)
    {
        static decimal D(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(D(expected), AccrualRules.ExpiringDays(D(carried), D(used), D(balance)));
    }

    [Fact]
    public void Balance_is_low_only_below_the_threshold()
    {
        var rules = Rules(threshold: 2m);

        Assert.True(rules.IsLow(1.99m));
        Assert.False(rules.IsLow(2m));
        Assert.False(Rules(threshold: null).IsLow(-10m));
    }
}
