# Aşama 4: Ortamlar (kind, Terraform, Kubernetes, Helm, Argo CD)

Videodaki DTAP: **D**evelopment, **T**est, **A**cceptance, **P**roduction. Bizde:

| Ortam | Nerede | Aşama |
|---|---|---|
| Dev | `docker compose` (bilgisayarında, kod derlenir) | 1 |
| Test | kind cluster'ı, `test` namespace'i | 4a (elle), 4b+ (Helm/Argo CD) |
| Acceptance | aynı cluster, `acceptance` namespace'i | 4b+ |
| Prod | aynı cluster, `prod` namespace'i | 4b+ |

Gerçek şirkette T/A/P genelde ayrı cluster'lar (hatta ayrı hesaplar) olur. Ücretsiz ve 16 GB'lık makinede tek
cluster + namespace ayrımı aynı fikri öğretir: aynı imaj, farklı ortam ayarı.

Parçalar:
- **4a:** Terraform ile kind cluster'ı + namespace'ler; Helm'siz düz YAML ile `test`'e ilk deploy.
- 4b: Helm chart'ları, ingress. 4c: Argo CD (GitOps).

---

## 4a: kind cluster'ı ve ilk manuel deploy

### Ne yaptık
- `infra/terraform/`: kind cluster'ı `rezervops` (1 node, 80/443 host portları ingress için hazır) ve
  `test`, `acceptance`, `prod` namespace'leri. Provider sürümleri tam sabit, `.terraform.lock.hcl` commit'li.
- `.gitignore`: `terraform.tfstate`, `.terraform/`, plan dosyası repoya girmez (neden aşağıda).
- `deploy/manuel/postgres.yaml`: PVC + Deployment + Service.
- `deploy/manuel/reservations-api.yaml`: GHCR'daki `0.2.0` imajı, Deployment + Service, üç probe.
- Veritabanı şifresi bir Kubernetes Secret'ında; Secret repoda yok, Taha `kubectl` ile oluşturur.

### Videodaki karşılığı
- "Ortamlar" (DTAP): `test` / `acceptance` / `prod` namespace'leri.
- "Infrastructure as Code": cluster'ı tıklayarak değil, kodla (Terraform) kurmak. Silip aynısını yeniden kurabilirsin.
- "Deploy": derlenmiş imajı (Aşama 3d'de GHCR'a gitti) bir ortama koymak. Burada derleme yok: CI'ın ürettiği imajın aynısı çalışır.

### Kubernetes kelimeleri (compose karşılığıyla)

| Kubernetes | Ne | compose'da en yakın şey |
|---|---|---|
| Cluster | Konteynerleri çalıştıran makineler + yönetim beyni | Docker Desktop'ın kendisi |
| Node | Cluster'daki bir makine. kind'da bir Docker konteyneri | (yok; tek makine) |
| Namespace | Cluster içinde ayrı oda; adlar odalar arasında çakışmaz | Ayrı bir compose projesi (`-p`) |
| Pod | Bir (ya da birkaç) konteyner + IP'si. Ölümlüdür, yenisi başka isimle gelir | Bir konteyner |
| Deployment | "Bu kalıptan N pod hep çalışsın" isteği. Eksik pod'u tamamlar, sürüm güncellemesini yönetir | `services.<ad>` + `restart:` |
| ReplicaSet | Deployment'ın altındaki sayıcı; pod sayısını tutar. Elle yazmazsın | (yok) |
| Service | Sabit DNS adı + pod'lara yük dağıtımı | Servis adının DNS adı olması |
| PVC | "Bana şu kadar kalıcı disk ver" talebi | `volumes: pgdata` |
| Secret | Hassas değer deposu (base64, şifreli değil) | `.env` dosyası |
| Probe | Kubelet'in konteynere sorduğu "iyi misin?" | `healthcheck:` |

---

### Terraform: `infra/terraform/`

Terraform "olması gereken durumu" yazdığın bir araç. `plan` mevcut durumla farkı gösterir, `apply` farkı kapatır.
Mevcut durumu **state** dosyasında (`terraform.tfstate`) hatırlar.

#### `versions.tf`
```hcl
terraform {
  required_version = "1.17.3"
```
Bu kodu çalıştırabilecek Terraform sürümü. Başka sürümde `init` hata verir. Tam sabit: herkes aynı sürüm.

```hcl
  required_providers {
    kind       = { source = "tehcyx/kind",          version = "0.13.0" }
    kubernetes = { source = "hashicorp/kubernetes", version = "3.6.0" }
```
**Provider** = Terraform'un bir sisteme konuşmasını sağlayan eklenti. `kind` provider'ı cluster'ı yaratır
(kind CLI'ını değil, kind'ın Go kütüphanesini kullanır; bu yüzden kurulu `kind` 0.33.0 ile sürümü bağımsız).
`kubernetes` provider'ı cluster'ın içine nesne (namespace) koyar. `source` = registry'deki adres.

compose karşılığı yok; en yakını Dockerfile'daki `FROM imaj:sürüm@digest`: "tam olarak bunu kullan".

#### `.terraform.lock.hcl` (Taha'nın `init`'i üretir, commit'lenir)
`versions.tf` "hangi sürüm" der; lock dosyası "o sürümün indirilen dosyasının hash'i bu" der. Biri registry'de dosyayı
değiştirse `init` hash uyuşmazlığıyla durur. npm'deki `package-lock.json` gibi. Windows'ta `init` sadece
`windows_amd64` hash'ini yazar; ileride CI Linux'ta çalışırsa diye `linux_amd64` da eklenir (komut aşağıda).

#### `main.tf` blok 1: `kind_cluster`
```hcl
resource "kind_cluster" "rezervops" {
  name = "rezervops"
```
`resource "<tür>" "<terraform içindeki ad>"`. `name` cluster'ın gerçek adı; kubectl context'i `kind-rezervops` olur.

```hcl
  node_image = "kindest/node:v1.36.4@sha256:099e0493…"
```
Node konteynerinin imajı = Kubernetes sürümü. Digest'e sabit (3d kuralı). v1.36: kubectl 1.36.1 ile aynı minor
(kubectl, sunucudan en fazla bir minor uzak olmalı). Değer kind 0.33.0 sürüm notlarından.

```hcl
  wait_for_ready = true
```
Apply, control plane hazır olunca biter. Yoksa namespace'leri oluşturmaya çalışırken API henüz cevap vermeyebilir.

```hcl
  kind_config {
    kind        = "Cluster"
    api_version = "kind.x-k8s.io/v1alpha4"
    node {
      role = "control-plane"
```
kind'ın kendi ayar dosyasının (YAML) HCL hali. Tek node: hem yönetim (control-plane) hem uygulama pod'ları.
Worker eklemek RAM yer; öğrenmek için gerek yok.

