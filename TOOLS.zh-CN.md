# Prism Windows 0.3.32 工具指南

## 从对话中使用工具

在输入框下方选择工作区和权限。模型须支持工具调用。设置中的默认权限用于新对话，输入框下的选择只改变这次对话，并立即生效。一次正常回复可以包含多次工具调用。只有完成一段目标回复才会扣除一轮。

- **每次询问** 会在工具运行前请求确认。
- **自动审批** 会在首次使用敏感工具、未授权站点或工作区操作时请求确认。选择在本对话中允许后，后续相同授权范围的调用可直接执行。
- **完全访问** 允许直接执行已开启的工具，包括命令、写入和删除。只在信任所选模型和工具服务时使用。已禁用的功能和已拒绝的站点仍受限制。

随时可以在「设置 → 工具与授权 → 工具连接」管理服务，在「设置 → 任务运行 → 定时与后台任务」检查任务、命令和输出。

## 完整清单

下表按可用条件分组。工具数包含向用户提问的 `ask_user`，不包含 MCP 服务器自行提供的子工具。

| 可用条件 | 能力 | 名称 |
|---|---|---|
| 普通对话，共 19 项 | 检索与请求 | `web_search`、`web_fetch`、`http_request`、`geocode` |
| | 计算与时间 | `calculate`、`convert_units`、`date_math`、`get_current_time` |
| | 代码 | `shell`、`python`、`sandbox` |
| | 协作与提问 | `todo_write`、`todo_read`、`task`、`ask_user` |
| | 自动化 | `schedule_create`、`schedule_manage`、`background_start`、`background_manage` |
| 绑定工作区，新增 24 项 | 文件 | `workspace_list`、`workspace_read`、`workspace_glob`、`workspace_grep`、`workspace_write`、`workspace_edit`、`workspace_move`、`workspace_delete` |
| | 项目技能 | `skill_discover`、`skill_read`、`skill_run` |
| | Git | `git_read`、`git_stage`、`git_branch`、`git_commit` |
| | 文档与数据 | `document_read`、`table_read`、`sqlite_query` |
| | 图像、语音与视频 | `media_read`、`image_resize`、`image_generate`、`image_edit`、`audio_transcribe`、`video_analyze` |
| 启用记忆，新增 2 项 | 查找、新增与更新 | `memory_search`、`memory_save` |
| 启用电脑操控，新增 10 项 | 应用与浏览器 | `computer_window`、`computer_tree`、`computer_screenshot`、`computer_browser`、`computer_wait` |
| | 输入与操作 | `computer_click`、`computer_type`、`computer_key`、`computer_scroll`、`computer_pointer` |
| 配好相应连接，最多新增 4 项 | 外部工具与数据库 | `mcp_list`、`mcp_call`、`mysql_query`、`postgres_query` |

常规配置最多提供 59 项。长输出出现后，本次回复临时增加第 60 项 `read_output`。Shell、Python、通用 HTTP 和网页正文每页最多返回 32,768 个 UTF-16 代码单元，尽量在换行处分页。将返回的 `outputId` 和 `nextOffset` 分别作为 `output_id` 和 `offset` 可继续读取，无需重跑。缓存只在本次回复中有效，过期后无法续读。`captureTruncated` 为真时，源输出超出采集上限。

## 文件、命令和子任务

专用文件工具使用工作区相对路径。`workspace_grep` 的 `path` 可指向文件或目录。默认按字面值搜索，`listen(` 不需要转义。设置 `regex=true` 可使用正则表达式，包括环视和反向引用。请尽量缩小搜索范围以避免超时。新建和移动都不覆盖已有文件，移动要求目标目录已存在。删除只接受普通文件，属于永久删除。Git 操作支持查看状态、历史、差异与分支，暂存指定文件，创建或切换分支，提交暂存内容。

直接执行的 Shell 和 Python 使用本机账户权限。工作区只决定它们的起始目录。无工作区时，省略 `folder` 会使用临时目录，指定目录编号会报错。前台脚本默认 60 秒，最长 600 秒。Python 包含 NumPy、pandas、Pillow、Matplotlib 和 Requests。需要隔离的小计算可用 `sandbox`，它在独立进程的 QuickJS 中执行 JavaScript，限制为 32 MiB 和 3 秒，未提供文件、网络和系统命令接口。

