using Sapphire.Data.GroupMember;
using Serilog;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;

namespace Sapphire.ImageGeneration;

public static class ImageGeneratorFunctions
{
    public static async Task<string> ToBase64Async(Image image)
    {
        using var ms = new MemoryStream();

        await image.SaveAsync(ms, new JpegEncoder
        {
            Quality = 50
        });

        return Convert.ToBase64String(ms.ToArray());
    }

    public static void DrawSimpleText(DrawingCanvas canvas, FontFamily fontFamily, float sizeInPt, string text,
        PointF point,
        HorizontalAlignment alignment, float opacity = 1f, float maxWidth = float.MaxValue, Color? color = null)
    {
        var textOptions = new RichTextOptions(fontFamily.CreateFont(sizeInPt))
        {
            Origin = point,
            Dpi = 96f,
            WrappingLength = maxWidth,
            TextEllipsis = TextEllipsis.Standard,
            HorizontalAlignment = alignment,
            MaxLines = 1,
            FallbackFontFamilies = [ColorPalette.FallbackFont, ColorPalette.EmojiFont]
        };

        canvas.DrawText(textOptions, text,
            Brushes.Solid(
                ColorPalette.GetColorWithNewTransparency(color ?? ColorPalette.FontColor, opacity))
            , null);
    }

    public static async Task<string> GetUserAvatarBase64Async(string userId, int spec = 100)
    {
        using var avatarImage = await GetUserAvatarAsync(userId, spec);
        return await ToBase64Async(avatarImage);
    }

    public static async Task<Image> GetUserAvatarAsync(string userId, int spec = 100)
    {
        var size = spec > 0 ? spec : 100;
        if (string.IsNullOrWhiteSpace(userId))
            return CreateFallbackAvatar(size);

        var url = GroupMemberDataManager.Instance != null
            ? await GroupMemberDataManager.Instance.GetOrCacheUserAvatarUrlAsync(userId)
            : GroupMemberDataManager.BuildDefaultAvatarUrl(userId, size);

        if (string.IsNullOrWhiteSpace(url))
            return CreateFallbackAvatar(size);

        try
        {
            using var resp = await Program.HttpClient.GetAsync(url);
            if (!resp.IsSuccessStatusCode)
                return CreateFallbackAvatar(size);

            await using var stream = await resp.Content.ReadAsStreamAsync();
            return await Image.LoadAsync(stream);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to download avatar for {UserId}", userId);
            return CreateFallbackAvatar(size);
        }
    }

    public static Image GetUserAvatar(string userId, int spec = 100)
    {
        return GetUserAvatarAsync(userId, spec).GetAwaiter().GetResult();
    }

    private static Image CreateFallbackAvatar(int size)
    {
        return new Image<Rgba32>(size, size, Color.Gray.ToPixel<Rgba32>());
    }
}
