FROM mcr.microsoft.com/dotnet/runtime:10.0-noble AS base
USER root
WORKDIR /app
RUN mkdir -p /tmp/nebula-workspace /tmp/Nebula && chmod -R 777 /tmp/nebula-workspace /tmp/Nebula

FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["Nebula.Cli/Nebula.Cli.csproj", "Nebula.Cli/"]
COPY ["Nebula.Agent/Nebula.Agent.csproj", "Nebula.Agent/"]
COPY ["Nebula.Autonomy/Nebula.Autonomy.csproj", "Nebula.Autonomy/"]
COPY ["Nebula.Core/Nebula.Core.csproj", "Nebula.Core/"]
COPY ["Nebula.Services/Nebula.Services.csproj", "Nebula.Services/"]
COPY ["Nebula.Llama.Client/Nebula.Llama.Client.csproj", "Nebula.Llama.Client/"]
COPY ["Nebula.Runner/Nebula.Runner.csproj", "Nebula.Runner/"]
COPY ["Nebula.Mongo.Context/Nebula.Mongo.Context.csproj", "Nebula.Mongo.Context/"]
COPY ["Nebula.Postgres.Context/Nebula.Postgres.Context.csproj", "Nebula.Postgres.Context/"]
RUN dotnet restore "Nebula.Cli/Nebula.Cli.csproj"
COPY . .
WORKDIR "/src/Nebula.Cli"
RUN dotnet publish "Nebula.Cli.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Nebula.Cli.dll", "--autonomy-worker"]
