# AI Pulse for a server: the page behind a sign-in, and the hub your computers send their readings to.
# One image for amd64 and arm64, used by compose.yaml and the Helm chart. See docs/SERVER.md.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src
COPY . .
RUN dotnet publish src/AiPulse/AiPulse.csproj -c Release -a $TARGETARCH --self-contained false -p:OutputType=Exe -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
ENV DOTNET_EnableDiagnostics=0 HOME=/data/home
COPY --from=build /out /opt/ai-pulse
RUN mkdir /data && chown 10001:10001 /data
USER 10001:10001
VOLUME /data
# 11450 is the page, behind sign-in. 11440 is for your own computers on your private network: never publish it to the internet.
EXPOSE 11450 11440
ENTRYPOINT ["dotnet", "/opt/ai-pulse/AiPulse.dll", "--data-dir", "/data"]
CMD ["--server"]
