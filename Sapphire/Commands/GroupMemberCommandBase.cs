using System.Text;
using Luolan.QQBot.Events;
using Sapphire.Commands.GroupMemberCommands;
using Sapphire.Data.GroupMember;

namespace Sapphire.Commands;

public abstract class GroupMemberCommandBase : CommandBase
{
    protected static GroupMemberDataManager? DataManager;

    public static bool TryGetUsers(MessageEventBase context, string key, out string[]? userIds)
    {
        var manager = GroupMemberDataManager.Instance;
        if (manager == null)
        {
            userIds = null;
            return false;
        }

        var trimmedKey = key.Trim();
        if (string.IsNullOrEmpty(trimmedKey))
        {
            userIds = [];
            return true;
        }

        var groupId = IsGroupMessage(context) ? GetChatId(context) : null;

        if (TryExtractMentionOpenId(context, trimmedKey, groupId, out var mentionedUserId))
        {
            userIds = [mentionedUserId];
            return true;
        }

        if (!string.IsNullOrEmpty(groupId))
        {
            var result = MatchExact(trimmedKey, groupId);
            if (result.Count > 0)
            {
                userIds = result.ToArray();
                return true;
            }

            var aliasPredicate = GroupMemberSearchCommand.CreateMemberAliasPredicate(trimmedKey, groupId);
            var namePredicate = GroupMemberSearchCommand.CreateNamePredicate(trimmedKey, groupId);
            result.AddRange(manager.AliasedUserIds.Where(aliasPredicate).Select(x => x.userId));

            if (GroupMemberDataManager.Instance != null)
                result.AddRange(GroupMemberDataManager.Instance.GroupMembers.Where(x => x.Key.GroupOpenId == groupId)
                    .Where(x => namePredicate((x.Key.GroupOpenId, x.Key.UserOpenId))).Select(x => x.Key.UserOpenId));
            
            if (result.Count > 0)
            {
                userIds = result.Distinct(StringComparer.Ordinal).ToArray();
                return true;
            }
        }

        if (manager.TryResolveKnownUserOpenId(trimmedKey, groupId, out var resolvedUserOpenId))
        {
            userIds = [resolvedUserOpenId];
            return true;
        }

        if (IsLikelyOpenId(trimmedKey))
        {
            userIds = [trimmedKey];
            return true;
        }

        userIds = [];
        return true;

        List<string> MatchExact(string searchKey, string targetGroupId)
        {
            var result = new List<string>();

            if (manager.AliasToUserIds.TryGetValue(searchKey.ToLower(), out var value))
                result.AddRange(value
                    .Where(x => x.groupId == targetGroupId)
                    .Select(x => x.userId));

            return result.Distinct(StringComparer.Ordinal).ToList();
        }
    }

    public static async Task<string?> GetNickname(string id, string groupId, bool forceGroupNickname = false)
    {
        if (GroupMemberDataManager.Instance == null)
            return null;

        return await GroupMemberDataManager.Instance.GetNicknameAsync(id, groupId, forceGroupNickname);
    }

    public static async Task<string?> GetNickname(string id)
    {
        if (GroupMemberDataManager.Instance == null)
            return null;

        return await GroupMemberDataManager.Instance.GetNicknameAsync(id);
    }

    protected static async Task SendMemberNotFoundError(MessageEventBase context)
    {
        await SendMessage(context, "未找到匹配的用户");
    }

    protected static async Task<string> BuildMemberListString(
        IEnumerable<string> users,
        string commandHint,
        string hint,
        string groupId)
    {
        var userSet = users.ToHashSet(StringComparer.Ordinal);
        var count = userSet.Count;

        if (count == 0)
            return "未找到符合条件的用户";

        if (count > 50)
            return "匹配的用户数量过多，请缩小查询范围";

        var stringBuilder = new StringBuilder("找到了如下用户：\n");

        foreach (var userId in userSet)
        {
            var nickName = await GetNickname(userId, groupId) ?? "未知";
            stringBuilder.AppendLine($"{nickName} ({userId})");
        }

        stringBuilder.AppendLine($"请发送指令 \"{commandHint}\" 以{hint}");

        return stringBuilder.ToString().Trim();
    }

    protected static async Task SendWrongContextMessage(MessageEventBase context)
    {
        await SendMessage(context, "该功能仅支持在群聊中使用");
    }

    private static bool TryExtractMentionOpenId(
        MessageEventBase context,
        string rawKey,
        string? groupId,
        out string userOpenId)
    {
        userOpenId = string.Empty;
        if (!rawKey.StartsWith("<@", StringComparison.Ordinal) || !rawKey.EndsWith('>'))
            return false;

        var inner = rawKey[2..^1];
        if (inner.StartsWith('!'))
            inner = inner[1..];

        inner = inner.Trim();
        if (string.IsNullOrEmpty(inner))
            return false;

        if (context.Message.Mentions is { Count: > 0 } mentions)
            foreach (var mention in mentions)
                if (mention.Id == inner ||
                    mention.MemberOpenId == inner ||
                    mention.UserOpenId == inner ||
                    mention.UnionOpenId == inner)
                {
                    userOpenId = mention.UnionOpenId ?? mention.UserOpenId ?? mention.MemberOpenId ?? mention.Id ?? inner;
                    return true;
                }

        if (GroupMemberDataManager.Instance != null &&
            GroupMemberDataManager.Instance.TryResolveKnownUserOpenId(inner, groupId, out var knownId))
        {
            userOpenId = knownId;
            return true;
        }

        userOpenId = inner;
        return true;
    }

    private static bool IsLikelyOpenId(string value)
    {
        if (value.Length is < 16 or > 256)
            return false;

        foreach (var c in value)
            if (!char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_')
                return false;

        return true;
    }
}
