FROM mcr.microsoft.com/dotnet/sdk:11.0-resolute-amd64 AS build
WORKDIR /maw-media

# restore
COPY Directory.Build.props .
COPY Directory.Packages.props .
COPY nuget.config .
COPY src/MawMedia/MawMedia.csproj src/MawMedia/
COPY src/MawMedia.Authorization/MawMedia.Authorization.csproj src/MawMedia.Authorization/
COPY src/MawMedia.LandmarkWorker/MawMedia.LandmarkWorker.csproj src/MawMedia.LandmarkWorker/
COPY src/MawMedia.LocationCorrectionWorker/MawMedia.LocationCorrectionWorker.csproj src/MawMedia.LocationCorrectionWorker/
COPY src/MawMedia.Models/MawMedia.Models.csproj src/MawMedia.Models/
COPY src/MawMedia.Services/MawMedia.Services.csproj src/MawMedia.Services/
COPY src/MawMedia.Services.Abstractions/MawMedia.Services.Abstractions.csproj src/MawMedia.Services.Abstractions/
RUN dotnet restore --runtime linux-x64 src/MawMedia/MawMedia.csproj

# build
COPY src/. src/
RUN dotnet publish \
        --no-restore \
        --no-self-contained \
        -c Release \
        -r linux-x64 \
        -o /build \
        src/MawMedia/MawMedia.csproj


# build runtime image
FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled-extra-amd64
WORKDIR /maw-media

COPY --from=build /build .

EXPOSE 8090

ENTRYPOINT [ "/maw-media/MawMedia" ]
