using System.Text;
using Luolan.QQBot.Events;

namespace Sapphire.Commands.GroupMemberCommands;

public class WhoamiCommand : GroupMemberCommandBase
{
    public WhoamiCommand()
    {
        CommandHeads = ["whoami"];
        DirectCommandHeads = ["whoami", "whoami"];

        SupportedFlags = [];

        ActivationSettingsIdentifier = "whoami.enabled";
    }

    protected override async Task Process(MessageEventBase context)
    {
        await SendMessage(context, $"Id: {context.Message.Author?.Id ?? "未知"}");
    }
}