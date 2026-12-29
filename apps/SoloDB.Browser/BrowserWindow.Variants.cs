using System.Text.Json.Nodes;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private sealed record Variant(Model Shape, string Key, Func<JsonNode> Tag);
    private Variant[] _variants = [];

    private void BindVariant()
    {
        _variant.Visible = false;
        if (_draft is not { AtRoot: true, Scalar: false } draft) return;
        var type = draft.Contract;
        _variants = type.Cases.Select(pair => new Variant(pair.Value, "Tag", () => JsonValue.Create(pair.Key)!))
            .Concat(type.Alternatives.Select(pair => new Variant(pair.Value, "$type", () => JsonValue.Create(pair.Key)!))).ToArray();
        if (_variants.Length == 0) return;
        _variant.Items = _variants.Select(v => v.Shape.Label).ToArray();
        _variant.SelectedIndex = Array.FindIndex(_variants, v => v.Shape == draft.Root);
        _variant.Visible = true;
    }

    private void SelectVariant()
    {
        if (_draft == null || !_variant.Visible || (uint)_variant.SelectedIndex >= _variants.Length) return;
        var choice = _variants[_variant.SelectedIndex];
        if (choice.Shape == _draft.Root) return;
        if (_draft.Errors.Count != 0)
        {
            SetStatus("Correct the invalid fields before switching document type.");
            ShowFields([], Field);
            return;
        }
        var next = _draft.Contract.ChangeShape(_draft.Data, choice.Shape, choice.Key, choice.Tag());
        _draft.Data.Clear();
        foreach (var (key, value) in next) _draft.Data[key] = value?.DeepClone();
        ShowFields([], "");
        UpdateDraft();
    }
}
