using System.Globalization;
using System.Text;
using Luolan.QQBot.Events;
using Sapphire.Data.Mai;
using Sapphire.Data.Mai.Dtos;
using Sapphire.Environments;
using Sapphire.ImageGeneration.ImageGenerators;

namespace Sapphire.Commands.MaiCommands;

public class UpsertCommand : MaiCommandBase
{
    private static readonly string[] SingleTokenValueFlags =
    [
        "--score",
        "--clear",
        "--clear-state",
        "--sync-state",
        "--level",
        "--dx-score",
        "--play-count"
    ];

    public UpsertCommand()
    {
        CommandHeads = ["upsert"];
        DirectCommandHeads = ["upsert"];
        ActivationSettingsIdentifier = "mai_upsert.enabled";

        SupportedFlags =
        [
            new FlagSpec
            {
                LongName = "--score",
                ShortName = "-s",
                TakesValue = true
            },
            new FlagSpec
            {
                LongName = "--clear",
                ShortName = "-c",
                TakesValue = true
            },
            new FlagSpec
            {
                LongName = "--clear-state",
                ShortName = "-cs",
                TakesValue = true
            },
            new FlagSpec
            {
                LongName = "--full-combo",
                ShortName = "-fc",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--full-combo-plus",
                ShortName = "-fcp",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--all-perfect",
                ShortName = "-ap",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--all-perfect-plus",
                ShortName = "-app",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--not-played",
                ShortName = "-np",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--sync-state",
                ShortName = "-sy",
                TakesValue = true
            },
            new FlagSpec
            {
                LongName = "--sync",
                ShortName = "-sc",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--full-sync",
                ShortName = "-fs",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--full-sync-plus",
                ShortName = "-fsp",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--full-sync-dx",
                ShortName = "-fsd",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--full-sync-dx-plus",
                ShortName = "-fsdp",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--fdx",
                ShortName = "-fdx",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--fdx-plus",
                ShortName = "-fdxp",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--basic",
                ShortName = "-bas",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--advanced",
                ShortName = "-adv",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--expert",
                ShortName = "-exp",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--master",
                ShortName = "-mas",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--remaster",
                ShortName = "-rem",
                TakesValue = false
            },
            new FlagSpec
            {
                LongName = "--level",
                ShortName = "-l",
                TakesValue = true
            },
            new FlagSpec
            {
                LongName = "--dx-score",
                ShortName = "-dx",
                TakesValue = true
            },
            new FlagSpec
            {
                LongName = "--play-count",
                ShortName = "-pc",
                TakesValue = true
            }
        ];
    }

    protected override async Task Process(MessageEventBase context)
    {
        await SendHelpMessage(context);
    }

