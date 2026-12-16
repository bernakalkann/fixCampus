using System.Reflection;
using System.Security.Claims;
using FixCampus.Web.Contracts;
using FixCampus.Web.Controllers;
using FixCampus.Web.Models;
using FixCampus.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

internal static class MyListingsChecks
{
    public static async Task RunAsync()
    {
        var first=Guid.NewGuid(); var second=Guid.NewGuid();
        ListingSummaryResponse Item(Guid owner,string type) => new(Guid.NewGuid(),owner,"Test",Guid.NewGuid(),"Kategori","Başlık","Açıklama",type,"Yer",null,"Aktif",DateTimeOffset.UtcNow,0,null);
        var rows=new[] { Item(first,"Sosyal"), Item(first,"Kayip"), Item(second,"Buluntu") };
        var service=DispatchProxy.Create<IListingService, MyListingsServiceProbe>();
        var probe=(MyListingsServiceProbe)(object)service;
        Guid requested=Guid.Empty; int calls=0;
        probe.Read=id=> { calls++; requested=id; return rows.Where(x=>x.SahipId==id).ToArray(); };
        IlanlarController Controller(Guid? id) => new(service,NullLogger<IlanlarController>.Instance) {
            ControllerContext=new ControllerContext { HttpContext=new DefaultHttpContext {
                User=new ClaimsPrincipal(new ClaimsIdentity(id.HasValue ? new[] { new Claim(ClaimTypes.NameIdentifier,id.Value.ToString()) } : Array.Empty<Claim>(),"test")) } } };
        void Check(bool ok,string message) { if(!ok) throw new Exception(message); }
        var c=Controller(first);
        c.Request.QueryString=new QueryString("?userId="+second);
        var vm=(MyListingsViewModel)((ViewResult)await c.Benim()).Model!;
        Check(requested==first && vm.Listings.Count==2 && vm.TotalCount==2,"İlanlarım kimliği oturumdan alınmadı.");
        vm=(MyListingsViewModel)((ViewResult)await Controller(second).Benim()).Model!;
        Check(requested==second && vm.Listings.Count==1 && vm.Listings.All(x=>x.SahipId==second),"İkinci hesabın ekranı hatalı.");
        vm=(MyListingsViewModel)((ViewResult)await Controller(first).Benim("Kayip")).Model!;
        Check(vm.Listings.Single().Tur=="Kayip" && vm.TotalCount==2 && vm.SocialCount==1 && vm.LostFoundCount==1,"Filtre sayaçları değiştirdi.");
        vm=(MyListingsViewModel)((ViewResult)await Controller(first).Benim("Buluntu")).Model!;
        Check(vm.Listings.Count==0 && vm.ErrorMessage==null,"Boş filtre sonucu hata sayıldı.");
        foreach (var (input, expected) in new[] { ("sosyal","Sosyal"), ("KAYIP","Kayip"), (" bUlUnTu ","Buluntu") })
        {
            vm=(MyListingsViewModel)((ViewResult)await Controller(first).Benim(input)).Model!;
            Check(vm.SelectedTur==expected && vm.Listings.All(x=>x.Tur==expected),"Tür harf/boşluk normalleştirmesi hatalı.");
        }
        vm=(MyListingsViewModel)((ViewResult)await Controller(first).Benim("  ")).Model!;
        Check(vm.SelectedTur==null && vm.TotalCount==2,"Boş tür tüm ilanları göstermeli.");
        var before=calls;
        Check(await Controller(null).Benim() is ChallengeResult && await Controller(Guid.Empty).Benim() is ChallengeResult,"Kimliksiz oturum kabul edildi.");
        c=Controller(first);
        Check(await c.Benim("Root") is ViewResult { Model: MyListingsViewModel { ErrorMessage: not null } } &&
            c.Response.StatusCode==400 && calls==before,"Geçersiz filtre sorguya gönderildi veya hata kartı gösterilmedi.");
        probe.Read=_=>throw new TimeoutException();
        c=Controller(first); vm=(MyListingsViewModel)((ViewResult)await c.Benim("Kayip")).Model!;
        Check(c.Response.StatusCode==503 && vm.ErrorMessage!=null && vm.SelectedTur=="Kayip","Bağlantı hatası boş liste gibi gösterildi.");
        var category=Guid.NewGuid();
        c=Controller(first);
        var search=(ListingListViewModel)((ViewResult)await c.Index("Sosyal",category,"kütüphane",3)).Model!;
        Check(c.Response.StatusCode==503 && search.ErrorMessage!=null && search.SelectedTur=="Sosyal" &&
            search.SelectedKategoriId==category && search.SearchQuery=="kütüphane" && search.RetryPage==3,
            "Arama hatası 503 dönmeli ve yeniden deneme filtrelerini korumalı.");        var listingId = rows[1].Id;
        foreach (var error in new Exception[] { new DbUpdateConcurrencyException(), new DbUpdateException(), new InvalidOperationException() })
        {
            probe.ChangeStatus = (_, _, _) => throw error;
            c = Controller(first);
            c.TempData = new TempDataDictionary(c.HttpContext, new EmptyTempDataProvider());
            Check(await c.Cozuldu(listingId, "Kayip", true, default) is RedirectToActionResult
                { ActionName: nameof(IlanlarController.Detay) } && c.TempData["ResolveError"] is string,
                "Durum kaydetme hatası detay sayfasında gösterilmedi.");
        }
        probe.ChangeStatus = (id, owner, resolved) =>
            new ListingOperationResult(id == listingId && owner == first && !resolved);
        c = Controller(first);
        c.TempData = new TempDataDictionary(c.HttpContext, new EmptyTempDataProvider());
        Check(await c.Aktif(listingId, "Kayip", false, default) is RedirectToActionResult
            { ActionName: nameof(IlanlarController.Benim) } redirect &&
            Equals(redirect.RouteValues?["tur"], "Kayip") && c.TempData["ResolveSuccess"] is string,
            "Yeniden açma işleminden sonra aktif filtre veya başarı mesajı kayboldu.");
        Console.WriteLine("PASS: ilan durumu kaydetme hatalarında geri dönüş ve yeniden açma.");
        Console.WriteLine("PASS: gerçek İlanlarım controller akışı, iki oturum kimliği, sahte userId, filtre/sayaç, boş sonuç ve 503 hata durumu.");
    }
    private sealed class EmptyTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }
}
public class MyListingsServiceProbe : DispatchProxy
{
    public Func<Guid,IReadOnlyList<ListingSummaryResponse>> Read { get; set; } = null!;
    public Func<Guid, Guid, bool, ListingOperationResult> ChangeStatus { get; set; } = null!;
    protected override object? Invoke(MethodInfo? method,object?[]? args) => method?.Name switch
    {
        "GetUserListingsAsync" => Task.FromResult(Read((Guid)args![0]!)),
        "GetListingsAsync" => throw new TimeoutException(),
        nameof(IListingService.SetLostFoundStatusAsync) =>
            Task.FromResult(ChangeStatus((Guid)args![0]!, (Guid)args[1]!, (bool)args[2]!)),
        _ => throw new NotSupportedException(method?.Name)
    };
}