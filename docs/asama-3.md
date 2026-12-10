# Aşama 3: CI (testler, Actions, SonarCloud, GHCR)

Videodaki karşılığı: "kod her push'ta otomatik derlenir ve test edilir; test kırmızıysa merge yok".
Bu belgede dört parça var: **3a testler**, **3b CI workflow** (GitHub Actions), **3c SonarCloud** (statik analiz),
**3d GHCR** (imajları paket deposuna gönderme). Aşama 3 `v0.2.0` ile kapanır.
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
- Bu tablodaki yüzdeler proje başına ve üretilmiş kod dahil. CI'daki eşik birleşik ve üretilmiş kod hariç ölçülüyor (3b).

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
- ~~SonarCloud, GHCR imajları~~: 3c ve 3d'de yapıldı.
- Frontend coverage (`@vitest/coverage-v8`).
- MailSender'ın gerçek SMTP (Mailpit) integration testi.
- E2E (Playwright) ve yük testi (k6): Aşama 5.
- `CreatedAt` POST ve GET'te farklı hassasiyette dönüyor: POST yanıtı .NET'teki değeri (100 ns) döndürüyor, GET
  Postgres'ten okunan değeri (µs). Fark < 1 µs, istemciyi bozmuyor; test bu farkı tolere ediyor. Düzeltmek için kayıttan
  önce değer µs'ye yuvarlanabilir (`CreatedAt` atanırken).

## 3b: CI workflow (GitHub Actions)

### Ne yaptık
- `.github/workflows/ci.yml`: her PR'da (hedef `main`) ve `main`'e her push'ta 3 job çalışır: `backend`, `frontend`, `docker`.
- `global.json` (kök): .NET SDK sürümü `10.0.401` tek yerde yazılı. CI (`setup-dotnet` → `global-json-file`) ve yerel
  makine aynı dosyayı okur. `rollForward: latestPatch`: hem yerelde hem CI'da **10.0.4xx bandındaki en yeni yama** seçilir
  (ör. runner'da 10.0.403 kuruluysa o kullanılır; 10.0.401'den eskisi ve 10.0.5xx kabul edilmez).
  Tradeoff: `latestPatch` güvenlik yamalarını kendiliğinden alır ama derleyici çalışmadan çalışmaya yama düzeyinde
  değişebilir; `disable` birebir aynı SDK'yı garanti eder ama o yama makinede yoksa build durur ve her yamada `global.json` elle güncellenir.
- `dotnet-tools.json` (kök, 1a'dan beri `dotnet-ef` burada): ReportGenerator `5.6.3` eklendi. `dotnet tool restore` ile kurulur.
- `.gitignore`: `/coverage/` (birleşik rapor çıktısı).

### Videodaki adımlarla eşleme
| Video | ci.yml'de |
|---|---|
| Build server | GitHub'ın verdiği geçici sanal makine (`runs-on: ubuntu-latest`). Her çalışmada sıfırdan açılır, işi bitince silinir. |
| Build | `dotnet build`, `npm run build`, `docker build` (3 imaj) |
| Unit test | `dotnet test` içindeki `ReservationsApi.UnitTests` + `MailServiceApi.UnitTests`; `npm test` (Vitest) |
| Integration test | `dotnet test` içindeki `ReservationsApi.IntegrationTests` (runner'ın Docker'ında gerçek Postgres) |
| Coverage | coverlet ölçer → ReportGenerator birleştirir → eşik adımı %78 altıysa kırmızı → tablo job summary'de |
| "Kırmızıysa merge yok" | Ruleset'te `backend`, `frontend`, `docker` zorunlu status check (aşağıda) |

### ci.yml blok blok
**`name: CI`**: Actions sekmesinde görünen workflow adı.

**`on`**: ne zaman çalışacağı. `pull_request: branches: [main]` = hedefi `main` olan bir PR açılınca ya da o PR'ın dalına
push gelince. `push: branches: [main]` = merge sonrası `main`'in kendisi de test edilir (iki PR ayrı ayrı yeşil olup birlikte
bozuk olabilir; bunu `main`'deki çalışma yakalar).

**`permissions: contents: read`**: her çalışmaya GitHub otomatik bir token (`GITHUB_TOKEN`) verir. Varsayılan yetkisi
repo ayarına göre yazma da içerebilir. Burada sadece okuma: bir adım ele geçirilse bile repoya push edemez, release silemez,
PR'a yorum atamaz. "En az yetki" ilkesi. Artifact yükleme ve job summary ek yetki istemez.

**`concurrency`**: aynı `group` adına sahip çalışmalardan aynı anda biri çalışır, en fazla biri de kuyrukta bekler.
Kuyruğa yenisi gelince **bekleyen eski çalışma iptal edilir** (`cancel-in-progress: false` bunu engellemez, sadece o an
çalışanı korur).
- PR'da grup = PR numarası, `cancel-in-progress: true`: PR'a art arda 3 push atınca ilk ikisi iptal edilir, dakika boşa gitmez.
- `main` push'ında grup = `github.run_id`, yani her çalışmanın kendi grubu. İlk tasarımda grup dal adıydı (`refs/heads/main`):
  üç merge art arda gelince ortadakinin çalışması kuyrukta iptal olur, sonucu hiç görünmezdi (denetçi yakaladı).
  Şimdi hiçbir merge'ün çalışması iptal edilmez.

**`env: MIN_LINE_COVERAGE: 78`**: eşik tek yerde. Tüm job'lar bu değişkeni görür.

**`jobs`**: birbirinden bağımsız iş grupları. Her job **ayrı, temiz bir makinede** çalışır (dosya paylaşmazlar).
Varsayılan olarak **paralel** çalışırlar: `backend` ve `frontend` aynı anda başlar.

**`name:`** (job içinde): PR'daki check adı ve ruleset'te seçilen ad. Bkz. "Job adları sabit".

**`runs-on: ubuntu-latest`**: hangi makinede. Ubuntu runner'da Docker kurulu gelir; Testcontainers onu kullanır.
Public repoda GitHub'ın makineleri ücretsiz.

**`steps`**: job içindeki adımlar, **sırayla** çalışır. Biri başarısız olursa sonrakiler atlanır (`if:` ile değiştirilmedikçe).

**`uses` ve `run`**:
- `uses:` başkasının yazdığı hazır bir **action**'ı çalıştırır (ör. `actions/checkout` repoyu makineye indirir,
  `actions/setup-dotnet` SDK kurar). `with:` ona parametre verir.
- `run:` kabuk komutu (Ubuntu'da bash). `dotnet test`, `npm ci` gibi bizim yazdığımız komutlar.
- Kural: işi bir komutla yapabiliyorsan `run`; kurulum ve cache gibi tekrar eden altyapı işi için `uses`. Docker job'unda
  hazır action yerine düz `docker build` kullandık: bir bağımlılık daha az.

**`actions/checkout` + `persist-credentials: false`**: checkout normalde token'ı `.git/config`'e yazar (sonra push
edilebilsin diye). Biz push etmiyoruz; token diskte kalmasın.

**`cache`**: her çalışma temiz makinede başladığı için paketler her seferinde internetten inerdi.
- Backend: `actions/cache`, `~/.nuget/packages` klasörünü saklar. Anahtar: `nuget-Linux-<tüm csproj'lar ve
  dotnet-tools.json'ın özeti>`. Paket listesi değişmedikçe anahtar aynı → cache'ten gelir. Değişince yeni anahtar;
  `restore-keys` en yakın eski cache'i başlangıç olarak alır, sadece eksikler iner. (`setup-dotnet`'in kendi `cache:`
  seçeneği `packages.lock.json` istiyor; repoda yok.)
- Frontend: `setup-node`'un `cache: npm` seçeneği aynı işi `~/.npm` için yapar, anahtar `package-lock.json`.
- Cache sadece hız içindir. Silinse sonuç değişmez, sadece yavaşlar.

**`if: ${{ !cancelled() }}`**: rapor, summary ve artifact adımları **test kırmızı olsa da** çalışır (asıl o zaman lazım).
Çalışma iptal edildiyse çalışmaz. Eşik adımında `if` yok: testler kırmızıysa eşiğe bakmanın anlamı yok.

