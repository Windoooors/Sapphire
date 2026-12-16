using System.Net;
using System.Text.Json;
using Luolan.QQBot.Events;
using Sapphire.Commands;
using Sapphire.Data.Wck.Dtos;
using Sapphire.Environments;

namespace Sapphire.Data.Wck;

public static class WckDataManager // Wck stands for WahlapConnectiveKits
{
    public static async Task<string?> GetSessionId(MessageEventBase context, bool sendHelp = true)
    {
        var userId = CommandBase.GetUserId(context);
        if (string.IsNullOrWhiteSpace(userId))
        {
            if (sendHelp)
                await CommandBase.SendUnknownError(context);
            return null;
        }

        try
        {
            return await GetSessionIdCore(userId);
        }
        catch (Exception ex)
        {
            if (ex is HttpRequestException { StatusCode: HttpStatusCode.BadRequest })
            {
                if (sendHelp)
                    await MaiCommandBase.SendNotLoggedInError(context);
                return null;
            }

            if (sendHelp)
                await CommandBase.SendUnknownError(context);
            return null;
        }
    }

    public static async Task<WckMusicDataResponseItemDto[]?> GetUserScores(string sessionId)
    {
        var env = SpEnvironmentHandler.Environment.WahlapConnectiveKits;

        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"{env.WckUrl}/v1/user_music_data?session_id={Uri.EscapeDataString(sessionId)}&range_from=0&range_to=200000");

        using var resp = await Program.HttpClient.SendAsync(request);
        if (resp.StatusCode != HttpStatusCode.OK)
            throw new HttpRequestException($"Unexpected status code: {resp.StatusCode}", null, resp.StatusCode);

        var responseString = await resp.Content.ReadAsStringAsync();
        var responseObject = JsonSerializer.Deserialize<WckMusicDataResponseDto>(responseString);
        if (responseObject?.Code != 200)
            return null;

        return responseObject.MusicData;
    }

    private static async Task<string?> GetSessionIdCore(string userId)
    {
        var env = SpEnvironmentHandler.Environment.WahlapConnectiveKits;

        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"{env.WckUrl}/v1/sessions?openid={Uri.EscapeDataString(userId)}");

        using var resp = await Program.HttpClient.SendAsync(request);

        if (resp.StatusCode != HttpStatusCode.OK)
            throw new HttpRequestException($"Unexpected status code: {resp.StatusCode}", null, resp.StatusCode);

        var responseString = await resp.Content.ReadAsStringAsync();
        var responseObject = JsonSerializer.Deserialize<SessionDto>(responseString);

        return responseObject?.Code == 200 ? responseObject.SessionId : null;
    }
}
