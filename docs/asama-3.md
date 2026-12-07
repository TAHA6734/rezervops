# Aşama 3: CI (testler, Actions, SonarCloud, GHCR)

Videodaki karşılığı: "kod her push'ta otomatik derlenir ve test edilir; test kırmızıysa merge yok".
Bu aşama iki parça: **3a testler** (bu belge), **3b CI workflow** (GitHub Actions, sonra eklenecek).
CI'ın "kırmızı/yeşil" kararı testlerden gelir. Önce test olmalı, sonra onları otomatik çalıştıran makine.

## 3a: Testler

### Ne yaptık
- Kökte `RezervOps.slnx` (.NET 10'un yeni solution biçimi): 2 servis + 3 test projesi. Kökten `dotnet test` hepsini çalıştırır.
- `tests/ReservationsApi.UnitTests` (18 test): doğrulama, e-posta normalleştirme, gece/tutar hesabı.
- `tests/ReservationsApi.IntegrationTests` (19 test): gerçek Postgres (Testcontainers) + gerçek uygulama, sahte mail servisi.
- `tests/MailServiceApi.UnitTests` (12 test): HTML şablonu (HtmlEncode, tr-TR tarih ve ₺), istek doğrulama.
- `frontend`: Vitest, `npm test` (19 test): `format.ts` ve `fieldForDetail`.
- **Küçük refactor:** `POST /api/reservations` içindeki doğrulama ve mail isteği oluşturma lambda'nın içindeydi; unit test
  edilemiyordu. `services/reservations-api/Endpoints/ReservationRules.cs`'e taşındı (`Validate`, `NormalizeEmail`,
  `ToMailRequest`). Davranış ve HTTP kodları aynı; integration testler bunu doğruluyor.
  `Program.cs` sonuna `public partial class Program;` eklendi (testteki `WebApplicationFactory<Program>` için).
- **Yeni eklenen** test paketleri tam sabit (`Version="4.0.4"`, `"vitest": "5.1.2"`; `^` ya da `*` yok). Frontend'in
  eski paketleri (`react`, `vite`...) `package.json`'da hâlâ `^` ile yazılı; onları sadece `package-lock.json` sabitliyor.
  Bu yüzden `npm ci` (lock dosyasına birebir uyar) kullanılmalı; lock'u yenileyen bir `npm install` sürümleri
  fark ettirmeden yükseltebilir.

### Test piramidi
```text
          /\        E2E (tarayıcıdan uçtan uca)      az, yavaş, kırılgan     → Aşama 5
         /  \
        /----\      Integration (API + gerçek DB)    orta: 19 test, ~3 sn
       /      \
      /--------\    Unit (saf fonksiyon)             çok, hızlı: 49 test, milisaniyeler
```
- **Alt katman** ucuz: DB yok, ağ yok. Bir hata olduğunda hangi fonksiyonun bozuk olduğu hemen belli olur.
- **Üst katman** pahalı ama daha çok güven verir: parçaların birlikte çalıştığını gösterir.
- Piramit şekli, "çoğu kontrolü ucuz katmanda yap, pahalı katmanda sadece birleşmeyi kontrol et" demek.

### Unit ve integration farkı (bu projeden)
| | Unit: `ToMailRequest_gece_ve_tutar` | Integration: `Ayni_oda_cakisan_tarih_409` |
|---|---|---|
| Ne çalışır | Tek bir C# fonksiyonu | HTTP → endpoint → EF Core → Postgres → hata kodu → 409 |
| Dış bağımlılık | Yok | Docker'da gerçek Postgres |
| Süre | < 1 ms | ~10 ms (+ container açılışı, bir kez) |
| Yakaladığı hata | 3 gece × 2500 ≠ 7500 | EXCLUDE kısıtı yoksa, 23P01 yakalanmıyorsa, migration eksikse |
| Yakalayamadığı | DB'nin ne yaptığı | Hatanın tam hangi satırda olduğu (daha geniş alan) |

409 kuralı **sadece veritabanında** (`no_overlapping_reservations` EXCLUDE kısıtı) yaşıyor; C# kodunda çakışma kontrolü yok.
Bu yüzden onu sadece integration testi doğrulayabilir.

