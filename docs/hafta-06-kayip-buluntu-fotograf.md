# Hafta 6 — Kayıp-Buluntu Etiketleri, Çözüldü Durumu ve İsteğe Bağlı Tek Fotoğraf

**Çalışma Dönemi:** 6. Hafta  
**Hafta Lideri:** Berke Mahmut Acar

---

## 📌 Hafta Özeti ve Kapsam

Bu hafta; **fixCampus** platformundaki **Kayıp Eşya** ve **Buluntu Eşya** duyurularının etiket ve durum akışları (`Aktif` ↔ `Cozuldu`) tamamlanmış; ilanlara isteğe bağlı **tek bir fotoğrafın** (JPEG, PNG veya WebP, en fazla 5 MiB) eklenip **Supabase Storage** üzerinde özel (`private`) bucket içinde saklanması, dosya türü/boyut/magic-byte doğrulamaları ve yalnızca yetkili oturumlarla erişilmesi sağlanmıştır.

### Görev Dağılımı

| Sorumlu Üye | Hafta Görevi | Kapsam |
|---|---|---|
| **Berke Mahmut Acar** *(Lider)* | İlan Formu & Web Akışları | `Views/Ilanlar/Yeni.cshtml` ve `Duzenle.cshtml` üzerinde isteğe bağlı tek fotoğraf yükleme/değiştirme/silme + canlı görsel önizleme (`_PhotoUploadScriptsPartial.cshtml`); `IlanlarController` & `ListingService` üzerinde fotoğraf kaydetme/silme ve kayıp-buluntu **Çözüldü** durum güncellemesi (`POST /Ilanlar/DurumGuncelle/{id}`); `Index`, `Detay`, `Benim` ve `Home/Index` ekranlarında fotoğraf önizlemeleri, Kayıp/Buluntu etiketleri ve `Aktif` / `Cozuldu` filtreleri |
| **Zülfikar Durak** | Fotoğraf API & Storage | `POST / GET / DELETE /api/ilanlar/{id}/fotograf` ve web çerezi için `GET /Ilanlar/{id}/Fotograf`; `SupabasePhotoStorage` (`ilan-fotograflari` private bucket), `ListingPhotoFiles` (5 MiB limit + JPEG/PNG/WebP magic-byte kontrolü + PostgreSQL `FOR UPDATE` kilidi) ve `ListingPhotoDatabaseChecks` |
| **Berna Kalkan** | Veri ve Durum | Kayıp-buluntu veri/durum kuralları, mobil entegrasyon ve API durum uyumu |

---

## 🌐 Fotoğraf ve Durum Uçları (Hafta 6)

| Yöntem | Endpoint | Yetki | Açıklama |
|---|---|---|---|
| `POST` | `/api/ilanlar/{id}/fotograf` | İlan Sahibi (Bearer) | Kayıp veya buluntu ilanına tek JPEG/PNG/WebP fotoğrafı (maks. 5 MiB) yükler (`201 Created`). Sosyal ilanda `404`, mevcut fotoğraf varsa `409`, geçersiz türde `415`, boyutta `413` döner. |
| `GET` | `/api/ilanlar/{id}/fotograf` | Öğrenci / Yönetici (Bearer) | Görünür kayıp/buluntu ilanının fotoğrafını özel Storage'dan okur (`nosniff`). |
| `DELETE` | `/api/ilanlar/{id}/fotograf` | İlan Sahibi (Bearer) | İlanın fotoğraf kaydını ve Storage nesnesini kaldırır (`204 No Content`). |
| `GET` | `/Ilanlar/{id}/Fotograf` | Web Oturumu (Cookie) | Web arayüzündeki ilan kartları ve detay ekranı için özel Storage fotoğrafını sunar. |
| `POST` | `/Ilanlar/DurumGuncelle/{id}` | İlan Sahibi (Cookie + CSRF) | Kayıp/buluntu ilanının durumunu `Cozuldu` veya tekrar `Aktif` olarak günceller; sahip dışında `403 Forbidden` döner. |
| `POST` | `/Ilanlar/FotografSil/{id}` | İlan Sahibi (Cookie + CSRF) | Web detay ekranından ilanın mevcut fotoğrafını kaldırır. |

---

## 🖥️ Web Arayüz ve Doğrulama Kuralları

1. **İsteğe Bağlı Tek Fotoğraf (`/Ilanlar/Yeni` ve `/Ilanlar/Duzenle/{id}`):**
   - Yalnızca `Kayip` ve `Buluntu` türlerinde fotoğraf yükleme kutusu açılır; `Sosyal` seçildiğinde otomatik gizlenir ve sunucu tarafında da sosyal ilana fotoğraf eklenmesi reddedilir.
   - Dosya boyutu en fazla **5 MiB** (`5.242.880` bayt) olabilir; uzantı, MIME türü ve dosya başlığı (magic bytes) birlikte doğrulanarak yalnızca gerçek **JPEG, PNG ve WebP** görseller kabul edilir.
   - İlan silindiğinde hem veritabanı kaydı hem de Supabase Storage üzerindeki fotoğraf nesnesi birlikte temizlenir.
2. **Kayıp-Buluntu Etiketleri & Çözüldü Durumu:**
   - Aktif kayıp ilanları **Aranıyor**, buluntu ilanları **Sahibini Bekliyor**, çözülenler ise **Çözüldü** rozetiyle gösterilir.
   - Yalnızca ilan sahibi kendi kayıp/buluntu ilanını **Çözüldü Olarak İşaretle** veya **Yeniden Aktif Et** ile güncelleyebilir (`Sosyal` buluşmalarda çözüldü durumu kullanılmaz).
   - `/Ilanlar` sayfasında birleşik **Kayıp & Buluntu** sekmesi ve **Durum (`Aktif` / `Cozuldu`)** filtresi sunulur.

---

## 🧪 Doğrulama Testleri

```powershell
dotnet run --project tests/FixCampus.ListingChecks
dotnet run --project tests/FixCampus.AuthChecks
dotnet run --project tests/FixCampus.AuthorizationChecks
dotnet run --project tests/FixCampus.DatabaseChecks -- --model-only
```
