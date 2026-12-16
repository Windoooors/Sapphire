using System.Text;
using Luolan.QQBot.Events;
using SixLabors.ImageSharp.Diagnostics;

namespace Sapphire.Commands;

public class PingCommand : CommandBase
{
    public PingCommand()
    {
        CommandHeads = ["ping"];
        DirectCommandHeads = ["ping"];
        ActivationSettingsIdentifier = "ping.enabled";
    }

    protected override async Task Process(MessageEventBase context)
    {
        var stringBuilder = new StringBuilder("Pong!\n");
        stringBuilder.Append("未释放 ImageSharp.Image 实例数量：");
        stringBuilder.Append(MemoryDiagnostics.TotalUndisposedAllocationCount);

        await SendMessage(context, stringBuilder.ToString());
    }
}