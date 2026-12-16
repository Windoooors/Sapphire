using Microsoft.EntityFrameworkCore;
using Sapphire.Data.Chuni.Database;
using Sapphire.Data.Chuni.Dtos;

namespace Sapphire.Data.Chuni;

public class ChuniDataManager
{
    public ChuniDataManager()
    {
        using var context = new ChuniMetadataContext();

        Songs = context.ChuniSongs
            .AsNoTrackingWithIdentityResolution()
            .Include(x => x.Charts.OrderBy(y => y.LevelIndex))
            .OrderBy(x => x.SapphireId)
            .ToArray();

        foreach (var song in Songs)
            song.Charts.Sort((a, b) => a.LevelIndex.CompareTo(b.LevelIndex));

        Instance = this;
    }

    public static ChuniDataManager? Instance { get; private set; }

    public ChuniSongDto[] Songs { get; init; }
}
