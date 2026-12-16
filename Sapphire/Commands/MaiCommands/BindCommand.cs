using Luolan.QQBot.Events;
using Sapphire.Data.DivingFishMai;

namespace Sapphire.Commands.MaiCommands;

public class BindCommand : MaiCommandBase
{
    public BindCommand()
    {
        CommandHeads = ["bind"];
        DirectCommandHeads = ["bind"];
        SupportedFlags =
        [
            new FlagSpec
            {
                LongName = "--divingfish",
                ShortName = "-df",
                TakesValue = false
            }
        ];

        ActivationSettingsIdentifier = "mai_bind.enabled";
    }

    protected override async Task ProcessWithArguments(CommandContext commandContext, MessageEventBase context)
    {
        if (commandContext.HasFlag("--divingfish"))
        {
            if (DivingFishMaiDataManager.Instance == null)
            {
                await SendUnknownError(context);
                return;
            }

            var userId = GetUserId(context);
            if (userId == null)
            {
                await SendUserIdNullError(context);
                return;
            }

            var urlResult = await DivingFishMaiDataManager.Instance.GetBindUserUrlAsync(userId);
            if (urlResult == null)
            {
                await SendUnknownError(context);
                return;
            }

            await SendMessage(
                context,
                $"请在 {TimeSpan.FromSeconds(urlResult.ExpirationPeriod).TotalMinutes:0} 分钟内访问 {urlResult.CompleteUrl} 来完成绑定");
            return;
        }

        await SendArgumentError(context);
    }
}
