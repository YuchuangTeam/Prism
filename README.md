# PrismStrata

An independent Windows desktop client for Strata. PrismStrata brings local model management, chat, and API access into one Windows application, **Prism**.

[中文使用手册](README.zh-CN.md) · [Contributing](CONTRIBUTING.md) · [Security](SECURITY.md) · [Third-party licenses](THIRD_PARTY.md) · [MIT license](LICENSE)

## Features

- Chat with local models, manage conversations, and use attachments.
- Download and manage models and inference engines on demand.
- Connect custom OpenAI- or Anthropic-compatible model services.
- Serve locally loaded models through OpenAI- and Anthropic-compatible APIs.
- Monitor inference performance and configure tool permissions.

## Getting started

The application targets Windows x64. Install the .NET 8 Desktop Runtime and Microsoft Edge WebView2 Runtime before running the installer.

1. Download the Windows x64 installer and its checksum from [Releases](https://github.com/YuchuangTeam/Prism/releases) when a release is available.
2. Run the installer and open Prism.
3. Open model management to download or load a model, then return to chat.

Model and engine downloads require internet access. Hardware requirements vary by model. See the [Chinese user guide](README.zh-CN.md) for setup, data locations, API configuration, and troubleshooting details.

## Build from source

On Windows x64, install Node.js 22 or 24, the .NET 8 SDK, Visual Studio C++ x64 build tools with the Windows SDK, and NSIS 3. The build downloads pinned dependencies and verifies their SHA-256 hashes.

Run from the repository root in PowerShell.

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Publish.ps1
npm.cmd test
~~~

The installer and checksum are written to `dist/`. Build outputs and downloaded dependencies are excluded from Git. See the [build and test guide](README.zh-CN.md#构建和验证) for additional checks.

## Repository layout

| Path | Contents |
| --- | --- |
| [app/](app/) | WPF desktop application and WebView2 integration |
| [ui/](ui/) | React chat interface |
| [runtime/](runtime/) | Process and API adapters |
| [third_party/](third_party/) | Included upstream source and notices |
| [tools/](tools/) | Build, packaging, and dependency scripts |
| [tests/](tests/) | Automated tests |

## Credits and licensing

PrismStrata uses components from [Strata](https://github.com/Niko1221/Strata). This is an independent project. See [THIRD_PARTY.md](THIRD_PARTY.md) for component licenses and attribution. Project-owned code is available under the [MIT license](LICENSE).
