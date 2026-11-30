# Birthday filters

`BirthdayAudienceDates.Resolve` evaluates today in the tenant's configured time zone. Week is Monday through Sunday. Today, this week, this month and a month/day range compare only month and day, independent of birth year. Ranges may cross December and January. Missing birthdays are excluded. In nonleap years, a February 29 birthday is included on February 28, per the owner's approved rule; in leap years it is included on February 29.

The selector shows birthday periods but neither a customer's birth date nor year. No automatic birthday campaign is created. Tests cover year boundaries, leap years, the approved policy and time-zone changes.
