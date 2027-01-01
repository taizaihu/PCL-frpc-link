# 开发说明（DEVELOPMENT）

面向改这个仓库的人。使用向的内容在 [README.md](README.md)，图文操作步骤在 [保姆级教程.md](保姆级教程.md)。

- 基线：官方 PCL 源码标签 **2.14.0.0**（commit `ade6e04`）
- 当前版本：**2.14.0.0-frpc-link.2**（experimental，2026-12-18）
- 技术栈：VB.NET / WPF / .NET Framework **4.8**（WinExe），依赖子模块 `MeloongCore`
- 联机改动在 `Modules/ModLink/`、`Pages/PageLink/`、`Pages/PageSetup/PageSetupLink.*`；另补回 `Modules/ModSecret.vb` 的部分官方行为并调整 `FormMain.xaml.vb`、`Settings.vb`、`PageSetupLink.xaml` 等

---

## 1. 构建

### 环境

| 组件 | 要求 |
|---|---|
| MSBuild | Visual Studio 2022 Build Tools（含「.NET 桌面开发 → Visual Basic」与 WPF 工作负载） |
| .NET Framework | 4.8 目标包（Developer Pack） |
| .NET SDK | 用于 `dotnet restore` 还原 SDK 风格子工程（本机验证过 8/9） |
| 子模块 | `MeloongCore`（`git submodule update --init --recursive`） |

### 命令

```powershell
git clone --recursive <repo>
cd <repo>
git submodule update --init --recursive

# 子模块里的三个 SDK 风格工程需要先还原，否则会报 CS0518（System.Boolean 未定义）
dotnet restore MeloongCore\Shared\MeloongCore.csproj
dotnet restore MeloongCore\Wpf\MeloongCore.Wpf.csproj
dotnet restore PCLCS\PCLCS.csproj

MSBuild.exe "Plain Craft Launcher 2.sln" /p:Configuration=Release /v:m /nologo
```

产物：`Plain Craft Launcher 2\bin\Plain Craft Launcher 2.exe`

已知无害警告：两条 `warning MSB3884`（找不到 `BasicDesignGuidelineRules.ruleset`），上游同样存在，可忽略。

产物目录（`bin/`、`obj/`、`MeloongCore/**/bin|obj`、`*.log`）已在 `.gitignore` 中，勿提交。

### 从零验证（发布前必做）

```powershell
git clone --recursive <repo> ..\verify
cd ..\verify
dotnet restore MeloongCore\Shared\MeloongCore.csproj
dotnet restore MeloongCore\Wpf\MeloongCore.Wpf.csproj
dotnet restore PCLCS\PCLCS.csproj
MSBuild.exe "Plain Craft Launcher 2.sln" /t:Rebuild /p:Configuration=Release /v:m /nologo
```

缺 `dotnet restore` 时第一次构建会在 `MeloongCore` 报一串 `CS0518 预定义类型未定义`，不是源码问题。

---

## 2. 代码地图