```hcl
      kubeadm_config_patches = ["kind: InitConfiguration\nnodeRegistration:\n  kubeletExtraArgs:\n    node-labels: \"ingress-ready=true\"\n"]
```
Node'a `ingress-ready=true` etiketi. 4b'de kuracağımız ingress-nginx'in kind sürümü sadece bu etiketli node'a
yerleşir. Şimdi koyuyoruz çünkü kind cluster'ı **sonradan değiştirilemez**: bu satırı sonra eklemek cluster'ı
silip yeniden kurmak demek (plan'da `-/+`).

```hcl
      extra_port_mappings {
        container_port = 80
        host_port      = 80
        listen_address = "127.0.0.1"
      }
```
compose'daki `"127.0.0.1:<host>:<konteyner>"` kalıbıyla aynı fikir (compose'da 80 yok; ör. frontend `127.0.0.1:3000:8080`): Windows'un 80 portu → node konteynerinin 80 portu. Şimdilik orada dinleyen
yok; 4b'de ingress dinleyecek ve `http://localhost` siteyi açacak. `127.0.0.1`: ağdaki başka makine erişemez
(compose'daki kuralımız). 443 aynı şekilde.

#### `main.tf` blok 2: `provider "kubernetes"`
```hcl
provider "kubernetes" {
  host                   = kind_cluster.rezervops.endpoint
  client_certificate     = kind_cluster.rezervops.client_certificate
  client_key             = kind_cluster.rezervops.client_key
  cluster_ca_certificate = kind_cluster.rezervops.cluster_ca_certificate
}
```
kubernetes provider'ının hangi cluster'a, hangi kimlikle bağlanacağı. Değerler cluster kaynağının çıktıları.
`client_key` = cluster'ın **yönetici anahtarı**. Bu değerler state'e yazılır: state'in neden repoya girmediği burada.

Bilinen tuzak: provider, aynı apply'da oluşan bir cluster'dan besleniyor. İlk kurulumda sorun yok. Ama cluster'ı
yeniden yaratan bir değişiklik (`-/+`) yaparsan namespace'ler eski cluster'ın bilgisiyle planlanır; o zaman önce
`terraform apply -target=kind_cluster.rezervops`, sonra düz `apply` (iki adım).

#### `main.tf` blok 3: namespace'ler
```hcl
resource "kubernetes_namespace_v1" "env" {
  for_each = toset(["test", "acceptance", "prod"])
  metadata {
    name = each.key
  }
}
```
`for_each`: listedeki her ad için bir kaynak. Plan'da `kubernetes_namespace_v1.env["test"]` gibi görünür.
`_v1` soneki: provider'ın güncel adı (eski `kubernetes_namespace` kullanımdan kalkıyor).
`kubectl create namespace test` komutunun kod hali; farkı, silip yeniden kurunca kendiliğinden yine oluşması.

#### State neden repoya girmez
Aynı anahtar bir yerde daha var: kind provider'ı kubeconfig'i `~/.kube/config`'e ek olarak çalışma klasörüne
`infra/terraform/rezervops-config` adıyla yazıyor (apply sonrası fark edildi, o da `.gitignore`'da).

`terraform.tfstate` düz JSON: cluster'ın `client_key`'i, `kubeconfig`'i açık metin durur. Public repoya girerse
herkes cluster'ın yöneticisi olur. `.gitignore`'da `*.tfstate`, `*.tfstate.*` (yedekler), `.terraform/` (indirilen
provider'lar, büyük ikili dosyalar) ve plan dosyası (`tfplan`, o da değerleri içerir) var.
Şirketlerde state uzak bir yerde (S3, Terraform Cloud) şifreli ve kilitli tutulur: "henüz yok" listesinde.

### Terraform komutları (Taha çalıştırır)
```powershell
cd infra/terraform
terraform init                 # provider'ları indirir (.terraform/), .terraform.lock.hcl'i yazar
terraform providers lock -platform=windows_amd64 -platform=linux_amd64   # lock dosyasına Linux hash'i de ekle
terraform fmt -check           # biçim kontrolü; çıktı yoksa temiz
terraform validate             # "Success! The configuration is valid."
terraform plan -out tfplan     # ne yapacağını göster, planı dosyaya kaydet
terraform apply tfplan         # SADECE kaydedilen planı uygula (arada bir şey değişmiş olamaz)
cd ../..
```
`apply tfplan` neden: plan'ı okudun, onayladın; apply tam onu yapsın. Düz `apply` planı yeniden hesaplar ve tekrar "yes" sorar.

### Plan çıktısını okumak
Satır başındaki simge, kaynağa ne olacağını söyler:

| Simge | Anlamı | Ne yapmalı |
|---|---|---|
| `+` | oluşturulacak | Beklenen (ilk kurulum) |
| `~` | yerinde güncellenecek | Hangi alan değişiyor, oku |
| `-` | silinecek | Neden silindiğini anla |
| `-/+` | **silinip yeniden yaratılacak** (replace) | Dur. Cluster için bu: içindeki her şey gider |
| `<=` | sadece okunacak (data source) | Zararsız |

Bu ilk planda beklenen:
```text
  # kind_cluster.rezervops will be created
  + resource "kind_cluster" "rezervops" {
      + client_certificate = (known after apply)
      + client_key         = (sensitive value)
      + endpoint           = (known after apply)
      + name               = "rezervops"
      + node_image         = "kindest/node:v1.36.4@sha256:…"
      ...
  # kubernetes_namespace_v1.env["acceptance"] will be created
  # kubernetes_namespace_v1.env["prod"] will be created
  # kubernetes_namespace_v1.env["test"] will be created

Plan: 4 to add, 0 to change, 0 to destroy.
```
- `(known after apply)`: değer ancak kaynak oluşunca belli (endpoint'in portu gibi).
- `(sensitive value)`: Terraform ekrana basmıyor ama **state'e yazıyor**.
- Son satır özet: 1 cluster + 3 namespace = 4. Sayı farklıysa apply etme, sor.
- `# forces replacement` notu görürsen o alan değişikliği `-/+` sebebidir.

Apply sonrası bir kez bak (sonra ekranı temizle): state'te anahtar açıkta mı?
```powershell
terraform -chdir=infra/terraform state list                              # 4 kaynak
terraform -chdir=infra/terraform state show kind_cluster.rezervops       # client_key = (sensitive value) der
terraform -chdir=infra/terraform show -json | Select-String -Quiet client_key   # True: anahtar JSON'da açık metin (state'in sır olduğunun kanıtı)
# -Quiet şart: JSON tek satır, -Quiet olmadan private key'in tamamı ekrana basılır (ekran görüntüsüne girmesin)
```

### Cluster'ı kontrol (Taha)
```powershell
kubectl config current-context      # kind-rezervops
kubectl get nodes                   # rezervops-control-plane   Ready   control-plane   …   v1.36.4
kubectl get namespaces              # default, kube-*, local-path-storage + test, acceptance, prod
docker ps --filter name=rezervops   # node aslında bir Docker konteyneri; PORTS: 127.0.0.1:80->80, 127.0.0.1:443->443
```

---

### Manuel deploy: `deploy/manuel/`

Neden Helm'siz: Helm bu YAML'ları şablondan üretir. Önce şablonun ürettiği şeyi elle yazıp anlamak, 4b'de Helm'in
neyi kolaylaştırdığını görmeyi sağlar. Her nesnede `namespace: test` açık yazılı: `-n` unutulursa `default`'a gitmesin.

#### Her YAML nesnesinin iskeleti
```yaml
apiVersion: apps/v1      # nesne türünün API grubu/sürümü
kind: Deployment         # nesne türü
metadata:                # kimlik: ad, namespace, etiketler
spec:                    # istenen durum
```
`---` bir dosyada birden çok nesneyi ayırır. `kubectl apply` "istenen durumu" cluster'a yazar; Kubernetes
gerçek durumu ona yaklaştırmak için sürekli çalışır (kontrol döngüsü). compose'da `up` bir kere yapar ve biter.

#### `postgres.yaml`

**PVC** ≈ `volumes: pgdata`
```yaml
kind: PersistentVolumeClaim
spec:
  accessModes: ["ReadWriteOnce"]   # disk aynı anda tek node'a bağlanır
  resources: { requests: { storage: 1Gi } }
```
"1 GB kalıcı disk istiyorum." `storageClassName` yazmadık: kind'ın varsayılanı `standard` (local-path)
node konteynerinin içinde bir klasör açar. Pod silinse de PVC ve verisi kalır; PVC silinirse veri gider.

**Deployment**
```yaml
spec:
  replicas: 1
  strategy: { type: Recreate }
```
`Recreate`: güncellemede önce eski pod kapanır, sonra yenisi açılır. Varsayılan `RollingUpdate` önce yenisini
açardı; iki postgres aynı disk klasörüne yazmaya çalışırdı. Veritabanında rolling update yok.
**Sınırı (Deney 4'te görüldü):** Recreate sadece rollout'ta (şablon/imaj değişince) geçerli. Pod silinince
ReplicaSet yenisini **hemen** açar, eskisinin kapanmasını beklemez. Bu garantiyi StatefulSet verir.

```yaml
  selector: { matchLabels: { app: postgres } }
  template:
    metadata: { labels: { app: postgres } }
```
`template` pod kalıbı. `selector` Deployment'ın hangi pod'ları sahiplendiği; etiketler aynı olmak zorunda
(değilse apply hata verir). compose'da servis adı bu işi görür; Kubernetes'te bağlantılar hep **etiketle** kurulur.

```yaml
      containers:
        - name: postgres
          image: postgres:17.12-alpine@sha256:cc4e…   # compose'la aynı digest
          env:
            - name: POSTGRES_PASSWORD
              valueFrom: { secretKeyRef: { name: postgres-auth, key: password } }
```
compose'daki `POSTGRES_PASSWORD: ${POSTGRES_PASSWORD}`. Orada değer `.env`'den gelir, burada Secret'tan.
Kullanıcı ve DB adı sır değil, düz yazılı.

```yaml
          volumeMounts: [{ name: data, mountPath: /var/lib/postgresql/data }]
      volumes:
        - name: data
          persistentVolumeClaim: { claimName: postgres-data }
```
compose'daki `pgdata:/var/lib/postgresql/data` iki parçaya bölünmüş: `volumes` (pod'a hangi disk), `volumeMounts`
(konteynerde nereye).

```yaml
          readinessProbe:
            exec: { command: ["pg_isready", "-U", "rezervops", "-d", "rezervops"] }
            periodSeconds: 5
```
compose `healthcheck`'inin aynısı. Başarısızsa Service bu pod'a trafik göndermez.

```yaml
          resources:
            requests: { cpu: 50m, memory: 128Mi }   # scheduler bu kadar yer ayırır
            limits: { memory: 512Mi }               # aşarsa OOMKilled
```
compose'da yazmadık; Kubernetes'te alışkanlık. `50m` = çekirdeğin %5'i. CPU limiti yok (yavaşlatır, öldürmez; bilerek).

**Service** ≈ servis adının DNS adı olması
```yaml
kind: Service
spec:
  selector: { app: postgres }
  ports: [{ port: 5432, targetPort: 5432 }]
```
Cluster içinde `postgres` (ya da `postgres.test.svc.cluster.local`) adı bu etiketli ve **ready** pod'lara gider.
Pod yeniden doğup IP'si değişse de ad aynı. `type` yok = ClusterIP: dışarıdan erişilmez (compose'da `ports:` yazmamak gibi).

#### `reservations-api.yaml`
```yaml
          image: ghcr.io/taha6734/rezervops-reservations-api:0.2.0
```
compose'da `build:` vardı; burada derleme yok, CI'ın imajı. Sürüm etiketi: hangi kodun çalıştığı belli, `latest` yok.

```yaml
            - name: ASPNETCORE_ENVIRONMENT
              value: Test
```
DTAP'in T'si. `Development` değil → Swagger kapalı (`Program.cs`). Aynı imaj, farklı ortam ayarı.

```yaml
            - name: DB_PASSWORD
              valueFrom: { secretKeyRef: { name: postgres-auth, key: password } }
            - name: ConnectionStrings__Default
              value: "Host=postgres;…;Password=$(DB_PASSWORD)"
```
Kubernetes `$(DEĞİŞKEN)`'i aynı konteynerin **daha önce tanımlanmış** env değeriyle doldurur (sıra önemli).
compose'daki `${POSTGRES_PASSWORD}` yerleştirmesinin aynısı, ama değer `.env` değil Secret. Şifre YAML'da yok.

```yaml
            - name: MailService__BaseUrl
              value: "http://mail-service-api:8080"
```
Geçerli URL olmazsa API açılışta patlar (fail-fast, `Program.cs`). Ama bu adda Service yok: mail isteği
"host bulunamadı" ile düşer, `MailServiceClient` yakalar, warning loglar, rezervasyon yine 201.
compose'da `depends_on` yazmamamızın Kubernetes'teki karşılığı: zaten `depends_on` diye bir şey yok.

**Üç probe** (hepsi `GET /health :8080`, sorulma zamanı ve sonucu farklı):

| Probe | Soru | Başarısızsa | compose |
|---|---|---|---|
| `startupProbe` | Açıldın mı? (sadece başta) | 30 x 2 sn = 60 sn sonra container yeniden başlar. Bitene kadar diğer ikisi beklemede | `start_period` |
| `livenessProbe` | Kilitlendin mi? | Container yeniden başlatılır | `healthcheck` + `restart` |
| `readinessProbe` | Trafik alabilir misin? | Service'ten çıkarılır, **öldürülmez** | (yok) |

startupProbe neden: migration `app.Run()`'dan önce çalışıyor, o sürede `/health` cevap vermez. Liveness bunu
"kilitlendi" sanıp öldürmesin. Not: `/health` veritabanına bakmıyor; DB düşse de pod "sağlıklı" kalır (Deney 4'te görülecek).

**Sıra yok, yeniden deneme var.** postgres hazır olmadan API açılırsa `Migrate()` hata verir, process çıkar,
kubelet container'ı yeniden başlatır (bekleme her seferinde uzar: CrashLoopBackOff). postgres hazır olunca kendiliğinden düzelir.

---

### Secret oluşturma (Taha; repoya girmez)
```powershell
# 32 karakter, sadece harf/rakam (";" bağlantı dizesini bozar). Komut geçmişine değer değil "$pw" yazılır.
$pw = -join ((48..57) + (65..90) + (97..122) | Get-Random -Count 32 | ForEach-Object { [char]$_ })
kubectl create secret generic postgres-auth -n test --from-literal=password=$pw
Remove-Variable pw
```
Göreceğin: `secret/postgres-auth created`.

Secret şifreli değil, base64:
```powershell
kubectl get secret postgres-auth -n test -o yaml     # data.password: <base64>; base64 çözen herkes okur
```
Bu yüzden Secret YAML'ı da repoya girmez. Git'te güvenle tutmak için Sealed Secrets / External Secrets: "henüz yok".

Not: postgres şifreyi sadece veri klasörü **boşken** (ilk açılış) okur. Secret'ı sonradan değiştirirsen eski şifre
geçerli kalır, API bağlanamaz. Sıfırdan başlamak için PVC'yi de silmen gerekir.

### Deploy (Taha)
```powershell
kubectl apply --dry-run=server -f deploy/manuel/   # sunucu şemaya göre doğrular, hiçbir şey oluşturmaz
kubectl apply -f deploy/manuel/postgres.yaml
kubectl get pvc,pods -n test -w                    # PVC Bound, pod 1/1 Running olunca Ctrl+C
kubectl apply -f deploy/manuel/reservations-api.yaml
kubectl get pods -n test -w                        # reservations-api-… 0/1 → 1/1 Running
kubectl logs -n test deploy/reservations-api       # migration log'ları, "Now listening on: http://[::]:8080"
```
Beklenen `get pods`:
```text
NAME                                READY   STATUS    RESTARTS   AGE
postgres-5c9d…-x2k4l                1/1     Running   0          1m
reservations-api-7f6b…-q8wzn        1/1     Running   0          30s
```
Pod adı = `<deployment>-<replicaset hash>-<rastgele>`. `0/1 Running` = container çalışıyor ama readiness henüz geçmedi.

İkisini tek seferde (`kubectl apply -f deploy/manuel/`) uygularsan API birkaç kez `Error`/`CrashLoopBackOff`
görebilir ve `RESTARTS` 1-2 olur: yukarıdaki "sıra yok, yeniden deneme var". Sebebi:
`kubectl logs -n test deploy/reservations-api --previous` (önceki, ölen container'ın log'u).

### Erişim: port-forward
```powershell
# Ayrı bir terminalde, açık kalsın (Ctrl+C kapatır). 5101: compose'un 5001'iyle çakışmasın.
kubectl port-forward -n test svc/reservations-api 5101:8080
```
Göreceğin: `Forwarding from 127.0.0.1:5101 -> 8080`. kubectl, senin makinenle pod arasında tünel açar; geliştirici
aracıdır, kullanıcı trafiği için değil (o 4b'de ingress).

Diğer terminalde:
```powershell
curl.exe http://localhost:5101/api/cities     # üç şehirli JSON dizisi (Türkçe harfler konsolda bozuk görünebilir)
curl.exe -i http://localhost:5101/swagger     # HTTP/1.1 404 Not Found: Test ortamında Swagger kapalı

$body = @{ roomId = 1; guestName = "Deneme Misafir"; email = "deneme@example.com"; checkIn = "2027-06-01"; checkOut = "2027-06-03" } | ConvertTo-Json
Invoke-RestMethod -Method Post -Uri http://localhost:5101/api/reservations -ContentType "application/json" -Body $body
# id, status: Active … (201)

kubectl logs -n test deploy/reservations-api --tail=20
# warn: ReservationsApi.Mail.MailServiceClient … onay maili gönderilemedi
#       System.Threading.Tasks.TaskCanceledException: … HttpClient.Timeout of 3 seconds elapsing.
# (DNS hatası beklemiştik, 3 sn timeout çıktı: "Gerçek sonuçlar" → Düzeltmeler. POST bu yüzden ~3 sn sürer.)
```
PowerShell 5.1'de `curl` = `Invoke-WebRequest`'in takma adı; gerçek curl için `curl.exe`. POST'u `Invoke-RestMethod`
ile yapıyoruz çünkü PS 5.1'de `curl.exe`'ye JSON tırnaklarını geçirmek kırılgan.

Gözlem: mail servisi yok, rezervasyon yine oldu. Yumuşak bağımlılık Kubernetes'te de çalışıyor.

---

### Bilerek bozma deneyleri (Taha)
Her deneyde ikinci terminalde `kubectl get pods -n test -w` açık olsun.

#### Deney 1: pod'u sil → geri gelir
```powershell
kubectl delete pod -n test -l app=reservations-api
```
Beklenen: eski pod `Terminating`, aynı anda **farklı isimde** yeni pod `ContainerCreating` → `Running`.
ReplicaSet "1 olmalı, 0 var" dedi ve yenisini yarattı. compose'daki `restart:` aynı konteyneri yeniden başlatır;
Kubernetes yeni pod yaratır (yeni IP, yeni ad). Bu yüzden pod'a adıyla değil Service ile ulaşılır.
Port-forward `svc/` ile açıldıysa bile pod değişince tünel kopar; yeniden başlat.

#### Deney 2: replicas 2 → sonra YAML kazanır
```powershell
kubectl scale deployment reservations-api -n test --replicas=2
kubectl get pods -n test -l app=reservations-api -o wide    # 2 pod, farklı IP'ler
kubectl get endpointslices -n test -l kubernetes.io/service-name=reservations-api   # Service'in arkasında 2 adres
kubectl apply -f deploy/manuel/reservations-api.yaml        # YAML'da replicas: 1
kubectl get pods -n test -l app=reservations-api            # biri Terminating: 1'e döndü
```
Ders: elle (imperatif) değişiklik kalıcı değil; git'teki YAML (deklaratif) tekrar uygulanınca kazanır.
4c'de Argo CD bunu otomatik yapacak: cluster'ı sürekli git'e eşitler.
Yan gözlem: ikinci pod da açılışta `Migrate()` çalıştırdı; DB zaten güncel olduğu için bir şey yapmadı.
Boş DB'de iki pod aynı anda migrate ederse yarış olur: ayrı migration Job'u "henüz yok"ta.

#### Deney 3: olmayan imaj etiketi → ImagePullBackOff
```powershell
kubectl set image deployment/reservations-api -n test api=ghcr.io/taha6734/rezervops-reservations-api:0.9.9
kubectl get pods -n test -l app=reservations-api
```
Beklenen:
```text
reservations-api-<yeni>   0/1   ErrImagePull → ImagePullBackOff
reservations-api-<eski>   1/1   Running        ← hâlâ çalışıyor
```
```powershell
kubectl describe pod -n test -l app=reservations-api   # Events: Failed to pull image "…:0.9.9": … not found
curl.exe http://localhost:5101/api/cities              # hâlâ cevap veriyor (port-forward eski pod'a bağlı)
kubectl rollout status deployment/reservations-api -n test   # "Waiting for deployment … rollout to finish" (Ctrl+C)
kubectl rollout undo deployment/reservations-api -n test     # önceki sürüme dön; yeni pod kaldırılır
```
Ders: RollingUpdate, yeni pod **ready** olmadan eskisini kapatmaz. Bozuk sürüm canlıdakini düşürmedi.
`BackOff`: kubelet tekrar dener ama aralığı her seferinde uzatır (10 sn, 20 sn, … 5 dk).
Sonra `kubectl apply -f deploy/manuel/reservations-api.yaml` ile YAML'daki hale eşitle.

#### Deney 4: postgres pod'unu sil → veri PVC'de kaldı mı
```powershell
curl.exe "http://localhost:5101/api/reservations?email=deneme@example.com"   # önce: rezervasyon listede
kubectl delete pod -n test -l app=postgres
kubectl get pods -n test -w                     # yeni postgres pod'u 0/1 → 1/1
curl.exe "http://localhost:5101/api/reservations?email=deneme@example.com"   # sonra: aynı rezervasyon hâlâ orada
kubectl get pvc -n test                         # postgres-data hep Bound, AGE değişmedi
```
Ders: pod ölümlü, PVC değil. Yeni pod aynı diske bağlandı.
Ara gözlem: postgres kapanırken API isteği 500 döner (sebebi "Gerçek sonuçlar" → Düzeltmeler), ama reservations-api pod'u **yeniden başlamaz**
(`RESTARTS` 0 kalır), çünkü `/health` DB'ye bakmıyor. Doğru mu? Liveness için evet (DB düşünce API'yi öldürmek
işe yaramaz); readiness için tartışmalı. Aşama 6 (izleme) notu.
(PVC'yi silmek veriyi gerçekten siler: deneme dışı.)

---

### kubectl kopya kâğıdı

Ortak bayraklar: `-n <namespace>` (yoksa `default`!), `-l app=<ad>` (etiketle seç), `-w` (izle, Ctrl+C),
`-o wide` (IP/node), `-o yaml` (nesnenin tamamı), `-A` (tüm namespace'ler).

| Komut | Ne yapar | compose karşılığı |
|---|---|---|
| `kubectl get pods -n test` | Pod listesi, durum, yeniden başlama sayısı | `docker compose ps` |
| `kubectl get all -n test` | Pod, Deployment, ReplicaSet, Service hepsi | |
| `kubectl get pods -n test -w` | Değişiklikleri canlı izle | |
| `kubectl describe pod -n test <ad>` | Ayrıntı + en altta **Events** (neden başlamadı, probe hataları) | `docker inspect` |
| `kubectl describe deployment -n test reservations-api` | Strateji, imaj, rollout durumu | |
| `kubectl logs -n test deploy/reservations-api` | Log (Deployment'tan bir pod seçer) | `docker compose logs <servis>` |
| `kubectl logs -n test <pod> -f` | Canlı log | `logs -f` |
| `kubectl logs -n test <pod> --previous` | **Çöken önceki** container'ın log'u (CrashLoop'ta şart) | |
| `kubectl port-forward -n test svc/reservations-api 5101:8080` | Makinenden Service'e tünel | `ports: "5101:8080"` |
| `kubectl delete pod -n test <ad>` | Pod'u sil (Deployment yenisini yaratır) | `docker rm -f` (ama o geri gelmez) |
| `kubectl delete -f deploy/manuel/` | Dosyadaki nesneleri sil (PVC dahil: veri gider) | `docker compose down -v` |
| `kubectl apply -f <dosya/klasör>` | İstenen durumu yaz | `docker compose up -d` |
| `kubectl exec -n test -it deploy/postgres -- psql -U rezervops` | Container içinde komut | `docker compose exec` |
| `kubectl rollout undo deployment/<ad> -n test` | Önceki sürüme dön | |

Hata ayıklama sırası: `get pods` (STATUS ne?) → `describe pod` (Events) → `logs` / `logs --previous`.

| STATUS | Anlamı |
|---|---|
| `Pending` | Yer bulunamadı ya da PVC bağlanmadı (`describe`'a bak) |
| `ContainerCreating` | İmaj çekiliyor / disk bağlanıyor |
| `ErrImagePull` / `ImagePullBackOff` | İmaj yok, etiket yanlış ya da yetki yok |
| `CreateContainerConfigError` | Genelde Secret yok ya da anahtar adı yanlış |
| `CrashLoopBackOff` | Uygulama açılıp çöküyor (`logs --previous`) |
| `Running` ama `0/1` | Çalışıyor, readiness geçmedi |
| `OOMKilled` (describe'da) | Memory limiti aşıldı |

### Temizlik
```powershell
kubectl delete -f deploy/manuel/                        # test'teki her şey (PVC dahil)
terraform -chdir=infra/terraform destroy                # cluster'ı tamamen sil ("yes" ister)
```
Cluster'ı silmek RAM'i geri verir; yeniden `plan`/`apply` aynısını kurar (IaC'nin faydası).

### Gerçek sonuçlar (11 Aralık 2026)

#### Kurulum
- Araçlar: Terraform 1.17.3, kubectl 1.36.1, kind 0.33.0, Helm 4.3.3. Docker'a ayrılan RAM ~7,6 GB.
- `terraform plan`: `Plan: 4 to add, 0 to change, 0 to destroy.` (1 cluster + 3 namespace). `apply tfplan` sorunsuz.
- `.terraform.lock.hcl`: iki provider, her biri için `windows_amd64` + `linux_amd64` hash'i (`providers lock`).
- `kubectl get nodes`: `rezervops-control-plane   Ready   control-plane   v1.36.4`.
- `kubectl get ns`: `test`, `acceptance`, `prod` → `Active`.
- **Sürpriz:** kind provider'ı kubeconfig'i `infra/terraform/rezervops-config` olarak da yazdı (içinde `client-key-data`).
  `git status`'ta untracked göründü, commit'lenmeden `.gitignore`'a eklendi. Ders: apply'dan sonra `git status --ignored` bak.

İlk deploy zaman çizelgesi (iki YAML art arda uygulandı):

| Ne | Süre | Not |
|---|---|---|
| postgres `1/1 Running` | 54 sn | İmaj çekme + ilk `initdb` |
| reservations-api `1/1 Running` | 73 sn, **3 restart** | postgres hazır değilken `Migrate()` patladı → container çıktı → kubelet yeniden başlattı, her seferinde daha uzun bekleyerek (backoff). postgres hazır olunca kendiliğinden düzeldi |

Bu, compose'daki `depends_on: service_healthy`'nin Kubernetes'te olmamasının doğrudan sonucu: sıra yok, yeniden deneme var.

#### Erişim
- `GET /api/cities` → 200, üç şehir.
- `GET /swagger` → **404**: `ASPNETCORE_ENVIRONMENT=Test`, Swagger sadece Development'ta.
- `POST /api/reservations` (Deneme Misafir, 2027-06-01) → **201**, id 1.
- Log'da `MailServiceClient … onay maili gönderilemedi` uyarısı. Mail servisi yok, rezervasyon yine oldu: yumuşak bağımlılık çalışıyor.

#### Bozma deneyleri
Deneyler port-forward **5102** üzerinden yapıldı (5101 o sırada Taha'nın kendi port-forward'ında açıktı; komutlardaki 5101 yerine 5102 okunmalı).

| Deney | Beklenen | Gözlenen |
|---|---|---|
| 1. API pod'unu sil | Yeni adla yeni pod | Yeni pod ~3 sn'de `1/1`, RESTARTS 0. ReplicaSet hash'i aynı (`58bdbc7846`): şablon değişmedi, aynı ReplicaSet eksiği tamamladı. Yeni pod, eskisi daha `Terminating`'deyken açıldı. `/api/cities` 200 |
| 2. `scale --replicas=2`, sonra `apply` | 2 pod, sonra 1 | 2 pod (iki ayrı IP), `apply` → `configured`, 1 pod. Kapatılan **en yeni** pod oldu; port-forward'ın bağlı olduğu pod kaldı |
| 3. İmaj `0.9.9` | Yeni pod ImagePullBackOff, eski çalışır | Aynen: eski pod `1/1 Running`, `/api/cities` **200**, kesinti yok. Events: `Failed to pull image "…:0.9.9": … not found` → `ErrImagePull` → `Back-off pulling image`. Yeni ReplicaSet `6d7cb4b664` (1 istenen, 0 hazır). `rollout undo` → `successfully rolled out`, pod hiç değişmedi. `history` 1,2 → 2,3 oldu (undo, eski şablonu yeni numarayla kaydeder). `apply` → `unchanged`, imaj `0.2.0`, replicas 1 |
| 4. postgres pod'unu sil | Veri kalır | Yeni pod ~2 sn'de `1/1`. Silme anında `/api/cities` bir kez **500**, 2. saniyede 200. API pod'u `1/1` kaldı, RESTARTS 0 (`/health` DB'ye bakmıyor). psql: id 1 hâlâ var. Ardından POST (roomId 2, 2027-07-01 → 07-03) → **201, id 2** |

Veri kontrolü:
```powershell
kubectl exec -n test deploy/postgres -- psql -U rezervops -d rezervops -c "select id, guest_name, check_in from reservations order by id;"
```

#### Düzeltmeler (dokümandaki tahminler ile gerçek)
- **(a) Recreate sadece rollout'ta geçerli.** Deney 4'te yeni postgres pod'u, eskisi daha kapanmadan (`Completed`)
  `ContainerCreating`'deydi. Pod silmede ReplicaSet beklemeden yenisini açar; tek node'da RWO disk ikisine de bağlanabildi.
  Veri bozulmadı ama iki postgres kısa süre aynı klasörü gördü. "Aynı anda en fazla bir pod" garantisi StatefulSet'te.
  Not: o ilk anlık görüntüde eski pod zaten `Completed`'dı, yani iki postgres **sürecinin** üst üste çalıştığı
  kanıtlanmadı. Kesin olan şu: ReplicaSet `Terminating` pod'u saymaz, yenisini beklemeden açar.
- **Rollout'ta Recreate (commit "postgres readiness ağ üzerinden").** `pg_isready`'ye `-h 127.0.0.1` eklenip `apply` edildi:
  eski pod `Completed` (22:42:54.428) → **sonra** yeni pod `ADDED` (54.530) → `1/1` (22:43:00, TCP readiness ~5 sn).
  Recreate burada çalıştı: yeni pod, eskisinin container'ı durduktan sonra açıldı. Bedeli kesinti: `/api/cities`
  ~6 sn **500** (log: `57P01` + `Failed to connect to 10.96.223.6:5432 … Connection refused`), API pod'u `1/1` ve
  RESTARTS 0 kaldı. Sonra psql: id 1 ve id 2 duruyor.
- **(b) Mail hatası DNS hatası değil, 3 sn timeout.** Beklenen `HttpRequestException` (host bulunamadı) idi; gerçek:
  `TaskCanceledException: … HttpClient.Timeout of 3 seconds elapsing`. Muhtemel sebep: pod'un DNS ayarındaki `ndots:5`.
  Noktası 5'ten az olan ad önce arama alanları eklenerek (`mail-service-api.test.svc.cluster.local`, `…svc.cluster.local`, …)
  denenir, zincir 3 sn'yi aştı. **Doğrulanmadı.** Sonuç: mail servisi yokken her POST ~3 sn sürüyor (ama 201).
- **(c) 500'ün sebebi kopmuş havuz bağlantısı.** Log: `Npgsql.PostgresException: 57P01: terminating connection due to administrator command`.
  postgres kapanırken havuzdaki açık bağlantıyı kesti; Npgsql o bağlantıyı kullandı. reservations-api'de
  `EnableRetryOnFailure` (ya da başka bir EF retry ayarı) **yok**, bu yüzden istek tekrar denenmedi, 500 döndü.
  Log'daki "likely due to a transient failure" yazısı retry yapıldığı anlamına gelmiyor: Npgsql'in varsayılan,
  retry yapmayan stratejisi hatayı sadece "geçici" diye etiketliyor.

#### 4b'ye notlar
- postgres için **StatefulSet** (düzeltme a).
- **mail-service-api** (ve Mailpit) cluster'a: timeout gecikmesi (düzeltme b) kalkar, mail uçtan uca görülür.
- **`libgssapi_krb5.so.2` log gürültüsü:** açılışta `Error loading shared library libgssapi_krb5.so.2`. Npgsql Kerberos
  kütüphanesini arıyor, alpine imajında yok. İşleyişe etkisi yok ama "Error" kelimesi Aşama 6 log alarmlarını kirletir.
- **Readiness tasarımı:** liveness DB'ye bakmamalı (DB düşünce API'yi yeniden başlatmak işe yaramaz). Readiness DB'ye
  bakarsa DB kısa süre düşünce tüm API pod'ları Service'ten çıkar. Karar verilecek. EF retry (düzeltme c) ayrı bir seçenek.
- **`rollout undo` sonrası uyarı:** `Rolling back will not update the kubectl.kubernetes.io/last-applied-configuration annotation`.
  Undo cluster'ı değiştirir ama `apply`'ın hatırladığı YAML'ı değiştirmez. Undo'dan sonra hemen git'teki YAML'ı `apply` et
  (Argo CD'de undo yerine git'te geri alma yapılacak).

### Henüz yok (4a)
- **Helm** (bu YAML'ların şablonu, ortam başına değerler) ve **Argo CD** (GitOps): 4b/4c.
- **Ingress** (80/443 portları hazır, dinleyen yok): 4b. Şimdilik erişim port-forward.
- mail-service-api, Mailpit ve frontend cluster'da yok.
- `acceptance` ve `prod` namespace'leri boş.
- **StatefulSet**: veritabanları için Kubernetes'in doğru nesnesi (sabit pod adı, pod başına disk). Compose
  eşlemesi net olsun diye Deployment + PVC + Recreate kullandık.
- **Migration Job'u**: migration hâlâ açılışta (`Program.cs` shortcut). Çok replikada yarış riski; ayrı Job ya da init container.
- `/health` veritabanını kontrol etmiyor (readiness için tartışmalı): Aşama 6.
- Secret'ları git'te güvenle tutmak (Sealed Secrets / External Secrets).
- Terraform remote state (S3/Terraform Cloud, şifreli + kilitli) ve Terraform'u CI'da çalıştırmak.
- **`securityContext` yok** (denetçi, 4b). İki pod için gerçekçi setler:
  - reservations-api: `runAsNonRoot: true` + `runAsUser: 1654`, `allowPrivilegeEscalation: false`,
    `capabilities: { drop: [ALL] }` (8080 > 1024, sorun yok), `seccompProfile: { type: RuntimeDefault }`.
    `readOnlyRootFilesystem: true` da muhtemelen olur, `/tmp` için `emptyDir` ile.
  - postgres: resmi imaj root başlar, veri klasörünü `chown` eder, sonra kullanıcı 70'e geçer. Bu yüzden ya
    (a) sadece `seccompProfile: RuntimeDefault` + `allowPrivilegeEscalation: false`, ya da (b) tam sertleştirme:
    `runAsUser/runAsGroup/fsGroup: 70`, `runAsNonRoot: true`, `drop: [ALL]` (`readOnlyRootFilesystem` istenirse
    `/var/run/postgresql` ve `/tmp` için `emptyDir`). `drop: [ALL]` ya da `runAsNonRoot` tek başına imajı bozar.
- **`runAsNonRoot` tuzağı:** Dockerfile'da `USER app` (isim). `runAsNonRoot: true` eklenince kubelet isimli kullanıcının
  root olmadığını doğrulayamaz, pod `CreateContainerConfigError` ("image has non-numeric user") ile açılmaz.
  Çözüm: pod'da `runAsUser: 1654` (.NET imajlarındaki `APP_UID`) ya da Dockerfile'da `USER $APP_UID`.
- **`automountServiceAccountToken: false`:** iki uygulama da Kubernetes API'sini kullanmıyor ama default
  ServiceAccount token'ı container'a bağlanıyor. Risk düşük (default SA'nın RBAC yetkisi yok), yine de kapatılmalı.
- **postgres'te livenessProbe yok:** kilitlenen postgres yeniden başlatılmaz. StatefulSet geçişinde eklenecek.
- **Selector değiştirilemez:** Deployment'ın `spec.selector`'ı sonradan değişmez. Helm chart'ları genelde
  `app.kubernetes.io/name` + `app.kubernetes.io/instance` kullanır; bu yüzden Helm'e geçişte elle kurulan
  Deployment'lar (Service'ler de) **silinip** Helm ile yeniden kurulacak (PVC'ye dikkat: veri isteniyorsa korunmalı).
- **Terraform dışından silinen cluster:** `kind delete cluster` ya da Docker sıfırlanırsa namespace'lerin refresh'i de
  başarısız olur (provider bağlanacak cluster bulamaz). Kurtarma: `terraform state rm 'kubernetes_namespace_v1.env'`
  (ya da tek tek `'kubernetes_namespace_v1.env["test"]'`), sonra `plan`/`apply`; ya da önce `apply -target=kind_cluster.rezervops`.
- **`.gitignore` ileriye dönük:** `*.tfvars` (değişken değerleri, sır olabilir), `override.tf` / `*_override.tf`
  (yerel geçersiz kılmalar). Şu an yoklar.
- **kubeconfig'in yeri:** kind provider'ı `kubeconfig_path` verilmezse kubeconfig'i modül klasörüne
  (`infra/terraform/rezervops-config`) yazıyor. Daha temizi `kubeconfig_path`'i repo dışına almak
  (ör. `pathexpand("~/.kube/rezervops-config")`). Alışkanlık: yeni bir araç ilk kez çalıştıktan sonra
  `git status --ignored` ile neyi ürettiğine bak.
- **İmaj digest'i:** `0.2.0` etiketi GHCR'da taşınabilir ve `imagePullPolicy` varsayılanı `IfNotPresent` olduğu için
  node'daki önbellek eski imajı çalıştırmaya devam edebilir (hangi kod çalışıyor belirsizleşir). Digest'e sabitlemek
  ya da "bir kez derle, terfi ettir": 4b/4c.

---

## 4b hazırlığı: migration modu ve retry (`features/migrate-only`)

Helm chart'ı (4b) migration'ı ayrı bir Job'a verecek. Bunun için uygulamanın "sadece migrate et ve çık" modu gerekiyordu;
chart yayınlanmamış imajı kullanamayacağı için bu küçük kod değişikliği ayrı PR'da önce gidiyor (merge → CI `sha-…` imajı → 4b).

### Ne değişti (`services/reservations-api/Program.cs`)
| Ayar / argüman | Ne yapar | Nerede kullanılır |
|---|---|---|
| `--migrate-only` | `Migrate()` çalışır, uygulama HTTP açmadan çıkar (hata → çıkış kodu ≠ 0 → Job yeniden dener) | 4b: migration Job'u |
| `Database__MigrateOnStartup` (varsayılan `true`) | `false` ise API açılışta şemaya dokunmaz | 4b: API Deployment'ı `false`; compose ve testler varsayılanla aynen çalışır |
| `EnableRetryOnFailure(maxRetryCount: 2, maxRetryDelay: 2 sn)` | Geçici DB hatalarında (kopmuş bağlantı `57P01`, bağlantı reddi…) isteği en fazla 2 kez daha dener | Her yerde (4a düzeltme c: 500'ün sebebi) |

Retry değerleri neden küçük: istek uzun süre asılı kalmasın. Npgsql'de **komut zaman aşımı da geçici hata sayılır**,
yani o da tekrar denenir; en kötü durumu zaman aşımları belirler. Bu yüzden bağlantı dizesine `Timeout=3;Command Timeout=5`
eklendi: compose'da bu PR'da (`docker-compose.yml`), Kubernetes'te 4b'de chart'ta (aynı değerler, dev/prod tutarlılığı).

| Bağlantı dizesi | Hesap (3 deneme × (bağlantı + komut) + EF beklemeleri ~1 + ≤2 sn) | En kötü |
|---|---|---|
| Npgsql varsayılanı (15 sn / 30 sn), eski compose | 3 × (15 + 30) + ~3 | ~138 sn |
| `Timeout=3;Command Timeout=10` (ilk plan) | 3 × (3 + 10) + ~3 | ~42 sn |
| **`Timeout=3;Command Timeout=5`** (compose + k8s) | 3 × (3 + 5) + ~3 | **~27 sn** |

Bu süre **DB işlemi başına**. `POST /api/reservations`'ta buna mail istemcisinin 3 sn zaman aşımı eklenir (~30 sn).
Gerçekçi kesintide (DB tamamen yok) ilk sorgu (oda araması) ~27 sn sonra düşer, istek oraya kadar gelmeden 500 döner.
Sorgularımız milisaniyeler sürüyor; 5 sn komut sınırı normal işte hiç devreye girmez.

**`23P01` tekrar denenmez.** Npgsql'in stratejisi sadece geçici hataları dener; çakışan rezervasyon (EXCLUDE kısıtı) geçici değil.
Elle transaction yok (sadece tekil `SaveChangesAsync`); ileride `BeginTransaction` eklenirse
`db.Database.CreateExecutionStrategy().ExecuteAsync(...)` ile sarılmalı (retry açıkken aksi halde EF hata verir; kodda yorum var).

**Bilinen sınır, belirsiz commit:** bağlantı COMMIT'ten sonra ama yanıt gelmeden koparsa EF INSERT'i tekrar dener; EXCLUDE kısıtı
kullanıcının **kendi** kaydıyla çakışır → kullanıcı 409 "zaten rezerve" alır, mail gitmez (kayıt tekrarlanmaz). Retry yokken aynı
durum 500'dü. Nadir; ileride idempotency anahtarı ya da EF'in `verifySucceeded` kancasıyla çözülebilir. Cancel (tek UPDATE,
`Status = 'Cancelled'`) idempotent, tekrar denenmesinin yan etkisi yok.

**Migration Job'una neden `MailService__BaseUrl` lazım:** `Program.cs` mail adresini açılışta doğrular (fail-fast), migrate-only
modu da bu kontrolden geçer. Job mail göndermez; yine de API'deki aynı geçerli adres verilir (4b chart'ı ortak env'i kullanır).
Kod sade kalsın diye kontrol mod'a göre dallanmadı.

**`--migrate-only` tam olarak ve tek başına:** `--migrate-only=true` yakalanmaz (uygulama normal açılır, Job bitmez). Job'da
`command` değil `args: ["--migrate-only"]` (imajın `ENTRYPOINT`'i `dotnet ReservationsApi.dll`).

### Testler
- `Ayni_oda_cakisan_tarih_409`: artık `reservations` tablosuna giden INSERT'leri sayan bir `DbCommandInterceptor` ile
  **INSERT sayısı = 2** (201'in ve 409'un tek denemesi) doğrulanıyor.
- `Retry_stratejisi_acik`: strateji gerçekten retry yapan strateji (yoksa yukarıdaki test anlamsız olurdu).
- `MigrateOnly_semayi_kurar_ve_cikar`: `dotnet ReservationsApi.dll --migrate-only` ayrı süreç olarak boş veritabanında
  çalışır, çıkış kodu 0, `reservations` tablosu oluşmuş.
- `MigrateOnStartup_false_semaya_dokunmaz`: uygulama açılır, tablo oluşmaz.

### Aşama 6'ya not: retry'ler log'da görünmüyor
`Program.cs`'te `CommandError` Information'a indiriliyor (23P01 gürültüsü için, ama tüm komut hatalarını kapsıyor) ve EF'in
`ExecutionStrategyRetrying` olayı zaten Information. Sonuç: retry ile kurtarılan DB kesintileri Warning bırakmıyor, alarm göremez.
Aşama 6'da: `(CoreEventId.ExecutionStrategyRetrying, LogLevel.Warning)`.

### Gerçek sonuçlar (11 Aralık 2026, yerel)
- Release + coverage: unit 25, mail 19, integration **22** test yeşil; birleşik satır coverage **%81,7** (eşik %78).
- **Bilerek bozma (commit'e girmedi):** `errorCodesToAdd: ["23P01"]` (çakışmayı "geçici" say) → `Ayni_oda_cakisan_tarih_409`
  **kırmızı**: `Expected: Conflict, Actual: InternalServerError`. Muhtemel sebep (log'da doğrulanmadı): tekrar denemeler tükenince
  EF `RetryLimitExceededException` fırlatır, `catch (DbUpdateException …)` onu yakalamaz → 500. Ders: yanlış sınıflanan hata hem gecikme hem yanlış yanıt üretir; test bunu yakalıyor.
