# Deployment Guide

This guide covers deploying a BizEnergy driver on Docker, Raspberry Pi, and bare-metal Linux systems using systemd.

## Deployment Targets

| Platform | Recommended Approach |
|----------|---------------------|
| Docker / Docker Compose | Official .NET runtime image |
| Raspberry Pi (Raspberry Pi OS) | systemd service + self-contained publish |
| Ubuntu / Debian server | systemd service + self-contained publish |
| Kubernetes | Deployment with ConfigMap/Secret |

---

## Docker

### Dockerfile

```dockerfile
FROM mcr.microsoft.com/dotnet/runtime:9.0 AS base
WORKDIR /app

FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY ["MyDriver.csproj", "."]
RUN dotnet restore
COPY . .
RUN dotnet publish -c Release -o /app/publish

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "MyDriver.dll"]
```

### docker-compose.yml

```yaml
services:
  my-driver:
    build: .
    restart: always
    env_file:
      - .env
    volumes:
      - ./data:/app/data          # Persistent storage for update markers
    devices:
      - /dev/ttyUSB0:/dev/ttyUSB0  # Expose serial device (if needed)
    logging:
      driver: "json-file"
      options:
        max-size: "10m"
        max-file: "3"
```

### .env (not committed to git)

```env
Driver__SiteId=YOUR_SITE_ID
Driver__DriverId=YOUR_DRIVER_ID
Driver__ApiKey=YOUR_API_KEY
Driver__CloudUrl=https://your-bizenergy-instance.com
Driver__PollIntervalMs=5000
```

### Build and run

```bash
docker compose up -d
docker compose logs -f my-driver
```

### OTA updates with Docker

For OTA updates to work correctly with Docker, the driver must be able to restart itself. The recommended approach is to use `restart: always` in Docker Compose. When the driver calls `Environment.Exit(0)`, Docker automatically restarts the container.

Mount a volume for the application directory to persist the update backup across restarts:

```yaml
volumes:
  - ./driver-app:/app  # Bind mount so new binaries persist
```

---

## Raspberry Pi

### Prerequisites

```bash
# Install .NET 9 on Raspberry Pi OS (64-bit)
curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 9.0
echo 'export PATH=$PATH:$HOME/.dotnet' >> ~/.bashrc
source ~/.bashrc
dotnet --version
```

### Publish self-contained

Build on your development machine and copy to the Pi:

```bash
# Linux ARM64 (Raspberry Pi 4/5)
dotnet publish -c Release -r linux-arm64 --self-contained -o ./publish

# Linux ARM32 (Raspberry Pi 3 and older)
dotnet publish -c Release -r linux-arm --self-contained -o ./publish

# Copy to Pi
scp -r ./publish/ pi@raspberrypi.local:/opt/my-driver/
```

### systemd service

Create `/etc/systemd/system/my-driver.service`:

```ini
[Unit]
Description=BizEnergy My Driver
After=network-online.target
Wants=network-online.target

[Service]
Type=simple
User=pi
WorkingDirectory=/opt/my-driver
ExecStart=/opt/my-driver/MyDriver
Restart=always
RestartSec=5

# Environment (or use EnvironmentFile)
Environment="Driver__SiteId=YOUR_SITE_ID"
Environment="Driver__DriverId=YOUR_DRIVER_ID"
Environment="Driver__ApiKey=YOUR_API_KEY"
Environment="Driver__CloudUrl=https://your-bizenergy-instance.com"

# Serial port access
SupplementaryGroups=dialout

# Logging
StandardOutput=journal
StandardError=journal
SyslogIdentifier=my-driver

[Install]
WantedBy=multi-user.target
```

Or use an environment file for secrets:

```ini
[Service]
EnvironmentFile=/etc/my-driver/env
```

Create `/etc/my-driver/env`:

```
Driver__SiteId=YOUR_SITE_ID
Driver__DriverId=YOUR_DRIVER_ID
Driver__ApiKey=YOUR_API_KEY
Driver__CloudUrl=https://your-bizenergy-instance.com
```

```bash
chmod 600 /etc/my-driver/env
```

### Enable and start

