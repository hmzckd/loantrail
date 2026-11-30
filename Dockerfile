FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props ./
COPY src/LoanTrail.Domain/LoanTrail.Domain.csproj src/LoanTrail.Domain/
COPY src/LoanTrail.Api/LoanTrail.Api.csproj src/LoanTrail.Api/
COPY src/LoanTrail.CreditBureau/LoanTrail.CreditBureau.csproj src/LoanTrail.CreditBureau/
RUN dotnet restore src/LoanTrail.Api/LoanTrail.Api.csproj -a $TARGETARCH \
    && dotnet restore src/LoanTrail.CreditBureau/LoanTrail.CreditBureau.csproj -a $TARGETARCH
COPY src/ src/
RUN dotnet publish src/LoanTrail.Api/LoanTrail.Api.csproj -c Release -a $TARGETARCH -o /out/api --no-restore \
    && dotnet publish src/LoanTrail.CreditBureau/LoanTrail.CreditBureau.csproj -c Release -a $TARGETARCH -o /out/bureau --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS api
WORKDIR /app
COPY --from=build /out/api .
USER $APP_UID
ENTRYPOINT ["dotnet", "LoanTrail.Api.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS bureau
WORKDIR /app
COPY --from=build /out/bureau .
USER $APP_UID
ENTRYPOINT ["dotnet", "LoanTrail.CreditBureau.dll"]
