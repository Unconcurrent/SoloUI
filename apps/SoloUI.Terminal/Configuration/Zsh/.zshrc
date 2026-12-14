__soloterm_restore_dotdir
if [[ $__soloterm_zsh_resume_globals == 1 ]]; then
    setopt globalrcs
    if [[ -r /etc/zshrc || -r /etc/zshrc.zwc ]]; then
        builtin source /etc/zshrc
    fi
fi
if [[ ! -o rcs ]]; then
    unset __soloterm_zsh_history
    __soloterm_clear_startup
    return
fi
if [[ ${ZDOTDIR-$HOME} != "$__soloterm_zsh_hooks" &&
    ( -r "${ZDOTDIR-$HOME}/.zshrc" || -r "${ZDOTDIR-$HOME}/.zshrc.zwc" ) ]]; then
    builtin source "${ZDOTDIR-$HOME}/.zshrc"
fi
__soloterm_clear_startup

__soloterm_before_command() {
    builtin printf '\033]133;C;soloterm=1\a'
}

__soloterm_report_directory() {
    emulate -L zsh
    unsetopt multibyte
    local LC_ALL=C
    local encoded_path='' byte
    local -i i
    for ((i=1; i <= ${#PWD}; i++)); do
        byte=$PWD[i]
        case "$byte" in
            [a-zA-Z0-9/._~-]) encoded_path+=$byte ;;
            *) builtin printf -v byte '%%%02X' "'$byte"; encoded_path+=$byte ;;
        esac
    done
    builtin printf '\033]7;file://localhost%s\a' "$encoded_path"
}

__soloterm_use_history() {
    local path=$__soloterm_zsh_history
    unset __soloterm_zsh_history
    (( ${HISTSIZE:-0} > 0 && ${SAVEHIST:-0} > 0 )) || return 0
    [[ -n ${HISTFILE-} && ${(t)HISTFILE} != *readonly* && ${(t)SAVEHIST} != *readonly* &&
       ${(t)HISTSIZE} != *readonly* ]] || return 0
    # Switch after login startup so the editor starts with only this pane's commands.
    unset HISTFILE
    builtin fc -p "$path" "$HISTSIZE" "$SAVEHIST" || return 0
    if [[ ! -o sharehistory && ! -o incappendhistorytime ]]; then
        setopt incappendhistory
    fi
}

__soloterm_at_prompt() {
    if [[ -n ${__soloterm_zsh_history-} ]]; then
        __soloterm_use_history
    fi
    builtin printf '\033]133;D;soloterm=1\a\033]133;A\a'
    __soloterm_report_directory
}

# Keep the user's hook order, while giving the terminal its event before later hooks can stop the chain.
preexec_functions=(__soloterm_before_command "${preexec_functions[@]}")
precmd_functions=(__soloterm_at_prompt "${precmd_functions[@]}")
chpwd_functions=(__soloterm_report_directory "${chpwd_functions[@]}")
