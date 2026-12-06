using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Linq;
using System.Text;

namespace InkTag.Cli;

/// <summary>
/// Generates shell autocompletion scripts for bash, zsh, fish, and PowerShell
/// by introspecting the System.CommandLine RootCommand tree.
/// </summary>
public static class CompletionGenerator
{
    public static readonly string[] SupportedShells = ["bash", "zsh", "fish", "powershell"];

    public static string Generate(RootCommand rootCommand, string shell)
    {
        ArgumentNullException.ThrowIfNull(rootCommand);
        if (string.IsNullOrWhiteSpace(shell))
        {
            throw new ArgumentException("Shell name cannot be empty.", nameof(shell));
        }

        return shell.Trim().ToLowerInvariant() switch
        {
            "bash" => GenerateBash(rootCommand),
            "zsh" => GenerateZsh(rootCommand),
            "fish" => GenerateFish(rootCommand),
            "powershell" or "pwsh" => GeneratePowerShell(rootCommand),
            _ => throw new ArgumentException(
                $"Unsupported shell '{shell}'. Supported shells: {string.Join(", ", SupportedShells)}.",
                nameof(shell))
        };
    }

    private static IReadOnlyList<Command> GetSubcommands(Command parent)
        => parent.Subcommands.Where(c => !c.Hidden).ToList();

    private static IReadOnlyList<string> GetOptionNames(Option option)
    {
        var names = new List<string> { option.Name };
        foreach (var alias in option.Aliases)
        {
            if (!names.Contains(alias, StringComparer.Ordinal))
            {
                names.Add(alias);
            }
        }
        return names;
    }

    private static IReadOnlyList<string> GetAllOptionTokens(Command cmd, IReadOnlyList<Option> globalOptions)
    {
        var tokens = new List<string>();
        foreach (var opt in cmd.Options.Where(o => !o.Hidden))
        {
            tokens.AddRange(GetOptionNames(opt));
        }
        foreach (var opt in globalOptions.Where(o => !o.Hidden))
        {
            foreach (var name in GetOptionNames(opt))
            {
                if (!tokens.Contains(name, StringComparer.Ordinal))
                {
                    tokens.Add(name);
                }
            }
        }
        return tokens;
    }

