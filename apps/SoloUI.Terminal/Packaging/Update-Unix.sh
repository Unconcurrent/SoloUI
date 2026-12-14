#!/bin/sh
set -eu
umask 077
source=$SOLOTERM_UPDATE_SOURCE
version=$SOLOTERM_UPDATE_VERSION
cache=$SOLOTERM_UPDATE_CACHE
owner=$SOLOTERM_UPDATE_OWNER
root=$SOLOTERM_UPDATE_ROOT
helper=$SOLOTERM_UPDATE_HELPER
lock="$cache/activation"
owns=false
cleanup() {
    if "$owns" && [ "$SOLOTERM_UPDATE_PLATFORM" = macos ]; then rm -f -- "$lock"; fi
    rm -f -- "$0"
    if [ "$SOLOTERM_UPDATE_PLATFORM" = macos ]; then rm -f -- "$source" "$source.sig"; fi
}
trap cleanup EXIT
trap 'exit 1' HUP INT TERM
exec 3<"$source"
printf 'ready\n'
exec >>"$(dirname "$source")/activation.log" 2>&1
# Temporary normal-exit handoff, never a standing watcher or a shell/PTY termination route.
remaining=120
while kill -0 "$owner" 2>/dev/null; do
    [ "$remaining" -gt 0 ] || exit 0
    remaining=$((remaining - 1))
    sleep 1
done
if [ "$SOLOTERM_UPDATE_PLATFORM" = macos ]; then
    if [ "${SOLOTERM_UPDATE_WRITER_HELD:-}" != 1 ]; then
        SOLOTERM_UPDATE_WRITER_HELD=1 "$root/Contents/Resources/update/swap-app" \
            --with-lock "$cache/writer" /bin/sh "$0"
        exit $?
    fi
else
    exec 8>"$cache/writer"
    /usr/bin/flock --exclusive --nonblock 8 || exit 0
fi
remaining=120
if [ "$SOLOTERM_UPDATE_PLATFORM" != macos ]; then exec 9>"$lock"; fi
claim() {
    if [ "$SOLOTERM_UPDATE_PLATFORM" = macos ]; then /usr/bin/shlock -p "$$" -f "$lock"
    else /usr/bin/flock --nonblock 9; fi
}
until claim; do
    [ "$remaining" -gt 0 ] || exit 0
    remaining=$((remaining - 1))
    sleep 1
done
owns=true
[ "$(cat "$SOLOTERM_UPDATE_READY" 2>/dev/null || true)" = "$version" ] || exit 0
attempt="$cache/activation-attempt"
[ "$(cat "$attempt" 2>/dev/null || true)" = "$SOLOTERM_UPDATE_PREVIOUS_ATTEMPT" ] || exit 0
claim_attempt() {
    [ "$(cat "$SOLOTERM_UPDATE_READY" 2>/dev/null || true)" = "$version" ] || exit 0
    printf '%s' "$SOLOTERM_UPDATE_ATTEMPT" >"$attempt.$$"
    mv -f -- "$attempt.$$" "$attempt"
}
if [ "$SOLOTERM_UPDATE_PLATFORM" = macos ]; then
    current=$(/usr/libexec/PlistBuddy -c 'Print CFBundleShortVersionString' "$root/Contents/Info.plist")
    if ! awk -v old="$current" -v new="$version" 'BEGIN {
        split(old,a,"."); split(new,b,".");
        for(i=1;i<=3;i++) if(a[i]+0!=b[i]+0) exit !(b[i]+0>a[i]+0); exit 1
    }'; then exit 0; fi
    claim_attempt
    quote() { printf "'%s'" "$(printf '%s' "$1" | sed "s/'/'\\\\''/g")"; }
    # Verify the privileged transaction's immutable snapshot against the installed root-owned trust.
    command='set -eu; work=$(/usr/bin/mktemp -d /private/tmp/soloterm-update.XXXXXXXX); '
    command="$command"'trap '\''/bin/rm -rf -- "$work"'\'' EXIT; '
    command="$command /usr/bin/install -m 600 $(quote "$source") \"\$work/update.pkg\"; "
    command="$command /usr/bin/install -m 600 $(quote "$source.sig") \"\$work/update.sig\"; "
    command="$command /usr/bin/openssl dgst -sha256 -verify $(quote "$root/Contents/Resources/release-public.pem")"
    command="$command -signature \"\$work/update.sig\" \"\$work/update.pkg\"; "
    command="$command /usr/sbin/installer -pkg \"\$work/update.pkg\" -target /"
    /usr/bin/osascript -e 'on run argv' \
        -e 'do shell script (item 1 of argv) with administrator privileges' -e 'end run' "$command"
else
    current=$(cat "$root/current/soloterm-version")
    if ! awk -v old="$current" -v new="$version" 'BEGIN {
        split(old,a,"."); split(new,b,".");
        for(i=1;i<=3;i++) if(a[i]+0!=b[i]+0) exit !(b[i]+0>a[i]+0); exit 1
    }'; then exit 0; fi
    claim_attempt
    if [ "$root" = /usr/local/lib/soloterm ]; then
        /usr/bin/pkexec --disable-internal-agent "$helper" <&3
    else
        /bin/bash "$helper" --user --signed-update <&3
    fi
fi
