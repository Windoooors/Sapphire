using Luolan.QQBot;
using Sapphire.Commands;
using Sapphire.Data.Settings;
using Sapphire.Environments;
using Sapphire.Utils;
using Serilog;
using Timer = Sapphire.Utils.Timer;

namespace Sapphire;

public static class Program
{
    public static BotSessionHandler BotSessionHandler = new();
    public static Timer Timer = new(SpEnvironmentHandler.Environment.Sapphire.UtcDayTickTime);
    public static HttpClient HttpClient = new();

    private static readonly CancellationTokenSource SessionCts = new();

    private static SettingsDataManager? _settingsDataManager;

    private static readonly CommandBase[] GroupCommands =
    [
        new PingCommand(),
        new MaiCommand(),
        new SettingsCommand(),
        new ConfirmationCommand(),
        new IcsAssistantCommand(),
        new GayFactor(),
        new GroupMemberCommand()
    ];

    private static CommandParser? _commandParser;

    public static async Task Main()
    {
        var keepAlive = new ManualResetEvent(false);

        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            SessionCts.Cancel();

            foreach (var groupCommand in GroupCommands) groupCommand.OnExitCall();

            Timer.Dispose();
            keepAlive.Set();
        };

        LoggerInitializer.Initialize();

        Log.Information("Initializing commands");

        try
        {
            _settingsDataManager = new SettingsDataManager();

            foreach (var groupCommandBase in GroupCommands) groupCommandBase.StartInitialize();
        }
        catch (Exception e)
        {
            Log.Error(e, "Error occurred when initializing commands");
#if DEBUG
            throw;
#endif
        }

        Log.Information("Commands initialized");

        try
        {
            await BotSessionHandler.RunSession(StartParsing, SessionCts.Token);
        }
        catch (Exception e)
        {
            Log.Error(e, "Unknown error occurred");
#if DEBUG
            throw;
#endif
        }

        keepAlive.WaitOne();
    }

    private static void StartParsing(QQBotClient session)
    {
        _commandParser = new CommandParser(
            GroupCommands,
            SpEnvironmentHandler.Environment.Sapphire.CommandPrefixes,
            (context, identifier) => SettingsDataManager.Instance?.GetValue(context, identifier) ?? true);

        session.OnGroupAtMessageCreate += context =>
        {
            _ = _commandParser.ParseAndExecute(context);
            return Task.CompletedTask;
        };

        session.OnGroupMessageCreate += context =>
        {
            _ = _commandParser.ParseAndExecute(context);    
            return Task.CompletedTask;
        };

        session.OnC2CMessageCreate += context =>
        {
            _ = _commandParser.ParseAndExecute(context);
            return Task.CompletedTask;
        };
    }
}
