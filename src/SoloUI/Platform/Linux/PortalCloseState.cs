using System.Xml;

namespace SoloUI.Platform.Linux;

// Cold cancellation policy, independent of native message ownership. A backend
// missing-object error alone says nothing about the public request's lifetime.
internal sealed class PortalCloseState
{
    private readonly TimeProvider _time;
    private readonly long _deadline;
    private Exception? _firstCloseFailure;
    private Exception? _failure;

    internal PortalCloseState(TimeProvider time)
    {
        _time = time;
        _deadline = (long)Int128.Min(long.MaxValue, (Int128)time.GetTimestamp() + (Int128)time.TimestampFrequency * 5);
    }

    internal PortalCloseStep Step { get; private set; }

    internal TimeSpan Delay { get; private set; }

    internal bool Done => Step is PortalCloseStep.Complete or PortalCloseStep.Failed;

    internal Result<Exception> Outcome => Step switch
    {
        PortalCloseStep.Complete => default,
        PortalCloseStep.Failed => new(_failure ?? throw new InvalidOperationException("The close failure is missing.")),
        _ => throw new InvalidOperationException("Cancellation has not finished."),
    };

    internal TimeSpan Remaining()
    {
        Int128 remaining = ((Int128)_deadline - _time.GetTimestamp()) * TimeSpan.TicksPerSecond / _time.TimestampFrequency;
        if (remaining <= 0)
        {
            Fail(_firstCloseFailure ?? new TimeoutException("The portal request did not close before its deadline."));
            return TimeSpan.Zero;
        }

        return TimeSpan.FromTicks((long)Int128.Min(long.MaxValue, remaining));
    }

    internal void Closed(Exception? error)
    {
        if (error is null)
        {
            Step = PortalCloseStep.Complete;
        }
        else if (IsMissing(error))
        {
            _firstCloseFailure ??= error;
            Step = PortalCloseStep.Inspect;
            Delay = TimeSpan.Zero;
        }
        else
        {
            Fail(error is TimeoutException && _firstCloseFailure is not null ? _firstCloseFailure : error);
        }
    }

    internal void Inspected(string? xml, Exception? error)
    {
        bool? exists = error is null ? HasRequest(xml) : IsMissing(error) ? false : null;
        if (exists is false)
        {
            Step = PortalCloseStep.Complete;
        }
        else if (exists is true)
        {
            Step = PortalCloseStep.Close;
            Delay = TimeSpan.FromMilliseconds(10);
        }
        else
        {
            Fail(_firstCloseFailure ?? throw new InvalidOperationException("Inspection has no preceding Close failure."));
        }
    }

    internal void Fail(Exception error)
    {
        _failure = error;
        Step = PortalCloseStep.Failed;
    }

    private static bool IsMissing(Exception error) =>
        error is DbusRemoteException { Name: "org.freedesktop.DBus.Error.UnknownObject" };

    private static bool? HasRequest(string? xml)
    {
        if (xml is null)
        {
            return null;
        }

        try
        {
            using var text = new StringReader(xml);
            // Standard introspection includes a DOCTYPE; skip it without
            // loading an external DTD or resolving entity definitions.
            using var reader = XmlReader.Create(text, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            if (reader.MoveToContent() != XmlNodeType.Element || reader.Name != "node" || reader.NamespaceURI.Length != 0)
            {
                return null;
            }

            bool found = false;
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.Depth == 1 && reader.Name == "interface"
                    && reader.NamespaceURI.Length == 0
                    && string.Equals(reader.GetAttribute("name"), "org.freedesktop.portal.Request", StringComparison.Ordinal))
                {
                    found = true;
                }
            }

            return found;
        }
        catch (XmlException)
        {
            return null;
        }
    }
}

internal enum PortalCloseStep
{
    Close,
    Inspect,
    Complete,
    Failed,
}
