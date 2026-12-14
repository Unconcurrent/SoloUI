using SoloUI.Controls;
using SoloUI.Drawing;

namespace SoloUI.ComponentShowcase.Pages;

/// <summary>Real item controls over one shared hundred-thousand-track order.</summary>
internal static class VirtualViewsPage
{
    private static readonly string[] _albums =
        [.. Enumerable.Range(1, 64).Select(static index => $"Album {index}")];
    private static readonly Icon _filledHeart = Icon.FromSvg(
        """
        <svg viewBox="0 0 24 24"><path fill="currentColor"
        d="M12 22 3.5 13.5C-2 8 5 1 10 5.5L12 7l2-1.5C19 1 26 8 20.5 13.5Z"/></svg>
        """).Value;

    public static Control Create()
    {
        var tracks = new Tracks();
        var list = new VirtualListView
        {
            Dock = Edges.Fill,
            Items = tracks,
            ItemHeight = 32,
            Generator = GenerateTrack,
            SelectionMode = SelectionMode.Multiple,
        };
        var grid = new VirtualGridView
        {
            Items = tracks,
            ItemSize = new(132, 82),
            Generator = GenerateAlbum,
            SelectionMode = SelectionMode.Multiple,
        };
        ItemMenuExample.Use(list, CreateTrackMenu(tracks));
        ItemMenuExample.Use(grid, CreateTrackMenu(tracks));
        return new TabView
        {
            Pages =
            [
                new TabPage
                {
                    Text = "Tracks",
                    Content = new Panel { UseThemeBackground = true, Controls = [list] },
                },
                new TabPage { Text = "Albums", Content = grid },
            ],
        };
    }

    private static ContextMenu CreateTrackMenu(Tracks tracks)
    {
        var like = new MenuItem("Like track");
        var menu = new ContextMenu { Controls = [like] };
        menu.Opening += (_, args) =>
        {
            like.Text = args.ItemTarget?.Key is long key && tracks.Liked.Contains(key) ? "Unlike track" : "Like track";
            return default;
        };
        like.Click += (sender, args) =>
        {
            if (args.ItemTarget is { Key: long key } target && target.TryResolve(out _)) { tracks.ToggleLike(key); }
            return default;
        };
        return menu;
    }

    private static Panel GenerateTrack(VirtualItemBinding item, Control? recycled)
    {
        if (recycled is Panel row && row.GetType() == typeof(Panel)
            && row.Children is [LikeCheckBox like, var play, var album] && like.HasRowChildren(play, album))
        {
            like.Bind(item);
            return row;
        }

        var playButton = new Button { Icon = Lucide.Get("play"), Dock = Edges.Left };
        var albumLabel = new Label { Dock = Edges.Fill };
        var likeButton = new LikeCheckBox(playButton, albumLabel);
        var panel = new Panel { Controls = [likeButton, playButton, albumLabel] };
        likeButton.Bind(item);
        return panel;
    }

    private static Button GenerateAlbum(VirtualItemBinding item, Control? recycled)
    {
        var album = recycled as Button ?? new Button { Icon = Lucide.Get("disc-3") };
        album.Text = _albums[(int)(item.Key % _albums.Length)];
        return album;
    }

    private sealed class LikeCheckBox : CheckBox
    {
        private readonly ControlPart _choicePaint;
        private readonly Button _play;
        private readonly Label _album;
        private VirtualItemBinding _item;

        internal LikeCheckBox(Button play, Label album)
        {
            _choicePaint = Composition.Parts[0].Part;
            _play = play;
            _album = album;
            Dock = Edges.Right;
            ToolTipText = "Like";
            CheckedIcon = _filledHeart;
            UncheckedIcon = Lucide.Get("heart");
            _play.Click += (_, _) =>
            {
                var tracks = (Tracks)_item.Source;
                tracks.Playing = _item.Key;
                _play.Text = "Playing";
                return default;
            };
        }

        // The choice reads its own state. Any additional painter can observe a sibling or ancestor instead.
        internal override bool IgnoresOtherHoverState => CompositionIfAny is { Parts: [var choice] }
            && ReferenceEquals(choice.Part, _choicePaint) && choice.Layer == CompositionLayer.Content;

        internal bool HasRowChildren(Control play, Control album) => ReferenceEquals(_play, play) && ReferenceEquals(_album, album);

        internal void Bind(VirtualItemBinding item)
        {
            _item = item;
            _album.Text = _albums[(int)(item.Key % _albums.Length)];
            var tracks = (Tracks)item.Source;
            _play.Text = tracks.Playing == item.Key ? "Playing" : "Play";
            IsChecked = tracks.Liked.Contains(item.Key);
        }

        protected override float IndicatorWidth(ThemeMetrics metrics) => metrics.ControlHeight;

        protected override ValueTask ActivateChoice()
        {
            var item = _item;
            bool liked = IsChecked == false;
            var activation = base.ActivateChoice();
            ((Tracks)item.Source).SetLiked(item.Key, liked);
            return activation;
        }
    }

    private sealed class Tracks : ItemSource, IItemOrderSnapshot
    {
        internal HashSet<long> Liked { get; } = [];
        internal long Playing { get; set; } = -1;
        public override int Count => 100_000;
        public override bool HasKeys => true;
        public override IItemOrderSnapshot GetOrderSnapshot() => this;
        public override long GetKey(int index) => index;
        public override int IndexOfKey(long key) => key >= 0 && key < Count ? (int)key : -1;
        public override string GetText(int index) => _albums[index % _albums.Length];

        internal void ToggleLike(long key)
        {
            SetLiked(key, !Liked.Contains(key));
            NotifyChanged((int)key, 1);
        }

        internal void SetLiked(long key, bool value)
        {
            if (value) { Liked.Add(key); }
            else { Liked.Remove(key); }
        }
    }
}