### Neden InMemory değil, Testcontainers
EF Core'un InMemory sağlayıcısının da bir sorgu çeviri katmanı var, ama **SQL üretmez**; sorguyu bellekteki
koleksiyonlar üzerinde çalıştırır. Bilinmeyen bir C# metot çağrısını da bellekte çalıştırmaya izin verir. Sonuçları:
1. **Eski `IsFree` hatası büyük olasılıkla görünmez.** Aşama 1'de tarihli arama 500 veriyordu: EF, sorgunun içindeki
   C# metodunu (`IsFree`) SQL'e çeviremiyordu. InMemory'de bu metot bellekte çalıştırılabilir → test büyük olasılıkla
   **yeşil** geçer (denenmedi). Gerçekte (Postgres) **500**. Yani test, yakalaması gereken hatayı gizler.
2. **409 hiç oluşmaz.** EXCLUDE kısıtı Postgres özelliği (btree_gist). InMemory'de kısıt yok; çakışan rezervasyon 201 alır.
3. **Uygulama açılmaz.** `Program.cs` açılışta `Database.Migrate()` çağırıyor; bu ilişkisel veritabanı ister, InMemory'de hata fırlatır.

"Test yeşil ama canlıda bozuk" en kötü durumdur: yanlış güven verir. Gerçek Postgres ile test, canlıdaki davranışı test eder.

### Testcontainers nasıl çalışıyor
`tests/ReservationsApi.IntegrationTests/Infrastructure.cs`:
1. `dotnet test` başlar. xUnit, `[assembly: AssemblyFixture(typeof(ApiFixture))]` sayesinde ilk testten önce
   `ApiFixture.InitializeAsync`'i **bir kez** çağırır.
2. Testcontainers Docker'a `postgres:17-alpine` (compose ile aynı imaj) container'ını **rastgele boş bir portta** açtırır,
   hazır olmasını bekler. Rastgele port: compose'daki Postgres (5432) ile çakışmaz, ikisi aynı anda çalışabilir.
   Yanında küçük bir `testcontainers/ryuk` container'ı da açılır (bekçi, aşağıda).
3. `ApiFactory` (`WebApplicationFactory<Program>`) uygulamayı **bellekte** açar (gerçek port yok). Connection string
   container'ı gösterir. `Program.cs` normal akışıyla `Migrate()` çalıştırır: tablolar, seed (3 otel, 10 oda), btree_gist,
   EXCLUDE kısıtı. Yani test şeması, canlı şemayla aynı migration'lardan gelir.
4. Testler çalışır (19 test).
5. Son testten sonra `DisposeAsync`: uygulama kapanır, container durdurulup **silinir**.
6. **Ryuk:** test süreci çökerse (ya da Ctrl+C) `DisposeAsync` çalışmaz. Ryuk test sürecinin bağlantısını izler;
   bağlantı koparsa onun açtığı container'ları siler. Docker'da artık container birikmez.

**Testler arası veri izolasyonu:**
- Her testten önce `ResetAsync`: `TRUNCATE reservations RESTART IDENTITY`. Rezervasyonlar silinir, ID'ler 1'den başlar.
  Otel/oda seed'i kalır (migration'dan gelir, testler değiştirmiyor). Sahte mail handler da sıfırlanır.
- Tüm DB test sınıfları `[Collection("db")]` içinde. xUnit aynı collection'daki testleri **seri** çalıştırır. Paralel
  çalışsalar bir testin TRUNCATE'i başka testin verisini silerdi.
- Neden test başına yeni container değil: her container ~2-5 sn. Bir kez açıp tabloyu boşaltmak milisaniye sürer.
- Tarihler `bugün + 30 gün` gibi üretilir: "giriş bugünden önce olamaz" kuralına ve saat dilimi sınırına takılmaz.

### Mail servisi testte sahte
`FakeMailHandler` (bir `HttpMessageHandler`), `MailServiceClient`'ın HttpClient'ına takılır. Gerçek ağ isteği gitmez.
Üç modu var:
- `Ok`: 200 döner, gelen JSON gövdesini kaydeder. Test, gece ve tutarın doğru gittiğini kontrol eder.
- `Error`: 500 döner → rezervasyon yine 201 (mail yumuşak bağımlılık).
- `Hang`: hiç yanıt vermez → `Program.cs`'teki 3 sn HttpClient timeout'u gerçekten tetiklenir → yine 201.
  Bekleme `Task.Delay(Timeout.Infinite, cancellationToken)`: timeout token'ı iptal edince bekleme biter. Test bunu
  `HangCancelled` ile doğrular; testten sonra asılı görev kalmaz. Bu test bilinçli olarak ~3 sn sürer.

