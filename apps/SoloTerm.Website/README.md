# SoloTerm download page

Serve the contents of `public/` at the root of the official SoloTerm HTTPS origin. The page uses local assets and requires no build step.

The release owner serves `/updates/stable.json` using schema version 1. The page displays the latest Windows x64 paired release found there and links to that exact immutable artifact. Before the feed loads or when it is unavailable, the download uses the stable `/download/SoloTerm-Setup-x64.exe` link. The host serves the current signed installer there or redirects to its same-origin versioned artifact.

The icon comes from SoloTerm’s application artwork. The image shows a native Windows SoloTerm 1.0.71 window with a neutral PowerShell workspace.
