# ===== 1. client (React + Vite) =====
FROM node:22-alpine AS client
WORKDIR /client
COPY client/package.json client/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY client/ ./
RUN npx tsc --noEmit -p tsconfig.json && npx vite build

# ===== 2. server (ASP.NET Core 9 + the conversion engine) =====
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS server
WORKDIR /src
COPY server/Scheti.Web.csproj ./
RUN dotnet restore Scheti.Web.csproj
COPY server/ ./
RUN rm -rf wwwroot bin \
 && dotnet publish Scheti.Web.csproj -c Release -o /app --no-restore /p:UseAppHost=false

# ===== 3. runtime =====
# Debian-based image on purpose: the engine needs full ICU (bg-BG culture data)
# and tzdata; the Alpine images run in invariant-globalization mode.
FROM mcr.microsoft.com/dotnet/aspnet:8.0
# NPOI measures text (autosize, BIFF8 column widths) through SixLabors.Fonts,
# which throws "No fonts found installed on the machine" on the bare image —
# the Microinvest .xls export needs at least one font. Liberation Sans is
# metric-compatible with Arial, NPOI's default.
RUN apt-get update \
 && apt-get install -y --no-install-recommends fonts-liberation \
 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    TZ=Europe/Sofia
COPY --from=server /app ./
COPY --from=client /client/dist ./wwwroot
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=40s --retries=3 \
  CMD ["dotnet", "Scheti.Web.dll", "--healthcheck"]
ENTRYPOINT ["dotnet", "Scheti.Web.dll"]
