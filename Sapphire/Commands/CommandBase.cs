using System.Globalization;
using System.Security.Cryptography;
using Luolan.QQBot.Events;
using Luolan.QQBot.Models;
using Sapphire.Environments;
using Serilog;

namespace Sapphire.Commands;

public class FlagSpec
{
    public string Name => LongName;
    public required string ShortName { get; set; }
    public required string LongName { get; set; }
    public required bool TakesValue { get; set; }
}

public class CommandContext
{
    public string? Argument { get; set; }

    public Dictionary<string, string> Flags { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string? GetFlag(string flagName, string? defaultValue = null)
    {
        return Flags.TryGetValue(flagName, out var val) ? val : defaultValue;
    }

    public bool HasFlag(string flagName)
    {
        return Flags.ContainsKey(flagName);
    }
}

public abstract class CommandBase
{
    // QQ media upload protocol: md5_10m is the MD5 of the first 10,002,432 bytes.
    private const int QqMediaUploadMd5PrefixByteCount = 10_002_432;
    private const int MaxTrackedMsgSeqEntries = 2048;

    private static readonly Lock MsgSeqLock = new();
    private static readonly Dictionary<string, int> MsgSeqCounters = new(StringComparer.Ordinal);
    private static readonly Queue<string> MsgSeqOrder = new();

    public CommandBase[] SubCommands { get; protected set; } = [];

    public string[] CommandHeads { get; protected set; } = [];
    public string[] DirectCommandHeads { get; protected set; } = [];

    public List<FlagSpec> SupportedFlags { get; protected set; } = [];

    public string ActivationSettingsIdentifier { get; protected set; } = "";

    public virtual void Initialize()
    {
    }

    public void StartInitialize()
    {
        Initialize();

        foreach (var subCommand in SubCommands) subCommand.StartInitialize();
    }

    protected virtual Task ProcessDirectly(MessageEventBase context)
    {
        return Task.CompletedTask;
    }

    public async Task ReceiveDirectly(MessageEventBase context)
    {
        await ProcessDirectly(context);

        foreach (var subCommand in SubCommands) await subCommand.ReceiveDirectly(context);
    }

    public static string? GetChatId(MessageEventBase context)
    {
        return context switch
        {
            GroupAtMessageCreateEvent or GroupMessageCreateEvent => context.Message.GroupOpenId,
            C2CMessageCreateEvent => context.Message.Author?.UnionOpenId ?? context.Message.Author?.UserOpenId ??
                context.Message.Author?.MemberOpenId ?? context.Message.Author?.Id,
            _ => null
        };
    }

    public static string? GetUserId(MessageEventBase context)
    {
        return context.Message.Author?.UnionOpenId ??
               context.Message.Author?.UserOpenId ??
               context.Message.Author?.MemberOpenId ??
               context.Message.Author?.Id;
    }

    protected async Task SendUserIdNullError(MessageEventBase context)
    {
        await SendMessage(context, "用户码缺失");
    }

    public async Task Receive(CommandContext commandContext, MessageEventBase context)
    {
        if (commandContext.Flags.Count == 0 && commandContext.Argument is null)
        {
            await Process(context);
            return;
        }

        await ProcessWithArguments(commandContext, context);
    }

    protected virtual async Task Process(MessageEventBase context)
    {
        await SendMessage(context, "dame");
    }

    protected virtual async Task ProcessWithArguments(CommandContext commandContext, MessageEventBase context)
    {
        await SendMessage(context, "dame");
    }

    public static async Task SendUnknownError(MessageEventBase context)
    {
        await SendMessage(context, "出现了未知的错误");
    }

    public static async Task SendArgumentError(MessageEventBase context)
    {
        await SendMessage(context, "参数错误");
    }

    public static async Task SendUnpermittedError(MessageEventBase context)
    {
        await SendMessage(context, "您无权执行该命令");
    }

    public static async Task SendHelpMessage(MessageEventBase context)
    {
        await SendMessage(context, "请访问 https://setchin.com/sapphire/docs 以查看帮助");
    }

    public void OnExitCall()
    {
        foreach (var subCommand in SubCommands) subCommand.OnExitCall();

        OnExit();
    }

    protected virtual void OnExit()
    {
    }

    public static bool IsGroupMessage(MessageEventBase context)
    {
        return context is GroupAtMessageCreateEvent or GroupMessageCreateEvent;
    }

    public static bool IsPrivateMessage(MessageEventBase context)
    {
        return context is C2CMessageCreateEvent;
    }

    protected static Task<string?> SendMessage(MessageEventBase context, string content, bool reply = true)
    {
        return SendMessage(context, new SendGroupMessageRequest
        {
            Content = content,
            MsgType = 0
        }, reply);
    }

