# GPT_Link V2ray

`GPT_Link V2ray` is a Windows x64 desktop build based on [2dust/v2rayN](https://github.com/2dust/v2rayN).

This repository keeps the upstream networking, subscription, routing, core, and update logic. The Windows presenter is replaced with the GPT_Link interface, the promotion entry is removed, and the window includes minimize, maximize, close, and **检查更新** controls.

## Current build

- Product name: `GPT_Link V2ray`
- Upstream lock: `2dust/v2rayN` `8.0.7`
- Build revision: `8.0.7.7`
- Target: Windows x64, self-contained single-file executable
- Core assets: Xray, sing-box, mihomo, TUN support files, and routing databases are embedded and extracted to `bin` on first launch.
- System proxy modes: clear, automatic configuration, keep unchanged, and PAC mode remain available from the system proxy control.
- License: GPL-3.0, with the upstream license retained in `LICENSE`

## Download

Open the [Releases](../../releases) page and download `GPT_Link-V2ray-v8.0.7.7-win-x64.exe`.

The home page includes **获取订阅**. Enter the same HTTPS panel address, username, and password used by the GPT-LINK PRO page. After verification, **获取订阅链接** opens the temporary 60-second subscription. **复制并加载** copies the link and updates one managed `GPT-LINK PRO 临时订阅` group automatically.

The in-app update button checks this repository and only accepts a matching GPT_Link release with a SHA-256 digest and product/version metadata. It does not install the upstream v2rayN desktop package, so the GPT_Link interface remains in place.

## Build locally

The build starts from the exact upstream commit in `upstream.json`, verifies all files outside the Windows application, applies the UI overlay, embeds the upstream Windows core package, and publishes a self-contained executable.

The core package must be downloaded and copied into `.build/stage/v2rayN/v2rayN.Windows/Link/Bin` before `dotnet publish`. The GitHub Actions workflow performs this step automatically. A publish made without that step will start without the bundled Xray and sing-box files.

```powershell
py -3 tools/prepare.py --source .build/source
$project = '.build/stage/v2rayN/v2rayN.Windows/v2rayN.Windows.csproj'
dotnet publish $project -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:DebugType=None -p:DebugSymbols=false -o dist
```

The executable is written as `dist/GPT_Link V2ray.exe`. The included GitHub Actions workflow builds the same package and publishes the release asset.

## Attribution

GPT_Link V2ray is an independent build. It is not affiliated with OpenAI. The upstream project and its dependencies remain subject to their respective licenses.
