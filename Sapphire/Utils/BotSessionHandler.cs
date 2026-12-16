using Luolan.QQBot;
using Luolan.QQBot.Models;
using Sapphire.Environments;
using Serilog;

namespace Sapphire.Utils;

public class BotSessionHandler
{
    private readonly Lock _botIdsLock = new();
    private readonly HashSet<string> _botOpenIds = new(StringComparer.Ordinal);

    public QQBotClient? Session { get; private set; }
    public string? BotUsername { get; private set; }

    public bool IsBotUser(string? openId)
    {
        if (string.IsNullOrWhiteSpace(openId))
            return false;

        lock (_botIdsLock)
        {
            return _botOpenIds.Contains(openId);
        }
    }

    private void RecordBotUser(User? user)
    {
        if (user == null)
            return;

        if (!string.IsNullOrWhiteSpace(user.Username))
            BotUsername = user.Username;

        lock (_botIdsLock)
        {
            if (!string.IsNullOrWhiteSpace(user.Id))
                _botOpenIds.Add(user.Id);
            if (!string.IsNullOrWhiteSpace(user.UnionOpenId))
                _botOpenIds.Add(user.UnionOpenId);
            if (!string.IsNullOrWhiteSpace(user.UserOpenId))
                _botOpenIds.Add(user.UserOpenId);
            if (!string.IsNullOrWhiteSpace(user.MemberOpenId))
                _botOpenIds.Add(user.MemberOpenId);
        }
    }

    private static QQBotClient CreateSession()
    {
        var qqConnectionEnvironment = SpEnvironmentHandler.Environment.QqConnection;

        if (string.IsNullOrWhiteSpace(qqConnectionEnvironment.AppId) ||
            string.IsNullOrWhiteSpace(qqConnectionEnvironment.ClientSecret))
        {
            Log.Error("AppId and ClientSecret are required in [QqConnection]");
            Environment.Exit(1);
        }

        return new QQBotClientBuilder()
            .WithAppId(qqConnectionEnvironment.AppId)
            .WithClientSecret(qqConnectionEnvironment.ClientSecret)
            .WithIntents(Intents.Default | Intents.GroupAndC2C)
            .WithWebSocketMaxReconnectAttempts(int.MaxValue)
            .Build();
    }

    public async Task RunSession(Action<QQBotClient> configureSession, CancellationToken cancellationToken = default)
    {
        Session = CreateSession();

        Session.OnReady += readyEvent =>
        {
            RecordBotUser(readyEvent.User);
            Log.Information("Connected with QQ Bot as {Username} (SessionId: {SessionId})",
                readyEvent.User?.Username, readyEvent.SessionId);
            return Task.CompletedTask;
        };

        configureSession(Session);

        await Session.StartAsync(cancellationToken);
    }

    public async Task StopAsync()
    {
        if (Session == null)
            return;

        await Session.StopAsync();
        Session.Dispose();
        Session = null;
    }
}