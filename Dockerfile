# Builds the screens and the server into one image. Used by Render: see render.yaml and Docs/Hosting.md.
FROM node:24-slim AS web
WORKDIR /app/web
COPY web/package.json web/package-lock.json ./
RUN npm ci
COPY web/ ./
# Vite writes to ../src/Clinic.Web/wwwroot.
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS server
WORKDIR /app
# .editorconfig is needed too: it says which files are generated, and the build is strict about the others.
COPY .editorconfig Directory.Build.props ./
COPY src/Clinic.Domain/Clinic.Domain.csproj src/Clinic.Domain/
COPY src/Clinic.Web/Clinic.Web.csproj src/Clinic.Web/
RUN dotnet restore src/Clinic.Web
COPY src/ src/
COPY --from=web /app/src/Clinic.Web/wwwroot src/Clinic.Web/wwwroot
RUN dotnet publish src/Clinic.Web -c Release --no-restore -o /out -p:OpenApiGenerateDocuments=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=server /out ./
# Render's free plan has 512 MB of memory.
ENV ASPNETCORE_HTTP_PORTS=10000 DOTNET_gcServer=0
EXPOSE 10000
USER $APP_UID
ENTRYPOINT ["dotnet", "Clinic.Web.dll"]
