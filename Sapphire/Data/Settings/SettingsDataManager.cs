using Luolan.QQBot.Events;
using Microsoft.EntityFrameworkCore;
using Sapphire.Commands;
using Sapphire.Data.Settings.Database;
using Sapphire.Data.Settings.Dtos;
using Sapphire.UserSettings;

namespace Sapphire.Data.Settings;

public class SettingsDataManager
{
    private readonly Lock _lock = new();
    private readonly Dictionary<(bool, string, string), bool> _settingValues;

    public SettingsDataManager()
    {
        using var context = new SettingsMetadataContext();

        context.Database.Migrate();

        _settingValues = context.SettingsItems.AsNoTracking()
            .ToDictionary(x => (x.IsGroup, x.ChatId, x.Identifier), x => x.Value);

        Instance = this;
    }

    public static SettingsDataManager? Instance { get; private set; }

    public bool GetValue(MessageEventBase context, string identifier)
    {
        var defaultValue = SettingsItems.DefaultValues.GetValueOrDefault(identifier, true);

        lock (_lock)
        {
            if (CommandBase.IsGroupMessage(context))
                return _settingValues.GetValueOrDefault(
                    (true, CommandBase.GetChatId(context) ?? "*", identifier), defaultValue);

            if (CommandBase.IsPrivateMessage(context))
                return _settingValues.GetValueOrDefault(
                    (false, CommandBase.GetChatId(context) ?? "*", identifier), defaultValue);
        }

        return defaultValue;
    }

    public async Task SetValue(MessageEventBase postContext, string identifier, bool value)
    {
        bool isGroup;
        if (CommandBase.IsGroupMessage(postContext))
            isGroup = true;
        else if (CommandBase.IsPrivateMessage(postContext))
            isGroup = false;
        else
            return;

        var chatId = CommandBase.GetChatId(postContext) ?? "*";

        lock (_lock)
        {
            _settingValues[(isGroup, chatId, identifier)] = value;
        }

        await using var context = new SettingsMetadataContext();
        var settingsItem = await context.SettingsItems.FindAsync(isGroup, chatId, identifier);
        if (settingsItem != null)
        {
            settingsItem.Value = value;
        }
        else
        {
            await context.SettingsItems.AddAsync(new SettingsStorageItemDto
            {
                Identifier = identifier,
                ChatId = chatId,
                IsGroup = isGroup,
                Value = value
            });
        }

        await context.SaveChangesAsync();
    }
}
