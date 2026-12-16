using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sapphire.Data.DivingFishMai.Dtos;
using Sapphire.Environments;
using Sapphire.Environments.SubEnvironments;
using Serilog;

namespace Sapphire.Data.DivingFishMai;

public static class ApiOperator
{
    private static readonly Lock CredentialsLock = new();
    private static readonly Dictionary<string, (string Token, DateTime ExpiresAt)> UserCredentials =
        new(StringComparer.Ordinal);

    public static async Task<(string? result, HttpStatusCode? statusCode)> PostWithCredentials(
        string url,
        Dictionary<string, string> requestBody,
        string userId,
        bool write = false)
    {
        var token = await GetValidTokenAsync(userId);
        if (token == null)
            return (null, null);

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = new FormUrlEncodedContent(requestBody);

        using var response = await Program.HttpClient.SendAsync(request);
        var stringResult = await response.Content.ReadAsStringAsync();

        return (stringResult, response.StatusCode);
    }

    public static async Task<(string? result, HttpStatusCode? statusCode)> PostWithCredentials(
        string url,
        HttpContent requestContent,
        string userId)
    {
        var token = await GetValidTokenAsync(userId);
        if (token == null)
            return (null, null);

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = requestContent;

        using var response = await Program.HttpClient.SendAsync(request);
        var stringResult = await response.Content.ReadAsStringAsync();

        return (stringResult, response.StatusCode);
    }

    public static async Task<(string? result, HttpStatusCode? statusCode)> GetWithCredentials(
        string url,
        string userId)
    {
        var token = await GetValidTokenAsync(userId);
        if (token == null)
            return (null, null);

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await Program.HttpClient.SendAsync(request);
        var stringResult = await response.Content.ReadAsStringAsync();

        return (stringResult, response.StatusCode);
    }

    private static async Task<string?> GetValidTokenAsync(string userId)
    {
        lock (CredentialsLock)
        {
            if (UserCredentials.TryGetValue(userId, out var cached) && DateTime.UtcNow < cached.ExpiresAt)
                return cached.Token;
        }

        if (!await FetchUserCredentialAsync(userId))
            return null;

        lock (CredentialsLock)
        {
            return UserCredentials.TryGetValue(userId, out var updated) ? updated.Token : null;
        }
    }

    private static async Task<bool> FetchUserCredentialAsync(string userId)
    {
        var env = GetEnvironment();
        var refString = GetUserRefString(userId);

        var requestContent = new Dictionary<string, string>
        {
            ["grant_type"] = "urn:diving-fish:params:oauth:grant-type:on-behalf-of",
            ["client_id"] = env.ClientId,
            ["client_secret"] = env.ClientSecret,
            ["scope"] = "prober.records.write prober.records.read",
            ["subject"] = "ref:" + refString
        };

        using var formContent = new FormUrlEncodedContent(requestContent);
        using var response = await Program.HttpClient.PostAsync($"{env.DivingFishAuthUrl}/oauth/token", formContent);

        if (response.StatusCode != HttpStatusCode.OK)
            return false;

        var responseContentString = await response.Content.ReadAsStringAsync();

        try
        {
            var contentObject = JsonSerializer.Deserialize<AccessTokenDto>(responseContentString);
            if (contentObject == null)
                return false;

            var item = (contentObject.AccessToken, DateTime.UtcNow.AddSeconds(contentObject.ExpiresIn - 30));

            lock (CredentialsLock)
            {
                UserCredentials[userId] = item;
            }

            return true;
        }
        catch (Exception e)
        {
            Log.Error(e, "Error occurred while deserializing DivingFish user access token");
            return false;
        }
    }

    public static DivingFishEnvironment GetEnvironment()
    {
        return SpEnvironmentHandler.Environment.DivingFish;
    }

    public static string GetUserRefString(string userId)
    {
        var bytes = Encoding.UTF8.GetBytes(SpEnvironmentHandler.Environment.DivingFish.ClientId + userId);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash).ToLower();
    }
}
