using Luolan.QQBot.Events;
using Luolan.QQBot.Models;
using Microsoft.EntityFrameworkCore;
using Sapphire.Commands;
using Sapphire.Data.GroupMember.Database;
using Sapphire.Data.GroupMember.Dtos;
using Sapphire.Environments;
using Sapphire.Utils;
using Serilog;

namespace Sapphire.Data.GroupMember;

public class GroupMemberDataManager
{
    private static readonly TimeSpan FailedApiLookupCooldown = TimeSpan.FromMinutes(10);

    private readonly Lock _cacheLock = new();
    private readonly Dictionary<(string GroupOpenId, string MemberOpenId), DateTime> _failedMemberApiLookups = [];
    private readonly Dictionary<(string GroupOpenId, string UserOpenId), GroupMemberDto> _groupMembers = [];
    private readonly Lock _indexLock = new();
    private readonly SemaphoreSlim _marriageWriteSemaphore = new(1, 1);

    private readonly Dictionary<string, Dictionary<string, (string PartnerId, DateTime MarriedAt)>> _pairings =
        new(StringComparer.Ordinal);

    private readonly Dictionary<string, UserDto> _users = new(StringComparer.Ordinal);

    public GroupMemberDataManager()
    {
        using var context = new GroupMemberDataContext();

        context.Database.Migrate();

        AliasList = context.GroupMemberAliases.AsNoTracking().ToList();

        var users = context.Users.AsNoTracking().ToList();
        foreach (var user in users)
            _users[user.UserOpenId] = user;

        var members = context.GroupMembers.AsNoTracking().ToList();
        foreach (var member in members)
        {
            _groupMembers[(member.GroupOpenId, member.UserOpenId)] = member;

            if (!member.IsInGroup)
                continue;

            if (!UserPool.TryGetValue(member.GroupOpenId, out var pool))
            {
                pool = new HashSet<string>(StringComparer.Ordinal);
                UserPool[member.GroupOpenId] = pool;
            }

            pool.Add(member.UserOpenId);
        }

        InitializePairingsOnStartup(context);

        BakeIndexingData();

        Program.Timer.DayChanged += OnDayChanged;
    }

    public static GroupMemberDataManager? Instance { get; private set; }

    public Dictionary<string, (string groupId, string userId)[]> AliasToUserIds { get; } = [];
    public Dictionary<(string groupId, string userId), string[]> AliasSearchKeys { get; } = [];
    public Dictionary<int, GroupMemberAliasDto> AliasIdToAlias { get; } = [];
    public (string groupId, string userId)[] AliasedUserIds { get; private set; } = [];
    public Dictionary<(string groupId, string userId), GroupMemberAliasDto[]> UserIdToAliases { get; } = [];

    public List<GroupMemberAliasDto> AliasList { get; }

    public Dictionary<string, HashSet<string>> UserPool { get; } = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, UserDto> Users => _users;
    public IReadOnlyDictionary<(string GroupOpenId, string UserOpenId), GroupMemberDto> GroupMembers => _groupMembers;