**`needs: [backend, frontend]`** (docker job'u): bu job, ikisi de başarılı bitince başlar. Biri kırmızıysa docker job'u hiç
çalışmaz ("skipped"). Bedeli: toplam süre uzar (önce testler, sonra imajlar). Kazancı: kırık kodun imajı için dakika harcanmaz.
Kilit, kırmızı olan job'un kendisinden gelir: `backend` kırılırsa `backend`, `frontend` kırılırsa `frontend` zorunlu
check olarak merge'ü engeller. **Deneyde görüldü:** "skipped" `docker` zorunlu olsa bile kilide katkı yapmaz, GitHub onu
geçmiş sayar. `backend` ve `frontend`'in de zorunlu olması bu yüzden şart
([Deney 1 sonucu](#deney-1-sonucu-pr-8-10-aralık-2026)).

**SHA sabitleme**: `uses: actions/checkout@3d3c42e...b1 # v7.0.1`. `@v7` gibi bir etiket (tag) **taşınabilir**: action'ın
sahibi (ya da hesabını ele geçiren biri) etiketi başka bir commit'e çevirebilir; bir sonraki çalışmada o kod bizim
makinemizde, token'ımızla çalışır. 2025'te `tj-actions/changed-files` olayında tam olarak bu oldu: etiketler sırları log'a
yazan bir commit'e çevrildi. Commit SHA'sı ise içeriğin özetidir, değiştirilemez. Yorumdaki sürüm adı insan okusun diye.
Bedeli: güncellemeyi elle yapmak gerekir (yeni sürümün SHA'sı: `gh api repos/actions/checkout/commits/v7.0.1 --jq .sha`).
Bu repoda sadece `actions/*` (GitHub'ın kendi) action'ları var; ilke onlara da uygulandı.

### backend job adımları
1. checkout → setup-dotnet (`global.json`) → NuGet cache
2. `dotnet tool restore` (ReportGenerator), `dotnet restore`, `dotnet build -c Release --no-restore`
3. `dotnet test -c Release --no-build --settings coverage.runsettings --collect:"XPlat Code Coverage" --logger trx --results-directory TestResults`:
   kökten 3 proje. Her proje kendi `TestResults/<guid>/coverage.cobertura.xml` dosyasını ve bir `.trx` (test sonucu) yazar.
   (3c'den beri `coverage.runsettings` aynı klasöre `coverage.opencover.xml` da yazdırır; backend onu kullanmaz.)
4. **Coverage raporu**: ReportGenerator 3 dosyayı birleştirir. Aynı satırı hem unit hem integration kapsıyorsa bir kez sayılır.
   - `-reports:"TestResults/*/coverage.cobertura.xml"`: tek seviye. `--logger trx` coverage dosyasının bir kopyasını
     `TestResults/<ad>/In/<makine>/` altına da koyuyor; `**` deseni aynı dosyayı iki kez okurdu.
   - `-assemblyfilters:"+ReservationsApi;+MailServiceApi"`: sadece uygulama kodu; test projelerinin kendisi sayılmaz.
   - `-filefilters:"-**/Migrations/**;-**/obj/**"`: EF migration'ları ve `obj/` altındaki üretilmiş kod (Regex source
     generator, 139 satır) hariç. Bizim yazmadığımız kod yüzdeyi şişirir.
5. **Job summary**: `coverage/SummaryGithub.md`, çalışmanın özet sayfasına tablo olarak eklenir.
6. **Coverage eşiği**: birleşik raporun `line-rate` değeri `MIN_LINE_COVERAGE` ile karşılaştırılır; altındaysa `exit 1` → job kırmızı.
7. **Artifact**: `.trx` dosyaları + `coverage/` klasörü, çalışma sayfasından zip olarak indirilebilir (14 gün saklanır).

### Coverage eşiği: neden %78, neden kendi adımımız
Ölçüm (7 Aralık 2026, yerelde, CI ile aynı komutlar):
| | Satır coverage |
|---|---|
| ReservationsApi | %95,7 |
| MailServiceApi | %48,4 |
| **Birleşik** | **%80,8** (313 satırın 253'ü) |

Migrations ve `obj/` dahil edilseydi %84,5 (452 satır) çıkıyordu. Eşik %78: bugünün 2,8 puan altı. Küçük refactor
CI'ı kırmaz; integration projesinin düşmesi ya da testsiz büyük kod eklenmesi yakalanır. Eşik yükseltilebilir, düşürülmemeli.

**ReportGenerator'ın eşik parametresi işe yaramadı:** `-minimumCoverageThresholds:lineCoverage=99` denendi. Çıktı
`Unknown command line parameter 'minimumCoverageThresholds'` ve **exit 0** (ücretsiz sürümde yok). CI'da bu, eşik %99 olsa
bile yeşil demekti. Bu yüzden eşiği 5 satırlık bash adımı kontrol ediyor ve yerelde iki yönde denendi: eşik 78 → exit 0,
eşik 99 → exit 1. Ders: "kırmızı olması gereken kontrol" kırmızıyı gerçekten verebiliyor mu, mutlaka denenir.

Denetçi bir boşluk daha buldu, yerelde doğrulandı: `-assemblyfilters` hiçbir projeyi yakalamazsa (ör. proje yeniden
adlandırıldı) ReportGenerator `line-rate="1" lines-valid="0"` yazıyor. "0 satırın %100'ü" demek; ilk sürüm bunu %100
okuyup **yeşil** geçerdi. Adım artık iki durumu ayrıca kırmızı yapıyor, `::error::` ile nedenini yazarak:
| Durum | Sonuç |
|---|---|
| Normal rapor, eşik 78 | %80,8 → exit 0 |
| Normal rapor, eşik 99 | exit 1, "eşik altında" |
| Filtre boş (`+YokBoyleProje`, gerçek ReportGenerator çıktısı) | exit 1, "lines-valid=0" |
| `Cobertura.xml` yok | exit 1, "yok ya da okunamadı" |

Dört durum, adımın ci.yml'deki metni olduğu gibi çıkarılıp GitHub'ın kabuk ayarıyla (`bash -eo pipefail`) çalıştırılarak denendi.

### Job adları sabit (önemli)
Ruleset'teki "required status check", check'i **adıyla** (`backend`, `frontend`, `docker`) bekler. Bir job'un `name:`'i
değişirse:
- Eski ad bir daha raporlanmaz; ruleset onu "Expected — Waiting for status to be reported" diye **sonsuza dek bekler**.
  Tüm PR'ların merge düğmesi kilitlenir.
- Yeni ad zorunlu değildir; kırmızı olsa da merge'ü engellemez.
Ad değişecekse sıra: önce ruleset'e yeni adı ekle, değişikliği merge et, sonra eski adı ruleset'ten çıkar.
(Job anahtarı `backend:` ile `name: backend` aynı tutuldu; ikisi de ci.yml'nin başındaki uyarıda.)

### Ruleset'e status check ekleme (ilk yeşil çalışmadan SONRA)
GitHub "Add checks" listesini repoda son zamanlarda raporlanmış check'lerden doldurur. Workflow hiç çalışmadan `backend`
listede çıkmaz. Bu yüzden sıra: PR aç → CI bir kez yeşil biter → ruleset'i düzenle.
1. Repo → **Settings** → **Rules** → **Rulesets** → `main` kuralını aç.
2. **Require status checks to pass** kutusunu işaretle.
3. **Add checks** → arama kutusuna `backend` yaz, **GitHub Actions** kaynaklı olanı seç. Aynısını `frontend` ve `docker` için yap.
4. **Require branches to be up to date before merging**: kapalı bırak. Açıkken her merge'den sonra açık tüm PR'lar
   `main`'i çekip CI'ı yeniden koşmak zorunda kalır; tek kişilik repoda maliyeti faydasından büyük. `main`'e push'ta CI
   zaten tekrar çalışıyor.
5. **Save changes**. PR sayfasında check'lerin yanında "Required" yazısı görünmeli.

### Komutlar (yerelde CI'ın aynısı)
```powershell
dotnet tool restore
dotnet test -c Release --settings coverage.runsettings --collect:"XPlat Code Coverage" --logger trx --results-directory TestResults
dotnet reportgenerator -reports:"TestResults/*/coverage.cobertura.xml" -targetdir:coverage `
  -reporttypes:"MarkdownSummaryGithub;Cobertura" -assemblyfilters:"+ReservationsApi;+MailServiceApi" `
  -filefilters:"-**/Migrations/**;-**/obj/**"
Get-Content coverage/SummaryGithub.md            # birleşik tablo
Remove-Item -Recurse TestResults, coverage       # sonraki ölçüm eski dosyaları karıştırmasın
```

### Bilerek bozma deneyleri (features/ci merge edilip check'ler ruleset'e eklendikten sonra)
Deneyler `main`'e karışmasın diye ortak akış:
```powershell
git switch main; if ($?) { git pull }; if ($?) { git switch -c deney/<ad> }
# ... bozan değişiklik, commit ...
git push -u origin deney/<ad>
gh pr create --draft --base main --title "DENEY: <ad> (merge edilmeyecek)" --body "Bozma deneyi, merge edilmeyecek."
# CI kırmızı + merge düğmesi kilitli → ekran görüntüsü
gh pr close <no> --delete-branch                 # merge etmeden kapat; uzak VE yerel dalı siler, main'e geçer
git branch --list 'deney/*'; git ls-remote --heads origin 'deney/*'   # kontrol: ikisi de boş olmalı
```
`deney/` öneki dalın iş değil deney olduğunu gösterir ([git-akisi.md](git-akisi.md)). Draft PR yanlışlıkla merge edilemez.

1. **`deney/kirik-test`**: `tests/ReservationsApi.UnitTests`'te `ToMailRequest_gece_ve_tutar` beklenen tutarını 1 artır.
2. **`deney/coverage-dusuk`**: `RezervOps.slnx`'ten `ReservationsApi.IntegrationTests` satırını sil. Beklenen: kalan tüm
   testler **yeşil**, ama ReservationsApi'nin büyük kısmı kapsanmaz → birleşik coverage %78'in çok altına düşer →
   "Coverage eşiği" adımı kırmızı.

#### Deney 1 sonucu (PR #8, 10 Aralık 2026)
`ToMailRequest_gece_ve_tutar` beklenen tutar 7500 → 7501.

| Job | Sonuç | Süre |
|---|---|---|
| `backend` | ❌ failure | 53 sn |
| `frontend` | ✅ success | 22 sn |
| `docker` | ⊘ skipped (`needs` yüzünden hiç başlamadı, adımı yok) | 0 |

Log (kısaltılmış):
```
Failed ReservationsApi.UnitTests.ReservationRulesTests.ToMailRequest_gece_ve_tutar [64 ms]
  Assert.Equal() Failure: Values differ
  Expected: 7501
  Actual:   7500
Failed!  - Failed: 1, Passed: 17, Total: 18 - ReservationsApi.UnitTests.dll
Passed!  - 12/12 MailServiceApi.UnitTests, 19/19 ReservationsApi.IntegrationTests
```
- `dotnet test` bir projede hata olunca durmaz; diğer iki test projesi de koştu.
- backend içinde: test adımı kırmızı olduktan sonra `Coverage raporu`, `Job summary` ve artifact yükleme yine çalıştı
  (`if: !cancelled()`; `Job summary` ek olarak rapor dosyası varsa); `Coverage eşiği` atlandı (onda `if` yok). Yukarıdaki tasarım doğrulandı.
- Merge kutusu: **"Some checks were not successful — 1 failing, 1 skipped, 1 successful"**. `backend` ❌ Required,
  `docker` ⊘ Skipped Required (nötr gri ikon, kırmızı değil), `frontend` ✓ Required. Merge düğmesi gri.
  `gh pr view`: `mergeStateStatus: BLOCKED`, `mergeable: MERGEABLE` (çakışma yok, engel check).
- **Kilidi koyan `backend`. Skipped `docker` kilide katkı yapmıyor**: GitHub, `needs`/`if` yüzünden atlanan job'u
  zorunlu check olarak geçmiş sayar. `docker` tek başına zorunlu olsaydı testler kırıkken PR geçebilirdi.
- İlk yüklemede "Checks cannot be loaded right now" göründü ama merge düğmesi yine gri kaldı: GitHub check durumunu
  okuyamayınca merge'e izin vermiyor (**fail closed**). Güvenlik kontrolünde doğru varsayılan budur.
- Draft PR'da merge kutusunda "Merge" yerine "Ready for review" düğmesi var. Kilitli Merge düğmesini görmek için PR
  geçici olarak `gh pr ready 8` ile ready yapıldı (ilk denemede GitHub 504 döndü, ikincide geçti), sonra merge edilmeden kapatıldı.

#### Deney 2 sonucu (PR #9, 10 Aralık 2026)
| Job | Sonuç | Süre |
|---|---|---|
| `backend` | ❌ failure | 29 sn (Deney 1'de 53 sn: integration testleri ve Testcontainers hiç çalışmadı) |
| `frontend` | ✅ success | 12 sn |
| `docker` | ⊘ skipped | 0 |

PR listesinde #9 **"❌ 2/3"** gösterdi: sayaçta `frontend` ve skipped `docker` "geçti" olarak sayılıyor, yalnızca
`backend` kırmızı. Deney 1'deki gözlemin (skipped = geçti) liste görünümündeki karşılığı.

backend adımları: `Test (unit + integration) + coverage` ✅ (**30/30 test yeşil**: 18 ReservationsApi.UnitTests +
12 MailServiceApi.UnitTests; integration satırı hiç yok), `Coverage raporu` ✅, `Job summary` ✅, `Coverage eşiği` ❌:
```
##[error]Coverage %24.6, eşik %78 altında
```
Artifact'taki raporun (`backend-test-sonuclari/coverage`) satır dökümü:

| | Normal (3a ölçümü) | Integration'sız |
|---|---|---|
| ReservationsApi | %95,7 (205/214) | **%13,5 (29/214)** |
| MailServiceApi | %48,4 (48/99) | %48,4 (48/99) |
| **Birleşik** | **%80,8 (253/313)** | **%24,6 (77/313)** |

Yüzdeler ReportGenerator'ın gösterdiği gibi: yuvarlamaz, aşağı keser (29/214 = %13,55 → %13,5; 205/214 = %95,79 → %95,7).
Branch coverage %50 (26/52). MailServiceApi değişmedi (integration projesi onu test etmiyor). ReservationsApi'de
endpoint'ler, EF ve mail istemcisi sadece integration testlerinde çalışıyor; unit testler neredeyse yalnız `ReservationRules`'ı kapsıyor.

**Ders: "testler yeşil" ≠ "yeterince test edildi".** 30 testin hepsi geçti ama kodun dörtte üçü hiç çalıştırılmadı.
Sadece "Test" adımına bakan biri bunu görmezdi; kırmızıyı eşik adımı verdi. Tahmin "%78'in çok altı" idi; gerçek düşüş
(%80,8 → %24,6) beklenenden de sert.

### Gerçek sonuçlar
CI ilk kez PR #7'de (`features/ci`) yeşil çalıştı ve merge edildi; ardından `backend`, `frontend`, `docker` ruleset'e
zorunlu check olarak eklendi. Kırmızı tarafın gerçek davranışı (job süreleri, check adları, merge kutusu, coverage
eşiği) yukarıdaki [Deney 1](#deney-1-sonucu-pr-8-10-aralık-2026) ve [Deney 2](#deney-2-sonucu-pr-9-10-aralık-2026) sonuçlarında.

### Henüz yok (3b)
- Dependabot (pinlenmiş SHA'ları güncel tutan PR'lar açar): ayrı karar.
- NuGet `packages.lock.json` (paketlerin alt bağımlılıklarını da sabitler).
- ~~Dockerfile'lardaki `mcr.microsoft.com/dotnet/sdk:10.0` ve `aspnet:10.0-alpine` kayan etiket~~: **3d'de kapandı**
  (`sdk:10.0.401` = `global.json`, hepsi digest'e sabit; bkz. "3d: Digest sabitleme").
- ~~GHCR push~~: 3d. (SonarCloud: 3c.)

## 3c: SonarCloud (statik analiz)

### Ne yaptık
- SonarCloud'da proje: organization `taha6734`, project key `TAHA6734_rezervops`. **Automatic Analysis kapalı**: analiz artık
  CI'dan gönderiliyor (ikisi birden açık olamaz).
- GitHub → Settings → Secrets → Actions: `SONAR_TOKEN` (SonarCloud → My Account → Security'den üretildi). Repoda token yok.
- `dotnet-tools.json`: `dotnet-sonarscanner` `12.1.0` (tam sürüm, `rollForward: false`).
- `ci.yml`: yeni `sonarcloud` job'u (begin → build → test → frontend coverage → end).
- Frontend: `@vitest/coverage-v8` `5.1.2` (vitest ile birebir), `vite.config.ts`'te lcov raporu; `frontend/coverage/`
  `.gitignore` ve `.dockerignore`'da.

### Videodaki karşılığı
| Video | Bizde |
|---|---|
| Kod kalitesi / statik analiz (kodu çalıştırmadan okuyup hata, açık, kötü koku arar) | SonarCloud, her PR'da ve `main`'e her push'ta |
| Quality gate ("kalite eşiği geçilmezse ilerleme") | SonarCloud'un "Sonar way" gate'i, PR'da ayrı check: **SonarCloud Code Analysis** |

Testlerden farkı: test "kod doğru çalışıyor mu" sorar, statik analiz "kod nasıl yazılmış" (sabit şifre, null riski,
kopya kod, okunmayan değişken). Coverage ikisini bağlar: hangi satırı hiçbir test çalıştırmıyor.

### Neden ayrı job (backend'e gömülmedi)
SonarCloud **dış bir servis**. Analiz `backend` job'unun içinde olsaydı SonarCloud'un kesintisi, token'ın süresinin dolması
ya da scanner'ın inememesi **zorunlu `backend` check'ini** kırmızı yapardı: kodda hiçbir hata yokken tüm merge'ler kilitlenirdi.
1b'deki **yumuşak bağımlılık** fikrinin aynısı: mail servisi çökünce rezervasyon yine 201 dönüyordu; burada da SonarCloud
çökünce merge devam edebilmeli.
- `sonarcloud` ruleset'te zorunlu **değil**: kırmızıysa PR'da görünür, merge'ü engellemez.
- `docker` job'unun `needs`'ine eklenmedi: Sonar'ın durumu imaj derlemeyi etkilemesin.
- Bedeli: build + testler ikinci kez koşar (backend süresi kadar runner dakikası; public repoda ücretsiz). Kaçış yok: scanner
  derlemeyi `begin` ile `end` arasında **izlemek** zorunda (C# analizi derleyicinin içinde çalışır).

### sonarcloud job'u blok blok
**`if: github.event_name == 'push' || github.event.pull_request.head.repo.full_name == github.repository`**: fork'tan
gelen PR'larda GitHub secret vermez (yoksa herkes PR açıp token'ı çalabilirdi). Token'sız `begin` hata verirdi; bu koşulla
job hiç başlamaz, "skipped" görünür, kırmızı olmaz. (`secrets` job düzeyindeki `if`'te kullanılamadığı için repo adı
karşılaştırılır.)

**`fetch-depth: 0`**: checkout normalde sadece son commit'i indirir. SonarCloud "yeni kod"u (bu PR'da/son sürümden beri
değişen satırlar) ve her satırın yazarını `git blame` ile bulur; bunun için tüm geçmiş lazım.

**setup-dotnet + cache + `dotnet tool restore`**: backend job'uyla aynı (aynı SHA'lar, aynı NuGet cache anahtarı).
İki job aynı anahtara aynı anda yazmaya çalışınca ikincisi "Unable to reserve cache" uyarısı alır: zararsız, cache'i biri yazar.

**`Sonar begin`**: scanner'ı hazırlar ve MSBuild'e takılır; sonraki `dotnet build` sırasında analizciler derleyiciyle birlikte çalışır.
- `/k` project key, `/o` organization, `sonar.host.url` SonarCloud adresi.
- `sonar.token="$SONAR_TOKEN"`: token `env:` ile sadece bu adıma verilir, komuta kabuk değişkeni olarak girer. YAML'a
  `${{ secrets.SONAR_TOKEN }}` doğrudan yazılmaz (değer betiğin içine gömülürdü). GitHub secret'ı log'da `***` yapar.
  `sonar.verbose` bu yüzden açılmadı (ayrıntılı log'a ayar dökümü düşer).
- `sonar.scanner.scanAll=true`: .NET scanner normalde sadece csproj'lerin içindeki dosyalara bakar. Bu ayar repo kökündeki
  diğer dosyaları da (frontend TS/CSS/HTML, Dockerfile'lar, workflow ve compose YAML'ları) analize katar. `.gitignore`'dakiler
  (`node_modules`, `dist`, `bin`, `obj`) git üzerinden dışarıda kalmalı; ilk analizde SonarCloud'un "Code" sekmesinden
  doğrulanacak. Varsayılan değere güvenmek yerine açıkça yazıldı: scanner sürümü değişse de davranış aynı kalsın.
- `sonar.cs.opencover.reportsPaths`: C# coverage dosyaları. `sonar.javascript.lcov.reportPaths`: frontend coverage.
- `sonar.exclusions`: `**/Migrations/**` (EF'in ürettiği kod; backend coverage eşiğindeki filtreyle aynı mantık) ve
  coverage çıktıları (`frontend/coverage/**`, `**/TestResults/**`): scanAll bunları kaynak kod sanmasın.

**`Build`** (`id: build`): begin'den sonra; analiz bu adımda olur.

**`Test + coverage (opencover)`**: SonarCloud C# coverage'ı için Cobertura okumuyor. Kökteki `coverage.runsettings`
coverlet'e tek çalıştırmada iki format yazdırır: `cobertura` (backend job'u: ReportGenerator + %78 eşiği) ve `opencover`
(bu job). İki job aynı dosyayı `--settings coverage.runsettings` ile verir; format ayarı tek yerde.
- **İlk denemede ne oldu:** format komut satırından verilmişti: `-- DataCollectionRunSettings.DataCollector.Configuration.Format=opencover`.
  VSTest bu noktalı yolu birebir XML'e çevirir; yolda `DataCollectors` sarmalayıcısı eksik olduğu için
  `<DataCollectionRunSettings><DataCollector>` diye geçersiz bir XML çıktı. Sonuç: "'DataCollectors' ayarları geçersiz.
  Beklenmeyen XmlElement: 'DataCollector'", build başarılı, **testler hiç çalışmadı** (3 projede `MSB6006`).
  Test platformuyla (xunit.v3.mtp-off / VSTest) ilgisi yoktu: doğru yolla (`...DataCollectors.DataCollector...`) aynı komut çalıştı.
  Dosyaya geçmenin artısı: XML'i okumak kolay, iki job aynı ayarı paylaşıyor, komut satırı kısa.
- Yerel doğrulama (10 Aralık 2026): 49 test geçti (18 + 12 + 19); `TestResults/*/coverage.opencover.xml` 3 dosya,
  `coverage.cobertura.xml` 3 dosya; birleşik satır coverage %80,8, eşik geçti (önceki ölçümle aynı).
- Not: `.runsettings` bir XML dosyası; yorumun içinde `--` geçemez (ilk yazımda `dotnet test --settings` yorumu dosyayı bozdu).

**setup-node + `Frontend test + coverage (lcov)`**: `npm ci --ignore-scripts` + `npm test -- --coverage` → `frontend/coverage/lcov.info`.
Neden böyle: SonarCloud'un ilk bulguları, aşağıda "Ne gördük". `vite.config.ts`'te:
- `lcovonly`: sadece `lcov.info` (düz `lcov` yanına JS dosyalı bir HTML rapor da yazar; analize karışmasın). `text`: terminale tablo.
- `projectRoot: '..'`: yollar repo köküne göre yazılır (`SF:frontend/src/format.ts`); SonarCloud dosyaları böyle eşleştirir.
- `include: ['src/**']`: testi hiç olmayan dosyalar da raporda %0 görünür. Yoksa sadece testlerin yüklediği dosyalar sayılır ve
  coverage olduğundan iyi çıkar (yerelde: %11,7 satır, 18 dosya).
(`defineConfig` bu yüzden `vitest/config`'ten geliyor: Vite'ın kendi tipinde `test` alanı yok, `tsc` hata veriyordu.)

**`Sonar end`**: toplanan sonuçları ve coverage'ı SonarCloud'a gönderir. Token buraya da verilir: scanner `begin`'deki
token'ı diske yazmaz.

**`if: !cancelled() && steps.begin.outcome == 'success' && steps.build.outcome == 'success'`** (frontend adımları ve end):
test kırmızı olsa da analiz gönderilsin (en çok o zaman lazım); ama begin (token yok, SonarCloud kapalı) ya da build kırıksa
gönderilecek analiz yok: bu adımlar atlanır, böylece log'daki tek kırmızı adım asıl hata olur. `id:` adımlara isim verir, `steps.<id>.outcome` sonucunu okur.

**Quality Gate'i job beklemiyor** (`sonar.qualitygate.wait` yok). İki ayrı sinyal:
- `sonarcloud` job'u (GitHub Actions): "analiz gönderilebildi mi".
- **SonarCloud Code Analysis** check'i (SonarCloud GitHub App'i yazar): "kod kalite eşiğini geçti mi".
Bu yüzden job'a `permissions` eklenmedi; workflow'un `contents: read`'i yeter, PR'a GITHUB_TOKEN ile bir şey yazılmıyor.

### Quality Gate zorunlu olsun mu? (karar: Taha)
**Artı:** güvenlik açığı, gözden geçirilmemiş hotspot, yeni kodda düşük coverage `main`'e giremez; videodaki quality gate
birebir uygulanır; review'de gözden kaçanı makine yakalar.

**Eksi:**
- SonarCloud kesintisinde check hiç gelmez → tüm PR'lar "Expected — Waiting for status" ile kilitlenir ("Job adları sabit"
  bölümündeki sorunun aynısı, ama bu kez kontrol bizde değil). Ruleset bypass ile aşılır, elle iş.
- Fork PR'larında analiz koşmaz → check asla gelmez → dışarıdan katkı merge edilemez.
- "Sonar way" yeni kodda %80 coverage ister: testi az olan frontend değişiklikleri gate'i kırabilir.
- Yanlış alarmlar gate'i kırar; SonarCloud'da "Safe / False positive" işaretlemek ek adım.

**Öneri:** şimdilik zorunlu değil. Birkaç PR boyunca gate'i gözlemle, mevcut bulguları ayrı PR'da temizle, sonra karar ver.
Zorunlu yapılırsa sıra 3b'deki gibi: check bir kez raporlansın → ruleset → Add checks → **SonarCloud Code Analysis**.

**Karar (Taha, 10 Aralık 2026):** Quality Gate şimdilik zorunlu değil; 2 PR gözlemlendi (#11, #12), Aşama 5'te tekrar
değerlendirilecek.

### Komutlar
```powershell
# Bir kerelik kurulum (yapıldı)
dotnet tool install dotnet-sonarscanner                     # kök dotnet-tools.json'a tam sürüm
cd frontend; npm install -D -E @vitest/coverage-v8@5.1.2; cd ..

# Yerelde coverage dosyalarını üret (Docker Desktop açık; analiz CI'da)
dotnet test -c Release --settings coverage.runsettings --collect:"XPlat Code Coverage" --results-directory TestResults
Get-ChildItem TestResults -Recurse -Filter coverage.opencover.xml | Select-Object FullName  # 3 proje
cd frontend; npx vitest run --coverage; cd ..
```

### Ne gördük (PR #11 ilk CI çalışması, 10 Aralık 2026)
`backend` 55 sn, `frontend` 14 sn, `docker` 40 sn, `sonarcloud` 1 dk 45 sn: hepsi yeşil. **SonarCloud Code Analysis: Failed.**

| Kontrol | Sonuç |
|---|---|
| Token log'da mı | Hayır. Komut satırında sadece `$SONAR_TOKEN` adı görünür; token öneki (`sqp_`) log'da 0 kez geçiyor. |
| Java | Runner'daki Java kullanılmadı; scanner kendi JRE'sini (OpenJDK 21) indirdi. Log "zaman alan işlem" diyor (begin ~40 sn). |
| Diller (scanAll) | "7 languages detected in 54 preprocessed files". `frontend/src` kaynak olarak, `*.test.ts` test olarak indekslendi; 1764 dosya `.gitignore` sayesinde dışarıda. GitHub Actions YAML analiz edildi (bulgu üretti). Docker için "no files to be analyzed": PR analizi IaC'de sadece **değişen** dosyalara bakıyor, Dockerfile değişmedi. Kesin cevap `main`'in tam analizinde. |
| Coverage | 3 opencover raporu okundu (C#, 10 dosya eşleşti); `frontend/coverage/lcov.info` analiz edildi. |
| docker job'u (`vitest/config` import'u) | Kırılmadı. |

**SonarCloud'un ilk katkısı: tedarik zinciri riski.** Gate'i kıran koşul `new_security_rating` = C (eşik A). 3 bulgu da bu
PR'ın **kendi yeni kodunda**, sonarcloud job'unun frontend adımında (eski bulgulardan biri değil):
- `githubactions:S6505` ×2: `npm ci` ve `npx`, paketlerin kurulum script'lerini (`preinstall`/`postinstall`) çalıştırır. Ele
  geçirilmiş bir paket bu script'le runner'da kod çalıştırabilir; sonarcloud job'unda `SONAR_TOKEN` da bellekte.
- `githubactions:S8543`: `npx <paket>`, paket yerelde yoksa sürümü sabitlenmemiş halini internetten indirip çalıştırır.

Değerlendirme: üçü de gerçek (yanlış alarm değil). Düzeltme:
- `npm ci --ignore-scripts`: lock'ta install script'li tek paket `fsevents` (sadece macOS, Linux'ta kurulmaz); bir şey bozulmadı
  (yerelde 19 test, `lcov.info`, `npm run build`).
- `npx vitest run --coverage` → `npm test -- --coverage`: `package.json`'daki `vitest run`, lock'taki sürümle.
- Aynı kural `frontend` job'undaki `npm ci`'ye de uygulandı (yeni kod olmadığı için PR gate'ine girmemişti; ayrı commit).

Ders: gate sadece "yeni kod"a bakar. Eski koddaki aynı sorun gate'i kırmaz; görmek için ana dalın genel bulgularına bakmak gerekir.

### Gerçek sonuçlar (`main`, PR #11 merge'ü, 10 Aralık 2026)
- `sonarcloud` job'u 1 dk 50 sn. Diller (satır kodu): TS 1026, C# 391, YAML 169 (sadece `ci.yml`), Docker 38 (3 Dockerfile),
  CSS 19, HTML 12. PR'da "Docker: no files" görünmesinin sebebi doğrulandı: PR analizi IaC'de sadece değişen dosyalara bakıyor.
- Coverage %34,6 (satır %43,4; C# + TS birlikte, frontend düşük olduğu için toplam düşük).
- Security C (2 vulnerability), Reliability C (1 bug), Maintainability A (23 code smell), hotspot 0, tekrar %0.
- Otomatik analizle karşılaştırma: o Security 3 / Reliability 4 diyordu. Security'deki fark büyük olasılıkla PR #11'de
  düzelttiğimiz `frontend` job'undaki `npm ci` (otomatik analizin listesi elimizde olmadığı için doğrulanmadı).

**`docker-compose.yml` analize girmedi.** SonarQube Cloud'un
[Docker belgesi](https://docs.sonarsource.com/sonarqube-cloud/advanced-setup/languages/docker/) sadece Dockerfile'ı anlatıyor
("all files named Dockerfile, Dockerfile.*, or *.dockerfile"; desen `sonar.lang.patterns.docker` ile değişir). Compose için
belgelenmiş destek yok. Log'da "IaC Docker Compose Sensor" adında bir sensör var ama 0 ms'de bitiyor; aynı log'da
"JSON/generic YAML analizi feature flag ile kapalı" satırı da var. Yorum: Compose analizi belgelenmemiş / henüz açılmamış bir
özellik; dosyamız YAML olarak sınıflandırılmadığı için sensöre ulaşmıyor. Peşine düşmedik: compose sadece Dev ortamı.

### Temizlik (`features/sonar-temizlik`)
`main`'deki 26 açık bulgu tek tek değerlendirildi: gerçek olanlar kodla düzeltildi (her biri ayrı commit), pratikte yanlış
alarm olanlar SonarCloud'da **Accept** edildi (gerekçe aşağıda ve SonarCloud'daki yorumda).

| # | Bulgu | Karar | Nasıl |
|---|---|---|---|
| 1 | `frontend/Dockerfile:11` docker:S6505 | Gerçek | `RUN npm ci --ignore-scripts`; `docker build frontend` + konteyner HTTP 200 |
| 2 | mail `ReservationMailRequest.cs:14` S6444 (regex timeout yok) | Gerçek | Aşağıda "E-posta doğrulaması" |
| 3 | `ReservationForm.tsx:118` S9383 (navigate Promise'i) | Pratikte yanlış alarm, kodla susturuldu | `void navigate(...)` |
| 4 | `ReservationForm.tsx:24` S8786 (regex geri izleme) | Gerçek, etkisi düşük | Aşağıda |
| 5–7 | `Program.cs` S6966 ×3 (`Migrate`/`Run` sync) | **Accept** | Açılışta tek seferlik çağrı, bekleyen istek yok; async'e çevirmenin faydası yok. Migrate Aşama 4'te ayrı job'a taşınacak. |
| 8 | reservations `Program.cs:50` ASP0027 | Gerçek (temizlik) | `public partial class Program;` silindi; .NET 10 zaten public yapıyor (build + 19 integration test yeşil) |
| 9 | mail `ReservationMailRequest.cs:14` SYSLIB1045 | Gerçek | `GeneratedRegex`'e geçti (reservations-api ile aynı desen) |
| 10 | `ReservationApiTests.cs:18` CA1816 | Yanlış alarm, kodla susturuldu | Sınıf `sealed` (finalizer'lı alt sınıf olamaz) |
| 11 | `ReservationMailTests.cs:62` xUnit1045 | **Accept** | Sadece Test Explorer'ın veri satırlarını ayrı göstermesini etkiler; CI'da 7 satırın 7'si koşuyor |
| 12–26 | `ReservationApiTests.cs` xUnit1051 ×15 | Gerçek, etkisi düşük | `static CancellationToken Ct => TestContext.Current.CancellationToken;` tüm HTTP çağrılarına |

Ayrıca SonarCloud'un **işaretlemediği** bir yer düzeltildi: `reservations-api` `ReservationRules.cs` aynı e-posta kalıbını,
timeout'suz ve herkese açık `POST /api/reservations`'ta kullanıyordu (`GeneratedRegex` olduğu için S6444 tetiklenmemiş).

#### E-posta doğrulaması (#2, #4, #9)
**Sorun:** `^[^@\s]+@[^@\s]+\.[^@\s]+$`. `@`'den sonraki iki grup da nokta içerebildiği için motor, eşleşmeyen bir girdide
noktayı her olası yerde dener; süre girdi uzunluğunun karesiyle büyür. Uzunluk sınırı da yoktu.

**Ölçüm (eski kod, `"a@" + 50.000 nokta + "@"`, yerel makine):**
| Yer | Eski kod, tüm doğrulama | Eski kalıp tek başına | Yeni kalıp tek başına |
|---|---|---|---|
| reservations-api (`GeneratedRegex`) | 2125 ms | 1877 ms | < 1 sn testi yeşil |
| mail-service-api (satır içi `Regex`) | 3110 ms | | < 1 sn testi yeşil |
| frontend (Node) | 1951 ms | 1951 ms | 0 ms |

Testler önce eski kodla çalıştırıldı ve kırmızıydı (süre > 1 sn, 255 karakterlik adres kabul ediliyordu), sonra yeşile döndü.

**Dikkat (denetçi yakaladı): hangi düzeltme neyi ölçüyor?** 50.000 karakterlik girdi 254 sınırına takılır; doğrulama
fonksiyonu üzerinden yapılan hız testi regex'e hiç ulaşmaz. Yani o test **uzunluk sınırını** ölçer, kalıbı değil: kalıp eski
karesel haline dönse bile yeşil kalırdı. Bu yüzden ayrıca regex'i sınırı atlayarak doğrudan çağıran testler var
(`EmailRegex_uzun_kotu_girdide_dogrusal`, frontend'de `EMAIL_RE`). Kanıt: reservations-api'ye geçici olarak eski kalıp konunca
bu test **kırmızı** oldu (1877 ms), sonra geri alındı. Testin "neyi" ölçtüğünü bilmek, yeşil olmasından önemli.

**Düzeltme (üç yerde aynı):**
- **254 karakter sınırı** (RFC 5321 yol sınırı): regex hiç çalışmaz. Asıl koruma bu. (Uzunluk UTF-16 karakteri olarak sayılır,
  RFC ise bayt der; unicode adreslerde sınır biraz gevşek kalır, üç yer kendi içinde tutarlı.)
- **Doğrusal kalıp:** `^[^@\s]+@[^@\s.]+(?:\.[^@\s.]+)+\z` (.NET), `...(?:\.[^@\s.]+)+$` (JS). Domain parçalarında nokta yok →
  belirsizlik yok. Davranış farkı: `a@b..c`, `a@.b.c`, `a@b.c.` artık reddediliyor (zaten geçersiz). Tarayıcıda regex timeout
  verilemediği için frontend'deki S8786 ancak bununla kapanır.
- **`\z`, `$` değil** (denetçi yakaladı): .NET'te `$` metnin sonunda **ve sondaki `\n`'den önce** eşleşir; `"a@b.com\n"`
  geçerli sayılıyordu (yerelde doğrulandı). reservations-api önce `Trim` yaptığı için etkilenmiyordu, ama mail servisinde `Trim`
  yok: adres `MailboxAddress`'e satır sonuyla gidecekti. `\z` sadece metnin gerçek sonu. JS'te `$` (`m` bayrağı yokken) zaten öyle.
- Regex ve `SafeIsMatch` `internal`: istek modelinin (DTO) public yüzeyine girmesin; testler `InternalsVisibleTo` ile erişir.
- **Timeout** (sunucu): `[GeneratedRegex(..., matchTimeoutMilliseconds: 100)]`. İkinci emniyet; sınır varken tetiklenmemeli.
- **Fail closed:** `RegexMatchTimeoutException` yakalanır ve "geçersiz e-posta" sayılır, **400** döner, 500 değil.
  Doğrulanamayan girdi reddedilir; 500 de log/alarm gürültüsü yaratırdı (Aşama 6'da alarmlar 5xx'e bakacak).
  Yardımcı: `SafeIsMatch(Regex, string)` (iki serviste; ortak kütüphane yok, servisler ayrı deploy ediliyor).
- **Timeout testi:** gerçek kalıp timeout'a düşmediği için test, bilerek felaket geri izleme yapan `^(a+)+$` (1 ms timeout)
  kullanır. Önce `Assert.Throws<RegexMatchTimeoutException>` ile regex'in gerçekten timeout'a düştüğü kanıtlanır (yoksa test
  catch yolunu denemeden yeşil geçebilirdi), sonra `SafeIsMatch`'in istisna sızdırmadan `false` döndüğü.
- Frontend: `export function validEmail` (uzunluk + kalıp), testi `frontend/src/pages/validEmail.test.ts`.

#### Sonuç (yerel)
- Build: 0 uyarı (xUnit1051 dahil; yeni testlerdeki `Assert.False(re.IsMatch(..))` için gelen xUnit2008 da
  `Assert.DoesNotMatch` ile giderildi).
- Testler: backend 63 (19 + 25 + 19), frontend 27, hepsi yeşil. Birleşik backend coverage **%81,3** (önce %80,8).

#### SonarCloud'da Accept (Taha, arayüzden)
1. sonarcloud.io → `TAHA6734_rezervops` → **Issues** → filtre Rule = `S6966` → 3 bulgu.
2. Her birinde durum menüsü → **Accept**; yorum olarak yukarıdaki gerekçe.
3. Aynısı `xUnit1045` (`ReservationMailTests.cs:62`) için.
Accept edilen bulgu rating'e ve açık bulgu sayısına girmez, Issues'ta filtreyle görünür ve geri alınabilir.

### Bilerek bozma deneyi: koda sabit şifre
Ana PR merge edildikten sonra `deney/sabit-sifre` dalında `services/reservations-api/Program.cs`'e açıkça sahte bir
sabit şifre (ör. connection string içinde `Password=Deneme123!`).
- **Beklenen:** S2068 (hard-coded credentials) → yeni kodda gözden geçirilmemiş Security Hotspot → Quality Gate **Failed**,
  SonarCloud check'i kırmızı. `backend`, `frontend`, `docker` yeşil; gate zorunlu değilse merge düğmesi açık kalır
  (zorunluluk kararının etkisini gösterir).
- Draft PR, merge edilmez, dal silinir. Gerçek bir sağlayıcı token'ına benzeyen değer kullanılmaz (GitHub push protection'ı
  tetiklemesin, gerçek sır sanılmasın).

### Henüz yok (3c)
- Quality Gate'in ruleset'te zorunlu olması: karar verildi, şimdilik hayır; Aşama 5'te tekrar bakılacak.
- Sonar cache (`~/.sonar/cache`): birkaç saniyelik kazanç, eklenmedi.
- Dependabot PR'ları da secret alamaz (Dependabot'un kendi secret'ları var); Dependabot eklenince ele alınacak.

## 3d: GHCR (imajları paket deposuna gönderme)

### Ne yaptık
- `ci.yml`'ye ayrı bir **`publish`** job'u: main'e push ve `v*` etiketi push'unda 3 imajı GitHub Container Registry'ye
  (GHCR) gönderir. PR'da hiç çalışmaz ("skipped").
  - `ghcr.io/taha6734/rezervops-reservations-api`
  - `ghcr.io/taha6734/rezervops-mail-service-api`
  - `ghcr.io/taha6734/rezervops-frontend`
- Giriş `GITHUB_TOKEN` ile; yeni secret yok. `packages: write` sadece bu job'da.
- Dockerfile'lardaki base imajlar (sdk, aspnet, node, nginx) ve compose'daki postgres/mailpit digest'e sabitlendi.
- Etiket push'unda SonarCloud koşmaz: sürüm etiketi main'deki bir commit'e konur, o commit main push'unda analiz edildi.
  (Bozma deneyindeki etiket main dışı bir commit'te; orada analiz zaten istenmiyor.)

### Videodaki karşılığı
| Videoda | Projede |
|---|---|
| Package: derlenen çıktı paketlenir | Docker imajı (uygulama + çalışma ortamı tek paket) |
| JFrog Artifactory (paket deposu) | GHCR: repo public olduğu için ücretsiz |
| "Hangi sürüm nerede?" | İmaj etiketi: `sha-abc1234` (hangi commit), `0.2.0` (hangi sürüm) |

3b'deki `docker` job'u "imaj derleniyor mu" sorusunu cevaplıyordu ama imaj iş bitince çöpe gidiyordu. Aşama 4'te
kind/Argo CD imajı bir yerden **çekecek**: o yer GHCR.

### publish job'u blok blok
```yaml
publish:
  needs: [backend, frontend, docker]
  if: github.event_name == 'push' && (github.ref == 'refs/heads/main' || startsWith(github.ref, 'refs/tags/v'))
```
- `needs`: üç zorunlu job yeşil değilse yayın yok. Kırık test → imaj depoya hiç girmez (videodaki "test geçmezse paket yok").
- `if`: çift güvence. `on:` zaten PR, main push ve `v*` etiketiyle sınırlı; `if` PR'ı açıkça dışarıda bırakır.
  PR'da job "skipped" görünür: PR CI'ında bunu görmek, "PR'da asla" kuralının kanıtı.
- Tetikleyici `tags: ['v[0-9]+.[0-9]+.[0-9]+*']`: sadece semver biçimli etiket (`v0.2.0`, `v0.0.0-deney.1`) CI'ı başlatır.
  `v-test` gibi bir etiket hiç tetiklemez. Tetikleseydi metadata-action etiket üretemez, push "tag is needed" hatasıyla
  kırmızı olurdu.

```yaml
  concurrency:
    group: publish-${{ matrix.image }}-${{ github.ref }}
    cancel-in-progress: false
```
- **Sorun (denetçi bulgusu):** main çalışmaları paralel koşar. A ve B art arda merge edilir, B'nin publish'i önce biter,
  A'nınki sonra: `:main` eski commit A'yı gösterir.
- **Çözüm:** aynı imaj + aynı ref için publish'ler sıraya girer. `cancel-in-progress: false`: koşan push yarıda kesilmez
  (yarım yazılmış imaj olmasın). GitHub bir grupta en fazla bir koşan + bir bekleyen tutar; yeni gelen, bekleyeni iptal
  edip yerine geçer. Böylece en son gelen kazanır.
- **Bedeli:** art arda 3 merge'de (A koşuyor, B bekliyor, C gelince B iptal) **B'nin `sha-` imajı hiç yayınlanmaz**,
  B'nin publish'i "cancelled" görünür. `:main` için sorun değil (doğru olan C), ama **"her main commit'inin imajı var"
  garantisi yok**. Aşama 4'te bir ortamı belirli bir commit'e kurarken önce imajın varlığını kontrol et; yoksa o commit
  için publish'i yeniden çalıştır (Re-run).

```yaml
  permissions:
    contents: read
    packages: write
```
- Job düzeyindeki `permissions` workflow düzeyindekini **ezer**, birleştirmez. `contents: read` yazılmasaydı checkout
  repoyu okuyamazdı. Yazılmayan her yetki "yok" sayılır.

```yaml
  strategy:
    matrix:
      include:
        - image: reservations-api
          context: services/reservations-api
        ...
```
- Aynı 5 adım üç imaj için; matrix üç ayrı job açar (`publish (frontend)` gibi), paralel koşar. Birinin kırılması
  diğerlerini durdurmaz mı? Varsayılan `fail-fast: true`: biri kırılınca diğer koşanlar iptal edilir. Yarım yayın
  (iki imaj yeni, biri eski) riskini azaltır ama tamamen önlemez: bitmiş olan push geri alınmaz.

Adımlar:
1. **checkout**: `persist-credentials: false`, token `.git/config`'te kalmasın.
2. **setup-buildx-action**: BuildKit'in `docker-container` sürücüsü. Düz `docker build` `type=gha` cache'ine yazamaz.
3. **login-action**: `ghcr.io`'ya `github.actor` + `GITHUB_TOKEN`. Token her çalışmada GitHub'ın ürettiği, iş bitince
   geçersiz olan geçici bir anahtar; repoya ya da Secrets'a eklenen kalıcı bir şifre değil.
4. **metadata-action**: etiketleri ve OCI label'larını üretir (aşağıda).
5. **build-push-action**: derler, etiketler, push eder; katmanları GitHub Actions cache'ine yazar (`scope` imaj başına,
   yoksa üç imaj aynı cache kaydını birbirinin üstüne yazar).

Bütün action'lar SHA'ya sabit (3b'deki tj-actions gerekçesi), yanında sürüm yorumu.

### Tradeoff: ayrı publish job'u mu, docker job'una koşullu push mu?
| | Ayrı `publish` (seçilen) | `docker` içinde `if:`'li push adımı |
|---|---|---|
| Yetki | `packages: write` sadece main/etiket job'unda; PR kodu bu token'ı hiç görmez | Yetki job düzeyinde verilir: PR'da da token yazma yetkili olur; Dockerfile'daki `RUN` dahil her adım onu kullanabilir |
| Ruleset | `docker` zorunlu check'i aynen kalır | Aynı ad, ama job'un anlamı "doğrula" + "yayınla" karışır |
| Okunurluk | "Doğrulama" ve "yayın" ayrı satır; kırmızının kaynağı belli | Tek satır |
| Maliyet | main'de imajlar iki kez derlenir (birkaç dakika), gha cache azaltır | Tek derleme |

Seçim ayrı job: en az yetki ve zorunlu check'in anlamının değişmemesi, birkaç dakikalık ikinci derlemeden önemli.

### Etiket stratejisi
| Etiket | Ne zaman | Değişir mi | Ne için |
|---|---|---|---|
| `sha-abc1234` | main'e her push | **Hayır** (re-run hariç) | "Bu commit'in imajı": Aşama 4'te ortamlar bunu kullanır, rollback buna döner |
| `main` | main'e her push | Kayar | "Son merge": elle denemek için |
| `0.2.0` | `v0.2.0` etiketi | Hayır | Sürüm |
| `0.2` | `v0.2.x` etiketleri | Kayar | "0.2 serisinin son yaması" |

**`sha-` neden sadece main'de?** Etiket push'u aynı commit'i yeniden derler. `created` label'ı değiştiği için digest
farklı çıkar. `sha-abc1234`'e ikinci kez yazılsaydı "değişmez" sözü bozulurdu. Bu yüzden etiket push'unda sha etiketi
üretilmez (`enable=${{ github.ref_type == 'branch' }}`). Daha doğru yol "bir kez derle, etiketle terfi ettir"
(`docker buildx imagetools create`): Aşama 4'e not.

**`latest` kullanılmadı.**
- Artı: `docker pull imaj` kısa; herkesin alışkanlığı.
- Eksi: neyi işaret ettiği belirsiz (son main mi, son sürüm mü?). Kubernetes'te `latest` + `IfNotPresent` eski imajda
  takılı kalabilir. Rollback'te "hangi sürüme dönüyorum" sorusunun cevabı yok. Sürümsüz bir imajın yanlışlıkla prod'a
  gitmesi kolaylaşır.
- Kayan etiket ihtiyacını `main` ve `0.2` zaten karşılıyor. metadata-action semver etiketinde `latest`'i varsayılan
  olarak ekler; `flavor: latest=false` ile kapatıldı.

### OCI label'ları
metadata-action otomatik ekler; elle yazılmadı:
- `org.opencontainers.image.source` = repo URL'i. GHCR paketi **bu label sayesinde repoya bağlar**: paket sayfasında
  repo görünür, repo README'si paket sayfasına gelir.
- `org.opencontainers.image.revision` = commit SHA (imajdan koda geri gitmek için).
- `org.opencontainers.image.created`, `version`, `title`, `url`.

### Digest sabitleme
`FROM node:24.21.0-alpine` bile tam sabit değil: yayıncı aynı etiketi güvenlik yaması için yeniden basabilir.
`@sha256:...` içeriğin özetidir, değişmez. Etiket insan okusun diye kalır; Docker ikisi birlikte yazılınca digest'i kullanır.

| İmaj | Dosya | Not |
|---|---|---|
| `dotnet/sdk:10.0.401@sha256:e70c…` | 2 API Dockerfile'ı | `global.json` ile aynı SDK. `sdk:10.0`'ın digest'i farklıydı: kayan etiket gerçekten başka SDK veriyordu |
| `dotnet/aspnet:10.0.16-alpine3.24@sha256:9dd9…` | 2 API Dockerfile'ı | `10.0-alpine` ile bugün aynı digest |
| `node:24.21.0-alpine@sha256:ebfe…` | frontend | |
| `nginx-unprivileged:1.30.6-alpine@sha256:f511…` | frontend | |
| `postgres:17.12-alpine@sha256:cc4e…` | compose | `17-alpine` ile bugün aynı digest |
| `axllent/mailpit:v1.34.1@sha256:1c0b…` | compose | |

Digest'ler çoklu mimari index digest'i (amd64 + arm64 aynı satırla çalışır). Güncellemek:
```powershell
docker buildx imagetools inspect mcr.microsoft.com/dotnet/aspnet:10.0-alpine   # "Digest:" satırı
```
Etiket tam sürüm (`10.0.16-alpine3.24`, `17.12-alpine`): sürüm yorumda değil etikette durur, digest güncellenince
etiket de değişmek zorunda kalır, yorum gibi eskiyemez. Kayan etiketi (`10.0-alpine`) sadece yeni sürümü bulmak için
sorgula, sonra tam sürüm etiketini ve digest'ini yaz.

**`unknown/unknown` satırı:** GHCR paket sayfasında imajın yanında `unknown/unknown` platformlu ek bir satır görünebilir.
Bu ikinci bir mimari değil; build-push-action'ın varsayılan olarak eklediği provenance kaydı (imaj nasıl, nerede derlendi).
mailpit'in index'inde de aynısı var. (Merge sonrası paket sayfasında doğrulanacak.)

Bedeli: güvenlik yamaları artık kendiliğinden gelmez; birinin digest'i güncellemesi gerekir (Dependabot: "Henüz yok").

### Komutlar
```powershell
# Yerelde: digest'li FROM'lar çekiliyor mu, imajlar derleniyor mu
docker build services/reservations-api
docker build services/mail-service-api
docker build frontend
docker compose config --quiet; docker compose pull postgres mailpit
```

### Merge sonrası sıra (Taha)
Sıra bilerek böyle: deney etiketi ancak etiket ruleset'inden **önce** silinebilir.
1. **Merge** → main çalışmasında `publish (…)` üç satır yeşil, GHCR'da üç paket (`sha-…`, `main`).
2. **Paketleri public yap** (aşağıda) + **doğrulama** (sha etiketiyle pull/çalıştır).
3. **Bozma deneyi** (`packages: write` yok) → deney etiketi ve dalı silinir.
4. **Etiket ruleset'i** (aşağıda).
5. **v0.2.0** etiketi + GitHub Release.

### 1-2. Paketleri public yapma
GHCR paketleri ilk gönderimde **private** olabilir. Aşama 4'te kind'ın şifresiz çekebilmesi için public olmalı:
1. `https://github.com/TAHA6734?tab=packages` → `rezervops-reservations-api`.
2. Sağda **Package settings** → en altta **Danger Zone** → **Change visibility** → **Public** → paket adını yaz → onayla.
3. Diğer iki paket için tekrar.

Not: GitHub belgelerine göre public yapılan paket tekrar private yapılamaz. Paket sayfasında "rezervops" repo bağlantısı
görünmeli (source label'ının işi).

### 2. Doğrulama (sha etiketiyle)
```powershell
git switch main; if ($?) { git pull }
$sha = git rev-parse --short=7 HEAD          # metadata-action'ın sha- etiketi 7 karakter
$img = "ghcr.io/taha6734/rezervops-mail-service-api:sha-$sha"
docker pull $img                              # private ise önce: docker login ghcr.io (read:packages yetkili PAT)
docker image inspect $img --format '{{json .Config.Labels}}'   # source, revision (= tam commit SHA), created
```
Not: art arda merge'lerde bir commit'in publish'i "cancelled" olabilir (bkz. concurrency); o zaman o sha imajı yoktur.

Uçtan uca (derleme yok, sadece GHCR imajları): repoya girmeyen bir override dosyası, ör. `$env:TEMP\ghcr.yml`
(`abc1234` yerine `$sha` değeri):
```yaml
services:
  reservations-api: { image: "ghcr.io/taha6734/rezervops-reservations-api:sha-abc1234" }
  mail-service-api: { image: "ghcr.io/taha6734/rezervops-mail-service-api:sha-abc1234" }
  frontend:         { image: "ghcr.io/taha6734/rezervops-frontend:sha-abc1234" }
```
```powershell
$f = @("-f", "docker-compose.yml", "-f", "$env:TEMP\ghcr.yml")
docker compose @f pull reservations-api mail-service-api frontend   # önce açıkça çek: up --no-build eksik imajı çekmeyebilir
docker compose @f up --no-build -d                                  # --no-build: build: satırları yok sayılır
docker compose ps                                                   # hepsi healthy
# localhost:3000'den rezervasyon → localhost:8025'te onay maili
docker compose @f down
```

### 3. Bilerek bozma deneyi: `packages: write`'ı kaldır
`deney/` dalının PR'ı publish'i tetiklemez (PR'da asla), main'i bozmak da istemiyoruz. Güvenli yol: **ön sürüm etiketi**.
Etiket push'u, etiketin gösterdiği commit'teki `ci.yml` ile çalışır; main'e dokunulmaz.
```powershell
git switch -c deney/paket-yetkisi main
# ci.yml → publish job'undan "packages: write" satırını sil, commit
git push -u origin deney/paket-yetkisi                    # dal push'u CI tetiklemez (push tetikleyicisi sadece main ve semver etiket)
git tag v0.0.0-deney.1; if ($?) { git push origin v0.0.0-deney.1 }
```
- **Beklenen:** backend/frontend/docker yeşil; publish'te login **geçer** (token geçerli), push **reddedilir**
  (yazma yetkisi yok). Gerçek hata mesajı "Gerçek sonuçlar"a yazılacak.
- Ön sürüm olduğu için `0.0` etiketi üretilmez; push başarısız olacağı için paket sürümü de oluşmaz.
- Ders: **login ≠ yetki**. Token'ın neye yazabileceğini `permissions` belirler.
- Temizlik (**4. adımdan önce**; ruleset'ten sonra etiket silinemez):
```powershell
git push origin --delete v0.0.0-deney.1; git tag -d v0.0.0-deney.1
git switch main; git branch -D deney/paket-yetkisi; git push origin --delete deney/paket-yetkisi
```

### 4. Etiket ruleset'i (Taha)
Amaç: yayınlanmış bir sürüm etiketi **taşınamasın, silinemesin**. `v0.2.0` bir kez atıldıysa hep aynı commit'i göstersin.
Settings → Rules → Rulesets → **New ruleset → New tag ruleset**:
- Ruleset name: `surum-etiketleri`, Enforcement status: **Active**.
- **Bypass list: boş.** Aşama 2'deki dal ruleset'iyle aynı ilke: admin bypass olursa koruma sahibine (Taha'ya) işlemez.
- Target tags → **Add target → Include by pattern** → `v*`.
- Rules:
  - Restrict creations: **kapalı** (yeni sürüm etiketi atılabilsin).
  - Restrict updates: **açık** (etiket başka commit'e taşınamaz).
  - Restrict deletions: **açık** (etiket silinemez).
  - Block force pushes: **açık**.
- Create.

**Dikkat:** bu ruleset'ten sonra `v*` ile başlayan deney etiketleri de **silinemez**. Bundan sonraki etiket deneyleri ya
ruleset geçici olarak kapatılıp yapılır ya da hiç yapılmaz. Bu yüzden 3. adımın temizliği önce.
Etiket sahibine bile kilitli: yanlış commit'e atılmış bir sürüm etiketi düzeltilemez, yeni bir yama sürümü (`v0.2.1`) atılır.

### 5. Aşama 3 kapanışı: v0.2.0
```powershell
git switch main; if ($?) { git pull }
if ($?) { git tag -a v0.2.0 -m "Aşama 3: CI, SonarCloud, GHCR" }
if ($?) { git push origin v0.2.0 }        # CI → publish: 0.2.0 ve 0.2 etiketli imajlar
gh release create v0.2.0 --verify-tag --title "v0.2.0: Aşama 3 (CI)" --generate-notes
```
Sonra: Releases sayfası ve 3 paketin `0.2.0` / `0.2` etiketleri kontrol edilir. MINOR artışı: geriye uyumlu yeni
yetenek (CI + paket), API değişmedi (bkz. `docs/git-akisi.md`, SemVer).

### Gerçek sonuçlar

#### İlk yayın (PR #13 merge'ü, `815341f`, 10 Aralık 2026)
- main çalışması yeşil: backend, frontend, docker, sonarcloud ve `publish` (3 satır).
- GHCR'da üç paket, her birinde `main` ve `sha-815341f` etiketleri.
- **Paketler public geldi.** Planda "ilk gönderimde private olabilir" demiştik; public repodan `GITHUB_TOKEN` ile
  gönderilen paketler repo görünürlüğünü aldı. Kanıt: `docker logout ghcr.io` sonrası, giriş yapmadan
  `docker pull ghcr.io/taha6734/rezervops-mail-service-api:sha-815341f` çalıştı. Anonim token ile manifest isteği de
  üç paket için HTTP 200 verdi. "1-2. Paketleri public yapma" adımına gerek kalmadı.
- **Label'lar doğru** (`docker image inspect`):
  - `org.opencontainers.image.source` = `https://github.com/TAHA6734/rezervops`
  - `org.opencontainers.image.revision` = `815341fb00e35d77ca471670cc0031679ac19933` (tam commit)
  - `org.opencontainers.image.created` = `2026-12-10T18:05:38.109Z`, `version` = `main`
- **`unknown/unknown` = provenance:** `docker buildx imagetools inspect` imajın index'inde iki manifest gösterdi:
  `linux/amd64` (imajın kendisi) ve `unknown/unknown`. İkincisinin annotation'ı
  `vnd.docker.reference.type: attestation-manifest`, yani ikinci bir mimari değil, provenance kaydı.
- **`main` ve `sha-815341f` aynı digest:** frontend için ikisi de `sha256:3cfa6ff15f85…`.
- **Uçtan uca (Taha):** GHCR imajlarıyla override dosyası + `docker compose … pull` + `up --no-build -d`: servisler
  ayağa kalktı, tarayıcıdan rezervasyon yapıldı, onay maili Mailpit'te göründü. Yerelde hiçbir şey derlenmedi:
  çalışan imajlar CI'ın ürettiğinin aynısı.

#### Bozma deneyi: `packages: write` yok (`v0.0.0-deney.1`, commit `6fd50d9`)
Deney commit'i `deney/paket-yetkisi` dalındaydı, main'e hiçbir şey gitmedi. CI'ı etiket push'u başlattı.

| Job | Sonuç | Not |
|---|---|---|
| backend / frontend / docker | yeşil | Deney sadece publish'i ilgilendiriyor |
| sonarcloud | **skipped** | Etiket push'unda koşmaz (`if: github.ref == 'refs/heads/main' …`) |
| publish (reservations-api) | **kırmızı** | login **geçti**, build-push push'ta **reddedildi** |
| publish (frontend), publish (mail-service-api) | cancelled | `fail-fast`: ilk kırmızı diğer ikisini iptal etti |

Job'un başındaki "GITHUB_TOKEN Permissions" grubu token'ın gerçek yetkisini gösterdi: `Contents: read`, `Metadata: read`.
`Packages` yok.

Hata mesajı (aynen):
```text
##[error]buildx failed with: failed to build: failed to solve: failed to push ghcr.io/taha6734/rezervops-reservations-api:0.0.0-deney.1: denied: installation not allowed to Write organization package
```
- İmaj derlendi, sadece push reddedildi: kırık olan yetki, kod değil.
- Mesajda "organization package" geçiyor ama paket kullanıcıya ait. GHCR'ın genel ret mesajı; asıl bilgi
  `denied` + "not allowed to Write".
- **GHCR'da iz yok:** üç pakette de `0.0.0-deney.1` manifest isteği HTTP 404 verdi, etiket listesi sadece
  `["main","sha-815341f"]`.
- **Temizlik:** etiket ve dal uzaktan ve yerelden silindi. `git ls-remote origin` çıktısında `deney` geçen satır yok.

**Ders: login ≠ yazma yetkisi.** `docker login` sadece "bu token geçerli mi" diye sorar ve geçerliyse kapıyı açar.
Token'ın neye yazabileceğine `permissions` bloğu karar verir, ve bu karar push anında devreye girer. Yetki eksikse
pipeline login'de değil, ilk yazma denemesinde kırılır. Bu yüzden `packages: write` sadece publish job'unda:
diğer job'ların token'ı aynı push'u denese aynı `denied` hatasını alırdı.

### Henüz yok (3d)
- **Bir kez derle, terfi ettir**: etiket push'u yeniden derliyor; doğrusu `sha-` imajına `imagetools create` ile
  `0.2.0` etiketi eklemek (aynı digest). Aşama 4'te Acceptance/Prod için önemli.
- "Her main commit'inin imajı var" garantisi (concurrency bedeli; bkz. publish job'u).
- Dependabot: digest'leri ve action SHA'larını güncel tutan PR'lar.
- Testcontainers'taki postgres imajı digest'e sabit değil.
- İmaj imzalama (cosign) ve SBOM.
- İmaj güvenlik taraması (Trivy): Aşama 5.
- Çoklu mimari (arm64) imaj: sadece amd64 derleniyor.
- `org.opencontainers.image.title` üç imajda da `rezervops` (metadata-action repo adını kullanıyor). İmaj adı yazılabilir:
  metadata-action'a `labels: org.opencontainers.image.title=rezervops-${{ matrix.image }}`. Zorunlu değil, şimdilik dokunulmadı.
