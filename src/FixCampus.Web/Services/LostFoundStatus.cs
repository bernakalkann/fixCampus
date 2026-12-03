using FixCampus.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace FixCampus.Web.Services;

internal enum LostFoundStatusResult { Success, NotFound, Forbidden, Ineligible }

internal static class LostFoundStatus
{
    public const string IneligibleMessage = "Yalnızca aktif kayıp veya buluntu ilanları çözüldü olarak işaretlenebilir.";
    public const string ReopenIneligibleMessage = "Yalnızca çözülen kayıp veya buluntu ilanları yeniden aktif edilebilir.";
    public const string InvalidTypeMessage = "Çözülen kayıp veya buluntu ilanı sosyal buluşmaya dönüştürülemez.";

    public static async Task<LostFoundStatusResult> SetAsync(
        FixCampusDbContext db, Guid id, Guid ownerId, bool resolved, CancellationToken ct)
    {
        var sourceStatus = resolved ? "Aktif" : "Cozuldu";
        var targetStatus = resolved ? "Cozuldu" : "Aktif";
        var visible = db.Ilanlar.AsNoTracking().Where(x => x.Id == id && x.Durum != "Gizli");
        var eligible = visible.Where(x => x.SahipId == ownerId && (x.Tur == "Kayip" || x.Tur == "Buluntu"));

        var changed = await eligible.Where(x => x.Durum == sourceStatus)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Durum, targetStatus), ct);
        if (changed != 0) return LostFoundStatusResult.Success;

        var listing = await visible.Select(x => new { x.SahipId, x.Tur, x.Durum }).SingleOrDefaultAsync(ct);
        if (listing is null) return LostFoundStatusResult.NotFound;
        if (listing.SahipId != ownerId) return LostFoundStatusResult.Forbidden;
        return (listing.Tur is "Kayip" or "Buluntu") && listing.Durum == targetStatus
            ? LostFoundStatusResult.Success
            : LostFoundStatusResult.Ineligible;
    }
}