    protected override async Task ProcessWithArguments(CommandContext commandContext, MessageEventBase context)
    {
        if (MaiDataManager.Instance == null)
        {
            await SendUnknownError(context);
            return;
        }

        var songQuery = ExtractSongArgumentAndNormalizeValueFlags(commandContext);
        if (string.IsNullOrWhiteSpace(songQuery))
        {
            await SendHelpMessage(context);
            return;
        }

        var hasScore = commandContext.HasFlag("--score");
        uint parsedScore = 0;
        if (hasScore)
        {
            var rawScore = commandContext.GetFlag("--score");
            if (string.IsNullOrWhiteSpace(rawScore) || !TryParseScoreString(rawScore, out parsedScore))
            {
                await SendMessage(context, "不支持的达成率参数");
                return;
            }
        }

        if (!TryParseClearStateFlags(commandContext, out var hasClear, out var parsedClear) ||
            !TryParseSyncStateFlags(commandContext, out var hasSync, out var parsedSync) ||
            !TryParseOptionalUshortFlag(commandContext, "--dx-score", out var hasDxScore, out var parsedDxScore) ||
            !TryParseOptionalUshortFlag(commandContext, "--play-count", out var hasPlayCount, out var parsedPlayCount))
        {
            await SendArgumentError(context);
            return;
        }

        if (!TryParseDifficultyFlags(commandContext, out var hasExplicitLevel, out var explicitLevelIndex))
        {
            await SendMessage(context, "不支持的难度参数");
            return;
        }

        if (!hasScore && !hasClear && !hasSync && !hasDxScore && !hasPlayCount)
        {
            await SendHelpMessage(context);
            return;
        }

        if (!TryGetSongsByString(songQuery, out var songs) || songs == null)
        {
            await SendUnknownError(context);
            return;
        }

        if (songs.Length == 0)
        {
            await SendSongNotFoundError(context);
            return;
        }

        if (songs.Length != 1)
        {
            var flagSuffix = RebuildFlagsForHint(
                hasExplicitLevel ? explicitLevelIndex : null,
                hasScore ? parsedScore : null,
                hasClear ? parsedClear : null,
                hasSync ? parsedSync : null,
                hasDxScore ? parsedDxScore : null,
                hasPlayCount ? parsedPlayCount : null);

            await SendMessage(
                context,
                BuildSongListString(
                    songs,
                    $"{SpEnvironmentHandler.Environment.Sapphire.CommandPrefixes[0]} mai upsert SID{songs[0].SapphireId}{flagSuffix}",
                    "更新列表中第一首乐曲的成绩"));
            return;
        }

        var song = songs[0];
        var levelIndex = hasExplicitLevel
            ? explicitLevelIndex
            : song.SongType == MaiSongType.Utage
                ? -1
                : 3;

        if (levelIndex < 0 || levelIndex >= song.Charts.Count)
        {
            await SendMessage(context, "不支持的难度参数");
            return;
        }

        if (hasDxScore)
        {
            var maxDxScore = MaiImageGeneratorFunctions.GetMaxDxScore(song.Charts[levelIndex]);
            if (maxDxScore > 0 && parsedDxScore > maxDxScore)
            {
                await SendArgumentError(context);
                return;
            }
        }

        var userId = GetUserId(context);
        if (userId == null)
        {
            await SendUserIdNullError(context);
            return;
        }

        var (succeeded, updatedRecord) = await MaiDataManager.Instance.UpsertUserPlayRecordAsync(
            userId,
            song.SapphireId,
            levelIndex,
            current =>
            {
                if (hasClear && parsedClear == ClearState.NotPlayed)
                    return (true, new MaiPlayRecord
                    {
                        Score = 0,
                        ClearState = ClearState.NotPlayed,
                        SyncState = SyncState.Empty,
                        PlayCount = 0,
                        DxScore = 0
                    });

                var isNewPlay = current.ClearState == ClearState.NotPlayed;

                var nextRecord = new MaiPlayRecord
                {
                    Score = hasScore
                        ? parsedScore
                        : isNewPlay
                            ? 0u
                            : current.Score,
                    ClearState = hasClear
                        ? parsedClear
                        : isNewPlay
                            ? ClearState.Empty
                            : current.ClearState,
                    SyncState = hasSync
                        ? parsedSync
                        : isNewPlay
                            ? SyncState.Empty
                            : current.SyncState,
                    DxScore = hasDxScore
                        ? parsedDxScore
                        : isNewPlay
                            ? (ushort)0
                            : current.DxScore,
                    PlayCount = hasPlayCount
                        ? parsedPlayCount
                        : isNewPlay
                            ? (ushort)0
                            : current.PlayCount
                };

                return (true, nextRecord);
            });

        if (!succeeded)
        {
            await SendUnknownError(context);
            return;
        }

        await SendMessage(context, BuildSuccessMessage(song, levelIndex, updatedRecord));
    }

    private static string? ExtractSongArgumentAndNormalizeValueFlags(CommandContext commandContext)
    {
        var trailingParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(commandContext.Argument))
            trailingParts.Add(commandContext.Argument);

