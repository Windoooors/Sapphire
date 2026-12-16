using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Sapphire.Data.DivingFishMai.Dtos;
using Serilog;

namespace Sapphire.Data.DivingFishMai;

public class DivingFishMaiDataManager
{
    public DivingFishMaiDataManager()
    {
        Instance = this;
    }

    public static DivingFishMaiDataManager? Instance { get; private set; }

    public async Task<bool> UploadUserRecordsAsync(DfUserRecordUploadDto[] userRecords, string userId)
    {
        var env = ApiOperator.GetEnvironment();

        var url = $"{env.DivingFishUrl}/api/maimaidxprober/player/update_records";

        var response = await ApiOperator.PostWithCredentials(url, JsonContent.Create(userRecords), userId);

        return response.statusCode == HttpStatusCode.OK && response.result != null;
    }

    public async Task<BindingUrlResponseDto?> GetBindUserUrlAsync(string userId)
    {
        var env = ApiOperator.GetEnvironment();

        var userReference = ApiOperator.GetUserRefString(userId);

        var requestBody = new Dictionary<string, string>
        {
            ["client_id"] = env.ClientId,
            ["client_secret"] = env.ClientSecret,
            ["scope"] = "prober.records.read prober.records.write",
            ["subject_ref"] = userReference,
            ["binding_label"] = ""
        };

        using var requestContent = new FormUrlEncodedContent(requestBody);

        using var result = await Program.HttpClient.PostAsync(
            $"{env.DivingFishAuthUrl}/oauth/device_authorization",
            requestContent);

        if (result.StatusCode != HttpStatusCode.OK)
            return null;

        var content = await result.Content.ReadAsStringAsync();

        try
        {
            return JsonSerializer.Deserialize<BindingUrlResponseDto>(content);
        }
        catch (Exception e)
        {
            Log.Error(e, "Error occurred while deserializing DivingFish binding response content");
            return null;
        }
    }

    public async Task<DfUserRecordsDto?> GetUserPlayRecordsAsync(string userId)
    {
        var env = ApiOperator.GetEnvironment();

        var url = $"{env.DivingFishUrl}/api/maimaidxprober/player/records";

        var response = await ApiOperator.GetWithCredentials(url, userId);

        if (response.statusCode != HttpStatusCode.OK || response.result == null)
            return null;

        try
        {
            return JsonSerializer.Deserialize<DfUserRecordsDto>(response.result);
        }
        catch (Exception e)
        {
            Log.Error(e, "Error occurred when trying to deserialize user record data from DivingFish");
            return null;
        }
    }
}
