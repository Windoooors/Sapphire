using Luolan.QQBot.Events;
using Sapphire.Data.GroupMember;
using Sapphire.Data.Settings;
using Sapphire.Environments;

namespace Sapphire.Commands.GroupMemberCommands;

public class RapeCommand : GroupMemberCommandBase
{
    public RapeCommand()
    {
        CommandHeads = ["日", "透", "透群友"];
        DirectCommandHeads = ["日", "透", "透群友"];
        ActivationSettingsIdentifier = "rape.enabled";
    }

    protected override async Task ProcessDirectly(MessageEventBase context)
    {
        if (!IsGroupMessage(context))
            return;

        if (!(SettingsDataManager.Instance?.GetValue(context, ActivationSettingsIdentifier) ?? true))
            return;

        var normalized = StripLeadingMentions(context.Message.Content);
        if (string.IsNullOrWhiteSpace(normalized))
            return;

        string? userReference = null;
        if (normalized.StartsWith("透群友", StringComparison.Ordinal))
        {
            if (normalized.Length <= 3 || char.IsWhiteSpace(normalized[3]))
                return;
            userReference = normalized[3..].Trim();
        }
        else if (normalized.StartsWith('透') || normalized.StartsWith('日'))
        {
            if (normalized.Length <= 1 || char.IsWhiteSpace(normalized[1]))
                return;
            userReference = normalized[1..].Trim();
        }

        if (string.IsNullOrEmpty(userReference))
            return;

        var manager = GroupMemberDataManager.Instance;
        var groupId = GetChatId(context);
        if (manager == null || string.IsNullOrWhiteSpace(groupId))
            return;

        if (string.Equals(userReference, SpEnvironmentHandler.Environment.Sapphire.BotName,
                StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(Program.BotSessionHandler.BotUsername) &&
             string.Equals(userReference, Program.BotSessionHandler.BotUsername,
                 StringComparison.OrdinalIgnoreCase)))
        {
            await ExecuteWithTargetAsync(context, userReference);
            return;
        }

        if (!TryGetUsers(context, userReference, out var userIds, true) ||
            userIds is not { Length: > 0 })
            return;

        // Avoid false-triggering on arbitrary 16+ char ASCII text after '日'/'透' unless it resolves to a known user or mention.
        if (userIds.Length == 1 &&
            !userReference.StartsWith("<@", StringComparison.Ordinal) &&
            !manager.TryResolveKnownUserOpenId(userIds[0], groupId, out _) &&
            !manager.UserIdToAliases.ContainsKey((groupId, userIds[0])))
            return;

        await ExecuteWithTargetAsync(context, userReference);
    }

    protected override async Task ProcessWithArguments(CommandContext commandContext, MessageEventBase context)
    {
        if (!IsGroupMessage(context))
        {
            await SendWrongContextMessage(context);
            return;
        }

        var targetString = commandContext.Argument;
        if (string.IsNullOrWhiteSpace(targetString))
        {
            await SendArgumentError(context);
            return;
        }

        await ExecuteWithTargetAsync(context, targetString);
    }

    protected override async Task Process(MessageEventBase context)
    {
        if (!IsGroupMessage(context))
        {
            await SendWrongContextMessage(context);
            return;
        }

        var manager = GroupMemberDataManager.Instance;
        var groupId = GetChatId(context);
        if (manager == null || string.IsNullOrWhiteSpace(groupId))
        {
            await SendUnknownError(context);
            return;
        }

        var currentUserId = GetUserId(context);
        if (string.IsNullOrWhiteSpace(currentUserId))
        {
            await SendUserIdNullError(context);
            return;
        }

        await manager.AddUserToPool(currentUserId, groupId);

        var targetUserId = await DrawRandomInGroupMemberAsync(
            groupId,
            currentUserId,
            false);

        if (string.IsNullOrWhiteSpace(targetUserId))
        {
            await SendNoAvailableMemberMessage(context);
            return;
        }

        await SendRapeResultMessageAsync(context, groupId, targetUserId);
    }

    private async Task ExecuteWithTargetAsync(MessageEventBase context, string targetString)
    {
        var manager = GroupMemberDataManager.Instance;
        var groupId = GetChatId(context);
        if (manager == null || string.IsNullOrWhiteSpace(groupId))
        {
            await SendUnknownError(context);
            return;
        }

        var currentUserId = GetUserId(context);
        if (string.IsNullOrWhiteSpace(currentUserId))
        {
            await SendUserIdNullError(context);
            return;
        }

        await manager.AddUserToPool(currentUserId, groupId);

        if (!TryGetUsers(context, targetString, out var userIds, true) || userIds == null)
        {
            await SendUnknownError(context);
            return;
        }

        if (userIds.Length == 0)
        {
            var trimmedTarget = targetString.Trim();
            if (string.Equals(trimmedTarget, SpEnvironmentHandler.Environment.Sapphire.BotName,
                    StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(Program.BotSessionHandler.BotUsername) &&
                 string.Equals(trimmedTarget, Program.BotSessionHandler.BotUsername,
                     StringComparison.OrdinalIgnoreCase)))
            {
                await SendMessage(context, "🥺我怕你把持不住");
                return;
            }

            await SendMemberNotFoundError(context);
            return;
        }

        if (userIds.Length > 1)
        {
            await SendMessage(
                context,
                await BuildMemberListString(
                    userIds,
                    $"{SpEnvironmentHandler.Environment.Sapphire.CommandPrefixes[0]} group-member 透 {userIds[0]}",
                    "透列表中第一位群友",
                    groupId));
            return;
        }

        var targetUserId = userIds[0];

        if (targetUserId == currentUserId)
        {
            await SendMessage(context, "哇 还有水仙");
            return;
        }

        if (IsBotTarget(context, targetUserId))
        {
            await SendMessage(context, "🥺我怕你把持不住");
            return;
        }

        if (!manager.IsMemberMarkedInGroup(groupId, targetUserId) ||
            !await VerifyAndMaintainInGroupAsync(groupId, targetUserId))
        {
            await SendMemberNotAvailableMessage(context);
            return;
        }

        await SendRapeResultMessageAsync(context, groupId, targetUserId);
    }

    private static Task SendRapeResultMessageAsync(MessageEventBase context, string groupId, string targetUserId)
    {
        return SendMemberAvatarResultAsync(
            context,
            groupId,
            targetUserId,
            (nickname, id) => $"您把群友 {nickname} ({id}) 配了");
    }

    private static Task SendNoAvailableMemberMessage(MessageEventBase context)
    {
        return SendMessage(context, "无可配群友");
    }

    private static Task SendMemberNotAvailableMessage(MessageEventBase context)
    {
        return SendMessage(context, "群友不可配");
    }

    private static string StripLeadingMentions(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
            return string.Empty;

        var span = content.AsSpan().TrimStart();
        while (span.StartsWith("<@", StringComparison.Ordinal))
        {
            var endBracket = span.IndexOf('>');
            if (endBracket < 0)
                break;

            span = span[(endBracket + 1)..].TrimStart();
        }

        return span.TrimEnd().ToString();
    }
}