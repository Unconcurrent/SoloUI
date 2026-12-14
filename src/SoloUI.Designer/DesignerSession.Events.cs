using System.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private string? _userPartial;

    /// <summary>Allows empty handler stubs to be appended to the paired, file-scoped template partial.</summary>
    /// <param name="path">The handwritten template partial beside the recorded generated partial.</param>
    public void EnableEventStubs(string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string expected = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_document.SourcePath)) ?? string.Empty,
            _windowClass + ".cs");
        if (!string.Equals(Path.GetFullPath(path), expected, StringComparison.Ordinal) || !File.Exists(expected))
        {
            throw new ArgumentException("Use the known handwritten partial from the project template.", nameof(path));
        }
        _userPartial = expected;
    }

    private void AddDefaultBinding(Control control)
    {
        if (_document.Find(control) is not { } item || DefaultEvent(item.Table) is not { } member)
        {
            return;
        }
        if (_document.Bindings.Any(binding => ReferenceEquals(binding.Instance, control) && binding.Event == member))
        {
            _status.Text = "The default event already has a named handler.";
            return;
        }
        if (_userPartial is not { } path)
        {
            _status.Text = "This session has no registered handwritten template partial.";
            return;
        }

        try
        {
            var registration = _catalog.Event(member);
            string method = "On" + member.Name + "_" + Guid.NewGuid().ToString("N");
            var binding = registration.AddPlaceholder(control, method);
            try
            {
                File.AppendAllText(path, _writer.HandlerStub(method, registration), Encoding.UTF8);
            }
            catch
            {
                binding.Remove();
                throw;
            }
            _document.Bindings.Add(binding);
            ScheduleOutput();
            _status.Text = "Handler added. Rebuild to run it.";
        }
        catch (IOException failure)
        {
            _status.Text = failure.Message;
        }
        catch (UnauthorizedAccessException failure)
        {
            _status.Text = failure.Message;
        }
        catch (InvalidOperationException failure)
        {
            _status.Text = failure.Message;
        }
    }

    private static DesignMember? DefaultEvent(DesignTable? table)
    {
        for (; table is not null; table = table.BaseTable)
        {
            foreach (var member in table.Members)
            {
                if (member is IDesignEvent { IsDefault: true }) { return member; }
            }
        }
        return null;
    }
}
