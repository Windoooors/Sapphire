using Luolan.QQBot.Events;
using Sapphire.Data.Mai;
using Sapphire.Data.Mai.Dtos;
using Sapphire.Environments;
using Sapphire.ImageGeneration;
using Sapphire.ImageGeneration.ImageGenerators.MaiCommandImageGenerators;

namespace Sapphire.Commands.MaiCommands;

public class InfoCommand : MaiCommandBase
{
    public InfoCommand()
    {
        DirectCommandHeads = ["info"];
        CommandHeads = ["info"];

        ActivationSettingsIdentifier = "mai_info.enabled";

        SupportedFlags =
        [
            new FlagSpec
            {
                LongName = "--user",
                ShortName = "-u",
                TakesValue = true
            },
            new FlagSpec
            {
                LongName = "--score",
                ShortName = "-s",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--japan",
                ShortName = "-jp",
                TakesValue = false
            }
        ];
    }

    protected override async Task ProcessWithArguments(CommandContext commandContext, MessageEventBase context)
    {
        var startTime = DateTime.UtcNow;

        if (MaiDataManager.Instance == null)
        {
            await SendUnknownError(context);
            return;
        }

        if (commandContext.Argument == null)
        {
            await SendArgumentError(context);
            return;
        }

        if (!TryGetSongsByString(commandContext.Argument, out var songs) || songs == null)
        {
            await SendUnknownError(context);
            return;
        }

        if (songs.Length == 0)
        {
            await SendSongNotFoundError(context);
            return;
        }

        if (songs.Length > 1)
        {
            await SendMessage(context,
                BuildSongListString(songs,
                    $"{SpEnvironmentHandler.Environment.Sapphire.CommandPrefixes[0]} mai info SID{songs[0].SapphireId}",
                    "查询列表中第一首乐曲的信息"));
            return;
        }

        var song = songs[0];

        if (commandContext.HasFlag("--score"))
        {
            var useAssignedUserId = commandContext.HasFlag("--user");
            var userIdString = commandContext.GetFlag("--user");

            var userId = GetUserId(context);
            if (useAssignedUserId)
            {
                if (userIdString == null ||
                    !GroupMemberCommandBase.TryGetUsers(context, userIdString, out var userIds) ||
                    userIds == null ||
                    userIds.Length != 1)
                {
                    await SendMessage(context, "无效的用户码");
                    return;
                }

                userId = userIds[0];
            }

            if (userId == null)
            {
                await SendUserIdNullError(context);
                return;
            }

            var userRecordBytes = await MaiDataManager.Instance.GetUserPlayRecordsInBytesAsync(userId);

            var queryTime = DateTime.UtcNow - startTime;
            var generationStartTime = DateTime.UtcNow;

            var userName = (IsGroupMessage(context) && GetChatId(context) is { } groupId
                ? await GroupMemberCommandBase.GetNickname(userId, groupId)
                : await GroupMemberCommandBase.GetNickname(userId)) ?? "未知";

            if (userRecordBytes != null)
            {
                var userRecords = MaiDataManager.Instance.DecodeUserPlayRecords(userRecordBytes);
                var songRecords = new List<MaiPlayRecord>();

                for (var i = 0; i < song.Charts.Count; i++)
                {
                    var index = (song.SapphireId - 1) * 5 + i;

                    if (index >= userRecords.Length)
                    {
                        songRecords.Add(new MaiPlayRecord
                        {
                            ClearState = ClearState.NotPlayed
                        });
                        continue;
                    }

                    songRecords.Add(userRecords[index]);
                }

                var imageString = await ImageGenerationHandler.Instance.AddTask(
                    InfoImageGenerator.Generate(
                        song,
                        [.. songRecords],
                        userId,
                        userName,
                        commandContext.HasFlag("--japan")));

                await SendMessage(
                    context,
                    $"查询用时 {queryTime.TotalMilliseconds}ms，图片生成用时 {(DateTime.UtcNow - generationStartTime).TotalMilliseconds}ms",
                    imageString);
                return;
            }

            await SendMessage(context, "无游玩记录");
        }
        else
        {
            var queryTime = DateTime.UtcNow - startTime;
            var generationStartTime = DateTime.UtcNow;

            var imageString = await ImageGenerationHandler.Instance.AddTask(
                InfoImageGenerator.Generate(song, null, null, null, null));

            await SendMessage(
                context,
                $"查询用时 {queryTime.TotalMilliseconds}ms，图片生成用时 {(DateTime.UtcNow - generationStartTime).TotalMilliseconds}ms",
                imageString);
        }
    }
}
