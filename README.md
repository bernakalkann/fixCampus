# fixCampus &bull; Kampüs İlan ve Sosyal Radar Platformu

**BLM4581 Ağ Tabanlı Teknolojiler ve Uygulamaları &bull; Dönem Projesi (2026–2027 Güz Yarıyılı)**

---

## 📌 Proje Hakkında
fixCampus; üniversite öğrencilerinin kampüs içinde sosyal buluşmalar organize edebileceği ("Sosyal Radar") ve kayıp-buluntu eşyalarını tek noktadan fotoğraflı ve çözüldü takipli olarak paylaşabileceği ("Kayıp & Buluntu") modern bir kampüs portalıdır.

- **GitHub Deposu:** [https://github.com/bernakalkann/fixCampus.git](https://github.com/bernakalkann/fixCampus.git)
- **Drive Klasörü:** [fixCampus Google Drive Klasörü](https://drive.google.com/drive/folders/1tOCk6avpzkecFvXFqZBoqK-UEW7HGLNB?usp=sharing)

---

## 👥 Proje Ekibi & Liderlik Dağılımı

| Ad Soyad | Öğrenci No | GitHub | Liderlik Haftaları | Temel Görev Kapsamı |
| :--- | :--- | :--- | :--- | :--- |
| **Berna Kalkan** | 22290948 | [@bernakalkann](https://github.com/bernakalkann) | 7, 8 ve 9. Haftalar | Veri modeli, Supabase Auth/Profil, CRUD API, Katılım/Yönetim API |
| **Berke Mahmut Acar** | 22290455 | [@berke1227](https://github.com/berke1227) | 4, 5 ve 6. Haftalar | **Web İskeleti**, Giriş Formları, İlan Sayfaları, Arama & Buluşma Ekranı, Mobil Uyum |
| **Zülfikar Durak** | 22290590 | [@zulficon](https://github.com/zulficon) | 1, 2 ve 3. Haftalar | **API İskeleti**, Rol Kontrolü, Doğrulama Kuralları, İlanlarım, Fotoğraf API |

---

## 🛠️ Kullanılan Teknolojiler
- **Çatı:** ASP.NET Core (MVC + Web API)
- **Arayüz & Tasarım:** Bootstrap 5, Plus Jakarta Sans, Bootstrap Icons, Sade & Kurumsal CSS Tasarım Sistemi
- **Veritabanı (Ortak):** PostgreSQL (Supabase) + Entity Framework Core (Npgsql)
- **API Dokümantasyonu:** Swagger / OpenAPI
- **Harici Entegrasyonlar:** Supabase Auth (Kimlik doğrulama) & Supabase Storage (Fotoğraf saklama)

---

## 🚀 Hafta 1 Kapsamında Tamamlanan Çalışmalar

### 1. API İskeleti & Servisler (Zülfikar Durak)
- [x] ASP.NET Core API iskeleti ve `src/FixCampus.Web` proje/solution (`fixCampus.slnx`) mimarisi kuruldu.
- [x] OpenAPI ve etkileşimli Swagger arayüzü yapılandırıldı.
- [x] Sistem sağlık kontrolü (`GET /api/durum`) ve örnek ilan akışı (`GET /api/ornek/ilanlar`) endpointleri hazırlandı.

### 2. Web İskeleti & Ekran Tasarımları (Berke Mahmut Acar)
- [x] **Sade Tasarım Sistemi & CSS (`wwwroot/css/site.css`):**
  - Sade, kurumsal ve nötr renk paleti, modern tipografi ve esnek bileşenler.
- [x] **Genel Layout (`Views/Shared/_Layout.cshtml`):**
  - Sade marka başlığı, menü navigasyonu (`Ana Sayfa`, `Sosyal Radar`, `Kayıp & Buluntu`, `Tüm İlanlar`).
  - Menü barının sağına, aksiyon butonlarının soluna entegre edilen ilan filtreleme ve arama çubuğu.
  - Sadeleştirilmiş alt bilgi (Footer) alanı.
- [x] **Ana Sayfa Yapısı (`Views/Home/Index.cshtml`):**
  - Proje tanıtımı, hedefleri ve planlanan modüllerin görev tanımları.
- [x] **Ekran Akışları İskeletleri:**
  - `Views/Home/Radar.cshtml` (Sosyal Radar ekranı ve yeni buluşma formu alanı).
  - `Views/Home/LostFound.cshtml` (Kayıp & Buluntu eşya ekranı ve ilan formu alanı).
  - `Views/Home/Ads.cshtml` (Menü filtresiyle senkronize çalışan tam genişlikli ilan akışı ve sayfalama).

---

### 3. Veri Modeli (Berna Kalkan)
- Altı model sınıfı: Profil, Kategori, Ilan, Katilim, IlanFotografi ve Sikayet.
- EF Core DbContext ile tablo ilişkileri, alan uzunlukları ve veri kısıtları.
- Tekrar katılımı ve ilan başına birden fazla fotoğrafı önleyen benzersiz indeksler.

Ayrıntılar: [Hafta 1 veri modeli](docs/hafta-01-veri-modeli.md).

---

## 💻 Temiz Kurulum, Yapılandırma, Migration ve Çalıştırma (Hafta 8–9)

Gereksinimler: **.NET 10 SDK** (`global.json`: `10.0.100` / CI: `10.0.113`), **Git** ve ortak **Supabase** proje ayarları.

1. **Derleme ve EF Core aracı:**
   ```sh
   dotnet tool restore --tool-manifest dotnet-tools.json
   dotnet restore fixCampus.slnx
   dotnet build fixCampus.slnx --no-restore
   ```
2. **Gizli yapılandırma (`.NET User Secrets` — değerler repoya yazılmaz):**
   ```sh
   dotnet user-secrets set "ConnectionStrings:Supabase" "Host=<HOST>;Port=<PORT>;Database=postgres;Username=<USER>;Password=<PASSWORD>;SSL Mode=VerifyFull" --project src/FixCampus.Web
   dotnet user-secrets set "Supabase:Url" "https://<PROJE>.supabase.co" --project src/FixCampus.Web
   dotnet user-secrets set "Supabase:PublishableKey" "<PUBLISHABLE_KEY>" --project src/FixCampus.Web
   dotnet user-secrets set "Supabase:StorageSecretKey" "<STORAGE_SECRET_KEY>" --project src/FixCampus.Web
   ```
   *(Ortam değişkeni karşılıkları: `ConnectionStrings__Supabase`, `Supabase__Url`, `Supabase__PublishableKey`, `Supabase__StorageSecretKey`, opsiyonel `Supabase__PhotoBucket` — varsayılan `ilan-fotograflari` private bucket, max 5 MiB, JPEG/PNG/WebP.)*
3. **EF Core migration uygulama (ortak DB’de 1 kez):**
   ```sh
   dotnet ef migrations has-pending-model-changes --project src/FixCampus.Web
   dotnet ef database update --project src/FixCampus.Web
   ```
4. **Örnek kategoriler ve final demo verisi (opsiyonel, idempotent):**
   Supabase SQL Editor’da [docs/hafta-09-ornek-veri.sql](docs/hafta-09-ornek-veri.sql) çalıştırılabilir. Ayrıntılı temiz kurulum ve final provası rehberi: [Hafta 8–9 Kurulum ve Örnek Veri](docs/hafta-08-09-kurulum-ve-ornek-veri.md).
5. **Uygulamayı başlatma:**
   ```sh
   dotnet run --project src/FixCampus.Web --launch-profile http
   ```

Uygulama yerel ortamda açıldığında:
- **Web Portalı & Sayfalar:** `http://localhost:5168/`
- **Swagger UI:** `http://localhost:5168/swagger`
- **OpenAPI Belgesi:** `http://localhost:5168/openapi/v1.json`

### API Endpointleri

| Adres | Açıklama |
|---|---|
| `GET /api/durum` | Uygulamanın çalıştığını bildirir (herkese açık). |
| `POST /api/auth/kayit`, `giris`, `yenile`, `cikis` | Supabase Auth vekil uçları (hız sınırlı). |
| `GET/PUT /api/profil` | Oturumlu kullanıcının profil okuma/güncelleme uçları. |
| `GET/POST/PUT/DELETE /api/kategoriler` | Kategori listeleme (öğrenci) ve CRUD (yalnız yönetici; geçersiz türde `400`, çakışmada `409`). |
| `GET/POST/PUT/DELETE /api/ilanlar`, `/sayfali`, `/benim` | Filtreli/sayfalı ilan CRUD (geçersiz türde `400`, sahip dışında `403`). |
| `PUT /api/ilanlar/{id}/cozuldu`, `/aktif` | Kayıp/buluntu durum geçişleri (yalnız sahip). |
| `PUT/DELETE /api/ilanlar/{id}/katilim`, `GET /katilimcilar` | Sosyal buluşma katılımı ve sahip-özel katılımcı listesi. |
| `GET/POST/DELETE /api/ilanlar/{id}/fotograf` | Kayıp/buluntu tek fotoğraf saklama (max 5 MiB). |
| `POST /api/sikayetler` | Öğrenci ilan şikâyet ucu (`204`, tekrar `409`). |
| `GET/PUT /api/yonetim/sikayetler` | Yönetici şikâyet inceleme ve ilan gizleme (`Yonetici`). |
| `/swagger` | Etkileşimli Swagger API dokümantasyonu (Bearer Authorize). |

### Hafta 8 & 9 — API Düzeltme, Kurulum ve Örnek Veri (Berna Kalkan)
- `GET /api/kategoriler`, `GET /api/ilanlar`, `GET /api/ilanlar/sayfali` ve `GET /api/ilanlar/benim` uçlarında geçersiz `tur` filtresi artık sessiz boş liste yerine kontrollü `400 BadRequest` döner; geçerli tür adları büyük/küçük harf duyarsız normalleştirilir.
- `GET/PUT /api/profil` uçlarında eksik/bozuk kullanıcı kimliği için güvenli `401 Unauthorized` kontrolü eklendi.
- Temiz kurulum, migration, yapılandırma, Storage bucket ve final gösterim verisi rehberi ([docs/hafta-08-09-kurulum-ve-ornek-veri.md](docs/hafta-08-09-kurulum-ve-ornek-veri.md)) ile tekrar çalıştırılabilir örnek veri SQL betiği ([docs/hafta-09-ornek-veri.sql](docs/hafta-09-ornek-veri.sql)) eklendi.

## Supabase bağlantısı ve tek ilan demosu

İlk migration, gizli bağlantı ayarı ve veritabanından okunan örnek ilan eklendi.
Kurulum komutları: [Supabase ilk migration ve demo](docs/supabase-ilk-migration-demo.md).

Demo sayfası: http://localhost:5168/veritabani-ornek

API: GET /api/veritabani/ornek-ilan (Development). Mevcut sabit örnek API değişmedi.

Canlı Supabase kurulumu için bağlantı ayarlarını yerelde tanımlayıp migration ve
demo komutlarını çalıştırmak gerekir; bu ortamda derleme/canlı bağlantı doğrulanmadı.


## Hafta 2 — Rol ve yetki kontrolü (Zülfikar Durak)

Uygulama rolü, Supabase'in doğruladığı kullanıcı kimliğiyle `Profiller.Rol`
alanından okunur. İstek gövdesi, başlık veya kullanıcı metadatasındaki rol
bilgisi yetki vermez. Rol değişikliği sonraki istekte geçerli olur.

| API | İzin |
|---|---|
| `GET /api/yetki/ogrenci` | Öğrenci veya yönetici |
| `GET /api/yetki/yonetici` | Yalnız yönetici |

Girişsiz/geçersiz oturum 401, yetersiz ya da tanımsız rol 403 döner. Auth veya
rol veritabanı erişimi kesilirse kontrollü JSON 503 döner; erişim verilmez.
İlk profilini oluşturacak kullanıcının `PUT /api/profil` akışı yalnızca geçerli
oturum gerektirir; henüz profili olmadığı için kilitlenmez.

Swagger'da **Authorize** alanına giriş yanıtındaki `access_token` değerini
vererek korunan uçları deneyebilirsiniz. Kayıt/giriş ve sabit örnek API'ler
herkese açık kalır. Yönetim işlevleri sonraki haftalarda bu politikaları kullanır.

Harici servise veya veritabanına yazmadan doğrulama:

```powershell
dotnet build fixCampus.slnx
dotnet run --project tests/FixCampus.AuthChecks
dotnet run --project tests/FixCampus.AuthorizationChecks
```

Kontroller gerçek HTTP hattında öğrenci/yönetici erişimini, rol/kimlik taklidini,
eksik profili, rol değişikliğini, servis kesintisini ve Swagger izinlerini sınar.

---

## 🚀 Hafta 3 — İlan CRUD API, Doğrulama ve Web İlan Sayfaları (Zülfikar Durak)

Platformun temel işlevi olan kampüs ilanlarının (Sosyal Radar buluşmaları ve Kayıp & Buluntu eşya duyuruları) uçtan uca yönetimi, tam CRUD API'si, iş doğrulama kuralları ve web sayfaları tamamlandı.

### Eklenen Yetenekler & Görev Dağılımı

1. **CRUD REST API & Swagger (Berna Kalkan):**
   - `GET /api/ilanlar`: Tür, kategori, arama metni ve sayfalama destekli ilan listesi.
   - `GET /api/ilanlar/{id}`: Detaylı ilan bilgisi (sahip, kategori, katılımcı sayısı).
   - `POST /api/ilanlar`: Oturum açmış kullanıcının kimliğiyle yeni ilan oluşturma.
   - `PUT /api/ilanlar/{id}`: İlan güncelleme (yalnızca ilan sahibi düzenleyebilir).
   - `DELETE /api/ilanlar/{id}`: İlan silme (yalnızca ilan sahibi silebilir).
   - `GET /api/kategoriler`: Türe göre kategorileri getirme.

2. **Web Arayüz Akışları (Berke Mahmut Acar):**
   - `IlanlarController` (`[Authorize]`) ve modern Bootstrap 5 Razor görünümleri:
     - `Views/Ilanlar/Index.cshtml`: Filtreli ve sayfalanmış ilan akışı.
     - `Views/Ilanlar/Detay.cshtml`: İlan detay sayfası ve sahiplik butonları (`Gizli` ilanlar açılmaz).
     - `Views/Ilanlar/Yeni.cshtml`: Dinamik tür ve kategori seçimli ilan verme formu.
     - `Views/Ilanlar/Duzenle.cshtml`: İlan güncelleme formu (gelecek buluşma tarihi doğrulamalı).
     - `Views/Ilanlar/Benim.cshtml`: Kullanıcının kendi ilanlarını yönetebileceği panel.

3. **İş Doğrulama Kuralları ve Sahiplik Kontrolü (Zülfikar Durak):**
   - **Tarih Kuralı:** Sosyal ilanlarda (hem oluşturma hem güncellemede) `BulusmaTarihi` zorunludur ve gelecek bir zaman olmalıdır; kayıp ve buluntu ilanlarında buluşma tarihi kabul edilmez (`null` zorunludur).
   - **Kategori Uyumu:** Seçilen kategorinin türü ile ilanın türü eşleşmelidir.
   - **Metin Sınırları:** Başlık 2–150 karakter, açıklama 1–3000 karakter, yer 1–200 karakter.
   - **Sahiplik (403 Forbidden):** Başka bir kullanıcının ilanını düzenleme veya silme denemeleri `403 Forbidden` ile engellenir.

### Hafta 3 Testlerini Çalıştırma

```powershell
dotnet run --project tests/FixCampus.ListingChecks
```

---

## 🚀 Hafta 4 — Kategori, Metin Arama, Sayfalama ve İlanlarım

fixCampus platformunda ilan keşif deneyimi ve kişisel ilan yönetimi tamamlanmıştır. Kullanıcıların kampüs içindeki sosyal buluşmaları ve kayıp/buluntu duyurularını kategori, ilan türü ve serbest metin arama yoluyla saniyeler içinde bulabilmesi sağlanmış; sayfalama yapısı optimize edilmiştir. Ayrıca öğrencilerin kendi oluşturdukları ilanları tek ekrandan istatistikleri ve durumlarıyla takip edebileceği, filtreleyip yönetebileceği "İlanlarım" paneli devreye alınmıştır.

### Eklenen Yetenekler & Görev Dağılımı

1. **Arama & Filtreleme Ekranı (Berke Mahmut Acar):**
   - `Views/Ilanlar/Index.cshtml`: Modern arama formu, hızlı tür seçimi butonları (Sosyal Radar, Kayıp Eşya, Buluntu Eşya, Tüm İlanlar), aktif filtre rozetleri ve filtreleri tek tıkla sıfırlama.
   - Sayfalama (Pagination): Arama ve filtre sorgu parametrelerini (`tur`, `kategoriId`, `q`) koruyan sayfalar arası akıcı gezinme.
   - Mobil uyumlu, responsive ve hover efektli ilan kartları.

2. **Sorgular & API İyileştirmeleri (Berna Kalkan):**
   - `GET /api/ilanlar/sayfali`: toplam kayıt/sayfa bilgisi, ortak Türkçe/çok kelimeli arama ve mobil ekran sorguları.
   - [Berna'nın 4. hafta sorgu ve doğrulama belgesi](docs/hafta-04-berna-sorgular.md).
   - `GET /api/ilanlar`: `tur`, `kategoriId`, `q` (büyük/küçük harf duyarsız başlık, açıklama ve yer araması), `sayfa` ve `sayfaBoyutu` filtreleme ve sayfalama parametreleri.
   - `GET /api/ilanlar/benim`: Giriş yapmış kullanıcının kendi aktif ilanlarını listeleme ucu (`tur` filtreleme destekli).
   - `GET /api/kategoriler`: Türe göre kategori filtreleme desteği.

3. **Kişisel Yönetim Paneli — İlanlarım (Zülfikar Durak):**
   - `Views/Ilanlar/Benim.cshtml` ve `IlanlarController.Benim`: Toplam ilan, Sosyal Radar ve Kayıp & Buluntu özet sayaçları.
   - Tür sekmeleri (Tümü, Sosyal, Kayıp, Buluntu), durum rozetleri (`Aktif`, `Cozuldu`), detay inceleme, düzenleme ve modal onaylı silme kontrolleri.

4. **Çift Hesap Simülasyonu & İlk Gösterim (Demo):**
   - İki farklı öğrenci hesabı üzerinden ilan oluşturma, arama, filtreleme, detay inceleme, sahiplik sınırları (403 Forbidden) ve kişisel ilan listesi izolasyonu uçtan uca doğrulanmıştır.

### Hafta 4 Testlerini Çalıştırma

```powershell
dotnet run --project tests/FixCampus.ListingChecks
```

---

## 🚀 Hafta 5 — Buluşmalara Yer, Tarih ve Saat Ekleme, Katılım İşlemleri ve Süre Kuralı (Berke Mahmut Acar)

Sosyal Radar buluşmaları için yer/tarih/saat formu, "Geliyorum" ve "Katılımı Geri Al" işlemleri, mükerrer katılım engeli ve süresi dolan sosyal buluşmaların ortak akıştan gizlenmesi tamamlandı.

### Eklenen Yetenekler & Görev Dağılımı

1. **Buluşma Formu & Web Arayüzü (Berke Mahmut Acar):**
   - `Views/Ilanlar/Yeni.cshtml` & `Duzenle.cshtml`: Hızlı kampüs konumu seçicileri ve ayrı **Buluşma Tarihi** / **Buluşma Saati** alanları (geçmiş tarih korumalı, geriye uyumlu model bağlama).
   - `Views/Ilanlar/Detay.cshtml` & `IlanlarController`: **Geliyorum** (`POST /Ilanlar/Katil/{id}`) ve **Katılımı Geri Al** (`POST /Ilanlar/Ayril/{id}`) akışları, kartlarda **Katılıyorsun** rozeti, konumlarda Google Maps **Haritada gör** linki ve yalnızca ilan sahibine katılımcı listesi görünümü.
   - `Views/Home/Index.cshtml`, `Radar.cshtml`, `LostFound.cshtml`: İlan verme kısayolları doğrudan `/Ilanlar/Yeni` sayfasına bağlandı.
2. **Katılım REST API, Harita Linki & Android Testleri (Berna Kalkan):**
   - `PUT /api/ilanlar/{id}/katilim` ve `DELETE /api/ilanlar/{id}/katilim`: Transaction ve `FOR SHARE` satır kilidi ile idempotent/çakışmasız katılım ve geri alma (`ListingResponse` üzerinde `katilimciSayisi` ve `katiliyor`).
   - `GET /api/ilanlar/{id}/katilimcilar`: Yalnızca ilan sahibine katılımcı profilleri (`AdSoyad`, `Bolum`, `Sinif`); sahip dışında `403 Forbidden`.
   - `ListingMapLink` (`haritaUrl`), geliştirme ortamı için `LocalFlutterCors` ve Pixel 7 Android emülatörü canlı kullanıcı testi ([Hafta 5 Android testi](docs/hafta-05-android-canli-test.md)).
3. **Süre Kuralı (Zülfikar Durak):**
   - `ListingQueries.Filter` (`visibleAtUtc`): Süresi dolmuş (`BulusmaTarihi <= now`) veya tarihsiz Sosyal buluşmalar ortak akıştan (`GET /api/ilanlar`, `GET /api/ilanlar/sayfali`, `/Ilanlar`) filtrelenir; veritabanı kaydı ve sahibinin `/Ilanlar/Benim` görünümü korunur.

### Hafta 5 Testlerini Çalıştırma

```powershell
dotnet run --project tests/FixCampus.ListingChecks
dotnet run --project tests/FixCampus.AuthChecks
dotnet run --project tests/FixCampus.AuthorizationChecks
dotnet run --project tests/FixCampus.DatabaseChecks -- --model-only
```

### Mobil geri bildirimleri ve canlı katılımcı kontrolü

Flutter Radar, ortak API'nin katılım ve katılımcı listesi uçlarını kullanır.
Katılımcı listesini yalnızca ilan sahibi okuyabilir. FixCampus.LiveChecks,
GET /api/ilanlar/{id}/katilimcilar için OpenAPI/Bearer, 401/403, liste içeriği,
katılımın geri alınması ve 404 senaryolarını da doğrular.

İki mevcut öğrenci test hesabıyla yerel API üzerinde çalıştırma:

```sh
dotnet run --project tests/FixCampus.LiveChecks -- http://127.0.0.1:5168
```

[Android canlı test gözlemleri ve geri bildirim düzeltmeleri](docs/hafta-05-android-canli-test.md)
iki depoda birlikte tutulur. Türkçe karakterlerin klavyeden girilmesi cihazda yeniden kontrol edilmelidir.

## Hafta 6 — Kayıp-buluntu etiketleri ve ilan durumu (Berna Kalkan)

İlan sahibi, **İlanlarım** sayfasından veya ilan detayından aktif Kayıp veya Buluntu ilanını
**Çözüldü olarak işaretle** işlemiyle kapatabilir. Çözülen ilan listelerde
görünür kalır ve “Çözüldü” etiketi alır. İlan sahibi **Yeniden aktif et**
işlemiyle ilanı geri açabilir. İki işlem de onay gerektirir. Flutter bu işlemleri
`PUT /api/ilanlar/{id}/cozuldu` ve `PUT /api/ilanlar/{id}/aktif` üzerinden
yapar. API, başarıda güncel ilanı döndürür ve aynı isteğin tekrarlanmasını
destekler.

## Hafta 7 — Yönetim API’si (Berna Kalkan)

Yönetim uçları, sunucuda doğrulanan `Yonetici` rolüyle korunur. Kategori uçları
ekleme, düzenleme ve silmeyi destekler; ilanı bulunan kategorinin türü
değiştirilemez ve kullanılan kategori silinemez. Aynı türde yinelenen kategori
adı `409 Conflict` döndürür.

`GET /api/yonetim/sikayetler?durum=Bekliyor` bildirimleri ilan ve kullanıcı
bilgileriyle listeler. `PUT /api/yonetim/sikayetler/{id}` gövdesindeki
`{ "gizle": true }` bildirimi incelendi olarak kapatır ve ilanı gizler;
`false` yalnızca bildirimi kapatır. Gizlenen ilanlar ortak API akışında
gösterilmez. Flutter tarafında bu uçları `ApiAdminService` kullanır.

### Hafta 7 — Web Yönetici Paneli Ekranı (Berke Mahmut Acar)

- **Canlı Yönetici Paneli (`/Admin`):** Yalnızca `Yonetici` rolüne açık (`[Authorize(Roles = "Yonetici")]`, `NoStore` önbellek koruması ve tüm POST aksiyonlarında Anti-Forgery doğrulaması).
- **Bildirilen İlanları İnceleme:** `Bekleyen` / `İncelenenler` / `Tümü` sekmeleriyle canlı şikâyet kuyruğu; onay pencereli **İlanı Gizle** (`Durum = "Gizli"` + şikâyet `Incelendi`) ve **İlanı Koru** (yalnızca şikâyet `Incelendi`) aksiyonları.
- **Kategori Yönetimi:** Canlı ilan sayacıyla listeleme, tür filtresi, yeni kategori ekleme (`POST /Admin/AddCategory`), modal ile düzenleme (`POST /Admin/EditCategory` — ilanı olan kategoride yalnız ad güncellenebilir, tür kilitlenir) ve kullanılmayan kategori silme (`POST /Admin/DeleteCategory`).

### Hafta 8 — Web Mobil Ekran Uyumu ve Kullanım Akışları (Berke Mahmut Acar)

- **Özel Responsive Stil Katmanı (`wwwroot/css/responsive.css`):** `320px–430px` telefon ve `< 992px` tablet kırılımları için yatay taşma koruması (`overflow-x: clip`), `.text-truncate-2` / `.text-truncate-3` kart kırpmaları, tam genişlik mobil menü arama/aksiyon düzeni, `16px` mobil form girişleri ve `40px` dokunmatik buton hedefleri eklendi.
- **Mobil Kart Görünümleri & Akış Düzeltmeleri:** `Home/Index` akış filtreleri sarmalayan haplara (`.fc-filter-pills`) taşındı; `Ilanlar/Benim` ve `Admin/Index` ekranlarına telefonlar için yatay kaydırmasız mobil kart listeleri (`d-md-none`) eklendi; `Account/Profile` ekranındaki eski statik `Home/Ads` bağlantısı canlı `Ilanlar/Index` + `Ilanlar/Benim` kısayollarına düzeltildi; `Admin` çift uyarı tekrarı ve `Ilanlar/Detay` sekme başlığı giderildi.
- Ayrıntılı belge: [Hafta 8 — Web Mobil Ekran Uyumu ve Kullanım Akışı Kontrolü](docs/hafta-08-mobil-uyum.md).

### Hafta 9 — Web Kontrolü ve Final Gösterim Provası (Berke Mahmut Acar)

- **Canlı Profil İstatistikleri (`AccountController.PopulateProfileAsync`):** `/Account/Profile` üzerindeki *Aktif İlanlarım*, *Katıldığım Buluşmalar* ve *Çözülen Kayıp/Buluntu* sayaçları canlı veritabanı sorgularına bağlandı; statik tarih ifadesi temizlendi.
- **Eski Statik Rota Yönlendirmeleri (`HomeController`):** `/Home/Radar`, `/Home/LostFound` ve `/Home/Ads` rotaları eski 1. hafta statik görünümleri yerine doğrudan canlı `/Ilanlar` filtre akışlarına yönlendirildi.
- **Son Form & Güvenlik Cilaları:** `Detay.cshtml` fotoğraf silme düğmesine onay penceresi eklendi; `Login`, `Register` ve `ForgotPassword` ekranlarının mobil boşlukları ve yönetici/öğrenci sekme simgesi senkronizasyonu düzeltildi.
- **Otomatik Final Kontrolü:** `FinalWebChecks` (otomatik MVC rota/yetki/görünüm doğrulaması) eklendi ve canlı öğrenci/yönetici final provası tamamlandı. Ayrıntılı belge: [Hafta 9 — Web Kontrolü ve Final Gösterim Provası](docs/hafta-09-web-kontrolu.md).

## Hafta 6 — İlan fotoğrafı API’si (Zülfikar Durak)

Kayıp ve buluntu ilanlarına JPEG, PNG veya WebP biçiminde **tek fotoğraf**
eklenebilir. Üst sınır 5 MiB (5.242.880 bayt). İlan sahibi fotoğrafı yükleyip
silebilir. Oturum açan kullanıcılar görünür ilanların fotoğraflarını okuyabilir.

| İşlem | Uç | Sonuç |
|---|---|---|
| Yükleme | `POST /api/ilanlar/{id}/fotograf` | `multipart/form-data`, alan `dosya`. `201` ve `fotografUrl`. |
| Görüntüleme | `GET /api/ilanlar/{id}/fotograf` | Fotoğraf içeriği. Görünür bir fotoğraf bulunamazsa `404`. |
| Silme | `DELETE /api/ilanlar/{id}/fotograf` | `204`. |

Swagger’da **Authorize** ile öğrenci Bearer belirteci girilir. İlan yanıtındaki
`fotografUrl` göreli bir API adresidir ve API üzerinden okunurken aynı Bearer
başlığı gönderilir. MVC ilan detayı mevcut web oturumuyla resmi açar.
Mevcut fotoğraf varsa yükleme `409` döner. Değiştirmek için önce eski fotoğrafı kaldırın.

Supabase Storage’da `ilan-fotograflari` adlı **private** bucket oluşturun.
Bucket boyut sınırını 5 MiB, izinli MIME türlerini `image/jpeg`, `image/png`
ve `image/webp` olarak ayarlayın. Farklı bir ad için `Supabase:PhotoBucket`
değerini ayarlayabilirsiniz. `Supabase:Url` yanında sunucu tarafında
`Supabase:StorageSecretKey` gerekir. Geliştirmede bu değeri .NET User Secrets’a,
dağıtımda `Supabase__StorageSecretKey` ortam değişkenine ekleyin.
İlan başına tek fotoğraf için mevcut `IlanFotograflari` tablosu kullanılır.

### Hafta 6 — Web İlan Formu, Kayıp-Buluntu Etiketleri ve Çözüldü Akışı (Berke Mahmut Acar)

- **Fotoğraflı İlan Oluşturma & Düzenleme (`/Ilanlar/Yeni` ve `/Ilanlar/Duzenle/{id}`):**
  - `Kayip` ve `Buluntu` türlerinde `multipart/form-data` üzerinden isteğe bağlı **tek fotoğraf** seçimi (JPEG, PNG, WebP ve en fazla 5 MB; hem istemci önizleme/doğrulama hem sunucu magic-byte doğrulaması).
  - Düzenleme ekranında mevcut fotoğrafı görüntüleme, yeni fotoğrafla değiştirme veya **Fotoğrafı Kaldır** seçeneği; detay ekranından tek tıkla fotoğraf kaldırma (`POST /Ilanlar/FotografSil/{id}`).
  - Fotoğraflar `GET /Ilanlar/{id}/Fotograf` ucu üzerinden yalnızca oturum açmış web kullanıcılarına güvenli biçimde sunulur.
- **Kayıp-Buluntu Etiketleri & Çözüldü Durumu:**
  - İlan kartlarında ve detay sayfasında net **Kayıp Eşya (Aranıyor)**, **Buluntu Eşya (Sahibini Bekliyor)** ve **Çözüldü** durum rozetleri.
  - İlan sahibinin kayıp/buluntu ilanını detay veya İlanlarım sayfasından onaylı biçimde **Çözüldü olarak işaretle / Yeniden aktif et** (`POST /Ilanlar/Cozuldu/{id}` & `POST /Ilanlar/Aktif/{id}`) aksiyonu.
  - `/Ilanlar` üzerinde birleşik **Kayıp & Buluntu** (`kayipBuluntu=true`) ve **Durum (`Aktif` / `Cozuldu`)** filtreleri.
- Ayrıntılı belge: [Hafta 6 — Kayıp-Buluntu Etiketleri, Çözüldü Durumu ve Tek Fotoğraf](docs/hafta-06-kayip-buluntu-fotograf.md).

## Hafta 8 — Web hata akışları (Zülfikar Durak)

| Kontrol | Beklenen sonuç |
|---|---|
| Oturum açmadan `/Ilanlar/Benim` sayfasına git | Girişten sonra aynı sayfa açılır. Oturumsuz form gönderimi ve kategori isteği `401` döndürür. |
| Öğrenci hesabıyla `/Admin` sayfasını aç | Erişim engellenir. Yetki sayfası `403` döndürür ve ana sayfaya dönüş sunar. |
| Olmayan bir ilanı aç | `404` ekranından ilan listesine dönülebilir. |
| Yeni ilan veya düzenleme formunda başlığı boş gönder | Sunucu `400` döndürür. Metin alanları korunur, hatalı kayıt yazılmaz. Fotoğraf varsa tekrar seçilir. |
| Kategori yüklenirken bağlantıyı kes, sonra tekrar dene | Eski kategori temizlenir. Kategoriler yüklenene kadar gönderim kapalı kalır. |
| Oturum doğrulama hizmeti kesildiğinde korumalı sayfayı aç | `503` ekranı tekrar deneme seçeneği sunar. Yetki verilmez. |

Supabase bağlantısı veya yayınlanabilir anahtarı tanımlıysa web girişi gerçek hesap gerektirir.
Yerel demo oturumu yalnızca iki ayarın da tanımsız olduğu `Development` ortamında kullanılabilir.

`dotnet run --project tests/FixCampus.AuthorizationChecks` komutu oturum ve HTTP hata yanıtlarını,
`node --test tests/web-errors.test.mjs` komutu ise zaman aşımı, geçersiz JSON ve kategori seçimlerini sınar.
Formların veritabanına etkisi `FixCampus.DatabaseChecks` içinde boş bir `fixcampus_test` veritabanıyla denetlenir.

## Hafta 9 — API kontrolü (Zülfikar Durak)

Web projesini `Development` ortamında `dotnet run --project src/FixCampus.Web --launch-profile http -- --Demo:Seed=false` ile başlatın.
İkinci terminalde aşağıdaki kontrollerden birini çalıştırın.

| Komut | Kapsam |
|---|---|
| `dotnet run --project tests/FixCampus.LiveChecks -- --swagger-only` | Hesap istemeden API durumu, Swagger, Bearer/JWT, yanıt kodları ve fotoğraf formu |
| `dotnet run --project tests/FixCampus.LiveChecks` | İki öğrenciyle profil güncelleme, arama, kategori filtresi, sayfalama, ilan CRUD, İlanlarım, katılım, durum, şikâyet ve yetki kontrolleri |
| `dotnet run --project tests/FixCampus.LiveChecks -- --full` | Önceki kontroller, fotoğraf yükleme/indirme/silme, yöneticiyle şikâyet inceleme ve kategori CRUD |

Varsayılan adres `http://127.0.0.1:5168`. Farklı bir yerel adresi `--` sonrasında seçeneklerden önce yazabilirsiniz.
Hesaplı modlar web uygulamasının bağlı olduğu veritabanına geçici kayıt yazar. İki farklı öğrenci test hesabı kullanın.
İlk öğrencinin adı `PUT /api/profil` ile geçici olarak değiştirilir ve eski değerine döndürülür.
Test yarıda kesilirse profil adını kontrol edin. `GET /api/ilanlar/sayfali` kontrolü üç deneme ilanını
tek tek sayfalarda arar ve kategori filtresiyle yalnızca kayıp ilanının döndüğünü doğrular.
Tam kontrol ayrıca bir yönetici test hesabı ve yapılandırılmış fotoğraf deposu gerektirir.
Şifreleri yalnızca terminal istediğinde girin. Araç açtığı oturumları kapatır ve oluşturduğu test kayıtlarını temizler.

Swagger provasında ilk öğrenciyle bir kayıp ilanı oluşturun. İkinci öğrenciyle aynı ilanı değiştirmeyi deneyin (`403`),
ardından `POST /api/sikayetler` ile bildirin (`204`). Yöneticiyle `GET /api/yonetim/sikayetler` listesinden
bu bildirimin kimliğini alın. `PUT /api/yonetim/sikayetler/{id}` için `{"gizle":false}` gönderin.
Kaydın `?durum=Incelendi` listesine geçtiğini gösterin. İlk öğrenciyle deneme ilanını silin.

Gizleme provası için silinebilir bir test veritabanında yeni bir ilan ve şikâyet oluşturun.
Yöneticiyle aynı inceleme isteğinde `{"gizle":true}` gönderin. Yanıtta `durum=Incelendi` ve
`ilanDurum=Gizli` görünmeli. Her iki öğrenci de `GET /api/ilanlar/{id}` için `404` almalı.
İlan sahibi gizli ilanı silemediğinden bu senaryo otomatik olarak yalnızca geçici PostgreSQL testinde çalışır.

`FixCampus.DatabaseChecks` iki hesaplı ve tam senaryoyu boş bir yerel `fixcampus_test` veritabanında da çalıştırır.
Bu testte gerçek HTTP ve PostgreSQL kullanılır. Supabase Auth ve Storage yanıtları yerel olarak taklit edilir.
