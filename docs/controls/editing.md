# Text and value entry

Assign `Text` as a string and handle `TextChanged` after the committed change. `TextBox` is single-line, `TextArea` supports wrapping, colour ranges and a line-number gutter, and `SearchBox` raises `Search` on Enter. Set `ReadOnly` to keep selection without accepting edits. `TextBox.Password` masks by grapheme and keeps the contents out of clipboard offers and native surrounding text. The application can still read the document.

Two views can share a `TextDocument`. This also works for a field and a read-only `Label`. The first read of `Text` after an edit can allocate a string containing the entire document. The document reuses that string until the next edit. Sharing the document lets both views read the same storage. Each view keeps its own caret, selection, scroll and IME composition. A committed edit reaches both views before their change handlers run. Capture `Text` in a local string if an async handler needs the same value after an await. Native composition is a draft and does not raise `TextChanged` until it commits.

A single-line view shows hard line breaks from its document as spaces and retains their original offsets. A multiline view of the same document continues to show those breaks. Typing or pasting a line break into the single-line view inserts a space.

```csharp
var notes = new TextDocument("Order notes");
var editor = new TextArea(notes) { ShowLineNumbers = true };
var preview = new TextArea(notes) { ReadOnly = true };
editor.TextChanged += (_, _) => SaveDraftAsync(editor.Text);
```

To read just a range, borrow the document on its owning thread. `CopyTo` reads directly from the stored pieces into your span, even when the range crosses a piece boundary. The start and length count UTF-16 code units. Dispose the read before editing or awaiting, and dispose nested reads in reverse order.

```csharp
static void ReadRange(TextDocument document, int start, Span<char> destination)
{
    using var read = document.Read();
    read.CopyTo(start, destination);
}

Span<char> prefix = stackalloc char[Math.Min(128, editor.Document.Length)];
ReadRange(editor.Document, 0, prefix);
```

An editable view exposes `IEditTarget` through `GetCapability<IEditTarget>()`. Its operations return the actual result. An empty selection declines Copy and Cut, and deletion for Cut follows an accepted clipboard offer. Paste applies only if the captured field, caret and document revision are still current. Undo and Redo replay groups of committed edits on the shared document. The history holds up to 128 entries and 262,144 UTF-16 code units of inserted and removed text combined. An individual edit larger than that clears history and cannot be undone.

Set `SelectedTextBackground` and `SelectedTextForeground` to customize the text highlight. A transparent background lets an active selection change only the glyph color. Set the foreground to `null` to retain each run's ordinary ink, including authored colors. `Selection` controls items and rows independently. The same `InactiveSelectionAmount` applies to either fill when inactive.

```csharp
window.Theme = Theme.Black with
{
    SelectedTextBackground = Color.Gold,
    SelectedTextForeground = Color.Black,
};
```

`NumericBox` and `DatePicker` parse and display values using their `Culture`. Their typed value remains the last accepted value while an incomplete draft is still in the field. `NumericBox` applies its range and step to commits and spinner input. Hold either spinner arrow or the Up or Down key to repeat. The first repeat follows a 400 ms delay, then steps arrive every 50 ms. On a touchscreen, hold an arrow until the touch hold is recognized. Release, focus loss, disabling the field or reaching a limit stops the repeat.

### Numeric precision

`NumericBox` keeps a `decimal` value and displays the shortest ordinary decimal spelling by default, dropping unnecessary fractional zeroes. Set `MaximumDecimalDigits` to cap precision or `MinimumDecimalDigits` to pad the fractional part. Setting both to the same number gives a fixed precision. The allowed range is 0 through 28, with the minimum no greater than the maximum.

| Value | Optional second digit | Fixed two digits |
|---|---|---|
| 343.4 | 343.4 | 343.40 |
| 343.456 | 343.46 | 343.46 |

```csharp
var compact = new NumericBox { MaximumDecimalDigits = 2, Value = 343.4m };
var fixedWidth = new NumericBox { MinimumDecimalDigits = 2, MaximumDecimalDigits = 2, Value = 343.4m };
```

Typing and pasting can include extra digits until commit. On Enter or focus loss the field rounds the stored value to the cap, with midpoint ties away from zero. Assignment and stepping follow the same rule. The field accepts the culture's decimal and group separators. A range that contains no representable value at the selected precision is rejected. Choose a step large enough to change the rounded value.