子任务默认单独分析。传入 `use_tools` 可让子任务使用一组受限工具，沿用当前对话权限，不能再委派子任务。项目中的 SKILL.md 可由模型发现和读取。匹配时，模型可按用户目标执行技能，技能内容本身不能授权操作。

启用记忆后，模型可根据用户明确说出的长期偏好和更正申请保存或更新记忆。「设置 → 记忆」可查看、修改、关闭或删除。删除对话不会删除这些记忆。

## 连接本机与外部服务

进入「工具连接」，选「添加连接」。本机模型服务可用回环 HTTP 地址，外部模型及远程 MCP 使用 HTTPS。同类模型优先选择已配置的本机服务，失败时不会自动把文件转给外部服务。连接配置使用当前 Windows 账户加密保存。

- **图片模型** 填写兼容接口的基础地址和模型 ID。生成使用 `images/generations`，编辑使用 `images/edits`，需要返回 `data[0].b64_json`。未配置模型也能在本地绘制文字和图形图层，或进行裁剪、旋转、镜像、亮度、对比度与滤镜处理。结果保存为工作区内的新 PNG。
- **语音识别** 未配置服务时使用 Windows 离线识别，需要安装对应语音识别语言。配置兼容服务后，通过 `audio/transcriptions` 提交文件并读取 `text`。选择外部服务会将相应文件交给该服务。
- **视频分析** 默认沿整个时间轴取 8 帧，可选 2 至 24 帧，附时间戳和文字识别结果。视觉模型也会收到帧图。可附加语音转写。快速变化的内容可能落在采样点之间，可用 `media_read` 按毫秒补帧。
- **MCP** 使用 Streamable HTTP 端点，或填写可信本机可执行文件的绝对路径和 JSON 字符串数组形式的启动参数。模型可列出工具及其输入格式，再按名称调用。标准输入输出服务以当前用户身份启动。
- **MySQL 和 PostgreSQL** 填写主机、端口、数据库和只读账号。远程连接要求可信 TLS 证书。专用工具仅接受单条 SELECT，每次最多读取 100 行。
- **浏览器** 启用电脑操控后，模型可在 Prism 内置浏览器列出、新建、切换和关闭标签页。不同标签保留各自的页面。

## 定时和后台任务

在对话中明确说明命令和执行时间。一次性任务可指定带时区的时间，周期任务用本机时区的五段 Cron，依次为分钟、小时、日、月、星期。例如 `0 9 * * 1-5` 表示周一到周五上午九点。Webhook 任务只接受带令牌的本机 POST，执行预先保存的命令。使用设置中的「复制 Webhook 命令」取得调用方式，请勿分享其中的令牌。

后台任务可查看日志、停止和删除。周期任务还可暂停、继续或运行一次。任务仅在 Prism 运行时执行，不注册到 Windows 任务计划程序。触发时会再次检查对话权限和工作区。如需自动触发，请在自动审批下为该对话授权调度，或使用完全访问。删除对话会取消并移除对应任务。

## 计算和网络

`//` 向下取整，`%` 与之配套。例如 `(-17)//5` 得到 −4，`(-17)%5` 得到 3。`log` 和 `ln` 为自然对数，`log10` 为常用对数。`round` 遇半数向远离零的方向舍入，`round_even` 取最近偶数。可传入小数位数，`round(2.675, 2)` 得到 2.68，`round(1250, -2)` 得到 1300。大整数使用有上限的高精度计算。

地名查询无匹配时返回空的 `results` 数组。搜索时可以提供公开的主题上下文消除短词歧义。网页提取优先保留正文。通用请求可设置最长 120 秒超时，GET 最多跟随 5 次同源跳转，跨源时返回跳转位置。

通用请求默认使用 Prism 的 User-Agent，支持自定义普通请求头。若要调用需要认证的接口，在「工具与授权 → 工具连接 → 添加连接」选择「HTTP 认证」，填写不带路径的 HTTPS 站点、连接名称和 `Authorization`、`X-API-Key` 或 `Cookie` 的值。让模型在 `http_request` 中用 `server` 指定连接名称。只向完全匹配的 HTTPS 站点发送凭据。请使用权限受限的凭据，避免在对话或模型提供的请求头里粘贴密钥。
