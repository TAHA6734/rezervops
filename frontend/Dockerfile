# Aşama 1c: frontend imajı. İki aşama: Node ile derle → nginx ile sun.
# Son imajda Node, node_modules ve kaynak kod YOK; sadece derlenmiş statik dosyalar + nginx.

# ---- 1. aşama: build ----
# Sürüm yama düzeyinde, içerik digest'le sabit (Aşama 3d): etiket aynı kalıp içerik değişse de aynı imaj
FROM node:24.21.0-alpine@sha256:ebfe2f90462722a7a4de65e91990e97fe0d401c70e0e762c5b53302f905ec1c1 AS build
WORKDIR /app
# Önce sadece bağımlılık listesi: kaynak kod değişse de bu katman cache'ten gelir
COPY package.json package-lock.json ./
# npm ci: lock dosyasına birebir uyar, uyuşmazlıkta hata verir (npm install gibi lock'u değiştirmez)
# --ignore-scripts: paketlerin kurulum script'leri çalışmaz (tedarik zinciri; SonarCloud S6505, docs/asama-3.md 3c)
RUN npm ci --ignore-scripts
COPY . .
# tsc tip kontrolü + vite build → /app/dist
RUN npm run build

# ---- 2. aşama: serve ----
# unprivileged: root değil (uid 101), 80 yerine 8080'i dinler
FROM nginxinc/nginx-unprivileged:1.30.6-alpine@sha256:f5116ed4606f3eb015dd4a8e28cb9b351476dc0ad4bc6e9f93b19cec130cdf03
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 8080
# USER/CMD yazmıyoruz: temel imaj zaten nginx kullanıcısıyla nginx'i ön planda başlatır