### Senaryolar (integration)
| Senaryo | Test |
|---|---|
| Tarihli otel ve oda araması 200 (IsFree regresyonu) | `Tarihli_otel_aramasi_200`, `Tarihli_oda_aramasi_200` |
| Dolu oda aramadan düşer; tüm odası dolu otel listeden düşer | `Dolu_oda_aramadan_duser`, `Tum_odalari_dolu_otel_listeden_duser` |
| Aynı oda çakışan tarih → 409 | `Ayni_oda_cakisan_tarih_409` |
| Yarı açık aralık: çıkış günü = yeni giriş → 201 | `Cikis_gunu_yeni_giris_olabilir_201` |
| İptal tarihi serbest bırakır; tekrar iptal 200 | `Iptal_tarihi_serbest_birakir` |
| 400: boş ad, bozuk e-posta, çıkış ≤ giriş, geçmiş giriş; aramada tek tarih | `Gecersiz_istek_400` (4 durum), `Aramada_tek_tarih_400` |
| Olmayan oda 404 | `Olmayan_oda_404` |
| `Location` başlığı + `GET /{id}`; olmayan id 404 | `Location_basligi_ve_GET_id` |
| Mail gövdesi (gece, tutar, otel, oda) | `Mail_istegi_gece_ve_tutar_dogru` |
| Mail 500 / timeout → yine 201 | `Mail_servisi_hata_verse_de_201`, `Mail_servisi_yanit_vermese_de_201` |
| Bozuk `MailService__BaseUrl` → uygulama açılmaz (fail-fast) | `Bozuk_MailService_BaseUrl_ile_uygulama_acilmaz` (2 durum) |

