using System.Globalization;
using SoloUI.Platform;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private string? _placementPath;
    private const int _maximumPlacementBytes = 256;
    private const float _maximumExtent = 32768;

    private void ReadDesktopPlacement(TerminalLaunch? launch)
    {
        var config = launch?.ConfigPath ?? launch?.UserConfigPath;
        if (config is null or "NONE") { return; }
        _placementPath = config + ".window-placement";
        TrackDesktopPlacement = true;
        try
        {
            using var reader = File.OpenText(_placementPath);
            if (reader.BaseStream.Length > _maximumPlacementBytes) { return; }
            var parts = reader.ReadToEnd().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (!TryReadPlacement(parts, out var saved, out bool maximized)) { return; }
            Size = saved.Size;
            StartupPlacement = saved;
            if (maximized) { State = WindowState.Maximized; }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static bool TryReadPlacement(string[] parts, out DesktopWindowPlacement placement, out bool maximized)
    {
        placement = default;
        maximized = false;
        if (parts.Length < 3 || !ReadNumber(parts[1], out float width) || !ValidExtent(width) ||
            !ReadNumber(parts[2], out float height) || !ValidExtent(height)) { return false; }

        int origin;
        switch (parts[0])
        {
            case "1" when parts.Length is 3 or 6:
                origin = 3;
                break;
            case "2" when parts.Length is 4 or 7 && parts[3] is "normal" or "maximized":
                origin = 4;
                maximized = parts[3] == "maximized";
                break;
            default:
                return false;
        }

        placement = new(new(width, height), ReadDesktopOrigin(parts.AsSpan(origin)));
        return true;
    }

    private static DesktopWindowPosition? ReadDesktopOrigin(ReadOnlySpan<string> parts)
    {
        return parts.Length == 3 && Enum.TryParse(parts[0], out DesktopCoordinates coordinates) && Enum.IsDefined(coordinates) &&
            ReadNumber(parts[1], out float x) && ReadNumber(parts[2], out float y) && Math.Abs(x) <= 1000000 && Math.Abs(y) <= 1000000
            ? new(coordinates, new(x, y)) : null;
    }

    private static bool ReadNumber(string word, out float value) =>
        float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

    private static bool ValidExtent(float size) => size > 0 && size <= _maximumExtent;

    private void SaveDesktopPlacement()
    {
        if (_placementPath is not { } file || Host is not { IsConfigured: true } host ||
            (host.NormalDesktopPlacement ?? StartupPlacement) is not { } placement ||
            !ValidExtent(placement.Size.Width) || !ValidExtent(placement.Size.Height)) { return; }
        var directory = Path.GetDirectoryName(file);
        if (directory is null) { return; }
        var mode = host.Configuration.State == WindowState.Maximized ? "maximized" : "normal";
        var text = FormattableString.Invariant($"2 {placement.Size.Width:R} {placement.Size.Height:R} {mode}");
        if (placement.Position is { } position)
        {
            text += FormattableString.Invariant($" {position.Coordinates} {position.Origin.X:R} {position.Origin.Y:R}");
        }

        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(temporary, text);
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }
}
