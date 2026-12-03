using FixCampus.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace FixCampus.Web.Services;

internal enum ResolveListingResult { Resolved, NotFound, Forbidden, Ineligible }

internal static class LostFoundStatus
{
    public const string IneligibleMessage = "Yalnızca aktif kayıp veya buluntu ilanları çözüldü olarak işaretlenebilir.";
    public const string InvalidTypeMessage = "Çözülen kayıp veya buluntu ilanı sosyal buluşmaya dönüştürülemez.";

    public static async Task<ResolveListingResult> ResolveAsync(
        FixCampusDbContext db, Guid id, Guid ownerId, CancellationToken ct)
    {
        var visible = db.Ilanlar.AsNoTracking().Where(x => x.Id == id && x.Durum != "Gizli");
        var eligible = visible.Where(x => x.SahipId == ownerId && (x.Tur == "Kayip" || x.Tur == "Buluntu"));

        var changed = await eligible.Where(x => x.Durum == "Aktif")
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Durum, "Cozuldu"), ct);
        if (changed != 0) return ResolveListingResult.Resolved;

        var listing = await visible.Select(x => new { x.SahipId, x.Tur, x.Durum }).SingleOrDefaultAsync(ct);
        if (listing is null) return ResolveListingResult.NotFound;
        if (listing.SahipId != ownerId) return ResolveListingResult.Forbidden;
        return (listing.Tur is "Kayip" or "Buluntu") && listing.Durum == "Cozuldu"
            ? ResolveListingResult.Resolved
            : ResolveListingResult.Ineligible;
    }
}
