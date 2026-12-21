# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# restore ก่อนเพื่อใช้ layer cache
# CPM + SDK pin ต้องมาก่อน restore ไม่งั้น build ใน container ล้ม
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY Onboarding.sln ./
COPY src/Onboarding.Domain/*.csproj          src/Onboarding.Domain/
COPY src/Onboarding.Application/*.csproj     src/Onboarding.Application/
COPY src/Onboarding.Infrastructure/*.csproj  src/Onboarding.Infrastructure/
COPY src/Onboarding.Api/*.csproj             src/Onboarding.Api/
RUN dotnet restore src/Onboarding.Api/Onboarding.Api.csproj

COPY src/ src/
RUN dotnet publish src/Onboarding.Api/Onboarding.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "Onboarding.Api.dll"]