| 路径 | 作用 |
|---|---|
| `Modules/ModLink/ILinkRunner.vb` | 联机后端统一接口：`Start` / `Stop` / `GetEndpoint` / `OnReady` / `OnFail`。只有房主侧实现 |
| `Modules/ModLink/FrpcRunner.vb` | frpc 后端：生成 `frpc.toml`、起进程、Job Object 托管、日志三态判定、停止与兜底查杀 |
| `Modules/ModLink/FrpcInstaller.vb` | 首次自动安装 frpc：下载官方 `frp 0.61.1 windows_amd64` zip → 取 `frpc.exe` → 校验 SHA-256 → 落盘；支持 `Link.ini` 的 `FrpcUrl` 覆盖下载源 |
| `Modules/ModLink/LinkConfig.vb` | `PCL\Link\Link.ini` 读写校验、token 打码；独立 INI，不进 PCL 设置注册表/日志 |
| `Modules/ModLink/LinkInvite.vb` | LINK 邀请码 生成/解析、版本与 mod 指纹、CRC-16、`FixCode` 容错 |
| `Modules/ModLink/LinkProcessGuard.vb` | 开房/测试前检测第三方穿透客户端（避免抢同一条隧道） |
| `Modules/ModLink/ProcessJob.vb` | Windows Job Object 封装（`KILL_ON_JOB_CLOSE`），PCL 被强杀时连带收走 frpc |
| `Pages/PageLink/PageLinkMain.xaml(.vb)` | 联机页：`Waiting` / `Loading` / `Ready` / `Failed` / `Finished`；房主开房 + 加入方就绪/启动/探测 |
| `Pages/PageSetup/PageSetupLink.xaml(.vb)` | 「设置 → 联机」配置页：界面维护 `ServerAddr / RemotePort / Token / McPort` 四项；「保存并测试」真等 `start proxy success` |
| `Pages/PageSetup/Settings.vb` | 设置项表；新增 `LinkAutoLaunch`（默认 True，`Sources.Registry`） |
| `Modules/ModSecret.vb` | 上游开源版删空的敏感模块。现已补回正版登录公共 ClientId、官方识别码算法、`RegFolder="PCL"`、CDN 签名、请求头与 CurseForge Key 读取。**公开源码绝不内嵌 CurseForge API Key** |
| `FormMain.xaml.vb` | 移除了开源版「该版本无法使用正版登录 / CurseForge」弹窗；其余启动流程未改 |
| `Pages/PageOther/PageOtherTest.xaml(.vb)` | 百宝箱：今日人品、内存优化、清理垃圾、自定义下载、回声洞；保留 Jrrp/MemoryOptimize/RubbishClear/StartCustomDownload/GetRandomHint 等外部调用入口 |
| `Pages/PageOther/PageOtherAbout.xaml` | 关于页：作者署名、赞助链接、致谢（EasyTier 换成中性 `frp` 表述） |
| `保姆级教程.md` | 面向用户/朋友的中文图文操作教程（建隧道、配置、开房、加入、排错） |

---

## 3. 关键实现约定

### 3.1 状态机（`PageLinkMain.xaml.vb`）

```vb
Enum LinkStates: Waiting | Loading | Ready | Failed | Finished
```

- `Waiting`：创建/加入两张卡（页面还显示上次邀请码提示）。
- `Loading`：房主开房进度；`LinkLoader` 等 frpc 真正 `start proxy success`，12 秒超时。
- `Ready`：**加入方**专用。邀请码 CRC 与版本/mod 校验通过、地址已得出、本机已选实例，但尚未启动游戏。显示地址、双方指纹、差异红字、隧道灯与三按钮；自动模式在 500ms 后调用统一启动入口。
- `Failed`：失败页。加载器/通道失败走原逻辑；启动游戏失败走 `LaunchFailReason` 分支，显示真实原因并让页面加载器切出加载态。
- `Finished`：**房主**房间已开启（公网地址 + 邀请码 + 复制/关闭），行为与旧版一致。

`UpdatePanelVisibility()`（PageEnter）控制 `PanSelect / PanFinish / PanReady`，在 Ready 时续上隧道探测；`TryExit` 的 Ready 分支不弹确认框，只停探测，回来恢复。

### 3.2 加入流程（`JoinInternal`）

1. `LinkInvite.TryParse` 校验格式与 CRC；失败红字提示。
2. 必须先在 PCL 主页选中 MC 实例（`McInstanceSelected`）；否则提示先选版本。
3. `ComputeMcToken(McInstanceSelected)` / `ComputeModHash(McInstanceSelected)` 与邀请码比较。
4. 不一致（`DescribeMismatch` 列出人类可读版本名、mod 指纹差异）：
   - `LinkAutoLaunch=True`：弹「版本不一致：继续 / 取消」；取消直接返回不进入下一步。
   - `LinkAutoLaunch=False`：不打断，把差异写入 `PendingMismatch`，在 Ready 页以红字常显。
5. 写入 `PendingInvite/Endpoint/Instance/Peer*/My*/Mismatch` → `ChangeState(LinkStates.Ready)`。

`FixCode` 只对 CRC 段做 `O→0 / I→1`，不要对整串做大写或 `O→0`（会改坏 host）。

### 3.3 Ready 页面（XAML：`PanReady`）

外层 `Grid` 撑满 → `local:MyScrollViewer VerticalScrollBarVisibility="Auto"` → 居中 `Grid`（MinWidth 520 / MaxWidth 640 / Margin 0,16），三张 `local:MyCard`：

