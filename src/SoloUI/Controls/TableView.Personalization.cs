using System.Globalization;

namespace SoloUI.Controls;

public partial class TableView : IPersonalizedControl
{
    /// <summary>Gets the stable key for this table within its window's personalization scope.</summary>
    public string? PersonalizationKey { get; init; }

    /// <summary>Gets whether an explicitly keyed table restores and saves user column widths.</summary>
    public bool PersistPersonalization { get; init; } = true;

    bool IPersonalizedControl.PersonalizationReady => _columns.Count > 0;

    private void QueueInitialColumnPersonalization()
    {
        if (_columns.Count == 1 && PersistPersonalization && PersonalizationKey is { Length: > 0 } &&
            Window is { Host.Application: { } app } owner)
        {
            app.QueuePersonalizationRestore(owner);
        }
    }

    void IPersonalizedControl.RestorePersonalization(PersonalizationValue value)
    {
        if (value is not { Kind: "table", Widths: { } widths }) { return; }
        var schema = PersonalizationSchema();
        bool sameSchema = value.Schema is { } stored && stored.AsSpan().SequenceEqual(schema);
        for (int index = 0; index < _columns.Count; index++)
        {
            if (ColumnPreferenceKey(index, schema, sameSchema) is { } key && widths.TryGetValue(key, out float width) &&
                float.IsFinite(width) && width >= 0)
            {
                _columns[index].Width = width;
            }
        }
    }

    private void SaveColumnPersonalization(TableColumn column)
    {
        if (!PersistPersonalization || PersonalizationKey is not { Length: > 0 } ||
            Window?.Host?.Application is not { Personalization: not null } app)
        {
            return;
        }
        int index = _columns.IndexOf(column);
        if (index < 0) { return; }
        var schema = PersonalizationSchema();
        if (ColumnPreferenceKey(index, schema, true) is not { } key) { return; }
        float width = column.Width;
        app.SavePersonalization(this, previous =>
        {
            var widths = new Dictionary<string, float>(StringComparer.Ordinal);
            if (previous is { Kind: "table", Widths: { } saved })
            {
                bool sameSchema = previous.Schema is { } stored && stored.AsSpan().SequenceEqual(schema);
                foreach (var (name, value) in saved)
                {
                    if (sameSchema || name.StartsWith("key:", StringComparison.Ordinal)) { widths[name] = value; }
                }
            }
            widths[key] = width;
            return new("table", Schema: schema, Widths: widths);
        });
    }

    private string[] PersonalizationSchema()
    {
        var schema = new string[_columns.Count];
        for (int index = 0; index < _columns.Count; index++)
        {
            var column = _columns[index];
            schema[index] = column.PersonalizationKey is { Length: > 0 } key ? "key:" + key : "header:" + column.Header;
        }
        return schema;
    }

    private static string? ColumnPreferenceKey(int index, string[] schema, bool sameSchema)
    {
        string identity = schema[index];
        if (Array.IndexOf(schema, identity) != Array.LastIndexOf(schema, identity)) { return null; }
        if (identity.StartsWith("key:", StringComparison.Ordinal)) { return identity; }
        return sameSchema && identity.Length > "header:".Length
            ? "slot:" + index.ToString(CultureInfo.InvariantCulture) : null;
    }
}

public sealed partial class TableColumn
{
    /// <summary>Gets the stable column identity used to restore width across header renames or column order changes.</summary>
    public string? PersonalizationKey { get; init; }
}