### Komutlar
```powershell
# Docker Desktop açık olmalı (integration testler container açar)
dotnet test                                            # kökten: 3 test projesi, 49 test
dotnet test tests/ReservationsApi.IntegrationTests     # sadece integration
dotnet test --collect:"XPlat Code Coverage"            # + coverage (coverlet collector)
cd frontend; npm test                                  # Vitest, 19 test
```
Coverage çıktısı: her test projesinde `TestResults/<guid>/coverage.cobertura.xml` (`.gitignore`'da). Yüzde,
dosyanın ilk satırındaki `line-rate` değeri.

### Gerçek sonuçlar (7 Aralık 2026)
| Proje | Test | Süre | Satır coverage | Dal coverage |
|---|---|---|---|---|
| ReservationsApi.UnitTests | 18 | ~0,1-0,3 sn | %13,4 (ReservationsApi) | %42,9 |
| ReservationsApi.IntegrationTests | 19 | ~3-4 sn | %96,0 (ReservationsApi) | %70,5 |
| MailServiceApi.UnitTests | 12 | ~0,1-0,3 sn | %49,5 (MailServiceApi) | %57,1 |
| frontend (Vitest) | 19 | ~0,3 sn | ölçülmedi | |

Süreler her çalıştırmada değişir (soğuk başlangıç, derleme önbelleği); yaklaşık değerlerdir. `dotnet test` toplam ~20 sn
(derleme ve container açılışı dahil). Coverage yüzdeleri `dotnet test --collect:"XPlat Code Coverage"` çıktısından.
- Unit'in %13'ü düşük görünüyor ama beklenen: sadece `ReservationRules`'u hedefliyor. Integration aynı projeyi %96 kapsıyor
  (migration kodu da sayılıyor, yüzdeyi biraz şişirir).
- MailServiceApi %49,5: `MailSender` (gerçek SMTP) ve `Program.cs` endpoint'i test edilmiyor. Mailpit'e karşı
  integration testi ileride eklenebilir.
- Coverage eşiği yok. 3b'de CI'da konacak.

### Testlerin yakaladığı / öğrettiği
- **`CreatedAt` hassasiyeti:** POST yanıtındaki `CreatedAt` .NET'in 100 ns hassasiyetinde, Postgres mikrosaniye saklıyor.
  Aynı kaydın GET yanıtı < 1 µs farklı. İlk yazılan "POST yanıtı = GET yanıtı" testi bu yüzden kırmızıydı. Uygulamada etkisi yok;
  test bu farkı kabul edecek şekilde yazıldı.
- **HtmlEncode ve Türkçe:** `WebUtility.HtmlEncode` ü/ö/ç gibi karakterleri `&#252;` yapıyor (ş/ğ/ı'yı yapmıyor).
  Tarayıcı doğru gösterir; test beklentisi buna göre.
- **`fieldForDetail` ve "tarih":** 409 metni ("...seçilen tarihlerde...") bu fonksiyona verilse `checkOut` döner. Ama
  fonksiyon sadece 400'lerde çağrılıyor, 409'un ayrı dalı var. Sorun yok, test bunu belgeliyor.
- **xUnit v3 ve .NET 10:** `xunit.v3` 4.x varsayılan olarak yeni test platformu (MTP) ile çalışıyor; .NET 10 SDK'da
  `dotnet test` bunu ek ayar olmadan reddetti. coverlet collector eski (VSTest) yolu istediği için `xunit.v3.mtp-off`
  paketi kullanıldı. MTP'ye geçiş ileride ayrı karar.

### Bilerek bozma deneyi: IsFree hatasını geri getir
Beklenen: tarihli arama testleri kırmızı (500 ≠ 200).
```powershell
git status                                              # temiz olmalı
git show 6d908c9 -- services/reservations-api/Endpoints/ApiEndpoints.cs | git apply -R -C1   # IsFree geri gelir
dotnet test tests/ReservationsApi.IntegrationTests      # KIRMIZI olmalı
git restore services/reservations-api/Endpoints/ApiEndpoints.cs                             # düzeltmeyi geri al
```
`-C1`: 6d908c9'dan sonra yakındaki satırlar (`.Produces...`) değişti, yama tam bağlamla uymuyor. `-C1` daha az bağlam satırıyla eşleştirir.

**Gerçek sonuç (Claude doğrulamak için çalıştırdı; Taha tekrarlayacak):**
```text
ReservationApiTests.Tarihli_otel_aramasi_200 [FAIL]          Expected: OK  Actual: InternalServerError
ReservationApiTests.Tarihli_oda_aramasi_200 [FAIL]           Expected: OK  Actual: InternalServerError
ReservationApiTests.Dolu_oda_aramadan_duser [FAIL]
ReservationApiTests.Tum_odalari_dolu_otel_listeden_duser [FAIL]
Başarısız! - Başarısız: 4, Başarılı: 15, Toplam: 19
```
Ne gördük: tarihli arama kullanan 4 testin hepsi 500 aldı. Diğer 15 test (rezervasyon, iptal, mail) etkilenmedi,
çünkü onlar arama sorgusunu kullanmıyor. Aşama 1'de bu hatayı elle smoke testte bulmuştuk; artık her `dotnet test` buluyor.

**InMemory ile aynı test (denenmedi, beklenen):** sağlayıcı `UseInMemoryDatabase` olsaydı InMemory SQL üretmediği ve
bilinmeyen C# metodunu bellekte çalıştırmaya izin verdiği için `IsFree` hata vermezdi. `Tarihli_otel_aramasi_200`
büyük olasılıkla **yeşil** geçer, hata canlıya giderdi. (Ayrıca `Migrate()` InMemory'de patladığı için
uygulama hiç açılmazdı; açılsa bile 409 testi kısıt olmadığı için kırmızı olurdu.) Ayrı bir InMemory projesi kurulmadı.

### Henüz yok
- CI workflow (GitHub Actions), coverage eşiği, ruleset'te zorunlu status check: **3b**.
- SonarCloud, GHCR imajları: 3b ve sonrası.
- Frontend coverage (`@vitest/coverage-v8`): gerekirse 3b.
- MailSender'ın gerçek SMTP (Mailpit) integration testi.
- E2E (Playwright) ve yük testi (k6): Aşama 5.
- `CreatedAt` POST ve GET'te farklı hassasiyette dönüyor: POST yanıtı .NET'teki değeri (100 ns) döndürüyor, GET
  Postgres'ten okunan değeri (µs). Fark < 1 µs, istemciyi bozmuyor; test bu farkı tolere ediyor. Düzeltmek için kayıttan
  önce değer µs'ye yuvarlanabilir (`CreatedAt` atanırken).
