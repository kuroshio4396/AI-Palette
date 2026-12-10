# AI调色盘 · DSH 桌面插件

从 DSH 左侧面板列表打开 **AI调色盘**。选择中国传统色（526 色）或日本传统色（250 色），点基础色系浏览，或输入色名、拼音、罗马音、HEX、RGB、CMYK、色阶。点击色卡确认选色，点击通道值或色阶复制。

**AI 找色**会在当前模块和色系内检索。首次使用直接调用 DSH 的内置 DeepSeek。插件通过宿主的 llm 服务查询内置 API 路由 deepseek-official 的可用模型。宿主仅通过账号登录提供模型时，使用内置 deepseek-account。默认选择该路由列出的第一个支持文本的模型。请求失败会在面板中提示。

在 **API 设置 → 测试连通性** 可向当前服务发送一条简短消息。选择 **手动配置…** 会打开 Windows 设置窗口，支持 DeepSeek、硅基流动、通义千问、Kimi Moonshot、OpenAI 官方、Google Gemini 和自定义 OpenAI 兼容服务。可以获取模型列表或测试草稿，点击 **保存并启用** 后才切换找色服务。取消或关闭会放弃未保存的修改。选择 **清除手动配置并恢复 DSH** 会清除调色盘的手动配置，并恢复宿主服务。

宿主凭据由 DSH 提供方管理。手动配置由 Windows DPAPI 按当前用户加密，单独存放在 DSH_HOME 下的 ai-palette/manual-api.bin，默认位于用户目录的 .dsh。安装载荷与运行配置分开。

**悬浮球**可拖动，点球打开紧凑搜色窗口。主面板与悬浮球共享选色。右击悬浮球可收起或发送选色。主面板选色后点 **设计工具…** 可向 Windows 画图传递色块、设置已注册 Photoshop 的前景色，或导出 PNG 色样。

## 安装

在 Windows 上双击 **install.cmd**，或在插件目录运行 `node install.mjs`。默认安装到 F:\大肥鱼桌面版，登记在 DSH 的 desktop profile。支持 `--app` 和 `--profile` 指定目录，`--check` 验证文件和注册状态。安装完成后启动 DSH；安装时已打开则完全退出并重新打开。安装器保留原有 bundle 并备份 profile 清单。同版本重复安装只校验；已有不同版本时先备份并移开该插件目录。

## 开发

客户端使用 DSH 提供的 React 和工作区插槽。宿主端通过管道与随包 Windows .NET Framework 4.8 组件通信，复用桌面版检索、OKLab 色系、API 对话框和设计软件交接代码。色库内附原始来源记录。修改原生组件后执行 `powershell -File native/build.ps1`，随后执行 `node --test test/*.test.mjs`。安装和使用无需下载 npm 依赖。