    private static string GenerateBash(RootCommand root)
    {
        var sb = new StringBuilder();
        var topCommands = GetSubcommands(root);
        var globalOpts = root.Options.Where(o => !o.Hidden).ToList();
        var topCmdNames = string.Join(" ", topCommands.Select(c => c.Name));
        var globalOptNames = string.Join(" ", globalOpts.SelectMany(GetOptionNames));

        sb.AppendLine("# InkTag bash completion script");
        sb.AppendLine("# Add to ~/.bashrc: eval \"$(inktag completion bash)\"");
        sb.AppendLine();
        sb.AppendLine("_inktag_completions()");
        sb.AppendLine("{");
        sb.AppendLine("    local cur prev words cword");
        sb.AppendLine("    cur=\"${COMP_WORDS[COMP_CWORD]}\"");
        sb.AppendLine("    prev=\"${COMP_WORDS[COMP_CWORD-1]}\"");
        sb.AppendLine();
        sb.AppendLine("    local cmd=\"\"");
        sb.AppendLine("    local subcmd=\"\"");
        sb.AppendLine("    for ((i=1; i < COMP_CWORD; i++)); do");
        sb.AppendLine("        case \"${COMP_WORDS[i]}\" in");
        sb.AppendLine("            -*) ;;");
        sb.AppendLine("            *)");
        sb.AppendLine("                if [[ -z \"$cmd\" ]]; then");
        sb.AppendLine("                    cmd=\"${COMP_WORDS[i]}\"");
        sb.AppendLine("                elif [[ -z \"$subcmd\" ]]; then");
        sb.AppendLine("                    subcmd=\"${COMP_WORDS[i]}\"");
        sb.AppendLine("                fi");
        sb.AppendLine("                ;;");
        sb.AppendLine("        esac");
        sb.AppendLine("    done");
        sb.AppendLine();
        sb.AppendLine("    if [[ -z \"$cmd\" ]]; then");
        sb.AppendLine("        if [[ \"$cur\" == -* ]]; then");
        sb.AppendLine($"            COMPREPLY=( $(compgen -W \"{globalOptNames} --help -h --version\" -- \"$cur\") )");
        sb.AppendLine("        else");
        sb.AppendLine($"            COMPREPLY=( $(compgen -W \"{topCmdNames}\" -- \"$cur\") )");
        sb.AppendLine("        fi");
        sb.AppendLine("        return 0");
        sb.AppendLine("    fi");
        sb.AppendLine();
        sb.AppendLine("    case \"$cmd\" in");

        foreach (var cmd in topCommands)
        {
            var nested = GetSubcommands(cmd);
            sb.AppendLine($"        {cmd.Name})");
            if (nested.Count > 0)
            {
                var nestedNames = string.Join(" ", nested.Select(n => n.Name));
                sb.AppendLine("            if [[ -z \"$subcmd\" ]]; then");
                sb.AppendLine($"                COMPREPLY=( $(compgen -W \"{nestedNames}\" -- \"$cur\") )");
                sb.AppendLine("                return 0");
                sb.AppendLine("            fi");
                sb.AppendLine("            case \"$subcmd\" in");
                foreach (var sub in nested)
                {
                    var subOpts = string.Join(" ", GetAllOptionTokens(sub, globalOpts));
                    sb.AppendLine($"                {sub.Name})");
                    sb.AppendLine("                    if [[ \"$cur\" == -* ]]; then");
                    sb.AppendLine($"                        COMPREPLY=( $(compgen -W \"{subOpts}\" -- \"$cur\") )");
                    sb.AppendLine("                    else");
                    sb.AppendLine("                        COMPREPLY=( $(compgen -f -X '!*.@(cbz|cbr|CBZ|CBR)' -- \"$cur\") $(compgen -d -- \"$cur\") )");
                    sb.AppendLine("                    fi");
                    sb.AppendLine("                    ;;");
                }
                sb.AppendLine("            esac");
            }
            else if (cmd.Name == "completion")
            {
                sb.AppendLine($"            COMPREPLY=( $(compgen -W \"{string.Join(" ", SupportedShells)}\" -- \"$cur\") )");
            }
            else
            {
                var cmdOpts = string.Join(" ", GetAllOptionTokens(cmd, globalOpts));
                sb.AppendLine("            if [[ \"$cur\" == -* ]]; then");
                sb.AppendLine($"                COMPREPLY=( $(compgen -W \"{cmdOpts}\" -- \"$cur\") )");
                sb.AppendLine("            else");
                sb.AppendLine("                COMPREPLY=( $(compgen -f -X '!*.@(cbz|cbr|CBZ|CBR)' -- \"$cur\") $(compgen -d -- \"$cur\") )");
                sb.AppendLine("            fi");
            }
            sb.AppendLine("            ;;");
        }

        sb.AppendLine("    esac");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("complete -F _inktag_completions inktag");
        return sb.ToString();
    }