1. **服务器地址**：`LabReadyIp`（FontSize 25）+ `BtnReadyCopyIp`（主蓝「复制地址」）。
2. **版本与隧道**：`LabReadyPeerVersion/Mod`、`LabReadyMyVersion/Mod`、`LabReadyWarn`（红字）、`ImgReadyLamp` + `LabReadyTunnel`。
3. **准备进服**：`BtnReadyLaunch`（「启动并进服」）、`BtnReadyCopy`（「只复制地址」）、`BtnReadyBack`（「返回」）。

`BtnReadyCopy` 与 `BtnReadyCopyIp` 都只复制地址不启动游戏；`BtnReadyBack` 回到 Waiting。

### 3.4 自动/手动开关（`Settings.vb` + `PageSetupLink.xaml`）

- `New Setting("LinkAutoLaunch", True, Source:=Sources.Registry)`，默认 `True`（等于旧行为）。
- 设置页「进服方式」卡片 `MyCheckBox` 文案「输入邀请码后自动启动游戏并进服」，`local:SettingService.Key="LinkAutoLaunch"` 绑定。
- `SwitchToReady` 末尾：`Settings.Get(Of Boolean)("LinkAutoLaunch")` 为真时 `Task.Run` 延迟 500ms 后回到 UI 调 `LaunchFromReady(IsAuto:=True)`（用 `ProbeVersion` 判断期间是否已离开 Ready）。自动与手动按钮共用唯一启动路径。
- 设置存储在 `HKCU\Software\PCL`（与官方正式版同一套键；只有 Debug 构建/调试模式才走 `PCLDebug`）。正常双击启动写入当前用户注册表即可持久化。

### 3.5 两道保险（`LaunchFromReady`）

- **保险一 `HasRunningGame()`**：`McLaunchLoader.State = Loading` 或任意 `java/javaw` 进程有主窗口 → `MyMsgBox("检测到游戏已启动，改为手动加入？", …)`；选「手动加入」→ 提示并留 Ready，不调 `McLaunchStart`；选「继续启动」则继续。
- **保险二**：
  - `Try McLaunchStart(New McLaunchOptions With {.ServerIp = Endpoint, .Instance = Instance}) Catch` → 异常写 `LaunchFailReason = "启动游戏失败（实例）：…"` → `Failed`；返回 `False` 同理。
  - `WatchLaunchResult`：返回 True 后轮询 `McLaunchLoader.State`（500ms，最多 180s）；若 `Failed` → 读 `McLaunchLoader.Error.Message` 写 `LaunchFailReason` 并切 Failed；`Finished` 结束。避免「启动器已接受但后台预检失败」留在 Ready 假装成功。
- `SwitchToFailed` 有 `LaunchFailReason` 时把 `LinkLoader.State = Failed`，标题「启动失败」，描述真实原因并日志 `加入房间失败：…`。

### 3.6 加入方隧道状态灯

加入方不启动 frpc，只每 2 秒 `TcpClient.BeginConnect` 探测 `PendingEndpoint`（2 秒超时）：

- 成功 → 绿 `#2BB24C`「隧道已就绪，可以和房主一起玩了」。
- 第 1 次失败 → 橙 `#F57A00`「隧道断开，正在重试……」。
- 连续 ≥2 次失败 → 红 `#D82929`「隧道不可用：连不上房主的地址……」。
- 初始灰 `正在检测隧道……`。`StopTunnelProbe()` 靠 `ProbeVersion` 自增取消旧循环。
- 语义仅为 TCP 可达，**不是** MC 协议握手，也不代表版本/mod 正确或房主存档仍开放。

### 3.7 房主路径与 frpc 生命周期

1. `Create_MouseLeftButtonUp`：`LinkProcessGuard.Check` → `Config.Validate`（缺项给出引导）→ `MyMsgBoxInput` 问游戏端口（1024~65535）→ 覆盖 `Config.McPort` 并保存 → `ChangeState(Loading)`。
2. `InitLaunch` 单任务「启动 frpc」：`FrpcRunner.Start()` → `Config.Validate()` → `FrpcInstaller.Ensure(Config)`（仅缺文件时下载校验）→ `WriteFrpcConfig()` 生成 `PCL\Link\frpc.toml` → 起进程（`UseShellExecute=False`，重定向 stdout/stderr，UTF-8）→ `ProcessJob.Attach(Core)`。
3. **地址不依赖日志**：`EndpointCache = Config.GetEndpoint()`，但 `RaiseReady()` 只在 `HandleLine` 收到 `start proxy success` 后触发。`RunnerReady` 生成 `InviteCode`；进度循环最多等 12 秒，超时抛错给用户看节点/占用提示。
4. `HandleLine()`：`start proxy success` → `ProxyStarted=True`；`login to server failed` / `start error` / `already exists` / `connect to server error` / `authorization failed` → `RaiseFail`；进程退出 → `RaiseFail`（附最近日志）。每行先 `Replace(Token, GetMaskedToken())` 再写日志。
5. `Stop()`：`Kill()` → 3 秒不退则 `taskkill /PID <pid> /T /F` → `Dispose` → 释放 Job → `ActiveCount -= 1`。
6. 静态 `ActiveCount`：房间占用时「保存并测试」直接拒绝，避免自己抢自己。

