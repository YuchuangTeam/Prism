# Contributing

## Build and test

See [README.md](README.md#build-from-source) for Windows build prerequisites. From the repository root, run the following in PowerShell.

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Publish.ps1
npm.cmd test
~~~

The [Chinese user guide](README.zh-CN.md#构建和验证) lists additional runtime and Windows tests.

## Changes

Keep generated outputs, local settings, credentials, and model weights out of commits. Add tests for behavior changes and include the steps needed to reproduce reported bugs. Remove private data from logs and examples.

For changes to included upstream code, preserve its license and provenance. The Strata host file hashes are checked by `tests/public-build.test.mjs`. See [THIRD_PARTY.md](THIRD_PARTY.md) for component notices.
