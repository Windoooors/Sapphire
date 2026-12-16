using Luolan.QQBot.Events;
using Sapphire.Commands.GroupMemberCommands;
using Sapphire.Data.GroupMember;

namespace Sapphire.Commands;

public class GroupMemberCommand : GroupMemberCommandBase
{
    public GroupMemberCommand()
    {
        CommandHeads = ["group", "group-member", "gm"];
        DirectCommandHeads = [];
        SubCommands =
        [
            new GroupMemberAliasCommand(),
            new GroupMemberSearchCommand(),
            new WhoamiCommand(),
            new MarryCommand(),
            new RapeCommand()
        ];
    }

    protected override async Task ProcessDirectly(MessageEventBase context)
    {
        if (GroupMemberDataManager.Instance != null)
            await GroupMemberDataManager.Instance.RememberFromMessageAsync(context);
    }

    public override void Initialize()
    {
        DataManager = new GroupMemberDataManager();
    }
}