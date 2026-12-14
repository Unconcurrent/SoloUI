using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI.Controls;

public sealed partial class WebView
{
    private sealed class PageOptions(Action<int?> complete) : IWebViewOptionMenu
    {
        private readonly Menu _menu = new();
        private bool _finished;

        internal bool Open(WebView view, RectangleF anchor, IReadOnlyList<WebViewOption> rows)
        {
            MenuItem? selected = null;
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                int index = i;
                var item = new MenuItem
                {
                    Text = row.Text.Replace("&", "&&", StringComparison.Ordinal),
                    Enabled = row.Enabled && !row.GroupLabel,
                    Checked = row.Selected,
                };
                if (row.Selected) { selected = item; }
                item.Click += (_, _) => { Finish(index); return default; };
                _menu.Controls.Add(item);
            }

            return _menu.OpenAt(view, anchor, PopupSide.Below, keyboard: false, preserveParentFocus: true, grabInput: false,
                shown: popup =>
                {
                    popup.Closed += (_, _) => { Finish(null); return default; };
                    _menu.HighlightHostedChoice(selected);
                }).IsSuccess;
        }

        public void HandleKey(KeyEventArgs key) => _menu.HandleHostedChoiceKey(key);

        private void Finish(int? selected)
        {
            if (_finished) { return; }
            _finished = true;
            complete(selected);
        }

        public void Dispose()
        {
            _finished = true;
            _menu.Dispose();
        }
    }
}