生成 `frpc.toml` 顺序：`serverAddr → serverPort → user(可选) → dnsServer(可选) → auth.method="token" → auth.token → log.* → [transport](tcpMux=true,protocol="tcp",tls.enable) → [[proxies]](name,type="tcp",localIP="127.0.0.1",localPort=McPort,remotePort=RemotePort)`。

### 3.8 LINK 邀请码

```
LINK:<MCVER>:<MODH>:<HOST>,<PORT>:<CRC>
```

- `MCVER`：4~6 位大写字母数字，由游戏版本派生；无版本时 `0000`。
- `MODH`：6 位 mod 指纹；无 mod 时 `000000`。
- `HOST,PORT`：房主公网地址（`ServerAddr:RemotePort`）。
- `CRC`：`CRC-16/ARC("{MCVER}:{MODH}:{host小写},{PORT}")` → base36 → 左补 `0` 到 4 位。
- 邀请码不加密，等同房间口令，文档要提醒不要公开传播。
- 解析兼容改名前的旧 `PCL3:` 前缀（CRC 不覆盖前缀，旧码校验不受影响）；生成一律 `LINK:`。

### 3.9 配置（`PCL\Link\Link.ini`，相对 exe 目录）

| 键 | 含义 | 缺省 |
|---|---|---|
| `ExePath` | `frpc.exe` 路径（相对或绝对） | `PCL\Link\frpc.exe` |
| `FrpcUrl` | 自动下载 zip 地址（可信镜像时用） | 空 = 官方 GitHub `frp 0.61.1 windows_amd64` |
| `ServerAddr` | 节点域名（不含端口/冒号） | 空（必填） |
| `ServerPort` | 节点端口（ChmlFrp 常见 7000/7200） | 7000（`<=0` 回落） |
| `RemotePort` | 面板给该隧道的公网端口 | 0（必填） |
| `Token` | `auth.token` | 空（必填） |
| `User` | `user`，ChmlFrp 等必须按面板填 | 空（可缺省） |
| `ProxyName` | `proxies.name` | `mclink` |
| `DnsServer` | 自定义 DNS | 空（不写该行） |
| `Tls` | `transport.tls.enable` | `false` |
| `McPort` | 本机游戏端口 | 25565（开房弹窗会覆盖） |

界面只写 `ServerAddr / RemotePort / Token / McPort`；`LinkConfig.Load()` 读取其余字段并在 `Save()` 时保留，所以手写的 `ServerPort/User/ProxyName/Tls` 不会被保存冲掉。修改 `Link.ini` 后应重启 PCL 让其重新加载（页面首次加载才 Reload）。

**密钥处理**：`Link.ini` 与 `frpc.toml` 含密钥，不入库不发包；日志绝不输出 token/user 原文（`GetMaskedToken` 前 4 后 2，新日志先替换再写）。

### 3.10 frpc 自动安装（`FrpcInstaller.vb`）

`Ensure()` 只在目标文件不存在时工作：

1. 下载 `FrpcUrl`（缺省官方 zip URL）。
2. 从 zip 中按文件名取 `frpc.exe`（发行包多一层目录也能处理）。
3. 校验 SHA-256 与 `ExpectedSha256`（`d9a8cf8b…57159d`）一致，不一致丢弃并抛可读异常。
4. 落盘 `PCL\Link\frpc.exe`；失败清理临时文件与 zip。已存在的 `frpc.exe` 不覆盖、不校验（允许用户用别的标准 frp 版本）。

升级 frp 必须同时改 `ExpectedVersion`、`ExpectedSha256`、`DefaultUrl` 三处。

### 3.11 `ModSecret.vb` 与密钥策略（公开仓库重点）

