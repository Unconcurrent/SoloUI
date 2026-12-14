#!/usr/bin/env bash
set -euo pipefail
umask 022

usage() {
    printf 'Usage: %s [--user | --destdir ROOT] [SIGNED_UPDATE_ZIP]\n' "${0##*/}"
}

fail() {
    printf 'soloterm installer: %s\n' "$*" >&2
    exit 1
}

desktop_string() {
    local value=$1
    value=${value//\\/\\\\}
    value=${value//$'\n'/\\n}
    value=${value//$'\r'/\\r}
    value=${value//$'\t'/\\t}
    printf '%s' "$value"
}

desktop_command() {
    local value=$1
    value=${value//\\/\\\\}
    value=${value//\"/\\\"}
    value=${value//\$/\\\$}
    value=${value//\`/\\\`}
    value=${value//%/%%}
    desktop_string "\"$value\""
}

write_user_desktop() {
    local executable=$1 line
    while IFS= read -r line || [[ -n $line ]]; do
        case "$line" in
            Exec=*) printf 'Exec=/usr/bin/env -- %s\n' "$(desktop_command "$executable")" ;;
            TryExec=*) printf 'TryExec=%s\n' "$(desktop_string "$executable")" ;;
            *) printf '%s\n' "$line" ;;
        esac
    done < "$desktop"
}

validate_release() {
    local release_path=$1 output status=0
    output=$(timeout --kill-after=1s 5s "$release_path/soloui-pty" </dev/null 2>&1) || status=$?
    if [[ $status -ne 64 || $output != 'Usage: soloui-pty '* ]]; then
        fail 'The staged terminal PTY helper could not start.'
    fi
}

assemble_release() {
    if [[ $line == framework-dependent ]]; then cp -R -- "$payload/managed/." "$release/"; fi
    cp -R -- "$payload/$line/$rid/." "$payload/common/$rid/." "$release/"
    find "$release" -type d -exec chmod 0755 {} +
    find "$release" -type f -exec chmod u-s,g-s,o-t,a+r,go-w {} +
    chmod 0755 -- "$release/soloterm" "$release/soloui-pty"
}

start_with_version() {
    local output
    output=$(/usr/bin/env -i PATH=/usr/bin:/bin /usr/bin/timeout --kill-after=1s 5s "$1" --version </dev/null 2>/dev/null) &&
        [[ $output == "SoloTerm $release_version" ]]
}

unpack_release() {
    if "$legacy_system"; then
        local current_key
        current_key=$(timeout --kill-after=1s 5s "$current/soloterm" ---show-update-public-key </dev/null) ||
            fail 'Could not read the installed update key.'
        [[ $current_key == "$(< "$script_dir/release-public.pem")" ]] ||
            fail 'The new bootstrap would change the installed update key.'
        timeout --kill-after=2s 90s "$current/soloterm" --unpack-signed-update "$incoming" "$installed_version"
    else
        local verifier=$script_dir
        if [[ -f $release_root/update/install.sh ]]; then
            verifier="$release_root/update"
            cmp -s -- "$verifier/release-public.pem" "$script_dir/release-public.pem" ||
                fail 'The installer would change the installed update key.'
        fi
        timeout --kill-after=2s 90s /usr/bin/python3 -I "$verifier/sign-update.py" \
            --unpack-update "$incoming" "$installed_version" "$verifier/release-public.pem"
    fi
}

prepare_update_helper() {
    local bootstrap="$release_root/update"
    if [[ -f $bootstrap/install.sh ]]; then
        cmp -s -- "$bootstrap/release-public.pem" "$script_dir/release-public.pem" ||
            fail 'The new bootstrap would change the installed update key.'
        [[ -f $bootstrap/sign-update.py && -x $prefix/libexec/soloterm-system-update ]] ||
            fail 'The installed system update helper is incomplete.'
    else
        local policies="$stage/usr/share/polkit-1/actions"
        mkdir -p -- "$bootstrap" "$prefix/libexec" "$policies"
        install -m 0644 -- "$desktop" "$icon" "$bootstrap/"
        install -m 0644 -- "$script_dir/sign-update.py" "$script_dir/release-public.pem" "$bootstrap/"
        install -m 0755 -- "$script_dir/soloterm-system-update" "$prefix/libexec/"
        install -m 0644 -- "$script_dir/com.sologub.soloterm.update.policy" "$policies/"
    fi
    next_installer=$(mktemp "$bootstrap/.installer.XXXXXXXX")
    install -m 0755 -- "$script_dir/install.sh" "$next_installer"
}

prepare_user_update() {
    local bootstrap="$release_root/update"
    mkdir -p -- "$bootstrap"
    if [[ -f $bootstrap/release-public.pem ]]; then
        cmp -s -- "$bootstrap/release-public.pem" "$script_dir/release-public.pem" ||
            fail 'The installer would change the installed update key.'
    else
        install -m 0644 -- "$desktop" "$icon" "$script_dir/sign-update.py" "$script_dir/release-public.pem" "$bootstrap/"
    fi
    next_installer=$(mktemp "$bootstrap/.installer.XXXXXXXX")
    install -m 0755 -- "$script_dir/install.sh" "$next_installer"
}

collect_superseded() {
    local directory name
    for directory in "$storage"/{release,.retired}.????????; do
        name=${directory##*/}
        [[ $name =~ ^(release|[.]retired)[.][a-zA-Z0-9]{8}$ && ! -L $directory &&
            -x $directory/soloterm && -x $directory/soloui-pty && -f $directory/soloterm-version ]] || continue
        [[ $directory != "$release" ]] || continue
        superseded+=("$directory")
    done
}

check_unused() {
    (( $# )) || return 0
    /usr/bin/python3 -I - "$@" <<'PYTHON'
import os
import sys

# Keep the canonical directories explicit so retirement cannot match unrelated files.
targets = tuple(path.rstrip("/") for path in sys.argv[1:])
busy = False


def owning_release(value):
    value = value.removesuffix(" (deleted)")
    return next((path for path in targets if value == path or value.startswith(path + "/")), None)


def references(process):
    for name in ("exe", "cwd", "root"):
        try:
            yield os.readlink(process + "/" + name)
        except OSError:
            pass
    try:
        with open(process + "/maps", encoding="utf-8", errors="surrogateescape") as mapped:
            for line in mapped:
                fields = line.rstrip("\n").split(None, 5)
                if len(fields) == 6:
                    yield fields[5].replace("\012", "\n")
    except OSError:
        pass
    try:
        with os.scandir(process + "/fd") as descriptors:
            for descriptor in descriptors:
                try:
                    yield os.readlink(descriptor.path)
                except OSError:
                    pass
    except OSError:
        pass


with os.scandir("/proc") as processes:
    for process in processes:
        if not process.name.isdecimal():
            continue
        for value in references(process.path):
            release = owning_release(value)
            if release:
                busy = True
                print(f"SoloTerm release {release} is in use by PID {process.name}.", file=sys.stderr)
                break

sys.exit(int(busy))
PYTHON
}

retire_if_unused() (
    local directory=$1 gate retired lease
    gate="$directory/.launch.lock"
    if [[ ! -f $gate ]]; then gate="$release_root/.launch.lock"; fi
    if [[ -f $gate ]]; then
        exec {lease}<"$gate" || return 1
        if ! flock --exclusive --nonblock "$lease"; then
            printf 'Keeping in-use SoloTerm release %s.\n' "$directory"
            return 0
        fi
    fi
    if ! check_unused "$directory"; then return 0; fi
    retired="$directory"
    if [[ ${directory##*/} != .retired.* ]]; then
        retired="$storage/.retired.${directory##*.}"
        [[ ! -e $retired && ! -L $retired ]] || return 1
        mv -T -- "$directory" "$retired" || return 1
        # Legacy launches without a lease can race the first process scan.
        if ! check_unused "$directory" "$retired"; then
            mv -T -- "$retired" "$directory"
            return
        fi
    fi
    rm -r --one-file-system -- "$retired"
)

script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
stage=
user_install=false
signed_update=false
case "${1:-}" in
    -h|--help) usage; exit ;;
    --user)
        [[ $EUID -ne 0 ]] || fail 'Run --user as the account that will use soloterm.'
        [[ ${HOME:-} == /* ]] || fail 'HOME must be an absolute path for --user.'
        user_install=true
        shift
        ;;
    --destdir)
        [[ $# -ge 2 && $2 == /* ]] || fail '--destdir requires an absolute path.'
        stage="$(realpath -m -- "$2")"
        [[ $stage != / ]] || stage=
        shift 2
        ;;
esac
if [[ ${1:-} == --signed-update ]]; then
    [[ $# -eq 1 ]] || { usage >&2; exit 2; }
    signed_update=true
    shift
fi
[[ $# -le 1 && ${1:-} != -* ]] || { usage >&2; exit 2; }
if ! "$user_install" && [[ -z $stage && $EUID -ne 0 ]]; then
    fail 'Use --user to install for your account, or run as root to install under /usr/local.'
fi

package="${1:-$script_dir/soloterm-update.zip}"
desktop="$script_dir/soloterm.desktop"
icon="$script_dir/soloterm.svg"
[[ -f $icon ]] || icon="$script_dir/../../Assets/soloterm.svg"
for asset in "$desktop" "$icon" "$script_dir/sign-update.py" "$script_dir/release-public.pem"; do
    [[ -f $asset ]] || fail "Missing $asset."
done

initial_system=false
if ! "$signed_update"; then
    [[ -f $package ]] || fail "Missing $package."
    if ! "$user_install"; then
        initial_system=true
        for asset in soloterm-system-update com.sologub.soloterm.update.policy; do
            [[ -f $script_dir/$asset ]] || fail "Missing $script_dir/$asset."
        done
        [[ -n $stage || -x /usr/bin/pkexec ]] || fail 'Install PolicyKit to enable system updates.'
    fi
fi
[[ -x /usr/bin/python3 && -x /usr/bin/openssl ]] || fail 'Install Python 3 and OpenSSL to verify the release.'
case $(uname -m) in
    x86_64) rid=linux-x64 ;;
    aarch64) rid=linux-arm64 ;;
    *) fail 'This Linux architecture is unsupported.' ;;
esac

if "$user_install"; then
    bin="$HOME/.local/bin"
    data_dir=${XDG_DATA_HOME:-}
    [[ $data_dir == /* ]] || data_dir="$HOME/.local/share"
    release_root="$data_dir/soloterm"
    targets=("$release_root/current/soloterm" "$release_root/current/soloterm.desktop"
        "$release_root/current/soloterm.svg")
else
    prefix="$stage/usr/local"
    bin="$prefix/bin"
    data_dir="$prefix/share"
    release_root="$prefix/lib/soloterm"
    targets=(../lib/soloterm/current/soloterm ../../lib/soloterm/current/soloterm.desktop
        ../../../../../lib/soloterm/current/soloterm.svg)
fi

applications="$data_dir/applications"
icons="$data_dir/icons/hicolor/scalable/apps"
mkdir -p -- "$bin" "$release_root/releases" "$applications" "$icons"
exec {lock}>"$release_root/.install.lock"
flock --exclusive --timeout 15 "$lock" || fail 'Another installation is in progress.'

links=("$bin/soloterm" "$applications/soloterm.desktop" "$icons/soloterm.svg")
if [[ -f ${links[1]} && ! -L ${links[1]} ]] &&
    grep -Fxq 'X-SoloTerm-TerminalRegistration=disabled' "${links[1]}"; then
    links[1]+=.soloterm-previous
fi
for index in "${!links[@]}"; do
    link="${links[$index]}"
    if [[ -e $link || -L $link ]]; then
        [[ -L $link && $(readlink -- "$link") == "${targets[$index]}" ]] || fail "Refusing to replace $link."
    fi
done
previous_release=
if [[ -e $release_root/current || -L $release_root/current ]]; then
    [[ -L $release_root/current ]] || fail "Refusing to replace $release_root/current."
    previous_release=$(readlink -- "$release_root/current")
    [[ $previous_release == releases/* ]] ||
        fail "Refusing to replace $release_root/current."
fi

incoming=
release=
relative_release=
next_installer=
committed=false
created_links=()
cleanup() {
    local link
    if ! "$committed"; then
        if [[ -n $relative_release && $(readlink -- "$release_root/current" || true) == "$relative_release" ]]; then
            if [[ -n $previous_release ]]; then
                ln -sT -- "$previous_release" "$incoming/restore-current"
                mv -Tf -- "$incoming/restore-current" "$release_root/current"
            else
                unlink -- "$release_root/current"
            fi
        fi
        for link in "${created_links[@]}"; do unlink -- "$link"; done
        if [[ -n $release ]]; then rm -r --one-file-system -- "$release"; fi
    fi
    if [[ -n $next_installer && -f $next_installer ]]; then rm -- "$next_installer"; fi
    if [[ -n $incoming ]]; then rm -r -- "$incoming"; fi
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

current="$release_root/current"
installed_version=
line=
legacy_system=false
if [[ -e $current ]]; then
    if [[ -f $current/soloterm-version ]]; then installed_version=$(< "$current/soloterm-version"); fi
    if [[ -f $current/soloterm-line ]]; then
        line=$(< "$current/soloterm-line")
    elif [[ -f $current/libcoreclr.so ]]; then
        line=native-aot
        if "$initial_system"; then
            [[ -n $installed_version && -x $current/soloterm ]] || fail 'The installed release cannot verify its successor.'
            legacy_system=true
        fi
    elif [[ -f $current/SoloUI.Terminal.dll ]]; then
        line=framework-dependent
    fi
    [[ $line == native-aot || $line == framework-dependent ]] || fail 'The installed release line is invalid.'
fi
incoming=$(mktemp -d "$release_root/.incoming.XXXXXXXX")
if "$signed_update"; then
    [[ -n $installed_version ]] || fail 'Install a system release with update support first.'
    release_version=$(unpack_release) || fail 'The signed release was refused.'
else
    release_version=$(unpack_release < "$package") || fail 'The signed release was refused.'
fi
payload="$incoming/payload"
release="$(mktemp -d "$release_root/releases/release.XXXXXXXX")"
relative_release="releases/${release##*/}"
if [[ -z $line ]]; then
    line=framework-dependent
    assemble_release
    if ! start_with_version "$release/soloterm"; then
        line=native-aot
        rm -r -- "$release"
        mkdir -- "$release"
        assemble_release
    fi
else
    assemble_release
fi
validate_release "$release"
if [[ $line == native-aot ]]; then
    [[ ! -e $release/SoloUI.Terminal.dll && ! -e $release/libcoreclr.so && ! -e $release/libhostfxr.so ]] ||
        fail 'The NativeAOT payload contains a managed runtime or terminal assembly.'
fi
start_with_version "$release/soloterm" || fail "The staged $line executable could not start as SoloTerm $release_version."
printf '%s\n' "$line" > "$release/soloterm-line"
printf '%s\n' "$release_version" > "$release/soloterm-version"
if "$user_install"; then
    write_user_desktop "${links[0]}" > "$release/soloterm.desktop"
else
    install -m 0644 -- "$desktop" "$release/soloterm.desktop"
fi
install -m 0644 -- "$icon" "$release/soloterm.svg"
storage=$(realpath -e -- "$release_root/releases")
release=$(realpath -e -- "$release")
superseded=()
collect_superseded
: >"$release/.launch.lock"
exec {launch_lock}<"$release/.launch.lock"
flock --exclusive "$launch_lock"

for index in "${!links[@]}"; do
    link="${links[$index]}"
    if [[ ! -L $link ]]; then
        ln -sT -- "${targets[$index]}" "$link"
        created_links+=("$link")
    fi
done
if "$initial_system"; then prepare_update_helper; fi
if "$user_install"; then prepare_user_update; fi
ln -sT -- "$relative_release" "$incoming/next-current"
mv -Tf -- "$incoming/next-current" "$release_root/current"
[[ $(realpath -e -- "$release_root/current") == "$release" && -x ${links[0]} ]] ||
    fail 'The new release did not become current.'
if [[ -n $next_installer ]]; then mv -Tf -- "$next_installer" "$release_root/update/install.sh"; fi
committed=true
exec {launch_lock}<&-

for directory in "${superseded[@]}"; do
    if ! retire_if_unused "$directory"; then
        printf 'soloterm installer: Could not retire %s.\n' "$directory" >&2
    fi
done
printf 'Installed %s\n' "${links[0]}"
