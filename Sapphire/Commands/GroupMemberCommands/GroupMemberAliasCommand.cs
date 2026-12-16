using System.Text;
using Luolan.QQBot.Events;
using Sapphire.Data.GroupMember;
using Sapphire.Environments;

namespace Sapphire.Commands.GroupMemberCommands;

public class GroupMemberAliasCommand : GroupMemberCommandBase
{
    public GroupMemberAliasCommand()
    {
        CommandHeads = ["alias"];
        DirectCommandHeads = ["member-alias", "malias"];

        SupportedFlags =
        [
            new FlagSpec
            {
                LongName = "--add",
                ShortName = "-a",
                TakesValue = true
            },
            new FlagSpec
            {
                LongName = "--remove",
                ShortName = "-rm",
                TakesValue = true
            }
        ];

        ActivationSettingsIdentifier = "group_member_alias.enabled";
    }

    private async Task QueryAliases(CommandContext commandContext, MessageEventBase context, string groupId)
    {
        if (!TryGetUsers(context, commandContext.Argument ?? "", out var userIds) || userIds == null)
        {
            await SendUnknownError(context);
            return;
        }

        if (userIds.Length == 0)
        {
            await SendMemberNotFoundError(context);
            return;
        }

        if (userIds.Length > 1)
        {
            await SendMessage(context,
                await BuildMemberListString(
                    userIds,
                    $"{SpEnvironmentHandler.Environment.Sapphire.CommandPrefixes[0]} group-member alias {userIds[0]}",
                    "查询列表中第一位用户的昵称",
                    groupId));
            return;
        }

        var userId = userIds[0];
        var nickname = await GetNickname(userId, groupId) ?? "未知";

        if (!(GroupMemberDataManager.Instance?.UserIdToAliases.TryGetValue((groupId, userId), out var aliases) ??
              false))
        {
            await SendMessage(context, $"用户 {nickname} ({userId}) 没有昵称");
            return;
        }

        var sb = new StringBuilder($"用户 {nickname} ({userId}) 有如下昵称：\n");

        foreach (var alias in aliases)
            sb.AppendLine($"AID{alias.MemberAliasId}. {alias.Alias}");

        await SendMessage(context, sb.ToString().Trim());
    }

    private async Task AddAlias(CommandContext commandContext, MessageEventBase context, string groupId)
    {
        var aliasToBeAdded = commandContext.GetFlag("--add")?.Trim();
        if (string.IsNullOrEmpty(aliasToBeAdded))
        {
            await SendArgumentError(context);
            return;
        }

        var userString = commandContext.Argument;
        if (GroupMemberDataManager.Instance == null ||
            !TryGetUsers(context, userString ?? "", out var users) ||
            users == null ||
            ConfirmationCommand.Instance == null)
        {
            await SendUnknownError(context);
            return;
        }

        if (users.Length == 0)
        {
            await SendMemberNotFoundError(context);
            return;
        }

        var nickname = await GetNickname(users[0], groupId) ?? "未知";

        if (users.Length > 1)
        {
            await SendMessage(context,
                await BuildMemberListString(
                    users,
                    $"{SpEnvironmentHandler.Environment.Sapphire.CommandPrefixes[0]} group-member alias {users[0]} --add {aliasToBeAdded}",
                    $"为用户 {nickname} ({users[0]}) 添加别名 \"{aliasToBeAdded}\"",
                    groupId));
            return;
        }

        await ConfirmationCommand.Instance.AddConfirmation(
            async () =>
            {
                switch (await GroupMemberDataManager.Instance.TryAddAlias(users[0], groupId, aliasToBeAdded))
                {
                    case true:
                        await SendMessage(context, "已添加");
                        break;
                    case false:
                        await SendMessage(context, "已存在该别名");
                        break;
                }
            },
            async () => { await SendMessage(context, "已取消"); },
            $"为用户 {nickname} ({users[0]}) 添加别名 \"{aliasToBeAdded}\"",
            context,
            users[0]);
    }

    private async Task RemoveAlias(CommandContext commandContext, MessageEventBase context, string groupId)
    {
        var aliasToBeDeleted = commandContext.GetFlag("--remove")?.Trim();
        if (!uint.TryParse(aliasToBeDeleted, out var aliasId))
        {
            var aliasIdString = aliasToBeDeleted?.ToLower().Replace("aid", "").Replace("id", "");

            if (!uint.TryParse(aliasIdString, out aliasId))
            {
                await SendArgumentError(context);
                return;
            }
        }

        if (GroupMemberDataManager.Instance == null || ConfirmationCommand.Instance == null)
        {
            await SendUnknownError(context);
            return;
        }

        if (!GroupMemberDataManager.Instance.AliasIdToAlias.TryGetValue((int)aliasId, out var alias) ||
            alias.GroupId != groupId)
        {
            await SendMessage(context, "未找到指定的别名");
            return;
        }

        var userId = GetUserId(context);
        if (userId == null)
        {
            await SendUserIdNullError(context);
            return;
        }

        var targetNickname = await GetNickname(alias.UserId, groupId) ?? "未知";

        await ConfirmationCommand.Instance.AddConfirmation(
            async () =>
            {
                var forced = IsBotAdministrator(context) || await IsGroupAdministrator(context);
                switch (await GroupMemberDataManager.Instance.TryRemoveAlias((int)aliasId, userId, forced))
                {
                    case true:
                        await SendMessage(context, "已删除");
                        break;
                    case false:
                        await SendMessage(context, "删除失败，您无权删除该别名");
                        break;
                }
            },
            async () => { await SendMessage(context, "已取消"); },
            $"为用户 {targetNickname} ({alias.UserId}) 删除别名 \"{alias.Alias}\"",
            context,
            userId);
    }

    protected override async Task ProcessWithArguments(CommandContext commandContext, MessageEventBase context)
    {
        if (!IsGroupMessage(context))
        {
            await SendWrongContextMessage(context);
            return;
        }

        var groupId = GetChatId(context);
        if (string.IsNullOrWhiteSpace(groupId))
        {
            await SendUnknownError(context);
            return;
        }

        if (commandContext.HasFlag("--add"))
        {
            await AddAlias(commandContext, context, groupId);
            return;
        }

        if (commandContext.HasFlag("--remove"))
        {
            await RemoveAlias(commandContext, context, groupId);
            return;
        }

        await QueryAliases(commandContext, context, groupId);
    }
}