```bash
sudo systemctl daemon-reload
sudo systemctl enable my-driver
sudo systemctl start my-driver
sudo systemctl status my-driver
```

### View logs

```bash
sudo journalctl -u my-driver -f
sudo journalctl -u my-driver --since "1 hour ago"
```

### Serial port permissions

If your driver uses a serial port (`/dev/ttyUSB0`, `/dev/ttyS0`, etc.), the service user needs access:

```bash
sudo usermod -aG dialout pi
# Or for a dedicated service user:
sudo usermod -aG dialout my-driver-user
```

---

## Bare Metal Linux (Ubuntu/Debian)

The same systemd approach works on any Debian-based Linux. Use a dedicated service account:

```bash
# Create service user (no login shell, no home directory)
sudo useradd -r -s /bin/false -M my-driver

# Create application directory
sudo mkdir -p /opt/my-driver
sudo chown my-driver:my-driver /opt/my-driver

# Copy binaries
sudo cp -r ./publish/* /opt/my-driver/
```

Update the service file:

```ini
[Service]
User=my-driver
WorkingDirectory=/opt/my-driver
ExecStart=/opt/my-driver/MyDriver
```

---

## Kubernetes

For Kubernetes deployments, use a `Deployment` with a `ConfigMap` and `Secret`:

```yaml
apiVersion: v1
kind: Secret
metadata:
  name: my-driver-credentials
type: Opaque
stringData:
  Driver__ApiKey: "YOUR_API_KEY"

---
apiVersion: v1
kind: ConfigMap
metadata:
  name: my-driver-config
data:
  Driver__SiteId: "YOUR_SITE_ID"
  Driver__DriverId: "YOUR_DRIVER_ID"
  Driver__CloudUrl: "https://your-bizenergy-instance.com"
  Driver__PollIntervalMs: "5000"

---
apiVersion: apps/v1
kind: Deployment
metadata:
  name: my-driver
spec:
  replicas: 1
  selector:
    matchLabels:
      app: my-driver
  template:
    metadata:
      labels:
        app: my-driver
    spec:
      containers:
        - name: my-driver
          image: your-registry/my-driver:latest
          envFrom:
            - configMapRef:
                name: my-driver-config
            - secretRef:
                name: my-driver-credentials
          resources:
            requests:
              memory: "64Mi"
              cpu: "100m"
            limits:
              memory: "256Mi"
              cpu: "500m"
```

Note: Hardware device access (serial ports) is not supported in standard Kubernetes. For hardware-attached drivers, use Docker Compose on a dedicated host.

---

## Update (OTA) Requirements

For OTA updates to work, the process manager must restart the driver when it exits:

| Platform | Configuration |
|----------|--------------|
| Docker Compose | `restart: always` |
| systemd | `Restart=always` |
| Kubernetes | Default pod restart policy (`Always`) |

The driver writes new binaries to the application directory and calls `Environment.Exit(0)`. The process manager restarts it with the new code.

### Persistent Application Directory

The application binaries are updated in-place. For Docker, use a bind mount (not a named volume) so that `docker compose pull` followed by restart does not overwrite your update:

```yaml
volumes:
  - /opt/my-driver:/app
```

Build and publish to `/opt/my-driver` on the host, and Docker will use the updated binaries.

---

## Health Checks

Add a health check endpoint if you want Kubernetes or load balancer readiness probes:

```csharp
// In Program.cs
builder.Services.AddHealthChecks()
    .AddCheck<DriverHealthCheck>("driver");

app.MapHealthChecks("/health");
```

Or use the Management channel — the cloud platform sends periodic `Heartbeat` management requests and will flag the driver as offline if they time out.

---

## Logging in Production

### Docker

Logs go to stdout/stderr and are captured by Docker:

```bash
docker compose logs my-driver
docker compose logs --since 1h my-driver
```

### systemd

Logs go to the journal:

```bash
journalctl -u my-driver -n 100
journalctl -u my-driver --since today
journalctl -u my-driver -p err  # errors only
```

### Log level

Set the minimum log level via environment variable:

```
Logging__LogLevel__Default=Warning
Logging__LogLevel__BizEnergy.Driver=Information
```

In production, use `Warning` or `Error` for the default to reduce log volume.
