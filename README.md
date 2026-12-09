# Vanadium

A fast, lightweight, modern native desktop proxy client built with **.NET 10** and **[CUI](https://github.com/yappologistic/CUI)** (via **[CuiSharp](https://github.com/slaveOftime/CuiSharp)**) over **[v2rayN](https://github.com/2dust/v2rayN)**'s `ServiceLib` backend.

[Website](https://black-baymax.github.io/vanadium/) · [Releases](https://github.com/black-baymax/vanadium/releases) · [Third-Party Notices](THIRD_PARTY_NOTICES.md) · [License (GPL-3.0)](LICENSE)

![Vanadium Desktop Client](docs/assets/screenshot.webp)

## Highlights

- **Native CUI Desktop Shell**: Immediate-mode native rendering powered by **[CUI](https://github.com/yappologistic/CUI)** with spring motion, full keyboard navigation, unified frameless title bar, collapsible contextual sidebar, virtualized 2-line server table & accent glass cards, live `Ctrl+K` command palette, and a slim footer for TUN, System Proxy, Routing, and speed telemetry — with zero Electron or WebView overhead.
- **Full `ServiceLib` Compatibility**: Built directly over `2dust/v2rayN`'s `ServiceLib`, supporting Xray and sing-box cores, 19 protocol formatters (VLESS, VMess, Trojan, Hysteria2, Shadowsocks, WireGuard, TUIC, Naive, and more), SQLite persistence, subscriptions, routing & DNS studio, TUN mode, System Proxy & PAC, QR code sharing, live connections & speedtesting, and local ZIP / WebDAV backup.
- **Curated Light & Dark OKLab Themes**: `Flux Clean`, `Cream & Ember`, `Mist & Emerald`, `Oryxis Emerald`, `Carbon & Amber`, and `Midnight Violet`, plus subtle accent gradients and custom JSON theme support.
- **Silent Verified Updates**: SemVer GitHub Releases checks (`Stable` and `Pre-release` channels) with `SHA256SUMS.txt` integrity verification and rollback-safe atomic upgrades via `Vanadium.Updater`.

## Downloads & Variants

Prebuilt binaries are published on the [Vanadium Landing Page](https://black-baymax.github.io/vanadium/) and [GitHub Releases](https://github.com/black-baymax/vanadium/releases) in two variants:

- **Full**: Includes bundled proxy cores (`Xray-core`, `sing-box`) and GeoIP / GeoSite data files out of the box.
- **Lite**: App & updater only — uses your existing or separately managed cores in `bin/`.

| Platform | Architecture | Packages (`Full` & `Lite`) |
| --- | --- | --- |
| **Windows** | `x64`, `arm64` | Portable `.zip`, InnoSetup installer (`-setup.exe`) |
| **Linux** | `x64`, `arm64` | Portable `.tar.gz`, Debian `.deb`, `.AppImage` |
| **macOS** | `arm64` | Portable `.tar.gz`, `.dmg` app bundle |

## Building from Source

Requires the **.NET 10 SDK** (`10.0+`):

```bash
git clone https://github.com/black-baymax/vanadium.git
cd vanadium
dotnet build Vanadium.sln -c Release
dotnet test tests/Vanadium.App.Tests/Vanadium.App.Tests.csproj -c Release
dotnet run --project src/Vanadium.App/Vanadium.App.csproj
```

To also run the vendored upstream backend tests:

```bash
dotnet run --project upstream/ServiceLib.Tests/ServiceLib.Tests.csproj -c Release
```

## UI Elements & Credits

- **[yappologistic/CUI](https://github.com/yappologistic/CUI)** — Native C99 immediate-mode UI component library and rendering engine powering all interface controls, spring animations, and keyboard navigation in Vanadium (MIT License).
- **[slaveOftime/CuiSharp](https://github.com/slaveOftime/CuiSharp)** — Zero-allocation .NET 10 bindings for CUI (MIT License).
- **[2dust/v2rayN](https://github.com/2dust/v2rayN)** — Upstream `ServiceLib`, `ServiceLib.UdpTest`, and `GlobalHotKeys` backend libraries powering protocol parsing, core lifecycle, routing, and proxy management (GPL-3.0).

## License

Licensed under the **GNU General Public License v3.0 (GPL-3.0)**, following upstream **v2rayN** — see [LICENSE](LICENSE) and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).