#!/bin/sh
set -eu
umask 022

fail() { printf 'soloterm installer: %s\n' "$*" >&2; exit 1; }

# Tests install into a scratch root without privileges. A production install runs as root with no prefix.
root=${SOLOTERM_INSTALL_ROOT:-}
if [ -n "$root" ]; then
    case "$root" in /*) : ;; *) fail 'The install root must be an absolute path.' ;; esac
    [ "$(id -u)" != 0 ] || fail 'An install root is for tests and cannot be used as root.'
fi

[ "${3:-/}" = / ] || fail 'Install SoloTerm on the running macOS volume.'
scripts=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd -P)
version=$(cat "$scripts/release-version")
printf '%s\n' "$version" | grep -Eq '^[0-9]+\.[0-9]+\.[0-9]+$' || fail 'The release version is invalid.'
state="$root/Library/Application Support/SoloTerm"
releases="$state/releases"
applications="$root/Applications"
application="$applications/SoloTerm.app"
old_application="$applications/Sologub's Terminal.app"
executable_suffix=/Contents/MacOS/SoloUI.Terminal
command="$root/usr/local/bin/soloterm"
media="$state/media/$version"
if [ "$(sysctl -n hw.optional.arm64 2>/dev/null || true)" = 1 ]; then rid=osx-arm64; else rid=osx-x64; fi
payload="$media/payload"
common="$payload/common/$rid"
framework="$payload/framework-dependent/$rid"
native="$payload/native-aot/$rid"
[ -x "$common/soloui-pty" ] && [ -x "$framework/SoloUI.Terminal" ] && [ -x "$native/SoloUI.Terminal" ] ||
    fail "The media has no complete pair for $rid."
lock="$state/.install-lock"
mkdir "$lock" || fail 'Another SoloTerm installation is in progress.'

next=
pending_command=
cleanup() {
    [ -z "$next" ] || rm -rf -- "$next"
    [ -z "$pending_command" ] || rm -f "$pending_command"
    rm -f "$lock/open" "$lock/errors" "$lock/earlier-command"
    rmdir "$lock"
}
trap cleanup EXIT
trap 'exit 1' HUP INT TERM

# A folder is in use while a process runs from it: its executable, by lsof's first text mapping or by the kernel's
# path, lies inside. A process that only maps or reads a file there, such as spindump, does not count. A process whose
# executable cannot be read counts as running.
require_idle() {
    folder=$(CDPATH='' cd -- "$1" && pwd -P)
    status=0
    /usr/sbin/lsof -nP -t +D "$folder" >"$lock/open" 2>"$lock/errors" || status=$?
    if { [ "$status" != 0 ] && [ "$status" != 1 ]; } || [ -s "$lock/errors" ]; then
        fail "Could not check whether $1 is in use."
    fi
    for pid in $(sort -u "$lock/open"); do
        first=$(/usr/sbin/lsof -nP -p "$pid" -a -d txt -Fn 2>/dev/null | sed -n 's/^n//p' | head -n 1)
        path=$("$scripts/swap-app" --executable "$pid" 2>/dev/null) || path=
        if [ -z "$first" ] || [ -z "$path" ]; then fail "Close SoloTerm: process $pid uses $1 and could not be identified."; fi
        case "$first" in "$folder"/*) fail "Close SoloTerm windows using $1 (process $pid runs $first)." ;; esac
        case "$path" in "$folder"/*) fail "Close SoloTerm windows using $1 (process $pid runs $path)." ;; esac
    done
    rm -f "$lock/open" "$lock/errors"
}

bundle_id() { /usr/libexec/PlistBuddy -c 'Print CFBundleIdentifier' "$1/Contents/Info.plist" 2>/dev/null || true; }

# The installed layout: none, the stable bundle, or the launcher with versioned releases of 1.0.71 to 1.0.75.
layout=none
installed=
if [ -e "$application" ] || [ -L "$application" ]; then
    [ ! -L "$application" ] && [ -d "$application" ] || fail 'The SoloTerm Applications entry is not managed by this installer.'
    if [ -L "$application$executable_suffix" ]; then
        [ "$(bundle_id "$application")" = org.sologub.soloterm.launcher ] ||
            fail 'The SoloTerm Applications entry is not managed by this installer.'
        executable=$(readlink "$application$executable_suffix")
        installed=${executable%"$executable_suffix"}
        [ "$(dirname "$(dirname "$installed")")" = "$releases" ] && [ -f "$(dirname "$installed")/.soloterm-release" ] ||
            fail 'The SoloTerm app points outside its release directory.'
        layout=launcher
    else
        [ -f "$application/Contents/.soloterm-release" ] && [ "$(bundle_id "$application")" = org.sologub.soloterm ] ||
            fail 'The SoloTerm Applications entry is not managed by this installer.'
        installed=$application
        layout=bundle
    fi
elif [ -e "$old_application" ] || [ -L "$old_application" ]; then
    fail 'This SoloTerm is older than 1.0.71. Install SoloTerm 1.0.75 first.'
fi
if [ "$layout" = launcher ] && { [ -e "$old_application" ] || [ -L "$old_application" ]; }; then
    [ -L "$old_application" ] && [ "$(readlink "$old_application")" = "$application" ] ||
        fail 'The old SoloTerm entry belongs to another installation.'
fi

line=
if [ "$layout" != none ]; then
    [ "$(bundle_id "$installed")" = org.sologub.soloterm ] || fail 'The existing app has a different bundle identifier.'
    old=$(/usr/libexec/PlistBuddy -c 'Print CFBundleShortVersionString' "$installed/Contents/Info.plist")
    printf '%s\n' "$old" | grep -Eq '^[0-9]+\.[0-9]+\.[0-9]+$' || fail 'The installed version is invalid.'
    awk -v old="$old" -v new="$version" 'BEGIN {
        split(old, a, "."); split(new, b, ".");
        for (i = 1; i <= 3; i++) if (a[i] + 0 != b[i] + 0) exit !(b[i] + 0 > a[i] + 0); exit 1
    }' || fail 'SoloTerm release versions must increase.'
    line=$(cat "$installed/Contents/.soloterm-line" 2>/dev/null || true)
    case "$line" in framework-dependent|self-contained) : ;; *) fail 'The recorded payload line is invalid.' ;; esac
fi

# The command is ours when it equals the one this release installs or the one 1.0.71 to 1.0.75 installed.
if [ -e "$command" ] || [ -L "$command" ]; then
    printf '%s\n' '#!/bin/sh' "exec \"/Applications/Sologub's Terminal.app/Contents/MacOS/SoloUI.Terminal\" \"\$@\"" \
        > "$lock/earlier-command"
    [ ! -L "$command" ] && { cmp -s "$media/soloterm" "$command" || cmp -s "$lock/earlier-command" "$command"; } ||
        fail 'The soloterm command belongs to another installation.'
fi

next=$(mktemp -d "$applications/.soloterm-next.XXXXXX")
chmod 755 "$next"
contents="$next/Contents"
macos="$contents/MacOS"
mkdir -p "$macos" "$contents/Resources"
cp "$media/Info.plist" "$contents/Info.plist"
cp "$media/soloterm.icns" "$contents/Resources/soloterm.icns"
if [ -n "$installed" ] && [ -f "$installed/Contents/Resources/release-public.pem" ]; then
    cmp -s "$installed/Contents/Resources/release-public.pem" "$media/release-public.pem" ||
        fail 'The installer would change the installed update key.'
fi
cp "$media/release-public.pem" "$contents/Resources/release-public.pem"
mkdir -p "$contents/Resources/update"
install -m 0755 "$scripts/swap-app" "$contents/Resources/update/swap-app"
if [ "$line" != self-contained ]; then
    cp -R "$payload/managed/." "$macos/"
    cp -R "$framework/." "$macos/"
fi
if [ -z "$line" ]; then
    uid=$(stat -f %u /dev/console)
    if [ -n "$root" ]; then
        "$macos/SoloUI.Terminal" --version </dev/null >/dev/null 2>&1 && line=framework-dependent || line=self-contained
    elif [ "$uid" -gt 0 ] && /bin/launchctl asuser "$uid" /usr/bin/sudo -u "#$uid" -- \
        "$macos/SoloUI.Terminal" --version </dev/null >/dev/null 2>&1; then
        line=framework-dependent
    else
        line=self-contained
    fi
    if [ "$line" = self-contained ]; then
        rm -rf -- "$macos"
        mkdir "$macos"
    fi
fi
if [ "$line" = self-contained ]; then
    cp -R "$native/." "$macos/"
    cp -R "$payload/managed/licenses" "$macos/"
fi
cp -R "$common/." "$macos/"
if [ -d "$macos/extensions" ]; then
    mv "$macos/extensions" "$contents/Resources/extensions"
fi
[ -x "$macos/SoloUI.Terminal" ] && [ ! -L "$macos/SoloUI.Terminal" ] && [ -x "$macos/soloui-pty" ] ||
    fail 'The staged application or PTY helper is missing.'
printf '%s\n' "$line" > "$contents/.soloterm-line"
touch "$contents/.soloterm-release"

case "$layout" in
    bundle) require_idle "$application" ;;
    launcher)
        for release in "$releases"/*; do
            [ -d "$release" ] && [ ! -L "$release" ] && [ -f "$release/.soloterm-release" ] || continue
            require_idle "$release"
        done
        ;;
esac

# The new command also works on the launcher layout, so it can change before the application does.
if ! cmp -s "$media/soloterm" "$command" 2>/dev/null; then
    mkdir -p "$(dirname "$command")"
    pending_command="$(dirname "$command")/.soloterm-next-$$"
    install -m 0755 "$media/soloterm" "$pending_command"
    mv -f "$pending_command" "$command"
    pending_command=
fi

if [ "$layout" = none ]; then
    mv "$next" "$application"
    next=
else
    # The bundle keeps its path and inode, so the Dock item and LaunchServices find the same application.
    "$scripts/swap-app" "$contents" "$application/Contents"
fi
touch "$application" || true

if [ "$layout" = launcher ]; then
    if [ -L "$old_application" ]; then rm -f "$old_application"; fi
    for release in "$releases"/*; do
        [ -d "$release" ] && [ ! -L "$release" ] && [ -f "$release/.soloterm-release" ] || continue
        rm -rf -- "$release"
    done
    rmdir "$releases" 2>/dev/null || true
fi
rm -rf -- "$media" || true
rmdir "$state/media" 2>/dev/null || true
printf 'Installed SoloTerm %s (%s).\n' "$version" "$line"
