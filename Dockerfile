FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["TutorBot/TutorBot.csproj", "TutorBot/"]
RUN dotnet restore "TutorBot/TutorBot.csproj"

COPY . .
RUN dotnet publish "TutorBot/TutorBot.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
WORKDIR /usr/src/app
COPY --from=build /app/publish .
RUN mkdir -p /app/data
ENTRYPOINT ["dotnet", "TutorBot.dll"]
