typeset __soloterm_zsh_hooks=$ZDOTDIR
typeset __soloterm_zsh_apple_startup=${SOLOTERM_ZSH_APPLE_STARTUP-0}
typeset __soloterm_zsh_history=${SOLOTERM_ZSH_HISTORY-}
if (( ${+SOLOTERM_ZSH_USER_DOTDIR} )); then
    export ZDOTDIR=$SOLOTERM_ZSH_USER_DOTDIR
else
    unset ZDOTDIR
fi
unset SOLOTERM_ZSH_USER_DOTDIR SOLOTERM_ZSH_APPLE_STARTUP SOLOTERM_ZSH_HISTORY

if [[ ${ZDOTDIR-$HOME} != "$__soloterm_zsh_hooks" &&
    ( -r "${ZDOTDIR-$HOME}/.zshenv" || -r "${ZDOTDIR-$HOME}/.zshenv.zwc" ) ]]; then
    builtin source "${ZDOTDIR-$HOME}/.zshenv"
fi

__soloterm_restore_dotdir() {
    if [[ $__soloterm_zsh_dotdir_present == 1 ]]; then
        typeset -g ZDOTDIR=$__soloterm_zsh_dotdir_value
        if [[ $__soloterm_zsh_dotdir_type == *export* ]]; then
            export ZDOTDIR
        fi
    else
        unset ZDOTDIR
    fi
}

__soloterm_clear_startup() {
    unset __soloterm_zsh_apple_startup __soloterm_zsh_resume_globals
    unset __soloterm_zsh_hooks __soloterm_zsh_dotdir_present __soloterm_zsh_dotdir_value __soloterm_zsh_dotdir_type
    unfunction __soloterm_restore_dotdir __soloterm_wrap_next_startup __soloterm_clear_startup
}

__soloterm_wrap_next_startup() {
    if [[ -o rcs && -o interactive && ${(t)ZDOTDIR} != *readonly* ]]; then
        typeset -g __soloterm_zsh_dotdir_present=${+ZDOTDIR}
        typeset -g __soloterm_zsh_dotdir_value=${ZDOTDIR-}
        typeset -g __soloterm_zsh_dotdir_type=${(t)ZDOTDIR}
        typeset -g +x ZDOTDIR=$__soloterm_zsh_hooks
        typeset -g __soloterm_zsh_resume_globals=0
        # Apple's global startup files need the user's dotfile directory.
        if [[ $__soloterm_zsh_apple_startup == 1 && -o globalrcs ]]; then
            typeset -g __soloterm_zsh_resume_globals=1
            unsetopt globalrcs
        fi
    else
        unset __soloterm_zsh_history
        __soloterm_clear_startup
    fi
}

# A user startup file can choose a different directory for the files that follow.
__soloterm_wrap_next_startup
