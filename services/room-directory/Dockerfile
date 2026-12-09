FROM golang:1.27-alpine AS build
WORKDIR /src
COPY go.mod go.sum ./
COPY cmd ./cmd
COPY internal ./internal
RUN CGO_ENABLED=0 go build -trimpath -ldflags="-s -w" -o /room-directory ./cmd/room-directory
RUN mkdir /data && chmod 0700 /data

FROM scratch
COPY --from=build /etc/ssl/certs/ca-certificates.crt /etc/ssl/certs/
COPY --from=build /room-directory /room-directory
COPY --from=build --chown=65532:65532 /data /data
ENV AUTH_DB_PATH=/data/smallarena.db
USER 65532:65532
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=3s CMD ["/room-directory", "healthcheck"]
ENTRYPOINT ["/room-directory"]