        foreach (var flagName in SingleTokenValueFlags)
        {
            if (!commandContext.Flags.TryGetValue(flagName, out var rawVal) || string.IsNullOrWhiteSpace(rawVal))
                continue;

            var trimmed = rawVal.Trim();
            var splitIndex = -1;
            for (var i = 0; i < trimmed.Length; i++)
                if (char.IsWhiteSpace(trimmed[i]))
                {
                    splitIndex = i;
                    break;
                }

            if (splitIndex <= 0)
            {
                commandContext.Flags[flagName] = trimmed;
                continue;
            }

            commandContext.Flags[flagName] = trimmed[..splitIndex];
            var rest = trimmed[(splitIndex + 1)..].Trim();
            if (!string.IsNullOrEmpty(rest))
                trailingParts.Add(rest);
        }

        return trailingParts.Count > 0 ? string.Join(" ", trailingParts) : null;
    }

    public static bool TryParseScoreString(string raw, out uint score)
    {
        score = 0;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var span = raw.AsSpan().Trim();
        if (span.Length == 0)
            return false;

        // Format 1: 0.0000% (with trailing % or ％)
        if (span[^1] is '%' or '％')
        {
            var numSpan = span[..^1].Trim();
            if (!decimal.TryParse(numSpan, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var pct) ||
                pct is < 0m or > 101m)
                return false;

            score = (uint)Math.Round(pct * 10000m, MidpointRounding.AwayFromZero);
            return true;
        }

        // Format 2: 0.0000 (decimal without %)
        if (span.Contains('.'))
        {
            if (!decimal.TryParse(span, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var dec) ||
                dec is < 0m or > 101m)
                return false;

            score = (uint)Math.Round(dec * 10000m, MidpointRounding.AwayFromZero);
            return true;
        }

        // Format 3: 0 (integer: raw x10000 achievement 0..1010000, or whole percentage 0..101)
        if (!uint.TryParse(span, NumberStyles.None, CultureInfo.InvariantCulture, out var intVal))
            return false;

        if (intVal > 1010000)
            return false;

        if (intVal <= 101 && !(span.Length >= 5 && span[0] == '0'))
        {
            score = intVal * 10000;
            return true;
        }

        score = intVal;
        return true;
    }

    private static bool TryParseClearStateFlags(
        CommandContext commandContext,
        out bool hasClear,
        out ClearState clearState)
    {
        hasClear = false;
        var resolvedClear = ClearState.Empty;
        var matchedCount = 0;

        void Match(ClearState state)
        {
            resolvedClear = state;
            matchedCount++;
        }

        if (commandContext.HasFlag("--full-combo")) Match(ClearState.FullCombo);
        if (commandContext.HasFlag("--full-combo-plus")) Match(ClearState.FullComboPlus);
        if (commandContext.HasFlag("--all-perfect")) Match(ClearState.AllPerfect);
        if (commandContext.HasFlag("--all-perfect-plus")) Match(ClearState.AllPerfectPlus);
        if (commandContext.HasFlag("--not-played")) Match(ClearState.NotPlayed);

        foreach (var flagName in new[] { "--clear", "--clear-state" })
        {
            if (!commandContext.HasFlag(flagName))
                continue;

            var val = commandContext.GetFlag(flagName);
            if (!TryParseClearStateValue(val, out var parsed))
            {
                clearState = ClearState.Empty;
                return false;
            }

            Match(parsed);
        }

        clearState = resolvedClear;
        if (matchedCount > 1)
            return false;

        hasClear = matchedCount == 1;
        return true;
    }

    private static bool TryParseClearStateValue(string? raw, out ClearState state)
    {
        state = ClearState.Empty;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        switch (raw.Trim().ToLowerInvariant())
        {
            case "app" or "ap+" or "allperfectplus" or "all-perfect-plus":
                state = ClearState.AllPerfectPlus;
                return true;
            case "ap" or "allperfect" or "all-perfect":
                state = ClearState.AllPerfect;
                return true;
            case "fcp" or "fc+" or "fullcomboplus" or "full-combo-plus":
                state = ClearState.FullComboPlus;
                return true;
            case "fc" or "fullcombo" or "full-combo":
                state = ClearState.FullCombo;
                return true;
            case "empty" or "none" or "clear" or "-":
                state = ClearState.Empty;
                return true;
            case "notplayed" or "not-played" or "not_played" or "np" or "unplayed" or "reset":
                state = ClearState.NotPlayed;
                return true;
            default:
                return false;
        }
    }

    private static bool TryParseSyncStateFlags(
        CommandContext commandContext,
        out bool hasSync,
        out SyncState syncState)
    {
        hasSync = false;
        var resolvedSync = SyncState.Empty;
        var matchedCount = 0;

        void Match(SyncState state)
        {
            resolvedSync = state;
            matchedCount++;
        }

        if (commandContext.HasFlag("--sync")) Match(SyncState.Sync);
        if (commandContext.HasFlag("--full-sync")) Match(SyncState.FullSync);
        if (commandContext.HasFlag("--full-sync-plus")) Match(SyncState.FullSyncPlus);
        if (commandContext.HasFlag("--full-sync-dx") || commandContext.HasFlag("--fdx"))
        {
            if (commandContext.HasFlag("--full-sync-dx") && commandContext.HasFlag("--fdx"))
            {
                syncState = SyncState.Empty;
                return false;
            }

            Match(SyncState.FullSyncDx);
        }

        if (commandContext.HasFlag("--full-sync-dx-plus") || commandContext.HasFlag("--fdx-plus"))
        {
            if (commandContext.HasFlag("--full-sync-dx-plus") && commandContext.HasFlag("--fdx-plus"))
            {
                syncState = SyncState.Empty;
                return false;
            }

            Match(SyncState.FullSyncDxPlus);
        }

        if (commandContext.HasFlag("--sync-state"))
        {
            var val = commandContext.GetFlag("--sync-state");
            if (!TryParseSyncStateValue(val, out var parsed))
            {
                syncState = SyncState.Empty;
                return false;
            }

            Match(parsed);
        }

        syncState = resolvedSync;
        if (matchedCount > 1)
            return false;

        hasSync = matchedCount == 1;
        return true;
    }

    private static bool TryParseSyncStateValue(string? raw, out SyncState state)
    {
        state = SyncState.Empty;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        switch (raw.Trim().ToLowerInvariant())
        {
            case "fsdp" or "fsd+" or "fdxp" or "fdx+" or "fullsyncdxplus" or "full-sync-dx-plus":
                state = SyncState.FullSyncDxPlus;
                return true;
            case "fsd" or "fdx" or "fullsyncdx" or "full-sync-dx":
                state = SyncState.FullSyncDx;
                return true;
            case "fsp" or "fs+" or "fullsyncplus" or "full-sync-plus":
                state = SyncState.FullSyncPlus;
                return true;
            case "fs" or "fullsync" or "full-sync":
                state = SyncState.FullSync;
                return true;
            case "sync":
                state = SyncState.Sync;
                return true;
            case "empty" or "none" or "-":
                state = SyncState.Empty;
                return true;
            default:
                return false;
        }
    }

    private static bool TryParseDifficultyFlags(
        CommandContext commandContext,
        out bool hasExplicitLevel,
        out int levelIndex)
    {
        hasExplicitLevel = false;
        var resolvedLevel = 3;
        var matchedCount = 0;

        void Match(int idx)
        {
            resolvedLevel = idx;
            matchedCount++;
        }

        if (commandContext.HasFlag("--basic")) Match(0);
        if (commandContext.HasFlag("--advanced")) Match(1);
        if (commandContext.HasFlag("--expert")) Match(2);
        if (commandContext.HasFlag("--master")) Match(3);
        if (commandContext.HasFlag("--remaster")) Match(4);

        if (commandContext.HasFlag("--level"))
        {
            var raw = commandContext.GetFlag("--level")?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(raw))
            {
                levelIndex = 3;
                return false;
            }

            int? parsed = raw switch
            {
                "0" or "bas" or "basic" => 0,
                "1" or "adv" or "advanced" => 1,
                "2" or "exp" or "expert" => 2,
                "3" or "mas" or "master" => 3,
                "4" or "rem" or "re" or "remaster" or "re:master" => 4,
                _ => null
            };

            if (parsed == null)
            {
                levelIndex = 3;
                return false;
            }

            Match(parsed.Value);
        }

        levelIndex = resolvedLevel;
        if (matchedCount > 1)
            return false;

        hasExplicitLevel = matchedCount == 1;
        return true;
    }

    private static bool TryParseOptionalUshortFlag(
        CommandContext commandContext,
        string flagName,
        out bool hasValue,
        out ushort parsedValue)
    {
        hasValue = commandContext.HasFlag(flagName);
        parsedValue = 0;

        if (!hasValue)
            return true;

        var raw = commandContext.GetFlag(flagName);
        return !string.IsNullOrWhiteSpace(raw) &&
               ushort.TryParse(raw.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out parsedValue);
    }

    private static string RebuildFlagsForHint(
        int? levelIndex,
        uint? score,
        ClearState? clearState,
        SyncState? syncState,
        ushort? dxScore,
        ushort? playCount)
    {
        var sb = new StringBuilder();

        if (levelIndex.HasValue)
            sb.Append(levelIndex.Value switch
            {
                0 => " -bas",
                1 => " -adv",
                2 => " -exp",
                3 => " -mas",
                4 => " -rem",
                _ => ""
            });

        if (clearState == ClearState.NotPlayed)
        {
            sb.Append(" -c notplayed");
            return sb.ToString();
        }

        if (score.HasValue)
            sb.Append($" -s {MaiImageGeneratorFunctions.GetAchievementText(score.Value)}");

        if (clearState.HasValue)
            sb.Append(clearState.Value switch
            {
                ClearState.FullCombo => " -fc",
                ClearState.FullComboPlus => " -fcp",
                ClearState.AllPerfect => " -ap",
                ClearState.AllPerfectPlus => " -app",
                ClearState.Empty => " -c none",
                _ => ""
            });

        if (syncState.HasValue)
            sb.Append(syncState.Value switch
            {
                SyncState.Sync => " -sc",
                SyncState.FullSync => " -fs",
                SyncState.FullSyncPlus => " -fsp",
                SyncState.FullSyncDx => " -fdx",
                SyncState.FullSyncDxPlus => " -fdxp",
                SyncState.Empty => " -sy none",
                _ => ""
            });

        if (dxScore.HasValue)
            sb.Append($" -dx {dxScore.Value}");

        if (playCount.HasValue)
            sb.Append($" -pc {playCount.Value}");

        return sb.ToString();
    }

    private static string BuildSuccessMessage(MaiSongDto song, int levelIndex, MaiPlayRecord record)
    {
        var difficultyName = song.SongType == MaiSongType.Utage
            ? "Utage"
            : levelIndex switch
            {
                0 => "Basic",
                1 => "Advanced",
                2 => "Expert",
                3 => "Master",
                4 => "Re:MASTER",
                _ => "Unknown"
            };

        if (record.ClearState == ClearState.NotPlayed)
            return $"已清空 {NormalizeSongNameString(song)} ({difficultyName}) 的游玩记录";

        var sb = new StringBuilder();
        sb.Append($"已更新 {NormalizeSongNameString(song)} ({difficultyName}) 的成绩：");
        sb.Append(MaiImageGeneratorFunctions.GetAchievementText(record.Score));

        if (song.SongType != MaiSongType.Utage) sb.Append($" ({MaiImageGeneratorFunctions.GetRateText(record.Score)})");

        var clearText = record.ClearState switch
        {
            ClearState.AllPerfectPlus => "AP+",
            ClearState.AllPerfect => "AP",
            ClearState.FullComboPlus => "FC+",
            ClearState.FullCombo => "FC",
            _ => null
        };
        if (clearText != null)
            sb.Append($" · {clearText}");

        var syncText = record.SyncState switch
        {
            SyncState.FullSyncDxPlus => "FDX+",
            SyncState.FullSyncDx => "FDX",
            SyncState.FullSyncPlus => "FS+",
            SyncState.FullSync => "FS",
            SyncState.Sync => "SYNC",
            _ => null
        };
        if (syncText != null)
            sb.Append($" · {syncText}");

        return sb.ToString();
    }
}