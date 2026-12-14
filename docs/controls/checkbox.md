# CheckBox state artwork

A CheckBox can display different artwork for its checked and unchecked states. Both icons occupy the same indicator slot, and the whole row remains the activation target.

```csharp
using SoloUI.Controls;
using SoloUI.Drawing;

var heart = Lucide.Get("heart");
var like = new CheckBox
{
    Text = "Like this track",
    CheckedIcon = heart,
    UncheckedIcon = heart,
};
```

The same outline uses the active theme's Primary when checked and the control's ForeColor when unchecked. Assign `CheckedIconColor` and `UncheckedIconColor` to choose explicit tints. `Color.Empty` restores the effective default. The tint applies to Lucide artwork and SVG `currentColor`. Explicit SVG colors and bitmap pixels keep their original colors. A muted outline marks disabled artwork.

For a stronger distinction, use separate outline and filled artwork:

```csharp
like.CheckedIcon = Icon.FromSvg(
    """
    <svg viewBox="0 0 24 24"><path fill="currentColor"
    d="M12 22 3.5 13.5C-2 8 5 1 10 5.5L12 7l2-1.5C19 1 26 8 20.5 13.5Z"/></svg>
    """).Value;
```

Set either icon to `null` to use the stock indicator for that state. Mixed always displays its standard minus. The live designer can edit and reset both artwork and tint declarations.
