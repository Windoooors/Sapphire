using System.Text;
using Luolan.QQBot.Events;
using Luolan.QQBot.Services;
using Sapphire.Commands.GroupMemberCommands;
using Sapphire.Data.GroupMember;
using Sapphire.ImageGeneration;
using Serilog;

namespace Sapphire.Commands;

public abstract class GroupMemberCommandBase : CommandBase
{
    protected static GroupMemberDataManager? DataManager;

    public static bool TryGetUsers(
        MessageEventBase context,
        string key,
        out string[]? userIds,
        bool excludeLeftMembers = false)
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
            if (excludeLeftMembers && !string.IsNullOrEmpty(groupId) &&
                manager.IsMemberKnownLeftGroup(groupId, mentionedUserId))
            {
                userIds = [];
                return true;
            }

            userIds = [mentionedUserId];
            return true;
        }

        if (!string.IsNullOrEmpty(groupId))
        {
            // 1. 精确命中匹配（别名 + 群昵称 + 用户名，参考 TryGetSongsByString）
            var exactResult = MatchExact(trimmedKey, groupId);
            if (exactResult.Count > 0)
            {
                userIds = exactResult.ToArray();
                return true;
            }

            // 2. 模糊匹配（别名 + 群昵称 + 用户名）
            var blurredResult = new List<string>();
            var aliasPredicate =
                GroupMemberSearchCommand.CreateMemberAliasPredicate(trimmedKey, groupId, excludeLeftMembers);
            var namePredicate =
                GroupMemberSearchCommand.CreateNamePredicate(trimmedKey, groupId, excludeLeftMembers);

            blurredResult.AddRange(manager.AliasedUserIds.Where(aliasPredicate).Select(x => x.userId));
            blurredResult.AddRange(manager.GroupMembers.Keys
                .Where(k => k.GroupOpenId == groupId && namePredicate((k.GroupOpenId, k.UserOpenId)))
                .Select(k => k.UserOpenId));

            if (blurredResult.Count > 0)
            {
                userIds = blurredResult.Distinct(StringComparer.Ordinal).ToArray();
                return true;
            }
        }

        if (manager.TryResolveKnownUserOpenId(trimmedKey, groupId, out var resolvedUserOpenId))
        {
            if (excludeLeftMembers && !string.IsNullOrEmpty(groupId) &&
                manager.IsMemberKnownLeftGroup(groupId, resolvedUserOpenId))
            {
                userIds = [];
                return true;
            }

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

            result.AddRange(manager.MatchExactNamesInGroup(targetGroupId, searchKey, excludeLeftMembers));

            if (manager.AliasToUserIds.TryGetValue(searchKey.ToLowerInvariant(), out var aliasValues))
                result.AddRange(aliasValues
                    .Where(x => x.groupId == targetGroupId &&
                                (!excludeLeftMembers || !manager.IsMemberKnownLeftGroup(targetGroupId, x.userId)))
                    .Select(x => x.userId));

            return result.Distinct(StringComparer.Ordinal).ToList();
        }
    }

    /// <summary>
    ///     懒校验目标群员是否仍在群聊中；若官方接口明确返回该成员不在群内，则将其持久化标记为退群（并在已配对时解除配对）。
    ///     若应用无群成员查询接口权限（如 11253）或发生网络错误，则默认保留原在群状态以避免误判。
    /// </summary>
    protected static async Task<bool> VerifyAndMaintainInGroupAsync(string groupOpenId, string userOpenId)
    {
        var manager = GroupMemberDataManager.Instance;
        if (manager == null || string.IsNullOrWhiteSpace(groupOpenId) || string.IsNullOrWhiteSpace(userOpenId))
            return false;

        if (!manager.IsMemberMarkedInGroup(groupOpenId, userOpenId))
            return false;

        var session = Program.BotSessionHandler.Session;
        if (session == null)
            return true;

        var memberOpenId = manager.GetGroupMemberOpenId(groupOpenId, userOpenId) ?? userOpenId;

        try
        {
            var member = await session.Api.GetGroupMemberAsync(groupOpenId, memberOpenId);
            if (member == null)
            {
                await manager.MarkMemberLeftGroupAsync(groupOpenId, userOpenId);
                return false;
            }

            if (!string.IsNullOrWhiteSpace(member.Username))
            {
                var resolvedMemberOpenId = !string.IsNullOrWhiteSpace(member.MemberOpenId)
                    ? member.MemberOpenId
                    : memberOpenId;
                await manager.CacheAndPersistGroupMemberAsync(
                    groupOpenId, userOpenId, resolvedMemberOpenId, member.Username, true);
                await manager.CacheAndPersistUserAsync(
                    userOpenId, member.Username, GroupMemberDataManager.BuildDefaultAvatarUrl(resolvedMemberOpenId));
            }

            return true;
        }
        catch (QQBotApiException apiEx) when (IsPermissionOrTransientApiError(apiEx))
        {
            Log.Debug(apiEx,
                "Skipped group membership lazy check for {MemberOpenId} in {GroupOpenId} (code={Code})",
                memberOpenId, groupOpenId, apiEx.Code);
            return true;
        }
        catch (QQBotApiException apiEx) when (IsMemberNotFoundApiError(apiEx))
        {
            Log.Information(
                "Member {UserOpenId} ({MemberOpenId}) is no longer in group {GroupOpenId} (code={Code}); marking left",
                userOpenId, memberOpenId, groupOpenId, apiEx.Code);
            await manager.MarkMemberLeftGroupAsync(groupOpenId, userOpenId);
            return false;
        }
        catch (QQBotApiException apiEx)
        {
            Log.Warning(apiEx,
                "Unexpected QQBotApiException while checking membership for {MemberOpenId} in {GroupOpenId} (code={Code})",
                memberOpenId, groupOpenId, apiEx.Code);
            return true;
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Transient error checking membership for {MemberOpenId} in {GroupOpenId}",
                memberOpenId, groupOpenId);
            return true;
        }
    }

    /// <summary>
    ///     从群员池中随机抽取一名在群成员（自动对抽中候选人执行退群懒校验，已退群者会被标记并自动重抽）。
    /// </summary>
    protected static async Task<string?> DrawRandomInGroupMemberAsync(
        string groupOpenId,
        string callerUserOpenId,
        bool unpairedOnly,
        Func<string, Task<(bool Accepted, string? FinalTargetId)>>? onVerifiedCandidate = null)
    {
        var manager = GroupMemberDataManager.Instance;
        if (manager == null)
            return null;

        var triedCandidates = new HashSet<string>(StringComparer.Ordinal);

        while (true)
        {
            var candidates = manager.GetInGroupCandidateIds(groupOpenId, callerUserOpenId, unpairedOnly)
                .Where(id => !triedCandidates.Contains(id))
                .ToArray();

            if (candidates.Length == 0)
                return null;

            var pickedId = candidates[Random.Shared.Next(candidates.Length)];
            triedCandidates.Add(pickedId);

            if (!await VerifyAndMaintainInGroupAsync(groupOpenId, pickedId))
                continue;

            if (onVerifiedCandidate == null)
                return pickedId;

            var (accepted, finalTargetId) = await onVerifiedCandidate(pickedId);
            if (accepted)
                return finalTargetId;
        }
    }

    protected static async Task SendMemberAvatarResultAsync(
        MessageEventBase context,
        string groupOpenId,
        string targetUserOpenId,
        Func<string, string, string> buildContent)
    {
        var nickname = await GetNickname(targetUserOpenId, groupOpenId) ?? "未知";
        var avatarBase64 = await ImageGeneratorFunctions.GetUserAvatarBase64Async(targetUserOpenId, 640);
        await SendMessage(context, buildContent(nickname, targetUserOpenId), avatarBase64);
    }

    protected static bool IsBotTarget(MessageEventBase context, string targetUserOpenId)
    {
        if (Program.BotSessionHandler.IsBotUser(targetUserOpenId))
            return true;

        if (context.Message.Mentions is { Count: > 0 } mentions)
            foreach (var mention in mentions)
                if (mention.Bot &&
                    (mention.Id == targetUserOpenId ||
                     mention.UnionOpenId == targetUserOpenId ||
                     mention.UserOpenId == targetUserOpenId ||
                     mention.MemberOpenId == targetUserOpenId))
                    return true;

        return false;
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

    private static bool IsPermissionOrTransientApiError(QQBotApiException ex)
    {
        if (ex.Code is 401 or 403 or 429 or >= 500 and < 600 or 11253 or 11242 or 11243 or 11281 or 11298)
            return true;

        var msg = ex.Message;
        return msg.Contains("权限", StringComparison.OrdinalIgnoreCase) ||
               msg.Contains("permission", StringComparison.OrdinalIgnoreCase) ||
               msg.Contains("unauthorized", StringComparison.OrdinalIgnoreCase) ||
               msg.Contains("forbidden", StringComparison.OrdinalIgnoreCase) ||
               msg.Contains("whitelist", StringComparison.OrdinalIgnoreCase) ||
               msg.Contains("白名单", StringComparison.OrdinalIgnoreCase) ||
               msg.Contains("rate", StringComparison.OrdinalIgnoreCase) ||
               msg.Contains("limit", StringComparison.OrdinalIgnoreCase) ||
               msg.Contains("频次", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsMemberNotFoundApiError(QQBotApiException ex)
    {
        if (ex.Code is 404 or 304023 or 11264 or 50001 or 620004)
            return true;

        var msg = ex.Message;
        return msg.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
               msg.Contains("not exist", StringComparison.OrdinalIgnoreCase) ||
               msg.Contains("not in", StringComparison.OrdinalIgnoreCase) ||
               msg.Contains("不存在", StringComparison.OrdinalIgnoreCase) ||
               msg.Contains("不在群", StringComparison.OrdinalIgnoreCase) ||
               msg.Contains("非群成员", StringComparison.OrdinalIgnoreCase);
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
                    userOpenId = mention.UnionOpenId ??
                                 mention.UserOpenId ?? mention.MemberOpenId ?? mention.Id ?? inner;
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