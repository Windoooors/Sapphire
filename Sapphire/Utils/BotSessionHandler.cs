using Luolan.QQBot;
using Sapphire.Environments;
using Serilog;

namespace Sapphire.Utils;

public class BotSessionHandler
{
    public QQBotClient? Session { get; private set; }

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
