#!/bin/sh
set -eu

if [ "$#" -ne 4 ]; then
    echo "Usage: $0 PAIRED_PAYLOAD_DIRECTORY ICON_FILE VERSION OUTPUT.pkg" >&2
    exit 2
fi

payload=$1
icon=$2
version=$3
output=$4
if ! printf '%s\n' "$version" | grep -Eq '^[0-9]+\.[0-9]+\.[0-9]+$' || [ ! -f "$icon" ]; then
    echo "A three-part release version and the native icon are required." >&2
    exit 2
fi
for file in SoloUI.Terminal.dll SoloUI.Terminal.deps.json SoloUI.Terminal.runtimeconfig.json \
    licenses/Audio/NLayer.txt licenses/Audio/NVorbis.txt; do
    [ -f "$payload/managed/$file" ] || { echo "Missing portable managed file $file." >&2; exit 2; }
done
set --
for rid in osx-x64 osx-arm64; do
    if [ ! -d "$payload/framework-dependent/$rid" ] && [ ! -d "$payload/native-aot/$rid" ] &&
        [ ! -d "$payload/common/$rid" ]; then
        continue
    fi
    arch=x86_64
    [ "$rid" = osx-x64 ] || arch=arm64
    for file in "framework-dependent/$rid/SoloUI.Terminal" "native-aot/$rid/SoloUI.Terminal" "common/$rid/soloui-pty"; do
        if [ ! -x "$payload/$file" ] || [ "$(lipo -archs "$payload/$file")" != "$arch" ]; then
            echo "Missing or wrong macOS architecture for $file." >&2
            exit 2
        fi
    done
    if [ -e "$payload/native-aot/$rid/SoloUI.Terminal.dll" ] || [ -e "$payload/native-aot/$rid/libcoreclr.dylib" ]; then
        echo "The NativeAOT payload contains framework runtime files." >&2
        exit 2
    fi
    if [ "$rid" = osx-arm64 ]; then
        quickjs="$payload/framework-dependent/$rid/native/$rid/libqjs.dylib"
        if [ ! -f "$quickjs" ] || [ "$(lipo -archs "$quickjs")" != "$arch" ]; then
            echo "Missing or wrong macOS architecture for the framework-dependent QuickJS dylib." >&2
            exit 2
        fi
    fi
    set -- "$@" -arch "$arch"
done
if [ "$#" -eq 0 ]; then
    echo "No complete paired macOS architecture is available." >&2
    exit 2
fi

work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
trap 'exit 1' HUP INT TERM
root=$work/root
media="$root/Library/Application Support/SoloTerm/media/$version"
scripts=$work/scripts
mkdir -p "$media/payload" "$scripts"
cp -R "$payload/." "$media/payload/"
cp "$icon" "$media/soloterm.icns"
cat > "$media/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleIdentifier</key><string>org.sologub.soloterm</string>
    <key>CFBundleExecutable</key><string>SoloUI.Terminal</string>
    <key>CFBundleIconFile</key><string>soloterm</string>
    <key>CFBundleName</key><string>SoloTerm</string>
    <key>CFBundleDisplayName</key><string>SoloTerm</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST
plutil -insert CFBundleShortVersionString -string "$version" "$media/Info.plist"
plutil -insert CFBundleVersion -string "$version" "$media/Info.plist"
plutil -lint "$media/Info.plist"
cat > "$media/soloterm" <<'LAUNCHER'
#!/bin/sh
exec "/Applications/SoloTerm.app/Contents/MacOS/SoloUI.Terminal" "$@"
LAUNCHER
chmod 755 "$media/soloterm"
script_dir=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd -P)
cp "$script_dir/../Assets/release-public.pem" "$media/release-public.pem"
cp "$script_dir/macos-postinstall.sh" "$scripts/postinstall"
chmod 755 "$scripts/postinstall"
xcrun --sdk macosx clang "$@" -mmacosx-version-min=12.0 -std=c11 -Wall -Wextra -Werror \
    "$script_dir/macos-swap-app.c" -o "$scripts/swap-app"
printf '%s\n' "$version" > "$scripts/release-version"
pkgbuild --root "$root" --scripts "$scripts" --install-location / \
    --identifier org.sologub.soloterm --version "$version" "$output"
