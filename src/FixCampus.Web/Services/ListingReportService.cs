using System.Data.Common;
using FixCampus.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace FixCampus.Web.Services;

public enum ReportSubmission { Saved, NotFound, Forbidden, Duplicate, Unavailable }

public sealed record ReportTarget(Guid OwnerId, string Title, bool AlreadyReported);

public sealed class ListingReportService(
    FixCampusDbContext db,
    TimeProvider clock,
    ILogger<ListingReportService> logger)
{
    public Task<ReportTarget?> FindTargetAsync(Guid id, Guid userId, CancellationToken ct) =>
        db.Ilanlar.AsNoTracking()
            .Where(x => x.Id == id && x.Durum != "Gizli")
            .Select(x => new ReportTarget(x.SahipId, x.Baslik, x.Sikayetler.Any(s => s.BildirenId == userId)))
            .SingleOrDefaultAsync(ct);

    public async Task<ReportSubmission> SubmitAsync(Guid id, Guid userId, string reason, CancellationToken ct)
    {
        try
        {
            // Keep the listing and reporter valid until the insert completes.
            // The unique index handles simultaneous mobile and web submissions.
            var count = await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Sikayetler" ("Id", "IlanId", "BildirenId", "Neden", "Durum", "OlusturulmaTarihi")
                SELECT {Guid.NewGuid()}, i."Id", p."Id", {reason.Trim()}, 'Bekliyor', {clock.GetUtcNow()}
                FROM "Ilanlar" AS i
                JOIN "Profiller" AS p ON p."Id" = {userId}
                WHERE i."Id" = {id} AND i."Durum" <> 'Gizli' AND i."SahipId" <> {userId}
                FOR SHARE OF i, p
                ON CONFLICT ("IlanId", "BildirenId") DO NOTHING
                """, ct);

            if (count == 1) return ReportSubmission.Saved;

            var target = await FindTargetAsync(id, userId, ct);
            if (target is null) return ReportSubmission.NotFound;
            if (target.OwnerId == userId || !await db.Profiller.AnyAsync(x => x.Id == userId, ct))
                return ReportSubmission.Forbidden;

            return target.AlreadyReported ? ReportSubmission.Duplicate : ReportSubmission.Unavailable;
        }
        catch (Exception ex) when (ex is DbException or TimeoutException or InvalidOperationException ||
                                   ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "İlan bildirimi kaydedilemedi: {ListingId}", id);
            return ReportSubmission.Unavailable;
        }
    }
}
