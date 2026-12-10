# Aşama 3: CI (testler, Actions, SonarCloud, GHCR)

Videodaki karşılığı: "kod her push'ta otomatik derlenir ve test edilir; test kırmızıysa merge yok".
Bu belgede iki parça var: **3a testler**, **3b CI workflow** (GitHub Actions). SonarCloud ve GHCR sonraki parçalarda.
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
- SonarCloud, GHCR imajları: Aşama 3'ün sonraki parçaları.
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
3. `dotnet test -c Release --no-build --collect:"XPlat Code Coverage" --logger trx --results-directory TestResults`:
   kökten 3 proje. Her proje kendi `TestResults/<guid>/coverage.cobertura.xml` dosyasını ve bir `.trx` (test sonucu) yazar.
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
dotnet test -c Release --collect:"XPlat Code Coverage" --logger trx --results-directory TestResults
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
- Dockerfile'lardaki `mcr.microsoft.com/dotnet/sdk:10.0` ve `aspnet:10.0-alpine` kayan etiket: imajdaki SDK `global.json`
  ile aynı olmayabilir, yarın başka sürüm gelebilir. Aşama 3d'de (GHCR) sürüm ya da digest ile sabitlenecek.
- SonarCloud, GHCR push.