    private static string GenerateZsh(RootCommand root)
    {
        var sb = new StringBuilder();
        var topCommands = GetSubcommands(root);
        var globalOpts = root.Options.Where(o => !o.Hidden).ToList();

        sb.AppendLine("#compdef inktag");
        sb.AppendLine("# InkTag zsh completion script");
        sb.AppendLine("# Add to ~/.zshrc: eval \"$(inktag completion zsh)\"");
        sb.AppendLine();
        sb.AppendLine("_inktag() {");
        sb.AppendLine("    local -a commands");
        sb.AppendLine("    commands=(");
        foreach (var cmd in topCommands)
        {
            var desc = EscapeZsh(cmd.Description ?? cmd.Name);
            sb.AppendLine($"        '{cmd.Name}:{desc}'");
        }
        sb.AppendLine("    )");
        sb.AppendLine();
        sb.AppendLine("    _arguments -C \\");
        foreach (var opt in globalOpts)
        {
            var desc = EscapeZsh(opt.Description ?? opt.Name);
            sb.AppendLine($"        '{opt.Name}[{desc}]' \\");
        }
        sb.AppendLine("        '1: :->cmds' \\");
        sb.AppendLine("        '*::arg:->args'");
        sb.AppendLine();
        sb.AppendLine("    case \"$state\" in");
        sb.AppendLine("        cmds)");
        sb.AppendLine("            _describe -t commands 'inktag commands' commands");
        sb.AppendLine("            ;;");
        sb.AppendLine("        args)");
        sb.AppendLine("            case \"$line[1]\" in");

        foreach (var cmd in topCommands)
        {
            sb.AppendLine($"                {cmd.Name})");
            var nested = GetSubcommands(cmd);
            if (nested.Count > 0)
            {
                sb.AppendLine("                    local -a subcommands");
                sb.AppendLine("                    subcommands=(");
                foreach (var sub in nested)
                {
                    sb.AppendLine($"                        '{sub.Name}:{EscapeZsh(sub.Description ?? sub.Name)}'");
                }
                sb.AppendLine("                    )");
                sb.AppendLine("                    _describe -t subcommands 'subcommands' subcommands");
            }
            else if (cmd.Name == "completion")
            {
                sb.AppendLine($"                    _values 'shell' {string.Join(" ", SupportedShells)}");
            }
            else
            {
                sb.AppendLine("                    _arguments \\");
                foreach (var opt in cmd.Options.Where(o => !o.Hidden))
                {
                    var desc = EscapeZsh(opt.Description ?? opt.Name);
                    sb.AppendLine($"                        '{opt.Name}[{desc}]' \\");
                }
                sb.AppendLine("                        '*:comic archive:_files -g \"*.(cbz|cbr|CBZ|CBR)(-.)\"'");
            }
            sb.AppendLine("                    ;;");
        }

        sb.AppendLine("            esac");
        sb.AppendLine("            ;;");
        sb.AppendLine("    esac");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("compdef _inktag inktag");
        return sb.ToString();
    }

    private static string GenerateFish(RootCommand root)
    {
        var sb = new StringBuilder();
        var topCommands = GetSubcommands(root);
        var globalOpts = root.Options.Where(o => !o.Hidden).ToList();

        sb.AppendLine("# InkTag fish completion script");
        sb.AppendLine("# Save to ~/.config/fish/completions/inktag.fish or run: inktag completion fish | source");
        sb.AppendLine();
        sb.AppendLine("complete -c inktag -f");
        sb.AppendLine();

        foreach (var opt in globalOpts)
        {
            var longName = opt.Name.TrimStart('-');
            var desc = EscapeFish(opt.Description ?? opt.Name);
            sb.AppendLine($"complete -c inktag -n '__fish_use_subcommand' -l '{longName}' -d '{desc}'");
        }
        sb.AppendLine();

        foreach (var cmd in topCommands)
        {
            var desc = EscapeFish(cmd.Description ?? cmd.Name);
            sb.AppendLine($"complete -c inktag -n '__fish_use_subcommand' -a '{cmd.Name}' -d '{desc}'");

            var nested = GetSubcommands(cmd);
            if (nested.Count > 0)
            {
                foreach (var sub in nested)
                {
                    var subDesc = EscapeFish(sub.Description ?? sub.Name);
                    sb.AppendLine($"complete -c inktag -n '__fish_seen_subcommand_from {cmd.Name}; and not __fish_seen_subcommand_from {string.Join(" ", nested.Select(n => n.Name))}' -a '{sub.Name}' -d '{subDesc}'");
                }
            }
            else if (cmd.Name == "completion")
            {
                foreach (var shell in SupportedShells)
                {
                    sb.AppendLine($"complete -c inktag -n '__fish_seen_subcommand_from completion' -a '{shell}'");
                }
            }
            else
            {
                foreach (var opt in cmd.Options.Where(o => !o.Hidden))
                {
                    var longName = opt.Name.TrimStart('-');
                    var optDesc = EscapeFish(opt.Description ?? opt.Name);
                    sb.AppendLine($"complete -c inktag -n '__fish_seen_subcommand_from {cmd.Name}' -l '{longName}' -d '{optDesc}'");
                }
                sb.AppendLine($"complete -c inktag -n '__fish_seen_subcommand_from {cmd.Name}' -F -k -a '(__fish_complete_suffix .cbz .cbr)'");
            }
        }

        return sb.ToString();
    }

