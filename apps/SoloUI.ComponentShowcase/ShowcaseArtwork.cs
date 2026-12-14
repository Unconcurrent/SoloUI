using SoloUI.Drawing;

namespace SoloUI.ComponentShowcase;

internal static class ShowcaseArtwork
{
    internal static readonly Icon MainIcon = Icon.FromSvg("""
        <svg viewBox="0 0 24 24">
          <rect x="1" y="1" width="22" height="22" rx="5" fill="#405FD2" />
          <rect x="5" y="6" width="14" height="3" rx="1" fill="#FFFFFF" />
          <rect x="5" y="11" width="5" height="7" rx="1" fill="#C7D7FF" />
          <rect x="12" y="11" width="7" height="7" rx="1" fill="#FFFFFF" />
        </svg>
        """).Value;

    internal static Icon AlternateIcon => Lucide.Get("panels-top-left");
}