    protected static async Task<string?> SendMessage(
        MessageEventBase context,
        string? content,
        string image,
        bool reply = true,
        string fileName = "image.jpg")
    {
        if (!TryResolveTarget(context, out var targetOpenId, out var isGroup))
            return null;

        var media = await UploadImageMediaAsync(targetOpenId, image, isGroup, fileName);
        if (media == null)
            return null;

        return await SendMessage(context, new SendGroupMessageRequest
        {
            Content = string.IsNullOrEmpty(content) ? " " : content,
            MsgType = 7,
            Media = media
        }, reply);
    }

    protected static async Task<string?> SendMessage(
        MessageEventBase context,
        SendGroupMessageRequest request,
        bool reply = true)
    {
        if (!TryResolveTarget(context, out var targetOpenId, out var isGroup))
            return null;

        if (string.IsNullOrEmpty(request.MsgId) && string.IsNullOrEmpty(request.EventId))
        {
            if (!string.IsNullOrEmpty(context.Message.Id))
                request.MsgId = context.Message.Id;
            else
                request.EventId = context.EventId;
        }

        if (!string.IsNullOrEmpty(request.MsgId) && request.MsgSeq <= 0)
            request.MsgSeq = NextMsgSeq(request.MsgId);

        if (reply && request.MessageReference == null && !string.IsNullOrEmpty(context.Message.Id))
            request.MessageReference = new MessageReference
            {
                MessageId = context.Message.Id,
                IgnoreGetMessageError = true
            };

        return await SendMessage(targetOpenId, request, isGroup);
    }

    protected static Task<string?> SendMessage(string targetOpenId, string content, bool isGroup = true)
    {
        return SendMessage(targetOpenId, new SendGroupMessageRequest
        {
            Content = content,
            MsgType = 0
        }, isGroup);
    }

    protected static async Task<string?> SendMessage(
        string targetOpenId,
        string? content,
        string image,
        bool isGroup = true,
        string fileName = "image.jpg")
    {
        var media = await UploadImageMediaAsync(targetOpenId, image, isGroup, fileName);
        if (media == null)
            return null;

        return await SendMessage(targetOpenId, new SendGroupMessageRequest
        {
            Content = string.IsNullOrEmpty(content) ? " " : content,
            MsgType = 7,
            Media = media
        }, isGroup);
    }

    protected static async Task<string?> SendMessage(
        string targetOpenId,
        SendGroupMessageRequest request,
        bool isGroup = true)
    {
        var session = Program.BotSessionHandler.Session;
        if (session == null || string.IsNullOrWhiteSpace(targetOpenId))
            return null;

        var response = isGroup
            ? await session.SendGroupMessageAsync(targetOpenId, request)
            : await session.SendC2CMessageAsync(targetOpenId, request);

        return response?.Id;
    }

    protected static bool IsBotAdministrator(string? openId)
    {
        if (string.IsNullOrWhiteSpace(openId))
            return false;

        return SpEnvironmentHandler.Environment.Sapphire.AdministratorOpenIds
            .Contains(openId, StringComparer.Ordinal);
    }

    protected static bool IsBotAdministrator(MessageEventBase context)
    {
        var author = context.Message.Author;
        if (author == null)
            return false;

        return IsBotAdministrator(author.UnionOpenId) ||
               IsBotAdministrator(author.UserOpenId) ||
               IsBotAdministrator(author.MemberOpenId) ||
               IsBotAdministrator(author.Id);
    }

    protected static async Task<bool> IsGroupAdministrator(MessageEventBase context)
    {
        if (!IsGroupMessage(context))
            return false;

        if (IsBotAdministrator(context))
            return true;

        var author = context.Message.Author;
        if (author?.MemberRole is "owner" or "admin")
            return true;

        var session = Program.BotSessionHandler.Session;
        var groupOpenId = context.Message.GroupOpenId;
        var memberOpenId = author?.MemberOpenId ?? author?.Id;

        if (session == null || string.IsNullOrWhiteSpace(groupOpenId) || string.IsNullOrWhiteSpace(memberOpenId))
            return false;

        try
        {
            var member = await session.Api.GetGroupMemberAsync(groupOpenId, memberOpenId);
            return member?.MemberRole is "owner" or "admin";
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to query group member role in {GroupOpenId} for {MemberOpenId}",
                groupOpenId, memberOpenId);
            return false;
        }
    }

    private static bool TryResolveTarget(MessageEventBase context, out string targetOpenId, out bool isGroup)
    {
        switch (context)
        {
            case GroupAtMessageCreateEvent or GroupMessageCreateEvent:
                targetOpenId = context.Message.GroupOpenId ?? string.Empty;
                isGroup = true;
                return !string.IsNullOrWhiteSpace(targetOpenId);

            case C2CMessageCreateEvent:
                targetOpenId = context.Message.Author?.UserOpenId ?? context.Message.Author?.Id ?? string.Empty;
                isGroup = false;
                return !string.IsNullOrWhiteSpace(targetOpenId);

            default:
                targetOpenId = string.Empty;
                isGroup = false;
                return false;
        }
    }

