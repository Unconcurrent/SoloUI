if status is-interactive
    function __soloterm_before_command --on-event fish_preexec
        builtin printf '\033]133;C;soloterm=1\a'
    end

    function __soloterm_after_command --on-event fish_postexec
        builtin printf '\033]133;D;soloterm=1\a\033]133;A\a'
    end

    function __soloterm_report_directory --on-event fish_prompt
        builtin printf '\033]7;file://localhost%s\a' (string escape --style=url -- "$PWD")
    end

    builtin printf '\033]133;D;soloterm=1\a\033]133;A\a'
end
