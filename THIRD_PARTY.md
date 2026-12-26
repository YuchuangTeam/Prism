# 第三方许可

Prism 自有代码采用 [MIT](LICENSE)。第三方代码、二进制和资源保留各自的许可。

| 组件 | 来源和许可 |
| --- | --- |
| Strata host | [固定提交](https://github.com/Niko1221/Strata/tree/64056e7d70b1a39ab2a69bb5bb33896e881a7bfd/app/host/server)，MIT，许可随 [源码](third_party/strata-host/LICENSE) 和安装包附带 |
| Strata Control | [0.1.94 Windows 发行包](https://github.com/Niko1221/Strata/releases/tag/v0.2.42)，主体为 MIT，包内 Python 依赖及资源有各自的许可 |
| Node.js | [24.12.0 官方发行包](https://nodejs.org/dist/v24.12.0/)，许可从发行包复制到安装目录 |
| Lobe Icons | [MIT](tools/LobeIcons-LICENSE.txt) |
| React 等前端依赖 | 依赖由 package-lock.json 固定，构建生成 `www/THIRD-PARTY.txt` |
| WebView2 | Microsoft WebView2 SDK 的许可随安装包附带，运行时由用户安装 |

构建会省略 Strata Control 中可选的 `data/experimental-speed-projection` 资源。该资源有单独的 Qwen 许可。其他随包资源的许可和声明保留在 Control 目录中。用户下载的模型遵循各模型发布者的许可。

发布二进制前，请核对所选版本的第三方许可和声明。升级依赖时也应重新检查资源及许可。

## Python tool libraries

The Windows installer includes the wheels pinned in `tools/libraries.json`, including QuickJS-NG, PyMySQL, pg8000, NumPy, pandas, requests, Matplotlib and Pillow. They are installed separately in `runtime/libraries` for Prism tools. Package metadata, licenses and third-party notices are distributed alongside each package in its `.dist-info` and library directories.
