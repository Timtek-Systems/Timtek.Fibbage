FROM mcr.microsoft.com/dotnet/aspnet:11.0
LABEL org.opencontainers.image.source="https://github.com/Timtek-Systems/Timtek.Fibbage"
WORKDIR /app
COPY . .
RUN mkdir -p /var/lib/fibbage/history && chown "$APP_UID" /var/lib/fibbage/history
ENV ASPNETCORE_HTTP_PORTS=5080
ENV QuestionHistory__Directory=/var/lib/fibbage/history
EXPOSE 5080
USER $APP_UID
ENTRYPOINT ["dotnet", "Timtek.Fibbage.Web.dll"]
