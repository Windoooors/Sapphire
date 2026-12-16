using System.Text;
using Luolan.QQBot.Events;
using Sapphire.Data.GroupMember;
using Sapphire.Utils;

namespace Sapphire.Commands.GroupMemberCommands;

public class GroupMemberSearchCommand : GroupMemberCommandBase
{
    public GroupMemberSearchCommand()
    {
        CommandHeads = ["search"];
        DirectCommandHeads = ["member-search", "msearch"];

        ActivationSettingsIdentifier = "group_member_search.enabled";
    }

    protected override async Task ProcessWithArguments(CommandContext commandContext, MessageEventBase context)
    {
        if (!IsGroupMessage(context))
        {
            await SendWrongContextMessage(context);
            return;
        }

        var groupId = GetChatId(context);
        if (GroupMemberDataManager.Instance == null || string.IsNullOrWhiteSpace(groupId))
        {
            await SendUnknownError(context);
            return;
        }

        if (string.IsNullOrEmpty(commandContext.Argument))
        {
            await SendMessage(context, "请指定查询范围");
            return;
        }

        var aliasPredicate = CreateMemberAliasPredicate(commandContext.Argument, groupId);
        var namePredicate = CreateNamePredicate(commandContext.Argument, groupId);
        var searchResult = GroupMemberDataManager.Instance.AliasedUserIds.Where(aliasPredicate).ToList();
        searchResult.AddRange(GroupMemberDataManager.Instance.GroupMembers.Keys
            .Where(k => k.GroupOpenId == groupId && namePredicate((k.GroupOpenId, k.UserOpenId)))
            .Select(k => (k.GroupOpenId, k.UserOpenId)));

        await SendMessage(context, await BuildSearchResultString(searchResult));
    }

    public static Func<(string groupId, string userId), bool> CreateNamePredicate(
        string? value,
        string groupId,
        bool excludeLeftMembers = false)
    {
        if (string.IsNullOrEmpty(value))
            return x => x.groupId == groupId &&
                        (!excludeLeftMembers ||
                         !(GroupMemberDataManager.Instance?.IsMemberKnownLeftGroup(groupId, x.userId) ?? false));

        var rawLowerKey = value.ToLowerInvariant();
        var normalizedLowerKey = SearchHelper.NormalizeCjkString(value).ToLowerInvariant();

        return x => x.groupId == groupId &&
                    (GroupMemberDataManager.Instance?.MatchesBlurredNameInGroup(
                        groupId, x.userId, rawLowerKey, normalizedLowerKey, excludeLeftMembers) ?? false);
    }

    public static Func<(string groupId, string userId), bool> CreateMemberAliasPredicate(
        string? value,
        string groupId,
        bool excludeLeftMembers = false)
    {
        if (value?.Length == 0)
            return x => x.groupId == groupId &&
                        (!excludeLeftMembers ||
                         !(GroupMemberDataManager.Instance?.IsMemberKnownLeftGroup(groupId, x.userId) ?? false));

        var inputKey = SearchHelper.NormalizeCjkString(value ?? "").ToLowerInvariant();
        if (inputKey.Length == 0)
            return x => x.groupId == groupId &&
                        (!excludeLeftMembers ||
                         !(GroupMemberDataManager.Instance?.IsMemberKnownLeftGroup(groupId, x.userId) ?? false));

        return x => x.groupId == groupId &&
                    (!excludeLeftMembers ||
                     !(GroupMemberDataManager.Instance?.IsMemberKnownLeftGroup(groupId, x.userId) ?? false)) &&
                    (GroupMemberDataManager.Instance?.AliasSearchKeys.TryGetValue(x, out var keys) ?? false) &&
                    keys.Any(y => y.Contains(inputKey, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<string> BuildSearchResultString(IEnumerable<(string groupId, string userId)> userIds)
    {
        var idSet = userIds.ToHashSet();
        var count = idSet.Count;

        if (count == 0)
            return "未搜索到符合条件的用户";

        if (count > 50)
            return "结果过多，请缩小查询范围";

        var stringBuilder = new StringBuilder("找到了如下用户：\n");

        foreach (var valueTuple in idSet)
        {
            var nickname = await GetNickname(valueTuple.userId, valueTuple.groupId) ?? "未知";
            stringBuilder.AppendLine($"{nickname} ({valueTuple.userId})");
        }

        return stringBuilder.ToString().Trim();
    }
}