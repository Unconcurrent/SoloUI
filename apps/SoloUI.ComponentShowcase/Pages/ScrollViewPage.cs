using SoloUI.Controls;

namespace SoloUI.ComponentShowcase.Pages;

/// <summary>The ScrollView page: two hundred rows in a scroll view.</summary>
internal static class ScrollViewPage
{
    public static Control Create()
    {
        var rows = new StackPanel { Padding = new(16), Spacing = 6 };
        for (var row = 1; row <= 200; row++)
        {
            rows.Controls.Add(new Label { Text = "Row " + row + " of 200" });
        }

        return new ScrollView { Content = rows };
    }
}
