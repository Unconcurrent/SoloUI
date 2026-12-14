__soloterm_bash_history=${SOLOTERM_BASH_HISTORY-}
unset SOLOTERM_BASH_HISTORY

if [[ -r ~/.bashrc ]]; then
    source ~/.bashrc
fi

__soloterm_save_history() {
    local path=${__soloterm_bash_history-}
    if [[ -n $path ]]; then
        unset __soloterm_bash_history
        [[ -o history && -n ${HISTFILE-} && ${HISTSIZE-} != 0 && ${HISTFILESIZE-} != 0 ]] || return 0
        case ${OSTYPE-} in
            msys*|cygwin*) path=$(command cygpath -u -- "$path" 2>/dev/null) || return 0 ;;
        esac
        builtin printf -v HISTFILE '%s' "$path" 2>/dev/null || return 0
        builtin history -c
        if [[ -r $HISTFILE ]]; then
            builtin history -r "$HISTFILE" || return 0
        fi
        __soloterm_bash_history_file=$HISTFILE
    elif [[ -n ${__soloterm_bash_history_file-} && ${HISTFILE-} == "$__soloterm_bash_history_file" &&
             -o history && ${HISTSIZE-} != 0 && ${HISTFILESIZE-} != 0 ]]; then
        builtin history -a 2>/dev/null || return 0
    fi
}

# OSC 7 uses a UTF-8 URI. Quote bytes in the C locale, leaving directory separators intact.
__soloterm_report_directory() {
    local path=$PWD byte byte_value encoded='' i
    if [[ $path != "${__soloterm_osc7_pwd-}" ]]; then
        case ${OSTYPE-} in
            msys*|cygwin*)
                path=$(command cygpath -am -C UTF8 -- "$path" 2>/dev/null) || return 0
                [[ $path == [a-zA-Z]:/* ]] || return 0
                path=/$path
                ;;
        esac
        [[ $path == /* ]] || return 0
        # Use byte operations only after converting the Windows path.
        local LC_ALL=C
        for ((i=0; i<${#path}; ++i)); do
            byte=${path:i:1}
            case "$byte" in
                [a-zA-Z0-9/._~-]) encoded+=$byte ;;
                *)
                    # Some Bash builds treat the input character as a signed byte.
                    builtin printf -v byte_value '%d' "'$byte"
                    builtin printf -v byte '%%%02X' "$((byte_value & 255))"
                    encoded+=$byte
                    ;;
            esac
        done
        __soloterm_osc7_pwd=$PWD
        __soloterm_osc7_path=$encoded
    fi
    # Reassert the local directory on return from a remote shell, even when PWD itself stayed the same.
    builtin printf '\e]7;file://localhost%s\a' "$__soloterm_osc7_path"
}

# PS0 runs after Bash accepts a complete command and before it executes it.
if (( BASH_VERSINFO[0] > 4 || (BASH_VERSINFO[0] == 4 && BASH_VERSINFO[1] >= 4) )); then
    __soloterm_start_marker=$'\e]133;C;soloterm=1\a'

    __soloterm_bash_start() {
        if [[ ${PS0-} != "$__soloterm_start_marker"* ]]; then
            PS0=$__soloterm_start_marker${PS0-}
        fi
    }

    __soloterm_done() {
        __soloterm_save_history
        builtin printf '\e]133;D;soloterm=1\a\e]133;A\a'
        __soloterm_report_directory
    }

    __soloterm_ble_attach() {
        [[ ! ${__soloterm_ble_active-} ]] || return 0
        __soloterm_ble_active=1
        __soloterm_ble_running=
        PS0=${PS0#"$__soloterm_start_marker"}
        __soloterm_ble_finished=1
        __soloterm_done
    }

    __soloterm_ble_start() {
        __soloterm_ble_running=1
        __soloterm_ble_finished=
        builtin printf '%s' "$__soloterm_start_marker"
    }

    __soloterm_ble_done() {
        [[ ${__soloterm_ble_running-} ]] || return 0
        __soloterm_ble_running=
        __soloterm_ble_finished=1
        __soloterm_done
    }

    __soloterm_ble_detach() {
        __soloterm_ble_active=
        __soloterm_ble_running=
        __soloterm_skip_native_prompt=${__soloterm_ble_finished-}
        __soloterm_bash_start
    }

    __soloterm_register_ble() {
        [[ ! ${__soloterm_ble_registered-} ]] && declare -F blehook >/dev/null || return 0
        # The attached editor owns execution and can omit Bash's PROMPT_COMMAND on return.
        if blehook PREEXEC!=__soloterm_ble_start POSTEXEC!=__soloterm_ble_done PRECMD!=__soloterm_ble_done \
            ATTACH!=__soloterm_ble_attach DETACH!=__soloterm_ble_detach; then
            __soloterm_ble_registered=1
            if [[ ${BLE_ATTACHED-} ]]; then __soloterm_ble_attach; fi
        fi
    }

    __soloterm_prompt() {
        local status=$?
        __soloterm_register_ble
        if [[ ${BLE_ATTACHED-} && ${__soloterm_ble_registered-} ]]; then
            # An interrupted foreground shell function can return straight to Bash's own prompt.
            __soloterm_ble_done
        else
            __soloterm_bash_start
            if [[ ${__soloterm_skip_native_prompt-} ]]; then
                __soloterm_skip_native_prompt=
            else
                __soloterm_done
            fi
        fi
        return "$status"
    }
    __soloterm_bash_start
    __soloterm_register_ble
else
    # Bash before 4.4 has no PS0, but can still report its directory before the user's prompt hooks.
    __soloterm_prompt() {
        local status=$?
        __soloterm_save_history
        __soloterm_report_directory
        return "$status"
    }
fi

if (( BASH_VERSINFO[0] > 5 || (BASH_VERSINFO[0] == 5 && BASH_VERSINFO[1] >= 1) )); then
    PROMPT_COMMAND=(__soloterm_prompt "${PROMPT_COMMAND[@]}")
else
    PROMPT_COMMAND=$'__soloterm_prompt\n'${PROMPT_COMMAND-}
fi
