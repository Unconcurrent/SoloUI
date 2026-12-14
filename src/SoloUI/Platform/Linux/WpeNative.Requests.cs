using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal static partial class WpeNative
{
    [LibraryImport(_library, EntryPoint = "webkit_web_view_load_uri", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void Navigate(nint web, string uri);

    [LibraryImport(_library, EntryPoint = "webkit_web_view_load_html", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void LoadHtml(nint web, string html, string? baseUri);

    [LibraryImport(_library, EntryPoint = "webkit_web_view_go_back")]
    internal static partial void GoBack(nint web);

    [LibraryImport(_library, EntryPoint = "webkit_web_view_go_forward")]
    internal static partial void GoForward(nint web);

    [LibraryImport(_library, EntryPoint = "webkit_web_view_reload")]
    internal static partial void Reload(nint web);

    [LibraryImport(_library, EntryPoint = "webkit_web_view_stop_loading")]
    internal static partial void StopLoading(nint web);

    [LibraryImport(_library, EntryPoint = "webkit_web_view_get_uri")]
    internal static partial nint GetUri(nint web);

    [LibraryImport(_library, EntryPoint = "webkit_web_view_get_title")]
    internal static partial nint GetTitle(nint web);

    [LibraryImport(_library, EntryPoint = "webkit_web_view_is_loading")]
    internal static partial int IsLoading(nint web);

    [LibraryImport(_library, EntryPoint = "webkit_web_view_can_go_back")]
    internal static partial int CanGoBack(nint web);

    [LibraryImport(_library, EntryPoint = "webkit_web_view_can_go_forward")]
    internal static partial int CanGoForward(nint web);

    [LibraryImport(_library, EntryPoint = "webkit_navigation_policy_decision_get_navigation_action")]
    internal static partial nint NavigationAction(nint decision);

    [LibraryImport(_library, EntryPoint = "webkit_navigation_action_get_request")]
    internal static partial nint NavigationRequest(nint action);

    [LibraryImport(_library, EntryPoint = "webkit_uri_request_get_uri")]
    internal static partial nint RequestUri(nint request);

    [LibraryImport(_library, EntryPoint = "webkit_policy_decision_use")]
    internal static partial void UsePolicy(nint decision);

    [LibraryImport(_library, EntryPoint = "webkit_policy_decision_ignore")]
    internal static partial void IgnorePolicy(nint decision);

    [LibraryImport(_library, EntryPoint = "webkit_script_dialog_get_dialog_type")]
    internal static partial int DialogType(nint dialog);

    [LibraryImport(_library, EntryPoint = "webkit_script_dialog_get_message")]
    internal static partial nint DialogMessage(nint dialog);

    [LibraryImport(_library, EntryPoint = "webkit_script_dialog_prompt_get_default_text")]
    internal static partial nint DialogDefault(nint dialog);

    [LibraryImport(_library, EntryPoint = "webkit_script_dialog_ref")]
    internal static partial nint RefDialog(nint dialog);

    [LibraryImport(_library, EntryPoint = "webkit_script_dialog_unref")]
    internal static partial void UnrefDialog(nint dialog);

    [LibraryImport(_library, EntryPoint = "webkit_script_dialog_close")]
    internal static partial void CloseDialog(nint dialog);

    [LibraryImport(_library, EntryPoint = "webkit_script_dialog_confirm_set_confirmed")]
    internal static partial void SetDialogConfirmed(nint dialog, int accepted);

    [LibraryImport(_library, EntryPoint = "webkit_script_dialog_prompt_set_text", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void SetDialogText(nint dialog, string text);

    [LibraryImport(_library, EntryPoint = "webkit_file_chooser_request_get_select_multiple")]
    internal static partial int ChooseMultiple(nint request);

    [LibraryImport(_library, EntryPoint = "webkit_file_chooser_request_select_files")]
    internal static partial void SelectFiles(nint request, nint files);

    [LibraryImport(_library, EntryPoint = "webkit_file_chooser_request_cancel")]
    internal static partial void CancelFiles(nint request);

    [LibraryImport(_library, EntryPoint = "webkit_web_view_evaluate_javascript", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void Evaluate(nint web, string script, nint scriptLength, string? world, nint source,
        nint cancellable, nint callback, nint data);

    [LibraryImport(_library, EntryPoint = "webkit_web_view_evaluate_javascript_finish")]
    internal static partial nint FinishEvaluation(nint web, nint result, out nint error);

    [LibraryImport(_library, EntryPoint = "webkit_web_view_terminate_web_process")]
    internal static partial void TerminateWebProcess(nint web);

    [LibraryImport(_library, EntryPoint = "jsc_value_to_json")]
    internal static partial nint ToJson(nint value, uint indent);

    [LibraryImport(_library, EntryPoint = "jsc_value_is_undefined")]
    internal static partial int IsUndefined(nint value);

    [LibraryImport(_library, EntryPoint = "webkit_option_menu_get_n_items")]
    internal static partial uint OptionCount(nint menu);

    [LibraryImport(_library, EntryPoint = "webkit_option_menu_get_item")]
    internal static partial nint OptionItem(nint menu, uint index);

    [LibraryImport(_library, EntryPoint = "webkit_option_menu_item_get_label")]
    internal static partial nint OptionLabel(nint item);

    [LibraryImport(_library, EntryPoint = "webkit_option_menu_item_is_enabled")]
    internal static partial int OptionEnabled(nint item);

    [LibraryImport(_library, EntryPoint = "webkit_option_menu_item_is_selected")]
    internal static partial int OptionSelected(nint item);

    [LibraryImport(_library, EntryPoint = "webkit_option_menu_item_is_group_label")]
    internal static partial int OptionGroup(nint item);

    [LibraryImport(_library, EntryPoint = "webkit_option_menu_activate_item")]
    internal static partial void ActivateOption(nint menu, uint index);

    [LibraryImport(_library, EntryPoint = "webkit_option_menu_close")]
    internal static partial void CloseOption(nint menu);

    private static readonly string[] _requestsExports =
    [
        "webkit_web_view_load_uri",
        "webkit_web_view_load_html",
        "webkit_web_view_go_back",
        "webkit_web_view_go_forward",
        "webkit_web_view_reload",
        "webkit_web_view_stop_loading",
        "webkit_web_view_get_uri",
        "webkit_web_view_get_title",
        "webkit_web_view_is_loading",
        "webkit_web_view_can_go_back",
        "webkit_web_view_can_go_forward",
        "webkit_navigation_policy_decision_get_navigation_action",
        "webkit_navigation_action_get_request",
        "webkit_uri_request_get_uri",
        "webkit_policy_decision_use",
        "webkit_policy_decision_ignore",
        "webkit_script_dialog_get_dialog_type",
        "webkit_script_dialog_get_message",
        "webkit_script_dialog_prompt_get_default_text",
        "webkit_script_dialog_ref",
        "webkit_script_dialog_unref",
        "webkit_script_dialog_close",
        "webkit_script_dialog_confirm_set_confirmed",
        "webkit_script_dialog_prompt_set_text",
        "webkit_file_chooser_request_get_select_multiple",
        "webkit_file_chooser_request_select_files",
        "webkit_file_chooser_request_cancel",
        "webkit_web_view_evaluate_javascript",
        "webkit_web_view_evaluate_javascript_finish",
        "webkit_web_view_terminate_web_process",
        "jsc_value_to_json",
        "jsc_value_is_undefined",
        "webkit_option_menu_get_n_items",
        "webkit_option_menu_get_item",
        "webkit_option_menu_item_get_label",
        "webkit_option_menu_item_is_enabled",
        "webkit_option_menu_item_is_selected",
        "webkit_option_menu_item_is_group_label",
        "webkit_option_menu_activate_item",
        "webkit_option_menu_close",
    ];
}
