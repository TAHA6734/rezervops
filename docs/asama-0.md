# Aşama 0: Hazırlık

## Ne yaptık
Git 2.56, .NET 10.0.401, Node 24, Claude Code, Docker 29 (WSL 2) kuruldu.
GitHub'da public `rezervops` reposu açıldı. CLAUDE.md ve 3 alt ajan eklendi.

## Ne gördük
`docker run hello-world`: Docker imajı Docker Hub'dan (bir registry) çekti,
ondan container oluşturup çalıştırdı. 3. aşamada aynı mekanizmayı ters yönde
kullanacağız: kendi imajımızı GHCR'a göndereceğiz.

## Not
Makine ~16 GB RAM: ilerideki aşamalarda sadece o aşamanın araçları açık tutulacak.