Both properties appear in the designer and generated C#. To connect a `Slider` and `ProgressBar`, convert the slider's `double` to `decimal` once on entry to the field, then use the committed `NumericBox.Value` for both controls.

`DatePicker.Value` is a `ContinuousDateOnly`. `CalendarMode` defaults to `DateCalendar.HistoricalGregorian`. Choose `DateCalendar.ProlepticGregorian` or `DateCalendar.ProlepticJulian` to use a single calendar throughout. Changing calendar mode relabels the committed day and any valid draft without changing their day numbers. The field retains rejected draft text for correction. Select the whole date to type a replacement in the field's date format. Left and Right move between date parts, and Escape restores the committed display.

Open the calendar with Alt+Down or the calendar icon. Use the heading or Ctrl+Up to browse months, years, and centuries. Page Up and Page Down move between pages. In the month, year, and century views, Home and End move to the first or last selectable entry on the page. Press Enter or click an entry to narrow the view and choose a day. Escape closes the calendar and returns to the field draft.

### Formatting a value for display

`SoloFormat` uses the host's numeric separators by default. Pass an explicit `CultureInfo` for a different number format. Use `TryNumber` to write directly to a span in an update loop, or `Number` to obtain a string. `TryParseNumber` reads the same decimal notation as a numeric field. `Real` accepts numeric format strings, including percentages. `Elapsed` displays total hours, minutes and seconds without consulting a calendar.

```csharp
Span<char> buffer = stackalloc char[64];
if (SoloFormat.TryNumber(123.40m, buffer, out int count))
{
    Console.Out.WriteLine(buffer[..count]);
}
string percent = SoloFormat.Real(0.125, "P1");
string playback = SoloFormat.Elapsed(TimeSpan.FromSeconds(65)); // 1:05
string date = ContinuousDateOnly.FromDateOnly(new DateOnly(2026, 12, 14)).ToShortDateString();
```

The browser reads number symbols and short date order from the host. The Windows date field reads the user's short date pattern. Explicit cultures can supply custom patterns and native digits. String columns use ordinal order by default. Specify a comparer on a column for linguistic sorting. Item prefix search is ordinal and case-insensitive. Override `ItemSource.FindPrefix` for language-specific matching.

Calling `ToString`, parsing or interpolating an application value can initialize runtime culture data before SoloUI sees the result. The browser host prepares the current culture's number, date and comparison data once at startup. The browser performance timeline records the time as `SoloUI.applicationCulture`. An application requesting another culture pays its first-use cost.

### Continuous days and civil dates

Open the example calendar on Thursday, October 4, 1582 and press Right. The next day is Friday, October 15.
Clear **Historical Gregorian** to see the same absolute day in the proleptic Gregorian calendar.
Use `ParseDraft()` to show the reason a
typed date was rejected before committing it.

```csharp
var picker = new DatePicker
{
    Value = ContinuousDateOnly.FromComponents(
        new(DateEra.AnnoDomini, 1582, 10, 4), DateCalendar.HistoricalGregorian).Value,
};
```

`ContinuousDateOnly` counts signed days from proleptic Gregorian January 1, AD 1. Day zero is its default value. Compare values or read `DayOfWeek` without choosing a calendar. Use `FromComponents` to interpret an era, positive year of era, month and day in a chosen calendar. Use `GetComponents` to label the same day in that calendar. `historical.ToShortDateString()` uses the same localized pattern as the date picker. Pass a calendar and culture explicitly to format for another audience.

In `DateCalendar.HistoricalGregorian`, Thursday October 4, 1582 is followed by Friday October 15. The labels October 5 through 14 return a `HistoricalGap` failure. The proleptic Gregorian and Julian calendars each allow those labels and assign them according to their own rules.

```csharp
var historical = ContinuousDateOnly.FromComponents(
    new CivilDateComponents(DateEra.AnnoDomini, 1582, 10, 4),
    DateCalendar.HistoricalGregorian);

if (historical.TryGetValue(out var day) && day.ToDateOnly().TryGetValue(out var gregorian))
{
    Console.WriteLine(gregorian.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)); // 1582-10-14
}
```

`FromDateOnly`, `FromDateTime` and `FromDateTimeOffset` preserve the input's Gregorian date. A `DateTime` uses its date fields regardless of `Kind`. A `DateTimeOffset` uses the date at its stored offset. To interpret the same numeric fields in another calendar, pass them to `FromComponents` with that calendar.