    private void InitializePairingsOnStartup(GroupMemberDataContext context)
    {
        var dayStart = GetCurrentDayStart();

        context.GroupMemberMarriages.Where(x => x.MarriedAt < dayStart).ExecuteDelete();

        var activeMarriages = context.GroupMemberMarriages.AsNoTracking()
            .Where(x => x.MarriedAt >= dayStart)
            .OrderBy(x => x.MarriageId)
            .ToList();

        var validPairedKeys = new HashSet<(string GroupId, string UserId)>();
        var invalidMarriageIds = new List<int>();

        foreach (var marriage in activeMarriages)
        {
            if (marriage.UserId == marriage.PartnerId ||
                !_groupMembers.TryGetValue((marriage.GroupId, marriage.UserId), out var userMember) ||
                !_groupMembers.TryGetValue((marriage.GroupId, marriage.PartnerId), out var partnerMember) ||
                !userMember.IsInGroup ||
                !partnerMember.IsInGroup ||
                validPairedKeys.Contains((marriage.GroupId, marriage.UserId)) ||
                validPairedKeys.Contains((marriage.GroupId, marriage.PartnerId)))
            {
                invalidMarriageIds.Add(marriage.MarriageId);
                continue;
            }

            if (!_pairings.TryGetValue(marriage.GroupId, out var groupPairs))
            {
                groupPairs = new Dictionary<string, (string PartnerId, DateTime MarriedAt)>(StringComparer.Ordinal);
                _pairings[marriage.GroupId] = groupPairs;
            }

            groupPairs[marriage.UserId] = (marriage.PartnerId, marriage.MarriedAt);
            groupPairs[marriage.PartnerId] = (marriage.UserId, marriage.MarriedAt);

            validPairedKeys.Add((marriage.GroupId, marriage.UserId));
            validPairedKeys.Add((marriage.GroupId, marriage.PartnerId));
        }

        if (invalidMarriageIds.Count > 0)
            context.GroupMemberMarriages.Where(x => invalidMarriageIds.Contains(x.MarriageId)).ExecuteDelete();

        var needsDbPairedSync = false;
        foreach (var (key, member) in _groupMembers)
        {
            var shouldBePaired = validPairedKeys.Contains(key);
            if (member.IsPaired != shouldBePaired)
            {
                member.IsPaired = shouldBePaired;
                needsDbPairedSync = true;
            }
        }

        if (needsDbPairedSync)
        {
            context.GroupMembers.Where(x => x.IsPaired)
                .ExecuteUpdate(s => s.SetProperty(m => m.IsPaired, false));

            foreach (var (groupId, userId) in validPairedKeys)
                context.GroupMembers
                    .Where(x => x.GroupOpenId == groupId && x.UserOpenId == userId)
                    .ExecuteUpdate(s => s.SetProperty(m => m.IsPaired, true));
        }
    }

    private void OnDayChanged()
    {
        _ = ResetAllPairingsAsync();
    }

    public async Task ResetAllPairingsAsync()
    {
        await _marriageWriteSemaphore.WaitAsync();
        try
        {
            lock (_cacheLock)
            {
                foreach (var member in _groupMembers.Values)
                    member.IsPaired = false;

                _pairings.Clear();
            }

            await using var context = new GroupMemberDataContext();
            await context.GroupMembers
                .Where(x => x.IsPaired)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.IsPaired, false));

