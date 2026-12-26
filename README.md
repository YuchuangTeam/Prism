# PrismStrata

An independent Windows desktop client for Strata. PrismStrata brings local model management, chat, and API access into one Windows application, **Prism**.

[中文使用手册](README.zh-CN.md) · [Contributing](CONTRIBUTING.md) · [Security](SECURITY.md) · [Third-party licenses](THIRD_PARTY.md) · [MIT license](LICENSE)

## Features

- Chat with local models, manage conversations, and use attachments.
- Type `/goal` to turn the next message into a multi-turn goal. Edit, pause, resume or delete it above the composer. Subsequent messages are normal follow-ups.
- Search, read, create and edit workspace files, inspect documents and media, query SQLite snapshots, and run PowerShell, Git Bash or Python under three permission modes.
- Import text conversations, personalize replies with instructions and saved notes, and read replies aloud with Windows voices.
- Configure branch naming, draft commit messages, confirm commits and pushes, and manage Git worktrees with restorable backups.
- Review generated code and changed files locally, then preview and save repaired copies without changing the originals.
- Optionally let models operate Windows apps through UI Automation control trees and mouse/keyboard actions (off by default, including screen capture and rendered browser actions), manage desktop windows manually, use Windows OpenSSH and browse HTTPS links with isolated WebView2 sessions, local history and download controls.
- Download and manage models and inference engines on demand.
- Refresh local model defaults from the active Control and engine after updates, keeping manual settings for each build.
- Fetch missing Glimmer, NemoChonk and DeepSeek draft files on load when enabled. Cancel the load during download, or turn drafting off to skip the download. If an automatic download fails, Prism loads the main model and tells you which draft was skipped.
- Connect custom OpenAI- or Anthropic-compatible model services.
- Serve locally loaded models through OpenAI- and Anthropic-compatible APIs.
- Monitor inference performance and configure tool permissions.

File tools are restricted to the current workspace. Shell and Python commands run as your Windows user with access beyond the workspace. They are not sandboxed. Computer use can share window titles, page content and screenshots with the selected model, including remote services. Full access allows enabled actions, including commands, writes and HTTP submissions, without a prompt. Auto approval asks before first use of sensitive tools and remembers explicit chat grants. Always ask requires approval on each invocation. Turning off Computer use clears desktop grants. The default permission mode applies to new chats. Each chat keeps its own mode.

## Getting started

The application targets Windows x64. Install the .NET 8 Desktop Runtime and Microsoft Edge WebView2 Runtime before running the installer.

1. Download the Windows x64 installer and its checksum from [Releases](https://github.com/YuchuangTeam/Prism/releases) when a release is available.
2. Run the installer and open Prism.
3. Open model management to download or load a model, then return to chat.

Chat and goal replies can make as many tool calls as needed. Stop a reply to cancel further calls. Continuous goals use the selected model to check progress and continue until it reports completion, needs input or encounters a blocker. Check the result yourself. New goals default to 20 rounds. Choose a custom limit or Unlimited under Settings → Task runs. In the same panel, choose whether new messages queue until the reply ends or steer it after the current step. Steering messages appear immediately with a pending label. Prism finishes the current output or tool call, then passes them to the model in order within the same turn. The counter drops by one as soon as the model finishes a full reply, before progress verification. Intermediate tool calls, clarification requests, truncated outputs and verification do not spend rounds. At the limit, Prism pauses and asks before adding more rounds. Remote services may charge for each request. Reopening an active chat requires you to resume the goal.

During a reply, choose a model or reasoning effort in the composer for the next turn. In-flight tools and steering continue on the current model. Open the chat summary to inspect and stop running services managed by Prism in the current chat or workspace. HTTP and HTTPS links open in the configured browser. Right-click to choose the other browser or copy the URL.

Model and engine downloads require internet access. Hardware requirements vary by model. See the [Chinese user guide](README.zh-CN.md) for setup, data locations, API configuration, and troubleshooting details.

## Build from source

On Windows x64, install Node.js 22 or 24, the .NET 8 SDK, Visual Studio C++ x64 build tools with the Windows SDK, and NSIS 3. The build downloads pinned dependencies and verifies their SHA-256 hashes.

Run from the repository root in PowerShell.

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Publish.ps1
npm.cmd test
~~~

The installer and checksum are written to `dist/`. Build outputs and downloaded dependencies are excluded from Git. See the [build and test guide](README.zh-CN.md#构建和验证) for additional checks.

GitHub Actions also builds from source on Windows. After the tests pass, download the **Prism-Windows-x64** artifact from the [Windows workflow](https://github.com/YuchuangTeam/Prism/actions/workflows/windows.yml). Pushing a version tag such as `v0.3.32` publishes that run's installer and checksum to GitHub Releases. The tag must match the version in `app/Prism.csproj`. Use an annotated tag for the release notes.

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
