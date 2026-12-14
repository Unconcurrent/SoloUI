# Button

`Button` sizes to its caption and theme padding. Set `Size` for a fixed extent. The caption is centered and unwrapped;
text that does not fit is clipped to the padded content area. `Style` defaults to `ButtonStyle.Primary` and also offers
`Secondary` and `Destructive`. Each selects its matching foreground and background roles. Explicit `ForeColor` and
`BackColor` values take precedence; fonts inherit through `Control`.

```csharp
var save = new Button { Text = "Save" };
save.Click += async (_, _) => await SaveAsync();
```

The shared `Press` handles pointer capture, dragging out and back, Space on release, Enter, and cancellation.
The framework supplies focus, the focus ring and the Busy cursor. `Press.IsBusy` stays true while a click handler
is pending. Further activations are dropped by default. Set `Press.BlocksWhileBusy = false` for an action that
must accept more clicks while work runs; Busy then lasts until every pending activation completes.

`TextChanged` runs only when the caption changes, after the protected virtual `OnTextChanged` hook. It uses the
framework setter-event boundary and follows its exception and asynchronous handler rules. Changing `Style` updates
the appearance through normal invalidation.
