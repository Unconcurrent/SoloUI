__soloterm_restore_dotdir
if [[ $__soloterm_zsh_resume_globals == 1 ]]; then
    setopt globalrcs
    if [[ -r /etc/zprofile || -r /etc/zprofile.zwc ]]; then
        builtin source /etc/zprofile
    fi
fi
if [[ -o rcs && ${ZDOTDIR-$HOME} != "$__soloterm_zsh_hooks" &&
    ( -r "${ZDOTDIR-$HOME}/.zprofile" || -r "${ZDOTDIR-$HOME}/.zprofile.zwc" ) ]]; then
    builtin source "${ZDOTDIR-$HOME}/.zprofile"
fi
__soloterm_wrap_next_startup
