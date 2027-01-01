# PCL-frpc-link

> **非官方二次创作**：本项目是第三方基于 [Plain Craft Launcher 2](https://github.com/Meloong-Git/PCL)（**PCL**，原作者 [龙腾猫跃](https://meloong.com/afd/a/LTCat)）**2.14.0.0** 版源码独立修改的产物，与官方无任何关联，也不代表官方。
> 本项目沿用 [LICENCE](LICENCE) 中的《PCL 存储库合理使用指南》作为分发与使用指引，原仓库的署名、赞助链接与正版购买劝导逻辑均保留。
> **实验性（experimental）**：联机只验证了基础的单房主 frpc 链路，真实整合包 / 多加入方 / 长时挂机等边界仍缺真机验证，**很可能还有没被发现的 bug**。详见「测试范围」。

把 PCL 的联机面板从「官方节点 + 专用客户端」换成 **标准 frpc + 面板预建隧道 + 固定远程端口**：
房主一键开房拿到邀请码，朋友粘进 PCL 校验后直接进服，不用装 ZeroTier、不用配虚拟网卡。

**第一次用请直接看图文步骤 → [联机功能保姆级教程](保姆级教程.md)**（房主建隧道、填 `Link.ini`、开房、加入方 Ready 页、报错对照都在里面）。

![设置 → 联机：填节点、远程端口、访问密钥、游戏端口](docs/img/screenshot-setup.png)
![加入方：邀请码校验通过，隧道已就绪](docs/img/screenshot-ready.png)
![房主：房间已开启，公网地址与邀请码自动复制](docs/img/screenshot-room.png)

> 截图里的节点地址、端口与邀请码已用灰条遮掉，实际显示的是你自己的。

---

## 这是什么

| | 官方 PCL 联机 | 本项目 |
|---|---|---|
| 穿透后端 | 官方节点（EasyTier） | 用户自己的 frp 隧道（ChmlFrp / OpenFrp / 自建 frps 等标准 frps 都行） |
| 房主准备 | 无需配置 | 在穿透面板建一条 TCP 隧道，把面板参数填进 PCL |
| 加入方 | 粘邀请码 | 粘邀请码；不用注册 frp、不用 `frpc.exe`、不用配置 |
| 邀请码 | 官方格式 | `LINK:<版本>:<mod指纹>:<地址>,<端口>:<CRC>`，带版本与 mod 一致性校验 |

主要改动在联机模块（`Modules/ModLink/`、`Pages/PageLink/`、`Pages/PageSetup/PageSetupLink.*`）。

此外，开源版被替换成空壳的 `Modules/ModSecret.vb` 已按官方 2.14.0.0 行为补回**日常必需**的部分（详见下方「开源版功能修复」）；
其余页面仍沿用上游 2.14.0.0 开源代码。

### 开源版功能修复（2026-12-18，frpc-link.2）

上游开源版为了不带加解密信息，把 `ModSecret.vb` 的多数实现删成了占位。本项目补回了会影响日常使用的部分：

- **正版微软登录**：内嵌官方公开的 OAuth 公共客户端标识（Device Code 公共客户端，不是密钥），也支持用环境变量 `PCL_MS_CLIENT_ID` 覆盖。
- **登录持久化**：注册表目录改回与官方相同的 `HKCU\Software\PCL`；`GetIdentify()` 按官方算法（主板标识 + 稳定种子）生成同一个 20 位识别码，因此 RefreshToken 等加密设置可被正确加解密，并与同一 Windows 用户下的官方 PCL 共用登录缓存。旧开源实验包用 `PCLDebug` 与写死识别码，升级后需重新登录一次。
- **官方 CDN 下载签名**：`SecretCdnSign` 按官方算法给以 `{CDN}` 结尾的地址追加 `sign` 参数；UA / Referer 对齐正式版，恢复官方下载源的签名访问。
- **CurseForge 调用**：恢复 `x-api-key` 注入逻辑；**公开源码不内嵌任何 CurseForge API Key**，需要时自己申请后设置环境变量 `PCL_CURSEFORGE_API_KEY`（见下）。
- 去掉「此版本无法使用正版登录 / CurseForge」的开源版提示弹窗。

**百宝箱（2026-12-18 同日补全）：** 恢复今日人品、内存优化、清理垃圾、自定义下载、回声洞五个面板及 `{hint}`/`{cave}` 等事件调用；自定义下载支持默认下载夹、指定目录/完整路径，写临时文件成功后落盘，失败不留下半截文件。

**仍与正式版不同的部分（实话实说）：**

- **官方自更新 / 更新按钮**：故意停用。官方自更新会下载官方 exe 覆盖当前文件，把 frpc 联机改造整个冲掉；点更新按钮只会提示当前为改造版。
- **远程公告弹窗 / 匿名遥测**：保持关闭（遥测地址为空；公告动作带远程设置修改与静默更新指令，不适合改造版照搬）。
- 主题相关仍是上游开源实现。

---

## 安装

### 方式 A：直接用 Release 的 exe（推荐）

1. 到本项目 Releases 下载最新的 `PCL-frpc-link-2.14.0.0-frpc-link.2-experimental.zip`，解压到**一个独立且有写入权限的文件夹**（例如 `D:\PCL-frpc-link`）。不要只把 exe 拖到桌面，旁边的 `PCL\Link\` 要跟着走。
2. 双击 `Plain Craft Launcher 2.exe`。首次运行会在 exe 同级生成 `PCL\` 等目录。
3. 首次「保存并测试」或「创建房间」时，若 `PCL\Link\frpc.exe` 不存在，程序会**自动下载 frp 0.61.1 官方 windows_amd64 发行包**、取出 `frpc.exe` 并校验 SHA-256，通过后才落盘；无需手工安装 frpc。
4. 加入方同样解压即用，不需要 frpc 和穿透配置。

> 不放心自动下载或访问 GitHub 失败：手动下载 [frp Releases](https://github.com/fatedier/frp/releases) 的 `frp_0.61.1_windows_amd64.zip`（或面板提供的同版本标准 frpc），只把 `frpc.exe` 放到 `PCL\Link\frpc.exe`。程序检测到文件已存在就不会再下载。
> 想换下载源：在 `PCL\Link\Link.ini` 的 `[Frpc]` 段写 `FrpcUrl = 你的 frp_0.61.1_windows_amd64.zip 地址`（仅信任可信镜像；内置校验只接受预期的 SHA-256）。

### 方式 B：自己编译

需要 **Visual Studio Build Tools**（含 VB.NET / WPF 组件）、.NET Framework 4.8 目标包，以及 .NET SDK 用来还原子模块工程。

```powershell
git clone --recursive https://github.com/taizaihu/PCL-frpc-link.git
cd PCL-frpc-link
git submodule update --init --recursive
dotnet restore MeloongCore\Shared\MeloongCore.csproj
dotnet restore MeloongCore\Wpf\MeloongCore.Wpf.csproj
dotnet restore PCLCS\PCLCS.csproj
MSBuild.exe "Plain Craft Launcher 2.sln" /p:Configuration=Release /v:m /nologo
# 产物：Plain Craft Launcher 2\bin\Plain Craft Launcher 2.exe
```

`MeloongCore` 是子模块，克隆时务必带 `--recursive`。更多构建约定见 [DEVELOPMENT.md](DEVELOPMENT.md)。

### 基底版本 2.14.0.0 从哪来

本项目基于上游标签 **2.14.0.0**（`git tag 2.14.0.0`，commit `ade6e04`）：<https://github.com/Meloong-Git/PCL/tree/2.14.0.0>。

---

## 房主：三步开房

### 第-1步（懒狗操作）:打开联机页 点击右上角登录你的chmlfrp账户 没有 就创建一个 创建完成之后会指引你创建隧道 随后登陆进启动器之后 往下翻 找到联机选项 游戏会自动填入你的第一个开启的隧道 即可愉快联机 往后的所有步骤只是非必要情况下 的 教程

### 第 0 步（只做一次）：准备穿透隧道并填配置

1. 注册一个内网穿透面板（如 [ChmlFrp](https://www.chmlfrp.net/)，免费档就够朋友玩；OpenFrp / 自建 frps 也可，具体配额以面板为准）。
2. 在面板新建一条 **TCP 隧道**：本地地址 `127.0.0.1`，本地端口先填 `25565`。记下面板给的 `serverAddr`、`serverPort`、`remotePort`、`auth.token`，以及多数服务商要的 `user`。
3. 打开 PCL → **设置 → 联机**，先填界面上的四项：节点地址、远程端口、访问密钥、游戏端口（默认 25565），点一次 **保存并测试** 让它生成 `PCL\Link\Link.ini`。
4. 关闭 PCL，用记事本打开 `PCL\Link\Link.ini`，把界面没有的字段按面板补齐：`ServerPort`、`User`、`ProxyName`、`Tls`（可选 `DnsServer`、`FrpcUrl`）。完整字段表和示例见 [保姆级教程 §4](保姆级教程.md)。
5. 重开 PCL 再点 **保存并测试**，出现绿字 `测试成功，公网地址：…` 才算配好。

> 界面四个框只覆盖 `ServerAddr / RemotePort / Token / McPort`，不会冲掉你在 `Link.ini` 里手写的 `ServerPort / User / ProxyName / Tls`。
> 没有注册面板和隧道，开房时会卡在配置校验——这是本方案唯一的门槛。

### 每次开房

1. 启动 Minecraft → 进入单人存档 → `ESC` → **对局域网开放**，记住聊天栏显示的本机端口（例如 `25565` 或 `5xxxx`，**每次都可能变**）。
2. 回到 PCL（不要关游戏）→ 顶部 **联机** → **创建房间** → 输入刚才游戏里显示的端口 → 确定。
3. 等 1~2 秒，frpc 真正输出 `start proxy success` 后出现 **房间已开启** 和 **邀请码**（已自动复制到剪贴板）。把完整邀请码发给朋友。

关房：在房间页点 **关闭房间** → 确定；frpc 会一并被结束。退出 PCL 时 Job Object 也会兜底收走 frpc。

## 加入方：两步进服

1. 用同一版改造 PCL，登录自己的账号，**先选中与房主版本、加载器、Mod 列表一致的 Minecraft 实例**。
2. 顶部 **联机 → 加入房间**，粘贴房主发来的完整邀请码 → 确定。

程序校验格式/CRC、版本与 mod 指纹后进入 **已就绪（Ready）** 页：显示服务器地址、双方版本与 mod 指纹、差异红字、隧道状态灯，以及「启动并进服 / 只复制地址 / 返回」按钮。

- 设置 → 联机 → **进服方式**：勾选「输入邀请码后自动启动游戏并进服」（默认开）时，Ready 页短暂显示后约 500ms 自动走启动路径；取消勾选则停在 Ready 页，由你手动点。
- **只复制地址**：只把 `公网地址:远程端口` 放进剪贴板，不启动游戏；可在已打开的 MC 里「多人游戏 → 直接连接」手动进服。
- **两道保护**：检测到游戏已在运行会先问「手动加入 / 继续启动」；PCL 启动加载器异步失败（如 Java 不匹配、实例没装好、玩家名为空）会切到「启动失败」页显示真实原因，不在 Ready 假装成功。
- **隧道状态灯**：加入方不启动 frpc，只是每 2 秒 TCP 探测房主公网地址；绿=可连、橙=刚失败重试中、红=连续两次失败。绿灯只说明端口可达，不保证游戏版本/世界状态没问题。

完整步骤与报错排查见 [保姆级教程](保姆级教程.md)。

---

## 常见问题

### 连不上，怎么查？

1. 看房主房间页是否仍显示 **房间已开启**、房主的游戏是否还对局域网开放、房主 PCL 是否还开着。
2. 看 `PCL\Log*.txt`（`PCL` 文件夹与 exe 同级）里 frpc 的原始输出：`start proxy success` 才是真通；`login to server failed` / `authorization failed` 查 Token 与 User；`connect to server error` / `forcibly closed` 查 ServerPort、Tls 与网络；`already exists` 说明其他 frpc 占了同一条隧道。
3. 核对邀请码是否完整、双方版本 / 加载器 / mod 是否一致。
4. 详细对照表（按红字查原因）见 [保姆级教程 §9](保姆级教程.md)。

### 端口为什么会变？

- **节点端口 `ServerPort`**：frpc 连接 frps 的端口，按面板填，常见 7000/7200。
- **远程端口 `RemotePort`**：面板分给你的公网端口，不删隧道就不变。
- **游戏端口 `McPort`**：本机「对局域网开放」的端口，每次开房都可能不同；开房弹窗必须填游戏实际显示的值，它会覆盖 `Link.ini` 的 `McPort`。

### 关掉启动器再打开，正版登录掉了？

旧开源实验包会出现这个问题：ClientId 默认为空、缓存写在隔离的 `PCLDebug`、识别码写死导致加密密钥与正式版不一致。`frpc-link.2` 已修复为与正式版相同的 `PCL` 注册表与识别码算法。升级后第一次重新登录，之后关闭重开会保持；如果旧的 `PCLDebug` 里有缓存不会自动迁移。仍未用真实微软账号做逐机回归，欢迎反馈结果。

### 正版登录与 CurseForge 的密钥怎么配？

- **正版登录**：公开源码内置官方公开的 Device Code 公共客户端标识，直接点登录即可；有自己的 Azure 应用可设 `PCL_MS_CLIENT_ID` 覆盖。
- **CurseForge**：公开仓库和公开 CI 产物**不内嵌 API Key**。去 CurseForge 申请后通过环境变量提供（当前会话有效；长期用 `setx` 或系统环境变量）：

```powershell
$env:PCL_MS_CLIENT_ID         = "可选：你自己的微软公共客户端 ID"
$env:PCL_CURSEFORGE_API_KEY   = "你自己申请的 CurseForge API Key"
.\Plain Craft Launcher 2.exe
```

不配 CurseForge Key 时仅影响 CurseForge 相关搜索/下载，Mojang、Modrinth 等其它源不受影响。**不要把任何 API Key、Token 提交进仓库或贴进 Issue。**

### 为什么没有百宝箱、更新通知和主题？

- **检查更新 / 官方自更新**：本改造版**有意停用**——官方更新包会把本 exe 覆盖成不含 frpc 联机的版本。按钮会提示这是改造版。
- **百宝箱**：已补全五个面板（今日人品、内存优化、清理垃圾、自定义下载、回声洞）；独立实现，与官方版界面细节可能略有差异。
- **远程公告弹窗 / 匿名遥测**：保持关闭，遥测地址为空。
- 主题相关仍是上游开源实现，不属于联机必需。

### 其它已知限制

- 免费面板的带宽、隧道数、流量、节点可用性由服务商决定，节点/端口配置可能变化。
- 同一条隧道同一时间只允许一个 frpc 在线；面板自带客户端与 PCL 互斥。
- 邀请码不加密：拿到码的人都能进入；别公开贴，也别外传 `Link.ini`。
- 超大整合包计算 mod 指纹时可能有几百毫秒卡顿。

---

## 测试范围（请先读）

**联机部分只验证了基础单房主链路，不是成熟软件。**

已实测：

- 「保存并测试」等待真正的 `start proxy success`，配置错时红字报错
- 创建房间 → 生成邀请码 → 关房后 frpc 被回收
- 邀请码 CRC、版本 / mod 指纹校验
- 外来 frpc / 面板客户端占用同一隧道时被拦下
- 强杀 PCL 后 frpc 由 Job Object 带走
- 公网端口用真实 MC 协议探针取回 `StatusResponse`
- Ready 页显示、页内滚动、开关关闭时停在 Ready、「只复制地址」不启动游戏
- 已有游戏进程时弹手动加入确认；启动加载器异步失败切到 Failed 显示原因
- 杀隧道监听后状态灯绿→橙→红且 PCL 不崩
- 账号修复：本机编译产物识别码与正式版一致；微软 Device Code 端点接受内置公共 ClientId；官方带签名 CDN URL 返回 200（不带签名 403）；CurseForge API 用环境变量 Key 返回 200（公开源码默认不带 Key）

**仍缺真机验证 / 可能藏 bug：**

- 有真实 MC 客户端的机器上完整走通「粘码 → 自动启动 → `--quickPlayMultiplayer` 真正进入房主世界」（开发机无真实客户端，只验证到启动加载器与假实例预检）
- 真实微软账号在朋友机器上关闭重开后的登录回归（本机无账号凭据）
- 真实整合包 / 带 mod 环境（mod 指纹只在空 `versions` 上验过）
- 3 人以上同时加入、长时间挂机、关房重开、断线重连
- ChmlFrp 以外的节点（OpenFrp、自建 frps、要求 `Tls = true`）
- IPv6、防火墙/杀软拦截、睡眠唤醒后的隧道存活
- `FrpcInstaller` 的坏 URL / 断网 / 哈希不符路径只做过代码保证，需真实环境回归

遇到异常请带版本号、复现步骤和脱敏后的 `PCL\Log*.txt` 片段反馈。

---

## 开发中

好友系统正在开发中（好友列表、聊天、语音），目前尚未完成测试，暂不包含在本开源版中。随缘更新，敬请期待。

## 反馈

- **代码 bug / 构建失败** → Issues（带版本、复现步骤、脱敏日志）。
- **环境问题 / 求配置 / 「我连不上」** → Discussions；上游 PCL 的问题请提到[上游仓库](https://github.com/Meloong-Git/PCL/issues)。
- 发日志前删掉节点地址、隧道名、账号信息与任何密钥。

---

## 许可与署名

- 仓库根目录的 [LICENCE](LICENCE) 为 PCL 官方《PCL 分发有限许可 / 存储库合理使用指南》原文，未修改。
- 本项目属于重度使用，依据该指南：明确声明为第三方二次创作；名称以 `PCL-frpc-link` 标注；关于页首位保留龙腾猫跃署名与赞助链接，并公开源码；保留与 `McLaunchPrecheck` 一致的正版购买劝导；主色保持蓝色、无赞助解锁类引导。
- PCL 版权归原作者所有；本项目仅对修改部分负责。
- 第三方组件（frp、MeloongCore、NAudio、Newtonsoft.Json 等）版权归各自作者。本项目不随包分发 `frpc.exe`，由程序首次运行从官方发行包下载并校验 SHA-256。
- 公开仓库与公开 CI 产物不内嵌 CurseForge API Key；仅内嵌 OAuth Device Code 公共客户端标识（公共信息、非机密）。
