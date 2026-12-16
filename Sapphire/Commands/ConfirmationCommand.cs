using System.Collections.Concurrent;
using Luolan.QQBot.Events;
using Sapphire.Environments;
using Sapphire.Environments.SubEnvironments;

namespace Sapphire.Commands;

public class ConfirmationCommand : CommandBase
{
    public ConfirmationCommand()
    {
        Instance = this;
    }

    public static ConfirmationCommand? Instance { get; private set; }

    private ConcurrentDictionary<string, ConfirmationItem> Items { get; } = new(StringComparer.Ordinal);

    protected override async Task ProcessDirectly(MessageEventBase context)
    {
        if (context.Message.Author == null || context.Message.Content == null)
            return;
        
        var id = context.Message.Author.Id;
        if (string.IsNullOrEmpty(id) || !Items.TryGetValue(id, out var item))
            return;

        if (GetUserId(context) == item.TargetUserId || IsBotAdministrator(context))
        {
            var trimmed = context.Message.Content.Trim();
            if (trimmed.EndsWith("确定", StringComparison.Ordinal))
            {
                if (Items.TryRemove(id, out _))
                    await item.OnAgree();
            }
            else if (trimmed.EndsWith("取消", StringComparison.Ordinal))
            {
                if (Items.TryRemove(id, out _))
                    await item.OnCancel();
            }
        }
    }

    public async Task AddConfirmation(Func<Task> onAgree, Func<Task> onCancel, string actionName,
        MessageEventBase context, string targetUserId)
    {
        var item = new ConfirmationItem
        {
            OnAgree = onAgree,
            OnCancel = onCancel,
            TargetUserId = targetUserId,
            Timestamp = DateTime.UtcNow
        };

        if (context.Message.Author?.Id != targetUserId)
        {
            var nickname = IsGroupMessage(context) && GetChatId(context) is { } groupId
                ? await GroupMemberCommandBase.GetNickname(targetUserId, groupId)
                : await GroupMemberCommandBase.GetNickname(targetUserId);

            await SendMessage(
                context,
                $"您正在尝试{actionName}，请用户 {nickname ?? "未知"} ({targetUserId}) 在 @{SpEnvironmentHandler.Environment.Sapphire.BotName} 后发送 “确定” 以确定，发送 “取消” 以取消。");
        }
        else
        {
            await SendMessage(
                context,
                $"您正在尝试{actionName}，请在 @{SpEnvironmentHandler.Environment.Sapphire.BotName} 后发送 “确定” 以确定，发送 “取消” 以取消。");
        }

        if (!Items.TryAdd(targetUserId, item))
            await SendMessage(context, "您已有待确定事项。如果您不确定这是什么，请先发送 “取消”。");
    }

    public class ConfirmationItem
    {
        public required Func<Task> OnAgree { get; init; }
        public required Func<Task> OnCancel { get; init; }
        public required string TargetUserId { get; init; }
        public DateTime Timestamp { get; init; }
    }
}
