# Release notes

## Unreleased

### Initial source distribution

- SoloUI provides retained controls, layout, CPU drawing, text editing and virtualized item views for .NET 10 and later. Desktop applications run on Windows, macOS and Linux with Wayland or X11.
- The browser backend hosts windows in a page using WebAssembly. The website and Order editor include build instructions for the experimental NativeAOT LLVM toolchain.
- The Component Showcase, visual Designer and Inspector demonstrate the controls, source generation and automation APIs. The desktop package consumer uses the library as a package built locally from this repository.
- SoloTerm uses the reusable terminal control and includes shell integration, session recovery and platform packaging tools.

### Calendar defaults

DatePicker now uses the historical Gregorian calendar by default. Thursday, October 4, 1582 is followed by Friday, October 15. Earlier dates display Julian labels. Stored `ContinuousDateOnly` day numbers are unchanged. Set `CalendarMode` to `DateCalendar.ProlepticGregorian` for Gregorian labels before the transition, or `DateCalendar.ProlepticJulian` for Julian labels throughout.