    private static int NextMsgSeq(string msgId)
    {
        lock (MsgSeqLock)
        {
            if (MsgSeqCounters.TryGetValue(msgId, out var current))
            {
                var next = current + 1;
                MsgSeqCounters[msgId] = next;
                return next;
            }

            MsgSeqCounters[msgId] = 1;
            MsgSeqOrder.Enqueue(msgId);

            while (MsgSeqCounters.Count > MaxTrackedMsgSeqEntries && MsgSeqOrder.TryDequeue(out var oldest))
                MsgSeqCounters.Remove(oldest);

            return 1;
        }
    }

    private static async Task<MediaInfo?> UploadImageMediaAsync(
        string targetOpenId,
        string image,
        bool isGroup,
        string fileName)
    {
        var session = Program.BotSessionHandler.Session;
        if (session == null || string.IsNullOrWhiteSpace(image))
            return null;

        try
        {
            if (image.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                image.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                var urlUploadRequest = new UploadMediaRequest
                {
                    FileType = 1,
                    Url = image,
                    FileName = fileName,
                    SrvSendMsg = false
                };

                var urlUploadResponse = isGroup
                    ? await session.Api.UploadGroupMediaAsync(targetOpenId, urlUploadRequest)
                    : await session.Api.UploadC2CMediaAsync(targetOpenId, urlUploadRequest);

                return string.IsNullOrWhiteSpace(urlUploadResponse.FileInfo)
                    ? null
                    : new MediaInfo { FileInfo = urlUploadResponse.FileInfo };
            }

            var bytes = DecodeBase64Image(image);
            var prepareRequest = new UploadPrepareRequest
            {
                FileType = 1,
                FileSize = bytes.Length.ToString(CultureInfo.InvariantCulture),
                FileName = fileName,
                Md5 = Convert.ToHexStringLower(MD5.HashData(bytes)),
                Sha1 = Convert.ToHexStringLower(SHA1.HashData(bytes)),
                Md510m = Convert.ToHexStringLower(
                    MD5.HashData(bytes.AsSpan(0, Math.Min(bytes.Length, QqMediaUploadMd5PrefixByteCount))))
            };

            var prepareResponse = isGroup
                ? await session.Api.PrepareGroupMediaUploadAsync(targetOpenId, prepareRequest)
                : await session.Api.PrepareC2CMediaUploadAsync(targetOpenId, prepareRequest);

            var offset = 0;
            if (prepareResponse.Parts != null)
                foreach (var part in prepareResponse.Parts.OrderBy(p => p.Index))
                {
                    var partLength = int.TryParse(part.BlockSize, NumberStyles.None, CultureInfo.InvariantCulture,
                        out var parsedLength)
                        ? Math.Min(parsedLength, bytes.Length - offset)
                        : bytes.Length - offset;

                    var partBytes = bytes.AsSpan(offset, partLength).ToArray();
                    offset += partLength;

                    using var putRequest = new HttpRequestMessage(HttpMethod.Put, part.PresignedUrl)
                    {
                        Content = new ByteArrayContent(partBytes)
                    };
                    using var putResponse = await Program.HttpClient.SendAsync(putRequest);
                    putResponse.EnsureSuccessStatusCode();

                    var finishRequest = new UploadPartFinishRequest
                    {
                        UploadId = prepareResponse.UploadId,
                        PartIndex = part.Index,
                        BlockSize = partBytes.Length.ToString(CultureInfo.InvariantCulture),
                        Md5 = Convert.ToHexStringLower(MD5.HashData(partBytes))
                    };

                    if (isGroup)
                        await session.Api.FinishGroupMediaUploadPartAsync(targetOpenId, finishRequest);
                    else
                        await session.Api.FinishC2CMediaUploadPartAsync(targetOpenId, finishRequest);
                }

            var completeRequest = new UploadMediaRequest
            {
                FileType = 1,
                FileName = fileName,
                UploadId = prepareResponse.UploadId,
                SrvSendMsg = false
            };

            var completeResponse = isGroup
                ? await session.Api.UploadGroupMediaAsync(targetOpenId, completeRequest)
                : await session.Api.UploadC2CMediaAsync(targetOpenId, completeRequest);

            return string.IsNullOrWhiteSpace(completeResponse.FileInfo)
                ? null
                : new MediaInfo { FileInfo = completeResponse.FileInfo };
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to upload image media to {TargetOpenId} (isGroup={IsGroup})", targetOpenId, isGroup);
            return null;
        }
    }

    private static byte[] DecodeBase64Image(string image)
    {
        var span = image.AsSpan().Trim();

        if (span.StartsWith("base64://", StringComparison.OrdinalIgnoreCase))
        {
            span = span["base64://".Length..];
        }
        else if (span.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            var commaIndex = span.IndexOf(',');
            if (commaIndex >= 0)
                span = span[(commaIndex + 1)..];
        }

        return Convert.FromBase64String(span.ToString());
    }
}