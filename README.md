<div align="center">

# ProxyOne

**A lightweight, all-in-one proxy server for Windows — with per-user accounts, live monitoring, and fine-grained access control.**

[![Release](https://img.shields.io/github/v/release/MrAriaNet/ProxyOne?include_prereleases&sort=semver)](https://github.com/MrAriaNet/ProxyOne/releases)
[![Release workflow](https://github.com/MrAriaNet/ProxyOne/actions/workflows/release.yml/badge.svg)](https://github.com/MrAriaNet/ProxyOne/actions/workflows/release.yml)
![Platform](https://img.shields.io/badge/platform-Windows%20x64-0078D6?logo=windows)
![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

[Features](#features) ·
[Download](#download) ·
[Quick start](#quick-start) ·
[Configuration](#configuration) ·
[Building from source](#building-from-source) ·
[Releasing](#releasing)

</div>

---

## Overview

ProxyOne turns a single Windows machine into a gateway for your whole network. It is designed in the spirit of
classic tools like CCProxy: install it on the machine that has Internet access, point the other computers at it,
and control **who** can go online, **when**, **how fast**, **how much**, and **where**.

Everything is managed from a native desktop UI (Windows Forms), with an optional browser-based admin panel for
remote management.

## Features

### Proxy services

| Service | Default port | Notes |
|---|---|---|
| HTTP / HTTPS | `808` | HTTPS via `CONNECT` tunneling (traffic is not decrypted) |
| SOCKS 4 / 4a / 5 | `1080` | SOCKS4/4a can be disabled independently |
| FTP | `2121` | FTP proxy for standard FTP clients |
| SMTP | `25` | Mail relay to a configured upstream server |
| POP3 | `110` | Mail retrieval through a configured upstream server |
| TCP port mapping | custom | Forward any local port to `remote-host:port` (Telnet, NNTP, SSL mail, …) |
| Web admin | `88` | Optional, disabled by default |

### Accounts & authentication

- Authenticate clients by **IP address**, **IP range**, **MAC address**, **username/password**, or combinations
  (`IP + user/password`, `MAC + user/password`, `IP + MAC`).
- **Permit all** or **permit only listed accounts** mode.
- Per-account **allowed services** (HTTP, SOCKS, FTP, Mail, Port map).
- **Max concurrent clients** per account (default `1`) — prevents a username from being shared by multiple people at
  the same time, with a configurable idle grace period before a slot is released.
- **Max TCP connections** per account.
- **Auto-disable date** for temporary or trial accounts. Disabling an account also drops its open sessions.
- **Upload and download allowances** (megabytes), separate from the speed cap. Usage is counted per account and shown as *used / allowance*.
- **Bulk edit** of max clients, max connections, bandwidth, and upload/download allowances for the selected accounts, one user group, or every account. Only the limits you check are changed.
- **Import** a ProxyOne JSON backup or a CCProxy `AccInfo.ini`. Import replaces the current account list and creates any missing groups by name. CCProxy passwords are decoded and stored with DPAPI.
- **Export** the account list to JSON, and **LAN scan** to list IP/MAC pairs from the local ARP table.

### Traffic control & filtering

- **Bandwidth limits** per account, in KB/s, applied to download, upload, or both. `-1` means unlimited.
- **Traffic allowances** per account and per user group:
  - An account value of `-1` inherits that group's allowance, or is unlimited when the group has none.
  - A set account allowance overrides the group.
  - `0` blocks that direction.
  - A full allowance rejects new connections and closes connections that are already open.
- **Web filters** with *forbidden sites* or *permitted sites only* lists, plus optional URL-extension and content rules for plain HTTP.
- **User groups** with group-level site policies (*allow all except blocked* / *block all except allowed*). A name such as `instagram.com` also covers `www` and every other subdomain. Wildcards (`*.example.com`) work too. When a host matches both lists, the more specific entry wins; a tie goes to the blocked list. Rules apply to new connections.
- **Time schedules** to restrict access to specific days and hours.

### Monitoring & reporting

- **Live monitor** of online users and active connections, with one-click disconnect.
- **Site report**: sites, connections, blocked attempts, and upload/download per user. Filter by user, period (today, yesterday, last 7 days, last 30 days, this month, all time), and site name. Export the view to CSV, open that user's log folder, or clear the stored site history (log files on disk are kept).
- **Access log** plus per-user daily log files.
- System **tray icon** for running in the background.

### Infrastructure

- **Parent (upstream) proxy** chaining over HTTP or SOCKS5, with optional credentials.
- **HTTP disk cache** with configurable size and TTL.
- **Remote web admin** for managing accounts, traffic allowances, and online users from a browser, including the same bulk-limit actions. A signed-in user (not the admin) can change their own password.
- **Security options**: password-protect the Accounts window, require a password on startup, start with Windows.
- Passwords are stored encrypted with Windows DPAPI (`LocalMachine`). A JSON account export only decrypts on the same machine.

## Download

Grab the latest build from the [**Releases**](https://github.com/MrAriaNet/ProxyOne/releases) page. Each release ships two
packages:

| Package | Size | Requirements |
|---|---|---|
| `ProxyOne-vX.Y.Z-win-x64-portable.zip` | ~65 MB | None — a single self-contained `ProxyOne.exe`. **Recommended.** |
| `ProxyOne-vX.Y.Z-win-x64-framework-dependent.zip` | ~1 MB | [.NET 8 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0) |

A `SHA256SUMS.txt` file is attached to every release. To verify a download:

```powershell
Get-FileHash .\ProxyOne-v1.0.0-win-x64-portable.zip -Algorithm SHA256
```

## Quick start

1. **Download and extract** the portable zip to a folder such as `C:\ProxyOne`.
2. **Run `ProxyOne.exe`.** Run it as Administrator if you use privileged ports (`25`, `88`, `110`) or the remote web
   admin.
3. **Allow it through Windows Firewall** when prompted (or open the ports manually — see below).
4. Open **Options** to review the enabled services and ports, then open **Accounts** to add users. Set **Upload MB** and **Download MB** there, or leave `-1` and put the allowance on the user group instead.
5. Click **Start Proxy**.
6. On each client computer, set the proxy to `<server-ip>:808` (HTTP) or `<server-ip>:1080` (SOCKS5).

### Opening firewall ports

```powershell
New-NetFirewallRule -DisplayName "ProxyOne" -Direction Inbound -Action Allow -Protocol TCP `
    -LocalPort 808,1080,2121,25,110,88
```

### Client configuration examples

| Client | Setting |
|---|---|
| Windows | *Settings → Network & Internet → Proxy → Manual proxy setup* → `server-ip`, port `808` |
| Browsers (Firefox) | *Settings → Network Settings → Manual proxy* → HTTP `server-ip:808`, SOCKS `server-ip:1080` |
| Command line | `curl -x http://user:pass@server-ip:808 https://example.com` |
| SOCKS5 | `curl --socks5-hostname user:pass@server-ip:1080 https://example.com` |

## Configuration

### Data location

All data lives in `%ProgramData%\ProxyOne\` (usually `C:\ProgramData\ProxyOne\`):

| Path | Contents |
|---|---|
| `proxyone.db` | SQLite database: accounts, groups, allowances, web filters, schedules, site traffic |
| `settings.json` | Application settings (ports, cache, parent proxy, security options) |
| `access.log` | Global access log |
| `logs\<user>\yyyy-MM-dd.log` | Per-user daily logs |
| `cache\` | Default HTTP cache folder |

Back up this folder to migrate ProxyOne to another machine.

### Remote web admin

1. Open **Options**, enable **remote web admin**, set the admin port (default `88`) and an admin password.
2. Browse to `http://<server-ip>:88/` and sign in with user name `admin` and that password.
3. The account table shows upload and download as *used / allowance*. Check rows and use **Bulk limits** to apply speed or traffic caps to the checked accounts, one group, or everyone.
4. A normal account can sign in with its own user name and password to change that password. It cannot edit other accounts.

To listen on all interfaces, Windows requires either running ProxyOne as Administrator or reserving the URL once:

```powershell
netsh http add urlacl url=http://+:88/ user=Everyone
```

Without this permission, the admin panel automatically falls back to `http://127.0.0.1:88/` (local access only).

### Parent proxy

If your network already sits behind another proxy, set **Parent proxy** in **Options** to `HTTP` or `SOCKS5` with the
upstream host, port, and optional credentials. All outbound traffic will be chained through it.

### Traffic allowances

Allowances are megabytes of total traffic, not a speed limit. Bandwidth (KB/s) still caps how fast a connection runs.

| Value | On an account | On a user group |
|---|---|---|
| `-1` | Inherit the group. Unlimited if the group is also `-1` or the account has no group. | Unlimited for members who inherit. |
| `0` | Block uploads or downloads. | Block that direction for members who inherit. |
| `100` | That account may transfer 100 MB, ignoring the group. | Each inheriting member may transfer 100 MB. |

Counters survive a restart. Raise the allowance, or set it back to `-1`, to let the user online again. Usage is not reset when you only change the cap.

### Importing accounts

**Accounts → Import** accepts:

| File | What happens |
|---|---|
| `proxyone-accounts.json` | A previous **Export** from this machine. Passwords stay DPAPI-protected and will not decrypt on a different PC. |
| CCProxy `AccInfo.ini` | Users, auth type, IP/MAC, bandwidth, services, expiry, and group name. Missing groups are created empty. |

Import **replaces** the current account list after you confirm. Web filters, schedules, and site history are left in place.

## Building from source

### Prerequisites

- Windows 10/11 or Windows Server 2016+ (x64)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

### Build, test, run

```powershell
git clone https://github.com/MrAriaNet/ProxyOne.git
cd ProxyOne

dotnet build ProxyOne.sln
dotnet test  ProxyOne.sln
dotnet run   --project src/ProxyOne.App
```

### Build script

`build.ps1` restores, tests, publishes, and zips the release packages in one step. It is the same script the GitHub
release workflow uses, so local builds match the published ones.

```powershell
.\build.ps1                                   # both flavors, version 0.0.0-dev, with tests
.\build.ps1 -Version 1.2.0 -Clean             # clean build of v1.2.0
.\build.ps1 -Flavor portable -SkipTests       # portable build only, no tests
.\build.ps1 -Flavor portable -NoZip           # leave files unzipped in dist\portable\
```

| Parameter | Default | Description |
|---|---|---|
| `-Version` | `0.0.0-dev` | SemVer version embedded in the exe and used in zip names |
| `-Flavor` | `all` | `all`, `portable`, or `framework-dependent` |
| `-Configuration` | `Release` | `Release` or `Debug` |
| `-Runtime` | `win-x64` | Target runtime identifier |
| `-OutputDir` | `.\dist` | Where zips and `SHA256SUMS.txt` are written |
| `-SkipTests` | off | Skip the unit tests |
| `-NoZip` | off | Keep published files as folders instead of zips |
| `-Clean` | off | Delete `bin`, `obj`, and the output folder first |

If script execution is blocked, run it with
`powershell -ExecutionPolicy Bypass -File .\build.ps1`.

### Project structure

```
ProxyOne/
├─ .github/workflows/release.yml   Manual release pipeline
├─ build.ps1                       Build, test, and package script
├─ src/
│  ├─ ProxyOne.App/                Windows Forms desktop UI
│  │  ├─ Forms/                    Main, Accounts, Options, Monitor, Site report, …
│  │  └─ Ui/                       Theme, layout helpers, custom controls
│  └─ ProxyOne.Core/               Proxy engine (UI-independent)
│     ├─ Admin/                    Browser-based remote admin
│     ├─ Models/                   Accounts, settings, rules
│     ├─ Networking/               TCP relay, bandwidth limiter, parent proxy, ARP/MAC lookup
│     ├─ Proxy/                    HTTP, SOCKS, FTP, mail, port-map handlers, quotas, access policy
│     └─ Storage/                  SQLite data store, settings, DPAPI, CCProxy AccInfo import
├─ tests/
│  └─ ProxyOne.Core.Tests/         xUnit tests, including local end-to-end smoke tests
└─ ProxyOne.sln
```

## Releasing

Releases are published **manually** through GitHub Actions:

1. Push your changes to GitHub.
2. Open the repository's **Actions** tab and select the **Release** workflow.
3. Click **Run workflow** and fill in:
   - **version** — SemVer without the `v`, for example `1.0.0` or `1.1.0-beta.1`
   - **prerelease** — mark the release as a pre-release
   - **draft** — create a draft you can review and publish later
   - **run_tests** — run the unit tests before publishing (recommended)
4. The workflow will:
   - validate the version and make sure the tag `vX.Y.Z` does not already exist,
   - run `build.ps1` to restore, test, and publish both the portable and framework-dependent builds with the version
     embedded in the exe,
   - package them as zip files (including `README.md` and `LICENSE`) with a `SHA256SUMS.txt`,
   - create the `vX.Y.Z` tag and a GitHub Release with auto-generated release notes.

> **Note:** the workflow needs write access to the repository contents. If it fails with a permissions error, go to
> *Settings → Actions → General → Workflow permissions* and select **Read and write permissions**.

## Limitations

- HTTPS traffic is tunneled, not decrypted; web filtering of HTTPS works at the host-name level only, and content
  filtering applies to plain HTTP.
- MAC-based authentication only works for clients on the same local network segment (MAC addresses are resolved from
  the ARP table).
- Windows only.

## Troubleshooting

| Problem | Solution |
|---|---|
| "Address already in use" when starting | Another program is using the port. Change it in **Options** or stop the other service (`netstat -ano \| findstr :808`). |
| Clients cannot connect | Check Windows Firewall rules and that the service's bind address is `0.0.0.0`. |
| Remote web admin only works locally | Run as Administrator or add the URL ACL shown in [Remote web admin](#remote-web-admin). |
| A user gets "busy" errors | The account reached its **max concurrent clients**. Disconnect the old session in **Monitor** or wait for the idle grace period. |
| A user is cut off after heavy use | The upload or download allowance is full. The access log shows `quota-blocked` or `quota-closed`. Raise **Upload MB** / **Download MB** on the account or its group. |
| Imported JSON accounts have empty passwords | The export was made on another machine. DPAPI passwords only decrypt on the PC that exported them. Re-enter the passwords, or import on the original machine. |
| Ports 25/110/88 fail to bind | Run ProxyOne as Administrator or choose ports above 1024. |

## Contributing

Issues and pull requests are welcome. Please make sure `dotnet test ProxyOne.sln` passes before opening a pull
request.

## License

ProxyOne is released under the [MIT License](LICENSE).

Copyright © 2026 [MrAriaNet](https://github.com/MrAriaNet)