            await context.GroupMemberMarriages.ExecuteDeleteAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to reset daily marriage pairings at UtcDayTickTime");
        }
        finally
        {
            _marriageWriteSemaphore.Release();
        }
    }

    private static DateTime GetCurrentDayStart()
    {
        var now = DateTime.UtcNow;
        var dayStart = now.Date.Add(SpEnvironmentHandler.Environment.Sapphire.UtcDayTickTime.ToTimeSpan());
        return now < dayStart ? dayStart.AddDays(-1) : dayStart;
    }

    public async Task RememberFromMessageAsync(MessageEventBase context)
    {
        var author = context.Message.Author;
        if (author?.Bot == true)
            return;

        var groupOpenId = CommandBase.IsGroupMessage(context) ? context.Message.GroupOpenId : null;

        var userOpenId = ResolveUserOpenId(author);
        if (string.IsNullOrWhiteSpace(userOpenId) || Program.BotSessionHandler.IsBotUser(userOpenId))
            return;

        var avatarOpenId = FirstNonEmpty(author?.UserOpenId, author?.MemberOpenId, author?.Id, userOpenId);
        var avatarUrl = FirstNonEmpty(author?.Avatar, BuildDefaultAvatarUrl(avatarOpenId));
        var userName = author?.Username;

        var nickname = (context.RawData?.TryGetProperty("author", out var authorElement) ?? false) &&
                       authorElement.TryGetProperty("member_nickname", out var prop)
            ? prop.GetString()
            : context.Message.Member?.Nick;

        await CacheAndPersistUserAsync(userOpenId, userName, avatarUrl, nickname);

        if (!string.IsNullOrWhiteSpace(groupOpenId))
        {
            var groupMemberOpenId = FirstNonEmpty(author?.MemberOpenId, author?.Id, userOpenId);
            var groupNickname = FirstNonEmpty(nickname, userName);
            await CacheAndPersistGroupMemberAsync(
                groupOpenId, userOpenId, groupMemberOpenId, groupNickname, true);
        }
    }

    public async Task CacheAndPersistUserAsync(
        string userOpenId,
        string? userName,
        string? avatarUrl,
        string? fallbackUserName = null)
    {
        if (string.IsNullOrWhiteSpace(userOpenId))
            return;

        string resolvedName;
        string resolvedAvatar;
        var shouldPersist = false;

        lock (_cacheLock)
        {
            _users.TryGetValue(userOpenId, out var existing);

            resolvedName = !string.IsNullOrWhiteSpace(userName)
                ? Truncate(userName, 256)
                : !string.IsNullOrWhiteSpace(existing?.UserName)
                    ? existing.UserName
                    : !string.IsNullOrWhiteSpace(fallbackUserName)
                        ? Truncate(fallbackUserName, 256)
                        : string.Empty;

            resolvedAvatar = !string.IsNullOrWhiteSpace(avatarUrl)
                ? Truncate(avatarUrl, 512)
                : existing?.UserAvatar ?? string.Empty;

            if (existing == null)
            {
                _users[userOpenId] = new UserDto
                {
                    UserOpenId = Truncate(userOpenId, 256),
                    UserName = resolvedName,
                    UserAvatar = resolvedAvatar
                };
                shouldPersist = true;
            }
            else if (existing.UserName != resolvedName || existing.UserAvatar != resolvedAvatar)
            {
                existing.UserName = resolvedName;
                existing.UserAvatar = resolvedAvatar;
                shouldPersist = true;
            }
        }

        if (!shouldPersist)
            return;

        try
        {
            await using var context = new GroupMemberDataContext();
            var dbUser = await context.Users.FirstOrDefaultAsync(x => x.UserOpenId == userOpenId);
            if (dbUser == null)
            {
                await context.Users.AddAsync(new UserDto
                {
                    UserOpenId = Truncate(userOpenId, 256),
                    UserName = resolvedName,
                    UserAvatar = resolvedAvatar
                });
            }
            else
            {
                dbUser.UserName = resolvedName;
                dbUser.UserAvatar = resolvedAvatar;
            }

            await context.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to persist cached user {UserOpenId}", userOpenId);
        }
    }

    public async Task CacheAndPersistGroupMemberAsync(
        string groupOpenId,
        string userOpenId,
        string? groupMemberOpenId = null,
        string? groupNickname = null,
        bool markInGroup = false)
    {
        if (string.IsNullOrWhiteSpace(groupOpenId) || string.IsNullOrWhiteSpace(userOpenId))
            return;

        string resolvedMemberOpenId;
        string resolvedNickname;
        bool resolvedInGroup;
        var shouldPersist = false;

        lock (_cacheLock)
        {
            _groupMembers.TryGetValue((groupOpenId, userOpenId), out var existing);

            resolvedMemberOpenId = !string.IsNullOrWhiteSpace(groupMemberOpenId)
                ? Truncate(groupMemberOpenId, 256)
                : !string.IsNullOrWhiteSpace(existing?.GroupMemberOpenId)
                    ? existing.GroupMemberOpenId
                    : Truncate(userOpenId, 256);

            resolvedNickname = !string.IsNullOrWhiteSpace(groupNickname)
                ? Truncate(groupNickname, 256)
                : existing?.GroupNickname ?? string.Empty;

            resolvedInGroup = markInGroup || (existing?.IsInGroup ?? true);

            if (resolvedInGroup)
            {
                if (!UserPool.TryGetValue(groupOpenId, out var pool))
                {
                    pool = new HashSet<string>(StringComparer.Ordinal);
                    UserPool[groupOpenId] = pool;
                }

                pool.Add(userOpenId);
            }

            if (existing == null)
            {
                _groupMembers[(groupOpenId, userOpenId)] = new GroupMemberDto
                {
                    GroupOpenId = Truncate(groupOpenId, 256),
                    UserOpenId = Truncate(userOpenId, 256),
                    GroupMemberOpenId = resolvedMemberOpenId,
                    GroupNickname = resolvedNickname,
                    IsInGroup = resolvedInGroup,
                    IsPaired = false
                };
                shouldPersist = true;
            }
            else if (existing.GroupMemberOpenId != resolvedMemberOpenId ||
                     existing.GroupNickname != resolvedNickname ||
                     existing.IsInGroup != resolvedInGroup)
            {
                existing.GroupMemberOpenId = resolvedMemberOpenId;
                existing.GroupNickname = resolvedNickname;
                existing.IsInGroup = resolvedInGroup;
                shouldPersist = true;
            }
        }

        if (!shouldPersist)
            return;

        try
        {
            await using var context = new GroupMemberDataContext();
            var dbMember = await context.GroupMembers
                .FirstOrDefaultAsync(x => x.GroupOpenId == groupOpenId && x.UserOpenId == userOpenId);

            if (dbMember == null)
            {
                await context.GroupMembers.AddAsync(new GroupMemberDto
                {
                    GroupOpenId = Truncate(groupOpenId, 256),
                    UserOpenId = Truncate(userOpenId, 256),
                    GroupMemberOpenId = resolvedMemberOpenId,
                    GroupNickname = resolvedNickname,
                    IsInGroup = resolvedInGroup,
                    IsPaired = false
                });
            }
            else
            {
                dbMember.GroupMemberOpenId = resolvedMemberOpenId;
                dbMember.GroupNickname = resolvedNickname;
                dbMember.IsInGroup = resolvedInGroup;
            }

            await context.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to persist cached group member {UserOpenId} in {GroupOpenId}",
                userOpenId, groupOpenId);
        }
    }

    public async Task MarkMemberLeftGroupAsync(string groupOpenId, string userOpenId)
    {
        if (string.IsNullOrWhiteSpace(groupOpenId) || string.IsNullOrWhiteSpace(userOpenId))
            return;

        await _marriageWriteSemaphore.WaitAsync();
        try
        {
            string? unpairedPartnerId = null;
            var changed = false;

            lock (_cacheLock)
            {
                if (UserPool.TryGetValue(groupOpenId, out var pool) && pool.Remove(userOpenId))
                    changed = true;

                if (_groupMembers.TryGetValue((groupOpenId, userOpenId), out var member))
                    if (member.IsInGroup || member.IsPaired)
                    {
                        member.IsInGroup = false;
                        member.IsPaired = false;
                        changed = true;
                    }

                if (_pairings.TryGetValue(groupOpenId, out var groupPairs) &&
                    groupPairs.TryGetValue(userOpenId, out var pairing))
                {
                    unpairedPartnerId = pairing.PartnerId;
                    groupPairs.Remove(userOpenId);
                    groupPairs.Remove(unpairedPartnerId);
                    if (groupPairs.Count == 0)
                        _pairings.Remove(groupOpenId);

                    if (_groupMembers.TryGetValue((groupOpenId, unpairedPartnerId), out var partnerMember))
                        partnerMember.IsPaired = false;

                    changed = true;
                }
            }

            if (!changed)
                return;

            await using var context = new GroupMemberDataContext();

            await context.GroupMembers
                .Where(x => x.GroupOpenId == groupOpenId && x.UserOpenId == userOpenId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(m => m.IsInGroup, false)
                    .SetProperty(m => m.IsPaired, false));

            if (!string.IsNullOrEmpty(unpairedPartnerId))
                await context.GroupMembers
                    .Where(x => x.GroupOpenId == groupOpenId && x.UserOpenId == unpairedPartnerId)
                    .ExecuteUpdateAsync(s => s.SetProperty(m => m.IsPaired, false));

            await context.GroupMemberMarriages
                .Where(x => x.GroupId == groupOpenId && (x.UserId == userOpenId || x.PartnerId == userOpenId))
                .ExecuteDeleteAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to persist left-group status for {UserOpenId} in {GroupOpenId}",
                userOpenId, groupOpenId);
        }
        finally
        {
            _marriageWriteSemaphore.Release();
        }
    }

    public async Task<string?> TryGetActivePartnerAsync(string groupOpenId, string userOpenId)
    {
        var dayStart = GetCurrentDayStart();
        var needsReset = false;
        string? partnerId = null;

        lock (_cacheLock)
        {
            if (_pairings.TryGetValue(groupOpenId, out var groupPairs) &&
                groupPairs.TryGetValue(userOpenId, out var pairing))
            {
                if (pairing.MarriedAt < dayStart)
                    needsReset = true;
                else
                    partnerId = pairing.PartnerId;
            }
        }

        if (needsReset)
        {
            await ResetAllPairingsAsync();
            return null;
        }

        return partnerId;
    }

    public async Task<(bool Succeeded, string? PartnerOpenId)> TryCreatePairingAsync(
        string groupOpenId,
        string userOpenId,
        string candidateOpenId)
    {
        if (string.IsNullOrWhiteSpace(groupOpenId) ||
            string.IsNullOrWhiteSpace(userOpenId) ||
            string.IsNullOrWhiteSpace(candidateOpenId) ||
            userOpenId == candidateOpenId)
            return (false, null);

        await _marriageWriteSemaphore.WaitAsync();
        try
        {
            var marriedAt = DateTime.UtcNow;

            lock (_cacheLock)
            {
                // If caller was concurrently paired by another member while verifying, return that active partner!
                if (_pairings.TryGetValue(groupOpenId, out var existingGroupPairs) &&
                    existingGroupPairs.TryGetValue(userOpenId, out var existingPair))
                    return (true, existingPair.PartnerId);

                if (!_groupMembers.TryGetValue((groupOpenId, userOpenId), out var userMember) ||
                    !_groupMembers.TryGetValue((groupOpenId, candidateOpenId), out var candidateMember) ||
                    !userMember.IsInGroup ||
                    !candidateMember.IsInGroup ||
                    userMember.IsPaired ||
                    candidateMember.IsPaired)
                    return (false, null);

                userMember.IsPaired = true;
                candidateMember.IsPaired = true;

                if (!_pairings.TryGetValue(groupOpenId, out var groupPairs))
                {
                    groupPairs = new Dictionary<string, (string PartnerId, DateTime MarriedAt)>(StringComparer.Ordinal);
                    _pairings[groupOpenId] = groupPairs;
                }

                groupPairs[userOpenId] = (candidateOpenId, marriedAt);
                groupPairs[candidateOpenId] = (userOpenId, marriedAt);
            }

            await using var context = new GroupMemberDataContext();

            await context.GroupMembers
                .Where(x => x.GroupOpenId == groupOpenId &&
                            (x.UserOpenId == userOpenId || x.UserOpenId == candidateOpenId))
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.IsPaired, true));

            await context.GroupMemberMarriages.AddAsync(new GroupMemberMarriageDto
            {
                GroupId = Truncate(groupOpenId, 256),
                UserId = Truncate(userOpenId, 256),
                PartnerId = Truncate(candidateOpenId, 256),
                MarriedAt = marriedAt
            });

            await context.SaveChangesAsync();

            return (true, candidateOpenId);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to persist marriage pairing in {GroupOpenId} between {UserA} and {UserB}",
                groupOpenId, userOpenId, candidateOpenId);
            return (false, null);
        }
        finally
        {
            _marriageWriteSemaphore.Release();
        }
    }

    public string[] GetInGroupCandidateIds(string groupOpenId, string excludeUserOpenId, bool unpairedOnly)
    {
        lock (_cacheLock)
        {
            var list = new List<string>();
            foreach (var member in _groupMembers.Values)
            {
                if (member.GroupOpenId != groupOpenId ||
                    !member.IsInGroup ||
                    member.UserOpenId == excludeUserOpenId ||
                    Program.BotSessionHandler.IsBotUser(member.UserOpenId))
                    continue;

                if (unpairedOnly && member.IsPaired)
                    continue;

                list.Add(member.UserOpenId);
            }

            return list.ToArray();
        }
    }

    public bool IsMemberMarkedInGroup(string groupOpenId, string userOpenId)
    {
        lock (_cacheLock)
        {
            return _groupMembers.TryGetValue((groupOpenId, userOpenId), out var member) && member.IsInGroup;
        }
    }

    public bool IsMemberKnownLeftGroup(string groupOpenId, string userOpenId)
    {
        lock (_cacheLock)
        {
            return _groupMembers.TryGetValue((groupOpenId, userOpenId), out var member) && !member.IsInGroup;
        }
    }

    public string? GetGroupMemberOpenId(string groupOpenId, string userOpenId)
    {
        lock (_cacheLock)
        {
            if (_groupMembers.TryGetValue((groupOpenId, userOpenId), out var member) &&
                !string.IsNullOrWhiteSpace(member.GroupMemberOpenId))
                return member.GroupMemberOpenId;

            return null;
        }
    }

    public List<string> MatchExactNamesInGroup(string groupOpenId, string searchKey, bool excludeLeftMembers)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(groupOpenId) || string.IsNullOrWhiteSpace(searchKey))
            return result;

        lock (_cacheLock)
        {
            foreach (var member in _groupMembers.Values)
            {
                if (member.GroupOpenId != groupOpenId)
                    continue;

                if (excludeLeftMembers && !member.IsInGroup)
                    continue;

                if (!string.IsNullOrWhiteSpace(member.GroupNickname) &&
                    string.Equals(member.GroupNickname, searchKey, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(member.UserOpenId);
                    continue;
                }

                if (_users.TryGetValue(member.UserOpenId, out var user) &&
                    !string.IsNullOrWhiteSpace(user.UserName) &&
                    string.Equals(user.UserName, searchKey, StringComparison.OrdinalIgnoreCase))
                    result.Add(member.UserOpenId);
            }
        }

        return result;
    }

    public bool MatchesBlurredNameInGroup(
        string groupOpenId,
        string userOpenId,
        string rawLowerKey,
        string normalizedLowerKey,
        bool excludeLeftMembers)
    {
        lock (_cacheLock)
        {
            if (!_groupMembers.TryGetValue((groupOpenId, userOpenId), out var member))
                return false;

            if (excludeLeftMembers && !member.IsInGroup)
                return false;

            if (MatchesNameField(member.GroupNickname, rawLowerKey, normalizedLowerKey))
                return true;

            if (_users.TryGetValue(userOpenId, out var user) &&
                MatchesNameField(user.UserName, rawLowerKey, normalizedLowerKey))
                return true;

            return false;
        }
    }

    private static bool MatchesNameField(string? candidate, string rawLowerKey, string normalizedLowerKey)
    {
        if (string.IsNullOrWhiteSpace(candidate))
            return false;

        if (candidate.Contains(rawLowerKey, StringComparison.OrdinalIgnoreCase))
            return true;

        if (normalizedLowerKey.Length > 0)
        {
            var normalizedCandidate = SearchHelper.NormalizeCjkString(candidate);
            if (normalizedCandidate.Contains(normalizedLowerKey, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public async Task<string?> GetNicknameAsync(string userOpenId, string groupOpenId, bool forceGroupNickname = false)
    {
        if (string.IsNullOrWhiteSpace(userOpenId))
            return null;

        if (!string.IsNullOrWhiteSpace(groupOpenId))
        {
            string memberOpenId;
            lock (_cacheLock)
            {
                if (_groupMembers.TryGetValue((groupOpenId, userOpenId), out var cachedMember))
                {
                    if (!string.IsNullOrWhiteSpace(cachedMember.GroupNickname))
                        return cachedMember.GroupNickname;

                    memberOpenId = !string.IsNullOrWhiteSpace(cachedMember.GroupMemberOpenId)
                        ? cachedMember.GroupMemberOpenId
                        : userOpenId;
                }
                else
                {
                    memberOpenId = userOpenId;
                }
            }

            var apiName = await TryFetchAndCacheGroupMemberNameAsync(groupOpenId, userOpenId, memberOpenId);
            if (!string.IsNullOrWhiteSpace(apiName))
                return apiName;
        }

        return forceGroupNickname ? null : await GetNicknameAsync(userOpenId);
    }

    public async Task<string?> GetNicknameAsync(string userOpenId)
    {
        if (string.IsNullOrWhiteSpace(userOpenId))
            return null;

        string? fallbackGroupNickname = null;
        (string GroupOpenId, string MemberOpenId)? candidateGroupLookup = null;

        lock (_cacheLock)
        {
            if (_users.TryGetValue(userOpenId, out var cachedUser) &&
                !string.IsNullOrWhiteSpace(cachedUser.UserName))
                return cachedUser.UserName;

            foreach (var member in _groupMembers.Values)
            {
                if (member.UserOpenId != userOpenId)
                    continue;

                if (!string.IsNullOrWhiteSpace(member.GroupNickname))
                {
                    fallbackGroupNickname = member.GroupNickname;
                    break;
                }

                candidateGroupLookup ??= (
                    member.GroupOpenId,
                    !string.IsNullOrWhiteSpace(member.GroupMemberOpenId) ? member.GroupMemberOpenId : userOpenId);
            }
        }

        if (!string.IsNullOrWhiteSpace(fallbackGroupNickname))
        {
            await CacheAndPersistUserAsync(userOpenId, fallbackGroupNickname, null);
            return fallbackGroupNickname;
        }

        if (candidateGroupLookup is { } lookup)
        {
            var apiName = await TryFetchAndCacheGroupMemberNameAsync(
                lookup.GroupOpenId, userOpenId, lookup.MemberOpenId);
            if (!string.IsNullOrWhiteSpace(apiName))
                return apiName;
        }

        return null;
    }

    public async Task<string?> GetOrCacheUserAvatarUrlAsync(string userOpenId)
    {
        if (string.IsNullOrWhiteSpace(userOpenId))
            return null;

        string? appScopedOpenId = null;

        lock (_cacheLock)
        {
            if (_users.TryGetValue(userOpenId, out var cachedUser) &&
                !string.IsNullOrWhiteSpace(cachedUser.UserAvatar))
                return cachedUser.UserAvatar;

            foreach (var member in _groupMembers.Values)
                if (member.UserOpenId == userOpenId && !string.IsNullOrWhiteSpace(member.GroupMemberOpenId))
                {
                    appScopedOpenId = member.GroupMemberOpenId;
                    break;
                }
        }

        var fallbackUrl = BuildDefaultAvatarUrl(appScopedOpenId ?? userOpenId);
        if (string.IsNullOrWhiteSpace(fallbackUrl))
            return null;

        await CacheAndPersistUserAsync(userOpenId, null, fallbackUrl);
        return fallbackUrl;
    }

    public string? GetCachedUserAvatarUrl(string userOpenId)
    {
        if (string.IsNullOrWhiteSpace(userOpenId))
            return null;

        lock (_cacheLock)
        {
            if (_users.TryGetValue(userOpenId, out var cachedUser) &&
                !string.IsNullOrWhiteSpace(cachedUser.UserAvatar))
                return cachedUser.UserAvatar;
        }

        return null;
    }

    public bool TryResolveKnownUserOpenId(string candidateId, string? groupOpenId, out string resolvedUserOpenId)
    {
        resolvedUserOpenId = string.Empty;
        if (string.IsNullOrWhiteSpace(candidateId))
            return false;

        lock (_cacheLock)
        {
            if (_users.ContainsKey(candidateId))
            {
                resolvedUserOpenId = candidateId;
                return true;
            }

            if (!string.IsNullOrWhiteSpace(groupOpenId))
            {
                if (_groupMembers.ContainsKey((groupOpenId, candidateId)))
                {
                    resolvedUserOpenId = candidateId;
                    return true;
                }

                foreach (var member in _groupMembers.Values)
                    if (member.GroupOpenId == groupOpenId &&
                        string.Equals(member.GroupMemberOpenId, candidateId, StringComparison.Ordinal))
                    {
                        resolvedUserOpenId = member.UserOpenId;
                        return true;
                    }
            }

            foreach (var member in _groupMembers.Values)
                if (string.Equals(member.UserOpenId, candidateId, StringComparison.Ordinal) ||
                    string.Equals(member.GroupMemberOpenId, candidateId, StringComparison.Ordinal))
                {
                    resolvedUserOpenId = member.UserOpenId;
                    return true;
                }
        }

        return false;
    }

    public Task RemoveUserFromPool(string userId, string groupId)
    {
        return MarkMemberLeftGroupAsync(groupId, userId);
    }

    public Task AddUserToPool(string userId, string groupId)
    {
        return CacheAndPersistGroupMemberAsync(groupId, userId, userId, markInGroup: true);
    }

    private async Task<string?> TryFetchAndCacheGroupMemberNameAsync(
        string groupOpenId,
        string userOpenId,
        string memberOpenId)
    {
        var session = Program.BotSessionHandler.Session;
        if (session == null || string.IsNullOrWhiteSpace(groupOpenId) || string.IsNullOrWhiteSpace(memberOpenId))
            return null;

        lock (_cacheLock)
        {
            if (_failedMemberApiLookups.TryGetValue((groupOpenId, memberOpenId), out var lastFailedAt) &&
                DateTime.UtcNow - lastFailedAt < FailedApiLookupCooldown)
                return null;
        }

        try
        {
            var member = await session.Api.GetGroupMemberAsync(groupOpenId, memberOpenId);
            var resolvedMemberOpenId = FirstNonEmpty(member?.MemberOpenId, memberOpenId);

            if (!string.IsNullOrWhiteSpace(member?.Username))
            {
                await CacheAndPersistGroupMemberAsync(
                    groupOpenId, userOpenId, resolvedMemberOpenId, member.Username, true);
                await CacheAndPersistUserAsync(
                    userOpenId, member.Username, BuildDefaultAvatarUrl(resolvedMemberOpenId));
                return member.Username;
            }
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Failed to query group member nickname in {GroupOpenId} for {MemberOpenId}",
                groupOpenId, memberOpenId);
        }

        lock (_cacheLock)
        {
            _failedMemberApiLookups[(groupOpenId, memberOpenId)] = DateTime.UtcNow;
        }

        return null;
    }

    private void BakeIndexingData()
    {
        lock (_indexLock)
        {
            Instance = null;

            AliasToUserIds.Clear();
            AliasSearchKeys.Clear();
            UserIdToAliases.Clear();
            AliasIdToAlias.Clear();

            foreach (var groupMemberAlias in AliasList)
            {
                var aliasLower = groupMemberAlias.Alias.ToLower();

                AliasToUserIds.TryAdd(aliasLower,
                    AliasList.Where(x => x.Alias.ToLower() == aliasLower)
                        .Select(x => (x.GroupId, x.UserId))
                        .Distinct()
                        .ToArray());

                AliasSearchKeys.TryAdd((groupMemberAlias.GroupId, groupMemberAlias.UserId),
                    AliasList.Where(x => x.UserId == groupMemberAlias.UserId && x.GroupId == groupMemberAlias.GroupId)
                        .Select(x => SearchHelper.NormalizeCjkString(x.Alias))
                        .ToArray());

                UserIdToAliases.TryAdd((groupMemberAlias.GroupId, groupMemberAlias.UserId),
                    AliasList.Where(x => x.UserId == groupMemberAlias.UserId && x.GroupId == groupMemberAlias.GroupId)
                        .ToArray());

                AliasIdToAlias.TryAdd(groupMemberAlias.MemberAliasId, groupMemberAlias);
            }

            AliasedUserIds = AliasSearchKeys.Keys.ToArray();

            Instance = this;
        }
    }

    public async Task<bool> TryAddAlias(string userId, string groupId, string alias)
    {
        lock (_indexLock)
        {
            if (AliasList.Any(x =>
                    string.Equals(x.Alias, alias, StringComparison.OrdinalIgnoreCase) &&
                    x.GroupId == groupId &&
                    x.UserId == userId))
                return false;
        }

        await using var context = new GroupMemberDataContext();

        var result = new GroupMemberAliasDto
        {
            Alias = Truncate(alias, 256),
            UserId = Truncate(userId, 256),
            GroupId = Truncate(groupId, 256)
        };

        await context.GroupMemberAliases.AddAsync(result);
        await context.SaveChangesAsync();

        lock (_indexLock)
        {
            AliasList.Add(result);
            BakeIndexingData();
        }

        return true;
    }

    public async Task<bool> TryRemoveAlias(int aliasId, string userId, bool forced = false)
    {
        await using var context = new GroupMemberDataContext();

        var alias = await context.GroupMemberAliases.FirstOrDefaultAsync(x => x.MemberAliasId == aliasId);
        if (alias == null)
            return false;

        if (!forced && alias.UserId != userId)
            return false;

        context.GroupMemberAliases.Remove(alias);
        await context.SaveChangesAsync();

        lock (_indexLock)
        {
            AliasList.RemoveAll(x => x.MemberAliasId == aliasId);
            BakeIndexingData();
        }

        return true;
    }

    public static string BuildDefaultAvatarUrl(string? openId, int spec = 640)
    {
        var appId = SpEnvironmentHandler.Environment.QqConnection.AppId;
        if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(openId))
            return string.Empty;

        return $"https://q.qlogo.cn/qqapp/{appId}/{openId}/{spec}";
    }

    private static string? ResolveUserOpenId(User? user)
    {
        return user?.UnionOpenId ?? user?.UserOpenId ?? user?.MemberOpenId ?? user?.Id;
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
            if (!string.IsNullOrWhiteSpace(value))
                return value.Trim();

        return string.Empty;
    }

    private static string Truncate(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : value[..maxLength];
    }
}