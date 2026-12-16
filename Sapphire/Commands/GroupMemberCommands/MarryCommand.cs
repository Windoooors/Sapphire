using Luolan.QQBot.Events;
using Sapphire.Data.GroupMember;

namespace Sapphire.Commands.GroupMemberCommands;

public class MarryCommand : GroupMemberCommandBase
{
    public MarryCommand()
    {
        DirectCommandHeads = ["娶", "嫁", "娶群友"];
        CommandHeads = ["娶", "嫁", "娶群友"];

        ActivationSettingsIdentifier = "marry.enabled";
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

        var existingPartnerId = await manager.TryGetActivePartnerAsync(groupId, currentUserId);
        if (!string.IsNullOrWhiteSpace(existingPartnerId) &&
            await VerifyAndMaintainInGroupAsync(groupId, existingPartnerId))
        {
            await SendMarriageMessageAsync(context, groupId, existingPartnerId);
            return;
        }

        var partnerId = await DrawRandomInGroupMemberAsync(
            groupId,
            currentUserId,
            true,
            candidateId => manager.TryCreatePairingAsync(groupId, currentUserId, candidateId));

        if (string.IsNullOrWhiteSpace(partnerId))
        {
            await SendNoAvailableMemberMessage(context);
            return;
        }

        await SendMarriageMessageAsync(context, groupId, partnerId);
    }

    private static Task SendMarriageMessageAsync(MessageEventBase context, string groupId, string partnerUserId)
    {
        return SendMemberAvatarResultAsync(
            context,
            groupId,
            partnerUserId,
            (nickname, id) => $"您今天的对象是 {nickname} ({id})！");
    }

    private static Task SendNoAvailableMemberMessage(MessageEventBase context)
    {
        return SendMessage(context, "无可娶群友");
    }
}