Check the `Result` returned by `ToDateOnly`, `ToDateTime` or `ToDateTimeOffset`. The date must fall from Gregorian January 1, AD 1 through December 31, AD 9999. Timestamp output takes an explicit `TimeOnly` plus a `DateTimeKind` or offset. An offset must be a whole number of minutes within ±14 hours of UTC, and the resulting UTC instant must fit the framework range. `DateConversionException.Failure` distinguishes these conditions.

Assign the initial value through `ICellEditor<T>.Value` to begin an explicit draft. It survives focus moving to another control, so an Apply button can call `CommitAsync` on the actual draft and display an error with `ErrorText`. The validated value goes back to the caller, which owns any repository save. `Cancel` ends the local draft and does not reverse a save already accepted by the caller. Plain click handlers and custom typed editors use the same ValueTask lifecycle.

In an explicit numeric or date draft, stepping and choosing a calendar day update the draft text. Enter can reach an enclosing editor's submit handler. `CommitAsync` accepts the typed value and `Cancel` restores the last accepted value. A custom composed editor can use a plain `TextBox` as its input and accept the value after its own validation completes.

## Dates, clocks and durations

Use `TemporalPicker<T>` for nullable `DateOnly`, `TimeOnly`, `DateTime`, `DateTimeOffset` or `TimeSpan`. Type an ISO date or timestamp, a 24-hour time, or a duration such as `-2.03:15:00`. Alt+Down or the icon opens the picker. Enter accepts a valid selection and Escape keeps the previous text. Date fields use Gregorian days throughout. Seconds accept a decimal point and up to seven fractional digits.

```csharp
var start = new TemporalPicker<DateTimeOffset> { Value = DateTimeOffset.UtcNow };
var elapsed = new TemporalPicker<TimeSpan> { Value = TimeSpan.FromMinutes(45) };
```

Read `Text` during editing to retain a partial draft. `Value` parses the draft and returns null when empty. Handle invalid input before committing. A timestamp with Z is UTC, an offset-free DateTime is unspecified, and DateTimeOffset retains the supplied offset. When reusing a text field for an unrelated record, call `Document.ClearHistory()` after binding the new text so undo stays within that record.

## Code editing

Use `CodeTextBox` for a multiline document with language assistance. [Compass.cs](Compass.cs) is a standalone consumer for a .NET console project with implicit usings and a reference to SoloUI. Type `n` and press Ctrl+Space, then Tab to insert `north`. The provider colours completed directions and supplies a description at the caret.

Assign an `ICodeLanguageProvider` to `Language`. Its `AnalyzeAsync` receives immutable text, a document revision, a UTF-16 caret offset, the environment version and a flag indicating whether to offer completions. Return sorted non-overlapping `TextStyleRange` values. Each completion specifies a display label, replacement text and the exact start and length to replace. Add `Kind`, `Type`, `Signature`, `Documentation` and `Annotation` to explain suggestions. Use `request.Dark` to choose colours for the current background. A single undo reverses an accepted suggestion. Handle `AnalysisChanged` to display `Analysis.Symbol`, `Signature` and `Diagnostics` in your own layout. A null result means the previous analysis is stale.

The call starts on the UI thread. Return promptly and queue expensive work on the provider's own worker. Observe cancellation and allow overlapping requests. SoloUI discards superseded responses. Replace the provider when changing languages, or call `RefreshLanguage()` when the project or declarations change. The application owns provider disposal.

Typing a dot requests completion. Ctrl+Space, Command+Space or `RequestCompletion()` on a focused editor also open suggestions. Up and Down move the selection. Click a suggestion or press Enter or Tab to accept it. Escape dismisses the list. Scroll the documentation beside a suggestion to see long signatures and explanations. The caret stays in the editor. Native composition keeps control of its own keystrokes.

The editor pairs brackets and quotes, indents new lines and selected blocks, and handles find, replace and line moves. Set the provider’s `LineComment` prefix for Ctrl+/ or return null to disable that command. Ctrl+F and Ctrl+H open find and replace. F3 repeats a search. Enter and line commands preserve the surrounding line-ending convention. Alt+Up or Alt+Down moves the selected lines. Hold Shift to duplicate them.

Diagnostics carry a UTF-16 span and a message. Set `IsWarning` for amber marks. Hover shows the problem or the symbol and its documentation. F8 and Shift+F8 select problems in source order. A separate problems view can call `GoToDiagnostic` with an item from the current analysis.