- `VersionBranchMain = "OpenSource"`（如实标记为本改造分支）；`RegFolder = "PCL"`（与官方共用登录/设置缓存）。
- `OAuthClientId`：公开的 Microsoft Device Code 公共客户端标识，可被 `PCL_MS_CLIENT_ID` 覆盖；**这不是 Secret**。没有自己的 Azure 应用也能走正版登录。
- `CurseForgeAPIKey`：**只从 `PCL_CURSEFORGE_API_KEY` 读取，默认空**。任何官方/他人的 API Key、Base64、内嵌常量都不进公开仓库、CI、Release。需要用 CurseForge 的普通用户自行申请并通过环境变量提供；私发构建若带 Key 绝不能当公开 Release 上传。
- `ClsBaseUrl = ""`：不向官方腾讯云上报匿名遥测。
- `GetIdentify()`：`HKLM\SYSTEM\HardwareConfig\LastConfig` + `Settings.Get("Identify")` 种子（不足 3 字符时用 `GetTimeMs()` 与物理内存生成并写入），`GetStableHashCode().ToString("X").EnsureLength("7"c,16)` 后按 `4,12,0,8` 取四段拼成 `XXXX-XXXX-XXXX-XXXX`。算法与官方 2.14 一致，DES 设置加密密钥＝`"PCL" & Identify` 派生，故缓存与正式版互通。**不要改动此算法或 RegFolder，否则用户会掉登录。**
- `SecretCdnSign`：仅对 `{CDN}` 结尾 URL 工作。取 `://` 后的 `/path`（含前导 `/`），`nonce=RandomInteger(0,2147483645).ToString("x")` 左补 0 到 8 位，`timestamp=GetUnixTimestampUtc()`，`MD5("{path}-{timestamp}-{nonce}-0-PCL2Server")` 小写 hex，追加 `?sign=timestamp-nonce-0-hash`（已有 `?` 用 `&`）。改动需对比官方行为并实测带签名 200/不带签名 403。
- `SecretHeadersSign`：设置 PCL2 UA、`Referer: http://{VersionCode}.pcl2.server/`、对 `api.curseforge.com` / `forgecdn.net` 追加 `x-api-key`（Key 为空则不加）。
- **更新相关（`UpdateCheckByButton/UpdateStart/UpdateRestart/UpdateReplace`）有意保持停用**：官方更新包会覆盖本 exe 导致 frpc 改造丢失；按钮提示改造版停用自更新。
- `ServerSub/ServerConfig`、`DownloadLatestPCL`、土豆码/赞助等级、主题高级刷新等未恢复：不影响联机核心；其中公告动作包含 `setup`/`update`/`slientupdate` 远程操作，公开改造版不应照搬。

---

## 4. 已知坑与设计取舍

| 症状 | 原因 | 处理 |
|---|---|---|
| frpc 一闪就退，只打印 banner | 第三方封装客户端拒绝被外部进程拉起 | 只用 frp 官方标准 frpc |
| 配置看着对但 `forcibly closed by the remote host` | 生成的 toml 缺 `[transport]` 段 | 显式输出 `tcpMux / protocol / tls.enable` |
| ChmlFrp 报「错误的用户token，此用户不存在」 | `Token` 与 `User` 混填/漏填，或隧道未启用 | 文档明确两者是不同字段，均从面板逐字抄；`ServerPort` 按节点填 |
| 邀请码永远校验失败 | 旧 `FixCode` 对整串大写/`O→0` 改坏 host | 只修 CRC 段 |
| `start error: proxy [...] already exists` | 同隧道已有 frpc 在线 | `LinkProcessGuard` 拦；退出其他客户端；`Stop()` 用 `taskkill /T /F` 兜底 |
| 强杀 PCL 后 frpc 还在 | 子进程没被回收 | `ProcessJob` KILL_ON_JOB_CLOSE |
| 「保存并测试」假成功 | 旧逻辑地址算出即 RaiseReady | 改等 `start proxy success`，12 秒超时 |
| 关掉启动器正版登录就掉 | 旧开源版空 ClientId + `PCLDebug` 隔离 + 写死识别码与官方加密密钥不同 | 见 3.11；升级后重新登录一次 |
| 下载官方 CDN 返回 403 | `SecretCdnSign` 退化成去标记不签名 | 见 3.11；签名/时间戳/路径前导斜杠必须与官方一致 |
| 自动进服后加载器异步失败页面却停 Ready | `McLaunchStart` 只挂任务，Java/实例/玩家名错误后发生 | `WatchLaunchResult` 轮询并切 Failed 显示原因 |
| 游戏已开着自动进服又起一个 | 旧逻辑未检查已有 java/javaw | `HasRunningGame` 先弹框让选手动/继续 |
| 设置开关重启就丢 | 受限令牌/无写权限时写 `HKCU\Software\PCL` 失败 | 日志 `写入注册表失败（LinkAutoLaunch…）`；正常双击用户应有权限；勿用受限沙箱结果判断桌面行为 |