    private static string GeneratePowerShell(RootCommand root)
    {
        var sb = new StringBuilder();
        var topCommands = GetSubcommands(root);
        var globalOpts = root.Options.Where(o => !o.Hidden).ToList();

        sb.AppendLine("# InkTag PowerShell completion script");
        sb.AppendLine("# Add to $PROFILE: inktag completion powershell | Out-String | Invoke-Expression");
        sb.AppendLine();
        sb.AppendLine("Register-ArgumentCompleter -Native -CommandName 'inktag' -ScriptBlock {");
        sb.AppendLine("    param($wordToComplete, $commandAst, $cursorPosition)");
        sb.AppendLine();
        sb.AppendLine("    $tokens = $commandAst.CommandElements | Select-Object -Skip 1 | ForEach-Object { $_.Extent.Text }");
        sb.AppendLine("    $cmd = $tokens | Where-Object { $_ -notlike '-*' } | Select-Object -First 1");
        sb.AppendLine();
        sb.AppendLine("    $commands = @(");
        foreach (var cmd in topCommands)
        {
            sb.AppendLine($"        '{cmd.Name}'");
        }
        sb.AppendLine("    )");
        sb.AppendLine();
        sb.AppendLine("    $globalOptions = @(");
        foreach (var opt in globalOpts.SelectMany(GetOptionNames))
        {
            sb.AppendLine($"        '{opt}'");
        }
        sb.AppendLine("    )");
        sb.AppendLine();
        sb.AppendLine("    $commandOptions = @{");
        foreach (var cmd in topCommands)
        {
            var opts = GetAllOptionTokens(cmd, globalOpts);
            var quoted = string.Join(", ", opts.Select(o => $"'{o}'"));
            sb.AppendLine($"        '{cmd.Name}' = @({quoted})");
        }
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    if (-not $cmd -or ($tokens.Count -eq 1 -and $wordToComplete -eq $cmd)) {");
        sb.AppendLine("        $candidates = if ($wordToComplete -like '-*') { $globalOptions } else { $commands }");
        sb.AppendLine("        $candidates | Where-Object { $_ -like \"$wordToComplete*\" } | ForEach-Object {");
        sb.AppendLine("            [System.Management.Automation.CompletionResult]::new($_, $_, 'ParameterValue', $_)");
        sb.AppendLine("        }");
        sb.AppendLine("        return");
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    if ($cmd -eq 'completion') {");
        sb.AppendLine($"        @({string.Join(", ", SupportedShells.Select(s => $"'{s}'"))}) | Where-Object {{ $_ -like \"$wordToComplete*\" }} | ForEach-Object {{");
        sb.AppendLine("            [System.Management.Automation.CompletionResult]::new($_, $_, 'ParameterValue', $_)");
        sb.AppendLine("        }");
        sb.AppendLine("        return");
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    if ($wordToComplete -like '-*' -and $commandOptions.ContainsKey($cmd)) {");
        sb.AppendLine("        $commandOptions[$cmd] | Where-Object { $_ -like \"$wordToComplete*\" } | ForEach-Object {");
        sb.AppendLine("            [System.Management.Automation.CompletionResult]::new($_, $_, 'ParameterName', $_)");
        sb.AppendLine("        }");
        sb.AppendLine("        return");
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    Get-ChildItem -Path \"$wordToComplete*\" -ErrorAction SilentlyContinue | Where-Object { $_.PSIsContainer -or $_.Extension -in '.cbz', '.cbr' } | ForEach-Object {");
        sb.AppendLine("        [System.Management.Automation.CompletionResult]::new($_.FullName, $_.Name, 'ProviderItem', $_.FullName)");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string EscapeZsh(string value)
        => value.Replace("'", "'\\''").Replace("[", "\\[").Replace("]", "\\]");

    private static string EscapeFish(string value)
        => value.Replace("'", "\\'");
}
