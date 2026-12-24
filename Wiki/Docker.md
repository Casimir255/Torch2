# Docker

The files are in the repository's `Docker` folder. Run all commands in the repository's main folder. There are no ready-made images to download yet, so you build them yourself.

## The website

Uses Linux containers:

```sh
docker compose -f Docker/docker-compose.yml up -d --build
docker compose -f Docker/docker-compose.yml logs website
```

The second command shows the setup code. Then open `http://localhost:7076`.

The website has no encryption of its own there. Put a reverse proxy with HTTPS in front of it before you open it to the internet.

### Settings

These environment variables change the website's settings:

| Variable | What it sets |
|---|---|
| `TORCH2_PANEL_NAME` | The website's name |
| `TORCH2_WEB_PORT` | The port inside the container, normally 7076 |
| `TORCH2_LOGIN_DAYS` | Days until somebody who doesn't visit has to sign in again |
| `TORCH2_LOG_LEVEL` | How much the website logs: `Trace`, `Debug`, `Information`, `Warning`, `Error` or `Critical` |
| `TORCH2_LOG_MAX_AGE_DAYS` | Days to keep log files, normally 30 |

## The manager with Space Engineers servers

Needs Windows containers. Run `Build.ps1` first, then:

```powershell
docker build -f Docker/Dockerfile.windows -t torch2-manager-windows .
```

```powershell
docker run -d --name torch2-manager --hostname torch2-manager -m 8g --cpus 4 --stop-timeout 180 -v torch2-manager:C:\data -p 27016:27016/udp torch2-manager-windows
```

- Add a `-p` for the port of every server.
- Without `-m` and `--cpus`, Windows gives the container only 1 GB of memory and 2 processors.
- The game isn't in the image. The manager downloads it into the volume.

Link it with a code from the **Machines** page, then restart it:

```powershell
docker exec torch2-manager Torch2.Manager.exe enroll <website> <code>
```

```powershell
docker restart torch2-manager
```

Use an address of the website that the container can reach, so not `localhost`.

## The manager on Linux

It can't run Space Engineers servers. To start it together with the website:

```sh
docker compose -f Docker/docker-compose.yml --profile manager up -d --build
docker compose -f Docker/docker-compose.yml exec manager ./Torch2.Manager enroll http://website:7076 <code> --allow-http
docker compose -f Docker/docker-compose.yml restart manager
```

## Your data

Everything worth keeping is in the `/data` volume, or `C:\data` on Windows. To update, build a new image and make a new container with the same volume.
