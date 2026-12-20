FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["TutorBot.csproj", "./"]
RUN dotnet restore "TutorBot.csproj"
COPY . .
RUN dotnet publish "TutorBot.csproj" -c Release -o /app/publish /p:UseAppHost=false
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "TutorBot.dll"]