---

## 5. 测试与验收要点

- 构建：Release `EXIT=0`，仅 2 条上游 `MSB3884`。
- 设置页开关、Ready 渲染/滚动/复制、自动/手动路径、两保险、灯状态用隔离测试目录 + UIA 验证；结果记录见发布准备目录。
- 账号修复静态/外部验证：反编译最终 exe 看 `RegFolder/GetIdentify/SecretCdnSign`；本机识别码与正式版日志一致；微软 Device Code 端点返回 200；带签名官方 CDN URL 200、不带 403；CurseForge（带环境变量 Key）200。
- 隔离互斥量启动测试注意：测试进程若用受限令牌，注册表写入失败属环境权限；不要据此判定源码 bug；测完只结束自己启动的测试 PID，别杀正在使用的用户 PCL；临时改的互斥量/文件名必须还原并重新出最终哈希。
- **未验**：真实 MC 客户端自动进服全链路、真实微软账号跨重启回归、坏 URL/断网/哈希不符的安装器路径、真实整合包 mod 指纹、多人/长时/非 ChmlFrp 节点。文档与 Release Notes 必须如实标注 experimental。

---

## 6. 发版流程（公开 Release 红线）

命名：`PCL-frpc-link-<上游版本>-frpc-link.<序号>-experimental.zip`（当前 `.2`）。Release 标题/正文必须标 experimental 并写清未验项。

```powershell
# 1. 干净重建（还原子模块后 Rebuild）
MSBuild.exe "Plain Craft Launcher 2.sln" /t:Rebuild /p:Configuration=Release /v:m /nologo

# 2. 打包：仅 exe + 文档 + 截图 + 空模板（见 .github/workflows/build.yml 的 Package 步）
#    公开包不得含：Link.ini(真实)、frpc.exe、frpc.toml、日志、任何 API Key/Token、含内嵌 Key 的私发 exe

# 3. 校验
Get-FileHash <zip> -Algorithm SHA256
# 4. 重新生成补丁需 git diff --output=（PowerShell > 默认 UTF-16 会坏补丁）；勿把私密目录加进暂存区
```

公开仓库检查清单：

- [ ] `git status` 只包含源码/文档/模板；无 `PCL/`、`bin/`、`obj/`、`*.log`、真实 `Link.ini`、`frpc.exe`
- [ ] `ModSecret.vb` 无内嵌 CurseForge Key/Base64/硬编码 token/真实节点；`ClsBaseUrl` 为空
- [ ] 全仓与改动 diff 扫描：本机用户名/路径、真实节点/token、旧教程私有路径、官方 Key 片段全部 0 命中
- [ ] `.github/workflows/build.yml` 不引用 `secrets.`，只做构建与打包
- [ ] README / CHANGELOG / DEVELOPMENT / 保姆级教程 内容与行为一致（自动下载 frpc、Ready、修复范围、未恢复项、env-only CF Key）
- [ ] 公开 zip 内每个文件哈希与校验表一致；发布的 exe 由**公开源码**重建（不含私发 Key）
- [ ] 含内嵌官方 API Key 的旧私发 `账号修复版.zip`、反编译研究目录、旧带真实 token 的压缩包/教程绝不进入公开 Release 或仓库
- [ ] 没有明确要求不 `git commit` / `push`；发版前按人工流程提交

## 7. 提交约定

- 只改必要模块；联机改动与账号修复分开列在 CHANGELOG。
- 提交前自查无调试输出、无写死本机路径、无 TODO/FIXME、无真实 token；文档中的节点/IP/端口/密钥全部占位符。
- `.gitignore` 保留上游模板，仅追加本项目运行期与打包产物规则；不要忽略官方 `patches/` 目录。
