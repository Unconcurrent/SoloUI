using System.ComponentModel;
using SoloUI.Controls;
using SoloUI.Text;
using SoloUI.Terminal.Platform;

namespace SoloUI.Terminal.Configuration;

internal sealed class TerminalRegistrationPanel : StackPanel
{
    private readonly TerminalRegistration _service;
    private readonly Label _status = new() { Wrapping = TextWrapping.Wrap };
    private readonly Button _register = new() { Text = "Register as a terminal option" };
    private readonly Button _choose = new();
    private readonly Button _remove = new() { Text = "Remove terminal registration" };
    private RegistrationState _state;
    private bool _working;

    internal TerminalRegistrationPanel(TerminalRegistration service, Dialog dialog)
    {
        _service = service;
        _choose.Text = service.ChooseText;
        Spacing = 6;
        Controls.Add(new Label { Text = "Default terminal" });
        Controls.Add(_status);
        Controls.Add(_register);
        Controls.Add(_choose);
        Controls.Add(_remove);
        RefreshButtons();
        dialog.ActivationChanged += (_, _) => dialog.IsActive ? ReadAsync() : default;
        _register.Click += (_, _) => ChangeAsync(_service.RegisterAsync);
        _remove.Click += (_, _) => ChangeAsync(_service.RemoveAsync);
        _choose.Click += (_, _) => OpenChooserAsync();
    }

    internal ValueTask ReadAsync() => ChangeAsync(_service.ReadAsync);

    private async ValueTask ChangeAsync(Func<ValueTask<RegistrationState>> change)
    {
        if (_working) { return; }
        _working = true;
        RefreshButtons();
        try
        {
            var state = await change();
            if (IsDisposed) { return; }
            _state = state;
            _status.Text = state switch
            {
                RegistrationState.Unregistered => "SoloTerm is not registered as a terminal option.",
                RegistrationState.Registered => "SoloTerm is registered as a terminal option.",
                RegistrationState.Selected => "SoloTerm is the default terminal.",
                RegistrationState.ChooseAnother => "Choose another default terminal before removing the registration.",
                _ => "Terminal registration is unavailable for this installation.",
            };
        }
        catch (Exception failure) when (failure is IOException or Win32Exception or UnauthorizedAccessException)
        {
            if (!IsDisposed) { _status.Text = failure.Message; }
        }
        finally
        {
            _working = false;
            if (!IsDisposed) { RefreshButtons(); }
        }
    }

    private async ValueTask OpenChooserAsync()
    {
        try
        {
            string message = await _service.OpenChooserAsync();
            await ReadAsync();
            if (!IsDisposed) { _status.Text = message; }
        }
        catch (Exception failure) when (failure is IOException or Win32Exception or UnauthorizedAccessException)
        {
            if (!IsDisposed) { _status.Text = failure.Message; }
        }
    }

    private void RefreshButtons()
    {
        _register.Visible = _state == RegistrationState.Unregistered;
        _choose.Visible = _remove.Visible = _state is RegistrationState.Registered or RegistrationState.Selected or
            RegistrationState.ChooseAnother;
        _register.Enabled = _choose.Enabled = _remove.Enabled = !_working;
    }
}
