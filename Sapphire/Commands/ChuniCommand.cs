using Luolan.QQBot.Events;
using Sapphire.Data.Chuni;

namespace Sapphire.Commands;

public class ChuniCommand : ChuniCommandBase
{
    public ChuniCommand()
    {
        CommandHeads = ["chuni", "chu", "chunithm", "c"];
        DirectCommandHeads = [];
    }

    public override void Initialize()
    {
        DataManager = new ChuniDataManager();
    }

    protected override async Task Process(MessageEventBase context)
    {
        await SendMessage(context, "chuni");
    }
}