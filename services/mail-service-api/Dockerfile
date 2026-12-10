# Aşama 1b: mail-service-api imajı (multi-stage)

# --- 1. AŞAMA: derleme (sadece derlemek için, SDK büyük bir imaj) ---
# Digest'e sabit (Aşama 3d): etiket okunsun diye, Docker digest'i kullanır. SDK = global.json (10.0.401).
FROM mcr.microsoft.com/dotnet/sdk:10.0.401@sha256:e70cdb7f80b0348f5cb85f19a8f670fca061f033d57eed12fa003d58b0e06317 AS build
WORKDIR /src

# Önce SADECE csproj'u kopyala ve restore et. Katman cache'i için: kaynak kod her
# değişir ama paketler nadiren değişir; csproj değişmediyse bu katman cache'ten gelir.
COPY MailServiceApi.csproj .
RUN dotnet restore

# Şimdi kalan kaynak kodu kopyala ve yayınla (bin/obj .dockerignore'da)
COPY . .
RUN dotnet publish -c Release -o /app --no-restore

# --- 2. AŞAMA: çalışma imajı (SDK yok, sadece runtime; alpine = küçük) ---
# .NET 10.0.16, Alpine 3.24 (10 Aralık 2026 digest'i)
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine@sha256:9dd98219c969bce690111b002347724bbcb903c4604ec3bd09b452ed640b816a AS final
WORKDIR /app

# Mail tr-TR biçimlendirir (₺, "Ocak"). Alpine imajı varsayılan olarak ICU'suz/invariant gelir;
# ICU kurmazsak tarih ve para İngilizce/¤ çıkar. Kurulum root iken yapılmalı (USER app'ten önce).
RUN apk add --no-cache icu-libs icu-data-full
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false

# Sadece yayınlanmış çıktıyı al; SDK, kaynak kod ve ara dosyalar imaja girmez
COPY --from=build /app .

# 8080: root olmayan kullanıcı 1024 altı portu dinleyemez
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

# Root yerine "app" kullanıcısı (aspnet imajında hazır gelir): güvenlik
USER app

ENTRYPOINT ["dotnet", "MailServiceApi.dll"]
