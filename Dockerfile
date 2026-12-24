# AI Pulse, Linux container, web interface only. Built from claude/new-interface.
# The server serves 127.0.0.1 only for now; the container-side bind and sign-in are not built yet.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/AiPulse/AiPulse.csproj -c Release -r linux-x64 --self-contained false -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
ENV DOTNET_RUNNING_IN_CONTAINER=true \
    DOTNET_EnableDiagnostics=0
RUN mkdir /data && chown 10001:10001 /data
COPY --from=build /out /opt/ai-pulse
WORKDIR /opt/ai-pulse
USER 10001
VOLUME ["/data"]
EXPOSE 11450
ENTRYPOINT ["dotnet", "AiPulse.dll"]
CMD ["--web", "--no-window", "--port", "11450", "--data-dir", "/data"]
