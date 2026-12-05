# 🔐 Security Policy

## Reporting a vulnerability

**Please do not open a public issue for a suspected vulnerability.**

Report it privately through GitHub: **Security → Report a vulnerability** on this repository. That opens a private advisory only the maintainer can see, with room for details and a proof of concept.

What to expect:

- An acknowledgment within **7 days**.
- An assessment and, for confirmed issues, a fix with credit to you (unless you prefer otherwise).
- Details made public only after a fix is available.

## Supported versions

GenWave is developed on `main`. Security fixes land there and in the latest release. Older releases are not patched, so upgrade to stay covered.

## Scope notes for operators

GenWave is a station for your own network. No port is meant to face the internet.

- The Liquidsoap control port (1234) has no authentication by design. The shipped compose file never publishes it, so keep it that way.
- Icecast's `/admin` shares the listener port (8000). It is password-protected but reachable by anyone on your network.
- Secrets live in `.env`, which is gitignored. An empty `ADMIN_PASSWORD` locks the admin plane entirely. Set one to use it.
- Broadcasting your library to the public internet is not a supported use. A personal library does not come with broadcast rights.

## 🧱 How the containers are locked down

Every container in the shipped compose files starts with two locks:

- 🚫 **`no-new-privileges`**: nothing inside a container can gain more rights than it started with.
- ✂️ **`cap_drop: [ALL]`**: no Linux capabilities (the root powers the kernel hands out one by one). A service that truly needs one gets it back by name, and compose.yaml says why on that line.

`tools/check-compose-hardening.sh` checks both on every compose file and profile combination in CI. It also checks that api never runs as root, and that only the two setup steps (`api-perms`, `piper-perms`) run as root with a capability added. A new service without both locks fails the build.

| Service | Runs as | Rights added back | Why |
|---|---|---|---|
| api | uid 1654 (`GENWAVE_UID` / `GENWAVE_GID` in `.env`) | none | |
| admin_ui | `node` | none | |
| engine (Liquidsoap) | `liquidsoap` | none | |
| icecast | `icecast2` | none | |
| kokoro | `appuser` (uid 1000) | none | |
| chatterbox | uid 10001 | none | |
| piper | uid 10002 | none | |
| voice-seed | uid 1654 | none | Copies starter voices, then exits. No network. |
| db (Postgres) | starts as root, then switches to `postgres` | CHOWN, FOWNER, DAC_OVERRIDE, SETUID, SETGID | Postgres' own start script prepares its data folder, then drops to its user. |
| api-perms, piper-perms | root, then exit | CHOWN, DAC_READ_SEARCH | Hand the data volumes to the api and piper users before they start. No network. |
| alloy (optional log shipping) | root | DAC_OVERRIDE | The upstream image runs as root, and its state folder is owned by `alloy`. |
| dockerproxy | root | none | See below. |

### 🐳 The Docker socket

Only `dockerproxy` touches `/var/run/docker.sock`, mounted read-only. `tools/check-compose-socket.sh` fails CI if any other service mounts it. The proxy lets through container listing, inspect and one-shot stats (for the Health page) and refuses everything else: images, host info and every write (create, start, stop, delete). Only api can reach it, on its own `stats` network.

It runs as root on purpose. A non-root user could read the socket only by joining the host's `docker` group, whose id differs on every host. With a wrong id the proxy stays up but answers nothing, and the Health page silently loses its stats. Root here holds no capabilities and can't gain any, so what protects the host is the allowlist, not the user.

### 🌐 Ports

Only four ports are published on the host: 8000 (listen), 8080 (API), 8081 (spectator page) and 3000 (admin UI). The database, the engine and the voice engines are reachable only on internal Docker networks. Put the host behind your router, and don't forward these ports to the internet.

### 📌 Images

Every image is pinned to a version, never `latest`. The socket proxy is pinned by digest because upstream rebuilds its tags every week. Images GenWave builds itself (api, admin_ui, engine, icecast, piper, chatterbox) set a non-root user in their Dockerfile.
