FROM mcr.microsoft.com/dotnet/aspnet:11.0
LABEL org.opencontainers.image.source="https://github.com/Timtek-Systems/Timtek.Fibbage"
WORKDIR /app
COPY . .
ENV ASPNETCORE_HTTP_PORTS=5080
EXPOSE 5080
USER $APP_UID
ENTRYPOINT ["dotnet", "Timtek.Fibbage.Web.dll"]
