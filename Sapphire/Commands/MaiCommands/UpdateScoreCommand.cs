using System.Net;
using Luolan.QQBot.Events;
using Sapphire.Data.DivingFishMai;
using Sapphire.Data.Mai;
using Sapphire.Data.Mai.Dtos;
using Sapphire.Data.Wck;
using Serilog;

namespace Sapphire.Commands.MaiCommands;

public class UpdateScoreCommand : MaiCommandBase
{
    public UpdateScoreCommand()
    {
        DirectCommandHeads = ["update"];
        CommandHeads = ["update"];

        ActivationSettingsIdentifier = "mai_update.enabled";

        SupportedFlags =
        [
            new FlagSpec
            {
                LongName = "--diving-fish",
                ShortName = "-df",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--wahlap",
                ShortName = "-wl",
                TakesValue = false
            }
        ];
    }

    private async Task UpdateDf(MessageEventBase context)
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

        var records = await DivingFishMaiDataManager.Instance.GetUserPlayRecordsAsync(userId);
        if (records == null)
        {
            await SendUnauthorizedError(context);
            return;
        }

        if (MaiDataManager.Instance == null)
        {
            await SendUnknownError(context);
            return;
        }

        var maxSapphireId = MaiDataManager.Instance.Songs.Length == 0
            ? 0
            : MaiDataManager.Instance.Songs.Max(x => x.SapphireId);
        var result = new MaiPlayRecord[maxSapphireId * 5];

        var count = 0;

        foreach (var record in records.Records)
        {
            if (!MaiDataManager.Instance.IdToSong.TryGetValue(record.SongId, out var song) ||
                song.SongType == MaiSongType.Utage)
                continue;

            var index = (song.SapphireId - 1) * 5 + record.LevelIndex;
            if ((uint)index >= (uint)result.Length)
                continue;

            result[index] = record.ToMaiPlayRecord();
            count++;
        }

        var succeeded = await MaiDataManager.Instance.InsertUserPlayRecords(result, userId);

        if (succeeded)
            await SendMessage(context, $"已成功更新 {count} 张谱面的游玩数据");
        else
            await SendUnknownError(context);
    }

    private async Task UpdateWahlap(MessageEventBase context)
    {
        var userId = GetUserId(context);
        if (userId == null)
        {
            await SendUserIdNullError(context);
            return;
        }

        try
        {
            var sessionId = await WckDataManager.GetSessionId(context);
            if (sessionId == null)
                return;

            await SendMessage(context, "正在尝试更新成绩，请稍等");

            var records = await WckDataManager.GetUserScores(sessionId);
            if (records == null)
            {
                await SendNotLoggedInError(context);
                return;
            }

            if (MaiDataManager.Instance == null)
            {
                await SendUnknownError(context);
                return;
            }

            var maxSapphireId = MaiDataManager.Instance.Songs.Length == 0
                ? 0
                : MaiDataManager.Instance.Songs.Max(x => x.SapphireId);
            var result = new MaiPlayRecord[maxSapphireId * 5];

            var count = 0;

            foreach (var record in records)
            {
                if (!MaiDataManager.Instance.IdToSong.TryGetValue(record.Id, out var song) ||
                    song.SongType == MaiSongType.Utage)
                    continue;

                var index = (song.SapphireId - 1) * 5 + record.Level;
                if ((uint)index >= (uint)result.Length)
                    continue;

                result[index] = record.ToMaiPlayRecord();
                count++;
            }

            var succeeded = await MaiDataManager.Instance.InsertUserPlayRecords(result, userId);

            if (succeeded)
                await SendMessage(context, $"已成功更新 {count} 张谱面的游玩数据");
            else
                await SendUnknownError(context);
        }
        catch (Exception ex)
        {
            if (ex is HttpRequestException httpEx && httpEx.StatusCode != HttpStatusCode.OK)
            {
                await SendMessage(context, "与服务器通信时出现问题");
                return;
            }

            await SendUnknownError(context);
            Log.Error(ex, "Error occurred while updating user records from wahlap");
        }
    }

    protected override async Task ProcessWithArguments(CommandContext commandContext, MessageEventBase context)
    {
        if (commandContext.HasFlag("--diving-fish"))
        {
            await UpdateDf(context);
            return;
        }

        if (commandContext.HasFlag("--wahlap"))
        {
            await UpdateWahlap(context);
            return;
        }

        await SendArgumentError(context);
    }
}
