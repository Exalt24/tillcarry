FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Tillcarry.Api/Tillcarry.Api.csproj src/Tillcarry.Api/
RUN dotnet restore src/Tillcarry.Api
COPY src/ src/
RUN dotnet publish src/Tillcarry.Api --configuration Release --no-restore --output /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out .
RUN mkdir -p /data/exports && chown app /data/exports
ENV ASPNETCORE_URLS=http://+:8080 \
    Exports__Directory=/data/exports
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "Tillcarry.Api.dll"]
