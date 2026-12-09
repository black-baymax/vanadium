# Upstream Backend Provenance

`Vanadium` vendors only the pure .NET core/backend libraries from `2dust/v2rayN` and `2dust/GlobalHotKeys` (zero WPF/Avalonia/XAML dependencies).

- **2dust/v2rayN**: `889d25f551768a2d8ba8bac14bd64fec307505cb`
  - `v2rayN/ServiceLib` -> `upstream/ServiceLib`
  - `v2rayN/ServiceLib.UdpTest` -> `upstream/ServiceLib.UdpTest`
  - `v2rayN/ServiceLib.Tests` -> `upstream/ServiceLib.Tests` (with `PublishAot` guarded by `$(IsAot) == 'true'`)
- **2dust/GlobalHotKeys**: `e507a76804b3500f84c14aae89447b3f9ea2a8ea`
  - `src/GlobalHotKeys` -> `upstream/GlobalHotKeys`

To resync from upstream, run `./tools/sync-upstream.sh`.
