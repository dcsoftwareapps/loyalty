using LoyaltyCloud.Application.Notifications.Custom;
using Xunit;

namespace LoyaltyCloud.Tests.Application;

public sealed class BirthdayAudienceDatesTests
{
    [Theory]
    [InlineData("2025-02-28T19:00:00Z", true)]
    [InlineData("2024-02-28T19:00:00Z", false)]
    [InlineData("2024-02-29T19:00:00Z", true)]
    public void Feb_29_uses_Feb_28_only_in_non_leap_years(string utc, bool includesLeapBirthday)
    {
        var days = BirthdayAudienceDates.Resolve(new TargetedAudienceCriteria(BirthdayPeriod: "Today"),
            DateTime.Parse(utc).ToUniversalTime(), "America/Tijuana");
        Assert.Equal(includesLeapBirthday, days.Contains(229));
    }

    [Fact]
    public void Today_uses_tenant_local_date()
    {
        var days = BirthdayAudienceDates.Resolve(new TargetedAudienceCriteria(BirthdayPeriod: "Today"),
            new DateTime(2026, 1, 1, 4, 0, 0, DateTimeKind.Utc), "America/Tijuana");
        Assert.Equal([1231], days);
    }

    [Fact]
    public void This_month_uses_actual_month_boundaries_and_birth_year_is_irrelevant()
    {
        var days = BirthdayAudienceDates.Resolve(new TargetedAudienceCriteria(BirthdayPeriod: "ThisMonth"),
            new DateTime(2026, 12, 31, 20, 0, 0, DateTimeKind.Utc), "America/Tijuana");
        Assert.Contains(1201, days);
        Assert.Contains(1231, days);
        Assert.DoesNotContain(101, days);
    }

    [Fact]
    public void Non_leap_week_including_Feb_28_also_includes_Feb_29_birthdays()
    {
        var days = BirthdayAudienceDates.Resolve(new TargetedAudienceCriteria(BirthdayPeriod: "ThisWeek"),
            new DateTime(2025, 2, 28, 20, 0, 0, DateTimeKind.Utc), "America/Tijuana");
        Assert.Contains(228, days);
        Assert.Contains(229, days);
    }

    [Fact]
    public void Week_starts_Monday_and_can_cross_year()
    {
        var days = BirthdayAudienceDates.Resolve(new TargetedAudienceCriteria(BirthdayPeriod: "ThisWeek"),
            new DateTime(2026, 1, 1, 20, 0, 0, DateTimeKind.Utc), "America/Tijuana");
        Assert.Contains(1229, days);
        Assert.Contains(104, days);
        Assert.DoesNotContain(105, days);
    }

    [Fact]
    public void Range_can_cross_December_and_January()
    {
        var days = BirthdayAudienceDates.Resolve(new TargetedAudienceCriteria(BirthdayPeriod: "Range",
            BirthdayStartMonth: 12, BirthdayStartDay: 30, BirthdayEndMonth: 1, BirthdayEndDay: 2),
            new DateTime(2026, 11, 24, 0, 0, 0, DateTimeKind.Utc), "America/Tijuana");
        Assert.Equal([101, 102, 1230, 1231], days);
    }

    [Fact]
    public void Invalid_range_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => BirthdayAudienceDates.Resolve(
            new TargetedAudienceCriteria(BirthdayPeriod: "Range", BirthdayStartMonth: 2,
                BirthdayStartDay: 30, BirthdayEndMonth: 3, BirthdayEndDay: 1),
            DateTime.UtcNow, "America/Tijuana"));
    }

    [Fact]
    public void Feb_28_range_in_non_leap_year_includes_Feb_29_birthdays()
    {
        var days = BirthdayAudienceDates.Resolve(new TargetedAudienceCriteria(BirthdayPeriod: "Range",
            BirthdayStartMonth: 2, BirthdayStartDay: 28, BirthdayEndMonth: 2, BirthdayEndDay: 28),
            new DateTime(2025, 1, 1, 20, 0, 0, DateTimeKind.Utc), "America/Tijuana");
        Assert.Contains(228, days);
        Assert.Contains(229, days);
    }

    [Fact]
    public void Feb_29_only_range_does_not_match_in_non_leap_year()
    {
        var days = BirthdayAudienceDates.Resolve(new TargetedAudienceCriteria(BirthdayPeriod: "Range",
            BirthdayStartMonth: 2, BirthdayStartDay: 29, BirthdayEndMonth: 2, BirthdayEndDay: 29),
            new DateTime(2025, 1, 1, 20, 0, 0, DateTimeKind.Utc), "America/Tijuana");
        Assert.Empty(days);
    }
}
