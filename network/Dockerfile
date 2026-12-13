FROM golang:1.27-alpine AS builder
WORKDIR /src
COPY go.mod go.sum ./
RUN go mod download
COPY *.go ./
COPY cmd/hub ./cmd/hub
RUN CGO_ENABLED=0 go build -trimpath -ldflags="-s -w" -o /hub ./cmd/hub
FROM scratch
COPY --from=builder /hub /hub
USER 65532:65532
ENTRYPOINT ["/hub"]
