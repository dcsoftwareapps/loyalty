namespace LoyaltyCloud.Application.Notifications.Custom;

/// <summary>Month/day keys for the tenant-local birthday window. Birth year is never compared.</summary>
public static class BirthdayAudienceDates
{
    public static int[] Resolve(TargetedAudienceCriteria criteria, DateTime nowUtc, string timeZoneId)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone));
        DateOnly start;
        DateOnly end;
        switch (criteria.BirthdayPeriod?.Trim().ToLowerInvariant())
        {
            case "today": start = end = today; break;
            case "thisweek":
                start = today.AddDays(-((int)today.DayOfWeek + 6) % 7); // Monday through Sunday.
                end = start.AddDays(6);
                break;
            case "thismonth":
                start = new DateOnly(today.Year, today.Month, 1);
                end = start.AddMonths(1).AddDays(-1);
                break;
            case "range":
                if (!ValidMonthDay(criteria.BirthdayStartMonth, criteria.BirthdayStartDay) ||
                    !ValidMonthDay(criteria.BirthdayEndMonth, criteria.BirthdayEndDay))
                    throw new ArgumentException("Indica un inicio y un fin de cumpleaños válidos.");
                // Leap reference year accepts Feb 29; a range may cross Dec/Jan.
                start = new DateOnly(2000, criteria.BirthdayStartMonth!.Value, criteria.BirthdayStartDay!.Value);
                end = new DateOnly(2000, criteria.BirthdayEndMonth!.Value, criteria.BirthdayEndDay!.Value);
                if (end < start) end = end.AddYears(1);
                var rangeDays = new HashSet<int>();
                for (var date = start; date <= end; date = date.AddDays(1))
                {
                    var calendarYear = today.Year + (date.Year > 2000 ? 1 : 0);
                    if (date.Month == 2 && date.Day == 29 && !DateTime.IsLeapYear(calendarYear))
                        continue;
                    rangeDays.Add(date.Month * 100 + date.Day);
                    if (date.Month == 2 && date.Day == 28 && !DateTime.IsLeapYear(calendarYear))
                        rangeDays.Add(229);
                }
                return rangeDays.Order().ToArray();
            default: throw new ArgumentException("Período de cumpleaños no válido.");
        }

        var dates = new HashSet<int>();
        for (var date = start; date <= end; date = date.AddDays(1))
        {
            dates.Add(date.Month * 100 + date.Day);
            // Customers born Feb 29 celebrate on Feb 28 in non-leap years.
            if (date.Month == 2 && date.Day == 28 && !DateTime.IsLeapYear(date.Year))
                dates.Add(229);
        }
        return dates.Order().ToArray();
    }

    private static bool ValidMonthDay(int? month, int? day) =>
        month is >= 1 and <= 12 && day is >= 1 && day <= DateTime.DaysInMonth(2000, month.Value);
}
