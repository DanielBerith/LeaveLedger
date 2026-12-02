using System.Globalization;

namespace LeaveLedger.Domain.Common;

/// <summary>Leave is counted in days with at most two decimals.</summary>
public static class LeaveDays
{
    public const int Decimals = 2;

    public static decimal Round(decimal value) => Math.Round(value, Decimals, MidpointRounding.AwayFromZero);

    public static bool HasValidScale(decimal value) => decimal.Round(value, Decimals) == value;

    public static string Format(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
