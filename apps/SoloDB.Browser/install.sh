#!/bin/sh
# The release builder fills in the version. An offline install takes an archive and its SHA-256.
set -eu

install_browser() (
    set -eu
    base=https://solodb.org/solodb-browser/releases
    fail() { printf '%s\n' "$*" >&2; exit 1; }
    case "$(uname -s)-$(uname -m)" in
        Linux-x86_64)
            platform=linux-x64
            version='@LINUX_VERSION@'
            archive=SoloDB.Browser-linux-x64.tar.gz
            source='SoloDB Browser'
            target="$HOME/.local/opt/solodb-browser"
            host=SoloDB.Browser
            data=${XDG_DATA_HOME:-"$HOME/.local/share"}
            ;;
        Darwin-arm64)
            platform=osx-arm64
            version='@MAC_VERSION@'
            archive=SoloDB.Browser-osx-arm64.zip
            source='SoloDB Browser.app'
            target="$HOME/Applications/$source"
            host=Contents/MacOS/SoloDB.Browser
            ;;
        *) fail 'Choose Linux x64 or macOS on Apple silicon.' ;;
    esac
    if [ -n "${SOLODB_BROWSER_ROOT:-}" ]; then
        case "$SOLODB_BROWSER_ROOT" in /*) ;; *) fail 'Use an absolute installation root.' ;; esac
        data="$SOLODB_BROWSER_ROOT/share"
        target="$SOLODB_BROWSER_ROOT/$source"
    fi
    check_closed() {
        if [ -e "$target" ]; then
            [ -f "$target/$host" ] || fail "Unexpected contents at $target. Nothing replaced."
            if [ "$platform" = linux-x64 ]; then
                for process in /proc/[0-9]*/exe; do
                    if [ "$process" -ef "$target/$host" ]; then
                        fail 'Save work and close SoloDB Browser before updating.'
                    fi
                done
            else
                command -v lsof >/dev/null || fail 'Cannot check for open windows without lsof.'
                if lsof -t "$target/$host" >/dev/null 2>&1; then
                    fail 'Save work and close SoloDB Browser before updating.'
                fi
            fi
        fi
    }
    check_closed
    temp=$(mktemp -d "${TMPDIR:-/tmp}/solodb-browser.XXXXXXXX")
    trap 'rm -rf "$temp"' EXIT
    trap 'exit 1' HUP INT TERM
    case $# in
        0)
            [ -n "$version" ] || fail "No release has been staged for $platform."
            url="$base/$platform/$version/$archive"
            curl -fsSL "$url.sha256" -o "$temp/digest"
            expected=$(cat "$temp/digest")
            file="$temp/$archive"
            curl -fSL "$url" -o "$file"
            ;;
        2) file=$1; expected=$2 ;;
        *) fail 'Usage: sh install.sh [archive sha256]' ;;
    esac
    if [ "$platform" = linux-x64 ]; then
        actual=$(sha256sum < "$file")
    else
        actual=$(shasum -a 256 < "$file")
    fi
    [ "${actual%% *}" = "$expected" ] || fail 'The downloaded archive does not match the release.'
    if [ "$platform" = linux-x64 ]; then
        tar -xzf "$file" -C "$temp"
        mkdir -p "$data/applications" "$data/icons/hicolor/1024x1024/apps"
        test -s "$temp/$source/solodb-browser.png"
    else
        ditto -x -k "$file" "$temp"
        test -s "$temp/$source/Contents/Resources/solodb-browser.icns"
    fi
    test -x "$temp/$source/$host" || fail 'Application executable missing.'
    parent=$(dirname "$target")
    mkdir -p "$parent"
    lock="$parent/.solodb-browser-install"
    mkdir "$lock" 2>/dev/null || fail 'Another installation is in progress.'
    backup=
    committed=no
    switched=no
    icon_stage=
    entry_stage=
    restore_entry() {
        if [ -e "$1/old" ] || [ -L "$1/old" ]; then
            mv -f "$1/old" "$2"
        elif [ ! -e "$1/new" ] && [ -f "$1/ready" ]; then
            rm -f "$2"
        fi
    }
    finish() {
        trap - EXIT HUP INT TERM
        if [ "$committed" = no ]; then
            if [ -n "$entry_stage" ]; then restore_entry "$entry_stage" "$desktop"; fi
            if [ -n "$icon_stage" ]; then restore_entry "$icon_stage" "$icon"; fi
            if [ "$switched" = yes ] && [ ! -e "$lock/new" ]; then mv "$target" "$lock/new"; fi
            if [ -n "$backup" ] && [ -d "$backup" ] && [ ! -e "$target" ]; then mv "$backup" "$target"; fi
        fi
        if [ -n "$entry_stage" ]; then rm -rf "$entry_stage"; fi
        if [ -n "$icon_stage" ]; then rm -rf "$icon_stage"; fi
        rm -rf "$lock/new"
        rmdir "$lock"
        rm -rf "$temp"
    }
    trap finish EXIT
    # The archive can be on a different volume. Only local renames touch installed files.
    mv "$temp/$source" "$lock/new"
    if [ "$platform" = linux-x64 ]; then
        icon="$data/icons/hicolor/1024x1024/apps/solodb-browser.png"
        desktop="$data/applications/solodb-browser.desktop"
        [ ! -d "$icon" ] && [ ! -d "$desktop" ] || fail 'The launcher or icon path is a directory.'
        icon_stage=$(mktemp -d "$(dirname "$icon")/.solodb.XXXXXXXX")
        entry_stage=$(mktemp -d "$(dirname "$desktop")/.solodb.XXXXXXXX")
        cp "$lock/new/solodb-browser.png" "$icon_stage/new"
        exe=$(printf '%s' "$target/$host" | sed 's/[%]/%%/g; s/["`$\\]/\\\\&/g')
        cat > "$entry_stage/new" <<EOF
[Desktop Entry]
Type=Application
Name=SoloDB Browser
Comment=Browse SoloDB and SQLite databases
Exec="$exe" %f
Icon=solodb-browser
StartupWMClass=solodb-browser
Terminal=false
Categories=Development;Database;
EOF
    fi
    check_closed
    if [ -e "$target" ]; then
        backup="$parent/.solodb-browser-previous-$(date +%Y%m%d%H%M%S)-$$"
        [ ! -e "$backup" ] || fail 'Backup path is in use.'
        mv "$target" "$backup"
    fi
    switched=yes
    mv "$lock/new" "$target"
    replace_entry() {
        touch "$1/ready"
        if [ -e "$2" ] || [ -L "$2" ]; then mv "$2" "$1/old"; fi
        mv "$1/new" "$2"
    }
    if [ "$platform" = linux-x64 ]; then
        replace_entry "$icon_stage" "$icon"
        replace_entry "$entry_stage" "$desktop"
    fi
    committed=yes
    printf 'Installed SoloDB Browser in %s\n' "$target"
    if [ -n "$backup" ]; then printf 'Previous installation retained in %s\n' "$backup"; fi
)
install_browser "$@"
