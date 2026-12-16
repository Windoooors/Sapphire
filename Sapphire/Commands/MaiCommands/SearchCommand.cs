using System.Text;
using Luolan.QQBot.Events;
using Sapphire.Data.Mai;
using Sapphire.Data.Mai.Dtos;
using Sapphire.Utils;

namespace Sapphire.Commands.MaiCommands;

public class SearchCommand : MaiCommandBase
{
    public SearchCommand()
    {
        CommandHeads = ["search"];
        ActivationSettingsIdentifier = "mai_search.enabled";
        DirectCommandHeads = ["搜歌", "m搜歌", "search"];
        SupportedFlags =
        [
            new FlagSpec
            {
                ShortName = "-b",
                LongName = "--bpm",
                TakesValue = true
            },
            new FlagSpec
            {
                ShortName = "-a",
                LongName = "--artist",
                TakesValue = true
            }
        ];
    }

    protected override async Task ProcessWithArguments(CommandContext commandContext, MessageEventBase context)
    {
        var searchResult = new List<MaiSongDto>();

        if (commandContext.Flags.Count == 0 && commandContext.Argument == string.Empty)
        {
            await SendMessage(context, "请指定查询范围");
            return;
        }

        var bpmRangeString = commandContext.GetFlag("--bpm");
        var bpmPredicate = CreateBpmPredicate(bpmRangeString);

        var songNamePredicate = CreateSongNamePredicate(commandContext.Argument);

        var artistRangeString = commandContext.GetFlag("--artist");
        var artistPredicate = CreateArtistPredicate(artistRangeString);

        var aliasPredicate = CreateSongAliasPredicate(commandContext.Argument);

        searchResult.AddRange(MaiDataManager.Instance?.Songs.Where(x =>
            bpmPredicate(x) && (songNamePredicate(x) || aliasPredicate(x)) && artistPredicate(x)) ?? []);

        await SendMessage(context, BuildSearchResultString(searchResult));
    }

    public static Func<MaiSongDto, bool> CreateSongNamePredicate(string? value)
    {
        var inputKey = SearchHelper.NormalizeCjkString(value ?? "").ToLowerInvariant();

        if (inputKey.Length == 0)
            return _ => true;

        return x =>
            (MaiDataManager.Instance?.SongNameSearchKeys.TryGetValue(x, out var key) ?? false) &&
            key.Contains(inputKey, StringComparison.Ordinal);
    }

    public static Func<MaiSongDto, bool> CreateSongNamePredicate(string? value, char utagePrefix)
    {
        var inputKey = SearchHelper.NormalizeCjkString(value ?? "").ToLowerInvariant();

        if (inputKey.Length == 0)
            return _ => true;

        return x =>
        {
            var manager = MaiDataManager.Instance;
            if (manager == null || !manager.SongNameSearchKeys.TryGetValue(x, out var songKey))
                return false;

            songKey = songKey.ToLowerInvariant();

            if (songKey.Length > 0 && songKey[0] == utagePrefix)
                songKey = songKey[1..];

            return songKey.Contains(inputKey, StringComparison.Ordinal);
        };
    }

    public static Func<MaiSongDto, bool> CreateSongAliasPredicate(string? value)
    {
        var inputKey = SearchHelper.NormalizeCjkString(value ?? "").ToLowerInvariant();

        if (inputKey.Length == 0)
            return _ => true;

        return x =>
            (MaiDataManager.Instance?.AliasSearchKeys.TryGetValue(x, out var keys) ?? false) &&
            keys.Any(y => y.Contains(inputKey, StringComparison.Ordinal));
    }

    public static Func<MaiSongDto, bool> CreateSongAliasPredicate(string? value, char utagePrefix)
    {
        var inputKey = SearchHelper.NormalizeCjkString(value ?? "").ToLowerInvariant();

        if (inputKey.Length == 0)
            return _ => true;

        return x =>
        {
            var manager = MaiDataManager.Instance;
            if (manager == null || !manager.AliasSearchKeys.TryGetValue(x, out var aliases))
                return false;

            return aliases.Any(alias =>
            {
                alias = alias.ToLowerInvariant();

                if (alias.Length > 0 && alias[0] == utagePrefix)
                    alias = alias[1..];

                return alias.Contains(inputKey, StringComparison.Ordinal);
            });
        };
    }

    private static Func<MaiSongDto, bool> CreateArtistPredicate(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return _ => true;

        var inputKey = SearchHelper.NormalizeCjkString(value).ToLowerInvariant();
        if (inputKey.Length == 0)
            return _ => true;

        return x =>
            (MaiDataManager.Instance?.ArtistSearchKeys.TryGetValue(x, out var key) ?? false) &&
            key.Contains(inputKey, StringComparison.Ordinal);
    }

    private static Func<MaiSongDto, bool> CreateBpmPredicate(string? value)
    {
        if (value == null)
            return _ => true;

        if (uint.TryParse(value, out var bpm))
            return x => x.SongBpm == bpm;

        var limits = value.Split('-');

        if (limits.Length != 2)
            return _ => true;

        var lower = value.StartsWith('-')
            ? 0
            : uint.TryParse(limits[0], out var lowerValue)
                ? lowerValue
                : 0;

        var upper = value.EndsWith('-')
            ? 0
            : uint.TryParse(limits[1], out var upperValue)
                ? upperValue
                : 0;

        return x =>
            x.SongBpm >= lower &&
            (upper == 0 || x.SongBpm <= upper);
    }

    private static string BuildSearchResultString(IEnumerable<MaiSongDto> songs)
    {
        var songsSet = songs.ToHashSet();
        var count = songsSet.Count;

        if (count == 0)
            return "未搜索到符合条件的乐曲";

        if (count > 50)
            return "结果过多，请缩小查询范围";

        var stringBuilder = new StringBuilder("找到了如下歌曲：\n");

        foreach (var maiSongDto in songsSet)
        {
            stringBuilder.Append("SID" + maiSongDto.SapphireId);
            if (maiSongDto.SongId != null)
                stringBuilder.Append(" · ID" + maiSongDto.SongId);
            stringBuilder.Append(". ");
            stringBuilder.AppendLine(NormalizeSongNameString(maiSongDto));
        }

        return stringBuilder.ToString().Trim();
    }
}
