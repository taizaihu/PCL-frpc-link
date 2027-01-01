# 更新日志

格式参照 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)，
版本号规则：`<上游 PCL 版本>-frpc-link.<本项目序号>`。

## 2.14.0.0-frpc-link.2 — 2026-12-18 · experimental

账号与官方功能修复版；联机加入方体验补全；文档重写并完成开源整理。仍为实验性，未做真实 MC 客户端进服回归。

### 新增

- **加入方「已就绪（Ready）」页**：大字服务器地址与一键复制、房主/本机版本与 mod 指纹、差异红字、隧道状态灯（灰/绿/橙/红，2 秒 TCP 探测）、「启动并进服 / 只复制地址 / 返回」；内容超高可页内滚动。
- **进服方式开关** `LinkAutoLaunch`（默认开，`Sources.Registry`）：开=Ready 短暂显示后约 500ms 自动走启动路径；关=停在 Ready 由用户决定，差异红字常显不打断。
- **两道保险**：检测到已有游戏进程 → 问「手动加入 / 继续启动」；启动加载器异步失败（Java 不匹配、实例损坏、玩家名为空等）→ 切 `Failed` 页显示真实原因；`McLaunchStart` 异常/返回 False 同理。
- **房主失败页补全原因**：`LaunchFailReason` 分支让加载器切出加载页，标题「启动失败」并写清日志原因。
- **[联机功能保姆级教程](保姆级教程.md)**：从建面板 TCP 隧道、`Link.ini` 全字段、保存并测试、开房、加入方自动/手动进服、灯语义到报错对照表；全部占位符，无真实节点/密钥。
- **开源版功能修复**：微软正版登录持久化（内置公开 OAuth Device Code ClientId，可用 `PCL_MS_CLIENT_ID` 覆盖）；注册表改回与官方共用的 `HKCU\Software\PCL`；`GetIdentify()` 恢复官方算法（主板标识 + 稳定种子 → 20 位识别码），加密缓存与官方互通；`SecretCdnSign` 恢复官方 CDN 签名与正式版 UA/Referer；恢复 CurseForge `x-api-key` 注入逻辑（公开源码仅从 `PCL_CURSEFORGE_API_KEY` 读取，不内嵌 API Key）；移除开源版功能缺失提示弹窗。
- **百宝箱补全（五面板）**：今日人品（按登录账号+日期稳定计算）、内存优化（工作集清理+GC）、清理垃圾（PCL 缓存/临时任务/旧日志保留最近 3 个）、自定义下载（浏览器式保存路径、进度提示、默认下载夹、临时文件成功后落盘）、回声洞（随机社区留言循环）；同时恢复 `Jrrp`/`MemoryOptimize`/`RubbishClear`/`StartCustomDownload`/`GetRandomHint` 等外部事件调用。

### 变更

- 设置页「怎么填」提示同步：frpc 默认自动下载并校验，界面四项之外的 `ServerPort / User / ProxyName / Tls` 需在 `Link.ini` 补齐。
- 版本号与文档同步为 `2.14.0.0-frpc-link.2`；状态机文档补 `Ready`，开发文档更新模块说明、密钥策略、测试范围与发版流程。
- 更新按钮对本改造版明确提示已停用官方自更新（避免官方 exe 覆盖 frpc 功能），不再笼统提示缺少该功能。
- 开源发布准备：新增清理后的教程与修复说明；公开源码不含 CurseForge API Key，CI 不注入任何密钥；带真实密钥的旧包与含内嵌 Key 的私发修复版 exe 不进入公开 Release。

### 已知问题

- 真实 MC 客户端「粘码 → 自动启动 → `--quickPlayMultiplayer` 进入房主世界」未在开发机回归（假实例只能验证到启动预检）。
- 真实微软账号跨重启的登录回归需在有账号凭据的机器上完成；从旧 `PCLDebug` 开源实验包升级要重新登录一次。
- `FrpcInstaller` 的坏 URL / 断网 / 哈希不符路径仍待真实环境回归；国内直连 GitHub 失败时需手动放 `frpc.exe` 或配置可信 `FrpcUrl`。
- 官方自更新、远程公告弹窗、匿名遥测按设计未恢复；百宝箱为独立补全实现，界面细节与官方版可能略有差异；主题相关沿用上游开源实现。
- 其余联机边界（真实整合包/mod 指纹、3 人以上、长时挂机、非 ChmlFrp 节点、Tls、IPv6、防火墙/睡眠）仍待更多真机验证。

## 2.14.0.0-frpc-link.1 — 2026-12-13 · experimental

基于官方 PCL **2.14.0.0** 的首个公开版本。功能可用但只做过小范围实测，标记为实验性。

### 新增

- 联机后端从官方 EasyTier 节点改为**标准 frpc + 面板预建隧道**，节点、远程端口、访问密钥、游戏端口全部由用户自填。
- **LINK 邀请码**：`LINK:<版本>:<mod指纹>:<地址>,<端口>:<CRC>`，粘进 PCL 即校验版本与 mod 一致性并进服。
- **联机页状态机**：`Waiting` / `Loading` / `Finished` / `Failed`；「房间已开启」以 `start proxy success` 为判据（12 秒超时）。
- **首次运行自动安装 frpc**：从 frp 官方发行包下载 `frpc.exe` 并校验 SHA-256，本仓库不分发第三方二进制；`Link.ini` 的 `FrpcUrl` 可换源。
- **进程防呆**：开房前检测第三方穿透客户端占用；frpc 挂进 Job Object，PCL 被强杀时连带收走，不留孤儿进程。
- **「保存并测试」**：真的起一次 frpc 等 `start proxy success`，不再出现假成功；房间占用时拒绝测试。
- 设置页「进服方式」开关：粘入邀请码后自动启动游戏并进服，或只显示地址由用户手动连。
- 联机配置独立放在 `PCL\Link\Link.ini`，token 只落盘不进日志（日志里前 4 后 2 打码）。

### 变更

- `PageLinkMain` 重写：删除全部 EasyTier 逻辑（`InitConfig` / `InitPrepareDownload` / `GetTargetPeers` / `Peer` / `NATTypes` / `RefreshPeer` / `GetPeerPing`）。
- `Settings.vb` 删除 `LinkLatencyMode` / `LinkCustomPeer` / `LinkEasyTierVersion` 三个设置项，清空 `ForcedSettings` 里的联机页隐藏开关。
- 关于页致谢里 EasyTier 换成中性的 `frp` 表述，其余作者署名与赞助链接保留。

### 已知问题

- **本版只把最基础的一条联机链路跑通过**：真实整合包/mod 环境、3 人以上同时加入、长时间挂机与关房重开、
  非 ChmlFrp 节点（OpenFrp / 自建 frps / 要求 Tls 的节点）、IPv6、防火墙与杀软干扰、自动进服的两条支路边界都没测。
  **很可能还有没被发现的 bug**，遇到请按仓库 Issues / Discussions 反馈。
- 本机「对局域网开放」的端口每次开房可能不同，需要手填。
- 免费面板档位有带宽/隧道数限制，节点地址随时可能变，换节点要改 `Link.ini`。
- 邀请码不加密，拿到码的人都能进同一房间。
- 超大整合包计算 mod 指纹时有几百毫秒卡顿。
