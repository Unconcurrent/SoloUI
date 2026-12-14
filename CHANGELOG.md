# Release notes

## Unreleased

DatePicker now uses the historical Gregorian calendar by default. Thursday, October 4, 1582 is followed by Friday, October 15. Earlier dates display Julian labels. Stored `ContinuousDateOnly` day numbers are unchanged. Set `CalendarMode` to `DateCalendar.ProlepticGregorian` for Gregorian labels before the transition, or `DateCalendar.ProlepticJulian` for Julian labels throughout.
