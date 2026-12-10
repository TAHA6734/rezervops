# rezervops

## Testler

```powershell
# Docker Desktop açık olmalı (integration testler Postgres container'ı açar)
dotnet test                                    # kökten: tüm .NET testleri (unit + integration)
dotnet test --collect:"XPlat Code Coverage"    # + coverage (TestResults/*/coverage.cobertura.xml)
cd frontend; npm test                          # frontend unit testleri (Vitest)
```

Ayrıntılar: [docs/asama-3.md](docs/asama-3.md).

Her PR'da ve `main`'e push'ta aynı testler GitHub Actions'ta otomatik çalışır (`.github/workflows/ci.yml`):
derleme, unit + integration test, birleşik coverage eşiği (%78), frontend test/build, 3 Docker imajı.
