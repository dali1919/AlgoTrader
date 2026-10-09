FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /source
COPY . .
RUN dotnet restore AlgoTrader.sln && dotnet publish src/AlgoTrader.Host/AlgoTrader.Host.csproj -c Release -o /out --no-restore
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
RUN adduser --disabled-password --gecos '' --uid 10001 appuser && mkdir -p /app/data && chown -R appuser:appuser /app
COPY --from=build --chown=appuser:appuser /out .
USER appuser
ENV ASPNETCORE_URLS=http://0.0.0.0:5080
EXPOSE 5080
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=3 CMD ["/bin/sh", "-c", "test -r /proc/1/stat"]
ENTRYPOINT ["dotnet", "AlgoTrader.Host.dll"]
