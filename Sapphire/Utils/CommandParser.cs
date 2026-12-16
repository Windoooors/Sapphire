using System.Text;
using Luolan.QQBot.Events;
using Sapphire.Commands;
using Serilog;

namespace Sapphire.Utils;

public class CommandParser(
    IEnumerable<CommandBase> rootCommands,
    string[] commandPrefixes,
    Func<MessageEventBase, string, bool>? isSettingEnabled = null)
{
    private const int MaxSeenMessageIds = 2048;

    private static readonly Dictionary<string, string> Shortcuts = new(StringComparer.OrdinalIgnoreCase)
    {
        { "score", "info -s" },
        { "ap50", "b50 -ap" },
        { "app50", "b50 -app" },
        { "fc50", "b50 -fc" },
        { "fcp50", "b50 -fcp" },
        { "pc50", "b50 -pc" },
        { "f50", "b50 -f" }
    };

    private readonly Lock _dedupLock = new();
    private readonly Queue<string> _seenMessageOrder = new();
    private readonly HashSet<string> _seenMessageIds = new(StringComparer.Ordinal);

    public async Task ParseAndExecute(MessageEventBase context)
    {
        if (IsDuplicateMessage(context.Message.Id))
            return;

        try
        {
            foreach (var rootCommand in rootCommands) await rootCommand.ReceiveDirectly(context);

            var commandLine = NormalizeContent(context.Message.Content);
            if (string.IsNullOrWhiteSpace(commandLine))
                return;

            foreach (var keyValuePair in Shortcuts)
                if (commandLine.StartsWith(keyValuePair.Key, StringComparison.OrdinalIgnoreCase))
                {
                    commandLine = keyValuePair.Value + commandLine[keyValuePair.Key.Length..];
                    break;
                }

            var tokens = Tokenize(commandLine);
            if (tokens.Count == 0)
                return;
            
            var (matchedCmd, consumedTokens) = MatchCommand(tokens);
            if (matchedCmd == null)
                return;

            if (!string.IsNullOrEmpty(matchedCmd.ActivationSettingsIdentifier) &&
                !(isSettingEnabled?.Invoke(context, matchedCmd.ActivationSettingsIdentifier) ?? true))
                return;

            var rawTokens = tokens.Skip(consumedTokens).ToList();

            var commandContext = ExtractFlagsAndArguments(rawTokens, matchedCmd);

            await matchedCmd.Receive(commandContext, context);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Unknown error occurred");
#if DEBUG
            throw;
#endif
        }
    }

    private bool IsDuplicateMessage(string? messageId)
    {
        if (string.IsNullOrEmpty(messageId))
            return false;

        lock (_dedupLock)
        {
            if (!_seenMessageIds.Add(messageId))
                return true;

            _seenMessageOrder.Enqueue(messageId);

            while (_seenMessageIds.Count > MaxSeenMessageIds && _seenMessageOrder.TryDequeue(out var oldest))
                _seenMessageIds.Remove(oldest);

            return false;
        }
    }

    private static string NormalizeContent(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
            return string.Empty;

        var span = content.AsSpan().TrimStart();

        // Strip leading <@...> mention tags produced by @bot messages.
        while (span.StartsWith("<@", StringComparison.Ordinal))
        {
            var endBracket = span.IndexOf('>');
            if (endBracket < 0)
                break;

            span = span[(endBracket + 1)..].TrimStart();
        }

        return span.TrimEnd().ToString();
    }

    private static CommandContext ExtractFlagsAndArguments(List<string> tokens, CommandBase cmd)
    {
        var context = new CommandContext();

        var positionalTokens = new List<string>();

        var flagLookup = new Dictionary<string, FlagSpec>(StringComparer.OrdinalIgnoreCase);
        if (cmd.SupportedFlags.Count > 0)
            foreach (var flag in cmd.SupportedFlags)
            {
                if (!string.IsNullOrEmpty(flag.ShortName)) flagLookup[flag.ShortName] = flag;
                if (!string.IsNullOrEmpty(flag.LongName)) flagLookup[flag.LongName] = flag;
            }

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];

            if (flagLookup.TryGetValue(token, out var spec))
            {
                if (spec.TakesValue)
                {
                    var valTokens = new List<string>();

                    while (i + 1 < tokens.Count && !flagLookup.ContainsKey(tokens[i + 1]))
                    {
                        valTokens.Add(tokens[i + 1]);
                        i++;
                    }

                    context.Flags[spec.Name] = valTokens.Count > 0
                        ? string.Join(" ", valTokens)
                        : string.Empty;
                }
                else
                {
                    context.Flags[spec.Name] = "true";
                }
            }
            else
            {
                positionalTokens.Add(token);
            }
        }

        context.Argument = positionalTokens.Count > 0
            ? string.Join(" ", positionalTokens)
            : null;

        return context;
    }

    private (CommandBase? command, int consumedTokensCount) MatchCommand(List<string> tokens)
    {
        if (tokens.Count >= 2 && commandPrefixes.Contains(tokens[0]))
        {
            CommandBase? matchedCmd = null;
            var currentPool = rootCommands;
            var matchIndex = 1;

            for (var i = 1; i < tokens.Count; i++)
            {
                var token = tokens[i];
                var match = currentPool.FirstOrDefault(c =>
                    c.CommandHeads.Any(y => string.Equals(y, token, StringComparison.OrdinalIgnoreCase)));

                if (match != null)
                {
                    matchedCmd = match;
                    currentPool = match.SubCommands;
                    matchIndex = i + 1;
                }
                else
                {
                    break;
                }
            }

            if (matchedCmd != null) return (matchedCmd, matchIndex);
        }


        var firstToken = tokens[0];
        var directMatch = FindDirectCommand(rootCommands, firstToken);
        if (directMatch != null) return (directMatch, 1);

        return (null, 0);
    }

    private static CommandBase? FindDirectCommand(IEnumerable<CommandBase> commands, string headToken)
    {
        foreach (var cmd in commands)
        {
            if (cmd.DirectCommandHeads.Length > 0 &&
                cmd.DirectCommandHeads.Any(y => string.Equals(y, headToken, StringComparison.OrdinalIgnoreCase)))
                return cmd;

            var childMatch = FindDirectCommand(cmd.SubCommands, headToken);
            if (childMatch != null) return childMatch;
        }

        return null;
    }

    private static List<string> Tokenize(string input)
    {
        var tokens = new List<string>();
        var currentToken = new StringBuilder();
        var inQuotes = false;

        foreach (var c in input)
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (currentToken.Length == 0)
                    continue;

                tokens.Add(currentToken.ToString());
                currentToken.Clear();
            }
            else
            {
                currentToken.Append(c);
            }

        if (currentToken.Length > 0)
            tokens.Add(currentToken.ToString());

        return tokens;
    }
}
