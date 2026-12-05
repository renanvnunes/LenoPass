# Servidor do LenoPass (API). Build: docker build -t lenopass-server .
# Dados: monte um volume em /data — é lá que fica o lenopass.db.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json ./
COPY src/LenoPass.Shared/LenoPass.Shared.csproj src/LenoPass.Shared/
COPY src/LenoPass.Server/LenoPass.Server.csproj src/LenoPass.Server/
RUN dotnet restore src/LenoPass.Server/LenoPass.Server.csproj
COPY src/LenoPass.Shared/ src/LenoPass.Shared/
COPY src/LenoPass.Server/ src/LenoPass.Server/
# Sem Native AOT no container: evita precisar de clang no build e a imagem do ASP.NET já traz o runtime
RUN dotnet publish src/LenoPass.Server/LenoPass.Server.csproj -c Release -o /app \
    -p:PublishAot=false --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
RUN mkdir /data && chown $APP_UID /data
USER $APP_UID

ENV ASPNETCORE_HTTP_PORTS=8080 \
    LENOPASS_DataDir=/data \
    LENOPASS_TrustProxy=true
EXPOSE 8080
VOLUME /data
ENTRYPOINT ["dotnet", "LenoPass.Server.dll"]
