Imports System.Collections.Generic
Imports System.Collections.ObjectModel
Imports System.Diagnostics
Imports System.Net.Sockets
Imports System.Threading
Imports System.Threading.Tasks

''' <summary>
''' 联机页（路线 A：上游 frpc）。
''' 隧道由用户在面板预先建好，公网地址由配置直接给出，不等日志。
''' </summary>
Public Class PageLinkMain

    Public Sub New()
        InitializeComponent()
        AddHandler MusicPlayer.Service.Changed, AddressOf OnLinkMusicChanged
        AddHandler MusicView.CloseRequested, AddressOf CloseMusicOverlay
        AddHandler BtnOpenMusicLink.Click, AddressOf OpenMusicOverlay
        AddHandler LocalMcdrService.Shared.Changed, AddressOf OnLocalMcdrChanged
        AddHandler McdrView.CloseRequested, AddressOf CloseLocalMcdrOverlay
        AddHandler McdrView.RoomCreateRequested, AddressOf CreateLocalMcdrRoomFromPanel
        AddHandler McdrView.RoomCloseRequested, AddressOf CloseLocalMcdrRoomFromPanel
        AddHandler McdrView.RoomPostcardRequested, AddressOf ShowRoomPostcard
        AddHandler BtnOpenLocalMcdr.Click, AddressOf OpenLocalMcdrOverlay
    End Sub


    Private Sub OnLinkMusicChanged()
        RunInUi(Sub() RefreshLinkMusicEntry())
    End Sub

    Private Sub RefreshLinkMusicEntry()
        If LabLinkMusicStatus Is Nothing Then Return
        Dim Text As String = If(MusicPlayer.Service.Provider.IsLoggedIn, "酷狗音乐 · " & MusicPlayer.Service.Provider.AccountName, "酷狗音乐 · 未登录")
        Dim Current As MusicTrack = MusicPlayer.Service.CurrentTrack
        If MusicPlayer.Service.Status = MusicPlayerStatus.Playing AndAlso Current IsNot Nothing Then Text &= " · 正在播放 " & Current.Title
        LabLinkMusicStatus.Text = Text
    End Sub

    Private Sub OpenMusicOverlay(sender As Object, e As MouseButtonEventArgs)
        MusicHost.Visibility = Visibility.Visible
        RefreshLinkMusicEntry()
        MusicView.ActivateView()
    End Sub

    Private Sub CloseMusicOverlay()
        MusicView.DeactivateView()
        MusicHost.Visibility = Visibility.Collapsed
        RefreshLinkMusicEntry()
    End Sub

    Private Sub RefreshLinkMusicOnEnter() Handles Me.PageEnter
        RefreshLinkMusicEntry()
        RefreshLocalMcdrEntry()
        RefreshLocalMcdrRoomUi()
        JoinPendingInvite()
    End Sub

    '=====================================================================
    ' 本地 MCDR 面板：显示与房间状态只做投影，隧道始终由本页原后端持有
    '=====================================================================

    Private Const LocalMcdrHideKey As String = "UiHiddenFunctionLocalMcdr"
    Private _LocalMcdrHostOwned As Boolean = False
    Private _LocalMcdrMcToken As String = ""
    Private _LocalMcdrModHash As String = ""
    Private RoomGameVersion As String = ""

    ''' <summary>供原生隐藏设置和 F12 临时显示调用。</summary>
    Public Shared Sub RefreshLocalMcdrEntryVisibility()
        If FrmLinkMain IsNot Nothing Then FrmLinkMain.RefreshLocalMcdrEntry()
    End Sub

    Private Sub RefreshLocalMcdrEntry()
        If CardLinkLocalMcdr Is Nothing Then Return
        Dim IsVisible As Boolean = PageSetupUI.HiddenForceShow OrElse Not Settings.Get(Of Boolean)(LocalMcdrHideKey)
        CardLinkLocalMcdr.Visibility = If(IsVisible, Visibility.Visible, Visibility.Collapsed)
        If Not IsVisible Then Return
        Dim Service = LocalMcdrService.Shared
        Dim Snap As LocalMcdrSnapshot = Service.GetSnapshot()
        Dim Item As LocalMcdrInstance = Service.GetSelectedInstance()
        If Snap.ProcessAlive OrElse Snap.State <> LocalMcdrState.Stopped Then
            Dim Text As String = If(String.IsNullOrEmpty(Snap.InstanceName), "本地实例", Snap.InstanceName) & " · " & LocalMcdrService.StateText(Snap.State)
            If Snap.State = LocalMcdrState.Running AndAlso Snap.PlayersObservedAtLocal.HasValue Then Text &= " · " & Snap.Players.Value & " 人在线"
            LabLinkMcdrStatus.Text = Text
        ElseIf Item IsNot Nothing Then
            LabLinkMcdrStatus.Text = Item.Name & " · 已停止 · 端口 " & Item.ServerPort
        Else
            LabLinkMcdrStatus.Text = "尚未发现 MCDR 实例"
        End If
    End Sub

    Private Sub OnLocalMcdrChanged(sender As Object, e As EventArgs)
        RunInUi(
        Sub()
            RefreshLocalMcdrEntry()
            RefreshLocalMcdrRoomUi()
            Dim Snap As LocalMcdrSnapshot = LocalMcdrService.Shared.GetSnapshot()
            If _LocalMcdrHostOwned AndAlso (Snap.State = LocalMcdrState.Stopping OrElse Snap.State = LocalMcdrState.Stopped) Then
                If LinkState = LinkStates.Finished Then
                    TryExit(True, False)
                    McdrView.ShowMessage("本地服务端已停止，由面板创建的联机房间已自动关闭。", False)
                ElseIf LinkState = LinkStates.Loading Then
                    ChangeState(LinkStates.Waiting)
                    McdrView.ShowMessage("本地服务端已停止，正在建立的联机房间已取消。", True)
                End If
            End If
        End Sub)
    End Sub

    Private Sub OpenLocalMcdrOverlay(sender As Object, e As MouseButtonEventArgs)
        CloseMusicOverlay()
        McdrHost.Visibility = Visibility.Visible
        McdrView.ActivateView()
        RefreshLocalMcdrRoomUi()
    End Sub

    Private Sub CloseLocalMcdrOverlay()
        McdrView.DeactivateView()
        McdrHost.Visibility = Visibility.Collapsed
    End Sub

    Private Sub CreateLocalMcdrRoomFromPanel()
        Dim ErrorText As String = CreateLocalMcdrRoom()
        If ErrorText IsNot Nothing Then McdrView.ShowMessage(ErrorText, True) Else McdrView.ShowMessage("正在通过现有隧道映射本地 25565，等待 frpc 真正建立代理…", False)
    End Sub

    Private Sub CloseLocalMcdrRoomFromPanel()
        If LinkState <> LinkStates.Finished Then Return
        TryExit(False, False)
    End Sub

    ''' <summary>面板的创建入口。返回 Nothing 表示已进入原联机加载状态。</summary>
    Public Function CreateLocalMcdrRoom() As String
        If LinkState <> LinkStates.Waiting Then Return "当前联机页已在处理其他房间，请先等待或关闭它。"
        Dim Service = LocalMcdrService.Shared
        Dim Snap As LocalMcdrSnapshot = Service.GetSnapshot()
        If Snap.State <> LocalMcdrState.Running Then Return "请先将本地 MCDR 服务端启动到「运行中」。"
        Dim Item As LocalMcdrInstance = Service.GetSelectedInstance()
        If Item Is Nothing OrElse Not String.Equals(LocalMcdrConfigStore.NormalizePath(Item.RootPath), LocalMcdrConfigStore.NormalizePath(Snap.InstanceRoot), StringComparison.OrdinalIgnoreCase) Then
            Return "运行中的服务端不是当前选中的实例，请切回该实例后再创建房间。"
        End If
        If Item.ServerPort <> 25565 Then Return "所选实例的 server.properties 游戏端口是 " & Item.ServerPort & "，联机面板只映射已核验的本地 25565。"
        If Not Service.IsGamePortReachable(25565) Then Return "本机 127.0.0.1:25565 当前不可连，请检查服务端监听地址和端口。"
        Dim Config As LinkConfig = LinkConfig.Load()
        Dim Conflict As String = LinkProcessGuard.Check(Config.GetExeFullPath())
        If Conflict IsNot Nothing Then Return Conflict
        Dim ConfigError As String = Config.Validate()
        If ConfigError IsNot Nothing Then Return "请先在 设置 → 联机 或 ChmlFrp 自动填入中准备好隧道配置。" & vbCrLf & ConfigError
        _LocalMcdrHostOwned = True
        _LocalMcdrMcToken = LocalMcdrLinkProfile.ComputeMcToken(Item, RoomGameVersion)
        _LocalMcdrModHash = LocalMcdrLinkProfile.ComputeModHash(Item)
        IsServerSide = True
        ServerPort = 25565
        Logger.Info("尝试由本地 MCDR 创建房间，实际游戏端口 25565，服务端指纹 " & _LocalMcdrMcToken & "/" & _LocalMcdrModHash)
        ChangeState(LinkStates.Loading)
        Return Nothing
    End Function

    Private Sub RefreshLocalMcdrRoomUi()
        If McdrView Is Nothing Then Return
        If Not McdrView.Dispatcher.CheckAccess Then
            McdrView.Dispatcher.BeginInvoke(Sub() RefreshLocalMcdrRoomUi())
            Return
        End If
        Dim Room As New LocalMcdrRoomSnapshot()
        Dim Snap As LocalMcdrSnapshot = LocalMcdrService.Shared.GetSnapshot()
        Dim Item As LocalMcdrInstance = LocalMcdrService.Shared.GetSelectedInstance()
        Select Case LinkState
            Case LinkStates.Waiting
                Room.Headline = "尚未创建房间"
                Room.CanCreate = Snap.State = LocalMcdrState.Running AndAlso Item IsNot Nothing AndAlso Item.ServerPort = 25565 AndAlso String.Equals(LocalMcdrConfigStore.NormalizePath(Item.RootPath), LocalMcdrConfigStore.NormalizePath(Snap.InstanceRoot), StringComparison.OrdinalIgnoreCase)
                If Snap.State = LocalMcdrState.Running AndAlso Not Room.CanCreate Then
                    Room.Detail = "当前实例不是运行中的端口 25565 服务端；请切回该实例后再创建房间。"
                ElseIf Snap.State = LocalMcdrState.Running Then
                    Room.Detail = "服务端已就绪。点击创建后，现有 frpc 会映射本地 25565，并用实际服务端版本与 Mod 指纹生成 LINK 邀请码。"
                Else
                    Room.Detail = "服务端进入「运行中」后可创建房间；无需进入单人游戏或点击对局域网开放。"
                End If
            Case LinkStates.Loading
                Room.Headline = "正在创建联机房间…"
                Room.Detail = "正在通过现有 frpc 建立公网隧道，只有代理真正启动成功后才会显示邀请码。"
                Room.IsLoading = True
            Case LinkStates.Finished
                Room.Headline = "房间已开启"
                Room.Detail = "把 LINK 邀请码发给朋友，对方在联机页粘贴并加入即可。关闭房间只关闭隧道，本地服务端会继续运行。"
                Room.InviteCode = If(String.IsNullOrEmpty(InviteCode), "", InviteCode)
                Room.PublicEndpoint = If(PublicEndpoint, "")
                Room.CanClose = True
                Room.OwnedByMcdr = _LocalMcdrHostOwned
            Case LinkStates.Ready
                Room.Headline = "当前正在加入其他房间"
                Room.Detail = "返回联机页完成或退出本次加入后，再由本地 MCDR 创建房间。"
            Case Else
                Room.Headline = "联机房间创建失败"
                Room.Detail = "请返回联机页查看失败原因、检查隧道状态后重试。本地 MCDR 服务端不受影响。"
        End Select
        McdrView.SetRoomSnapshot(Room)
    End Sub

    '===============================
    '  状态机
    '===============================

    Public Enum LinkStates
        Waiting
        Loading
        '加入方：邀请码校验通过、地址可用，但还没启动游戏
        Ready
        Failed
        Finished
    End Enum
    Public Shared LinkState As LinkStates = LinkStates.Waiting

    Private Sub ChangeState(NewState As LinkStates)
        If LinkState = NewState Then Return
        Dim OldState = LinkState
        LinkState = NewState
        Logger.Info($"主状态由 {OldState} 变更为 {NewState}")
        RunInUi(
        Sub()
            Select Case NewState
                Case LinkStates.Waiting
                    SwitchToWaiting(OldState)
                Case LinkStates.Loading
                    SwitchToLoading(OldState)
                Case LinkStates.Ready
                    SwitchToReady(OldState)
                Case LinkStates.Failed
                    SwitchToFailed(OldState)
                Case LinkStates.Finished
                    SwitchToFinished(OldState)
            End Select
            RefreshStatusPills()
            RefreshLocalMcdrRoomUi()
        End Sub)
    End Sub

    Private Sub LoaderInit() Handles Me.Initialized
        PageLoaderInit(Load, PanLoad, PanContent, PanAlways, LinkLoader, AutoRun:=False)
        AddHandler LinkLoader.OnStateChangedUi,
        Sub(Loader As LoaderBase, NewState As LoadState, OldState As LoadState)
            Select Case NewState
                Case LoadState.Finished
                    ChangeState(LinkStates.Finished)
                Case LoadState.Failed
                    ChangeState(LinkStates.Failed)
            End Select
        End Sub
        AddHandler FrmMain.Activated, AddressOf FrmMain_Activated
    End Sub

    Private Sub UpdatePanelVisibility() Handles Me.PageEnter
        FrmLinkMain.PanSelect.Visibility = If(LinkState = LinkStates.Waiting, Visibility.Visible, Visibility.Collapsed)
        FrmLinkMain.PanFinish.Visibility = If(LinkState = LinkStates.Finished, Visibility.Visible, Visibility.Collapsed)
        FrmLinkMain.PanReady.Visibility = If(LinkState = LinkStates.Ready, Visibility.Visible, Visibility.Collapsed)
        '回到联机页时续上「已就绪」页的隧道探测（离开页面时探测已停）
        If LinkState = LinkStates.Ready Then RestartTunnelProbe()
        '右上角隧道状态、ChmlFrp 用户名标签、等待页输入框随页面进入刷新
        RefreshStatusPills()
        RefreshChmlAccount()
        If LinkState = LinkStates.Waiting Then RefreshDraftFields()
        Try
            LinkScroll.ScrollToHome()
        Catch ex As Exception
            Logger.Warn(ex, "联机页复位滚动位置失败")
        End Try
        '页面切换动画期间 WPF 可能把聚焦控件滚进视野，布局完成后再复位一次兜底
        RunInUi(
        Sub()
            Try
                LinkScroll.ScrollToHome()
            Catch ex As Exception
                Logger.Warn(ex, "联机页延迟复位滚动位置失败")
            End Try
        End Sub, True)
    End Sub

    ''' <summary>
    ''' PCL 主窗口加载完成后后台恢复 ChmlFrp 登录态并检测已开启隧道，预先覆盖 Link.ini。
    ''' 启动阶段只复用已保存的登录，不主动打开任何网页。
    ''' </summary>
    Public Sub AutoFillTunnelOnStartup()
        Try
            RefreshChmlAccount()
        Catch ex As Exception
            Logger.Warn("启动时自动检测 ChmlFrp 隧道失败：" & ex.GetType().Name)
        End Try
    End Sub

    ''' <summary>
    ''' 刷新等待页的输入框：游戏端口取本机配置中的默认值。
    ''' </summary>
    Private Sub RefreshDraftFields()
        If TxtCreatePort Is Nothing Then Return
        Try
            Dim Config As LinkConfig = LinkConfig.Load()
            TxtCreatePort.Text = Config.McPort.ToString()
        Catch ex As Exception
            Logger.Warn(ex, "读取联机默认端口失败")
        End Try
    End Sub

    ''' <summary>
    ''' 右上角网络标签取当前 LinkState 与实际隧道探测结果，不伪造 NAT 类型。
    ''' </summary>
    Private Sub RefreshStatusPills()
        If LabNetStatus Is Nothing Then Return
        Dim Config As LinkConfig = Nothing
        Try
            Config = LinkConfig.Load()
        Catch ex As Exception
            Logger.Warn(ex, "读取联机配置状态失败")
        End Try
        Dim NetText As String
        Select Case LinkState
            Case LinkStates.Waiting
                NetText = If(Config IsNot Nothing AndAlso Config.Validate() Is Nothing, "TCP 隧道 · 未启动", "TCP 隧道 · 待配置")
            Case LinkStates.Loading
                NetText = "TCP 隧道 · 连接中"
            Case LinkStates.Finished
                NetText = "TCP 隧道 · 在线"
            Case LinkStates.Failed
                NetText = "TCP 隧道 · 异常"
            Case LinkStates.Ready
                Select Case CurrentTunnelState
                    Case TunnelStates.Ready
                        NetText = "TCP 隧道 · 可达"
                    Case TunnelStates.Disconnected
                        NetText = "TCP 隧道 · 重连中"
                    Case TunnelStates.Failed
                        NetText = "TCP 隧道 · 不可用"
                    Case Else
                        NetText = "TCP 隧道 · 探测中"
                End Select
            Case Else
                NetText = "TCP 隧道 · 未启动"
        End Select
        LabNetStatus.Text = NetText
        Dim NetTip As String = "当前联机通道使用 frpc TCP 隧道。" & vbCrLf &
                               "状态：" & NetText.Replace("TCP 隧道 · ", "")
        If Config IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(Config.ServerAddr) AndAlso Config.RemotePort > 0 Then
            NetTip &= vbCrLf & $"节点：{Config.ServerAddr.Trim()}:{Config.RemotePort}（远程端口，不含密钥）"
        End If
        NetTip &= vbCrLf & "点击刷新本机显示。"
        CardNetStatus.ToolTip = NetTip
    End Sub

    '===============================
    '  ChmlFrp 账号：浏览器 OAuth 设备授权，自动获取并显示用户名
    '===============================

    Private Enum ChmlAccountStates
        Missing
        Loading
        Authorizing
        Loaded
    End Enum
    Private ChmlAccountState As ChmlAccountStates = ChmlAccountStates.Missing
    Private ChmlUserName As String = ""
    Private ChmlOAuthSession As ChmlFrpAccount.OAuthSession = Nothing
    Private ChmlLookupVersion As Integer = 0
    Private ChmlPendingVerificationUrl As String = Nothing
    Private ChmlPendingUserCode As String = Nothing
    Private ChmlDetectVersion As Integer = 0
    Private ChmlTunnelAwaitingCreation As Boolean = False
    Private Const ChmlPanelTunnelListUrl As String = "https://panel.chmlfrp.net/tunnel/list"

    ''' <summary>
    ''' 右上角账号标签与设置卡片只显示登录状态或 ChmlFrp 用户名；令牌永远不进入界面。
    ''' </summary>
    Private Sub ApplyChmlAccountLabel()
        If LabAccountName Is Nothing Then Return
        Select Case ChmlAccountState
            Case ChmlAccountStates.Authorizing
                LabAccountName.Text = "等待授权…"
                Dim AuthTip As String = "已打开 ChmlFrp 官方授权页面，请在浏览器中登录并确认授权。"
                If Not String.IsNullOrEmpty(ChmlPendingUserCode) Then AuthTip &= vbCrLf & "设备码：" & ChmlPendingUserCode
                AuthTip &= vbCrLf & "完成后这里会自动显示用户名；点击标签可以重新打开授权页面。"
                CardAccount.ToolTip = AuthTip
            Case ChmlAccountStates.Loading
                LabAccountName.Text = "获取中…"
                CardAccount.ToolTip = "正在同步 ChmlFrp 账号信息……"
            Case ChmlAccountStates.Loaded
                LabAccountName.Text = ChmlUserName
                CardAccount.ToolTip = "ChmlFrp 用户名：" & ChmlUserName & vbCrLf & "点击刷新账号信息。"
            Case Else
                LabAccountName.Text = "未添加"
                CardAccount.ToolTip = "尚未登录 ChmlFrp 账号。" & vbCrLf & "点击打开 ChmlFrp 官方授权页面，在浏览器中登录并确认授权后，这里会自动显示用户名，无需手动粘贴令牌。"
        End Select
        If LabSettingsIdentity IsNot Nothing Then LabSettingsIdentity.Text = LabAccountName.Text
        CardAccount.Cursor = Cursors.Hand
    End Sub

    ''' <summary>
    ''' OAuth 登录成功时自动把 ChmlFrp 用户令牌写入 Link.ini 的 User 字段，供原有 frpc 隧道逻辑使用。
    ''' 不改变 frpc 配置的其它字段，也不把令牌显示到任何界面。
    ''' </summary>
    Private Sub ApplyChmlLegacyToken(Session As ChmlFrpAccount.OAuthSession)
        If Session Is Nothing OrElse String.IsNullOrWhiteSpace(Session.LegacyUserToken) Then Return
        Try
            Dim Config As LinkConfig = LinkConfig.Load()
            Dim LegacyToken As String = Session.LegacyUserToken.Trim()
            If String.Equals(Config.User, LegacyToken, StringComparison.Ordinal) Then Return
            Config.User = LegacyToken
            Config.Save()
            If FrmSetupLink IsNot Nothing Then FrmSetupLink.Reload()
        Catch ex As Exception
            Logger.Warn("写入 ChmlFrp 隧道用户凭据失败：" & ex.GetType().Name)
        End Try
    End Sub

    ''' <summary>
    ''' 恢复本机加密保存的登录态；没有 OAuth 会话时兼容已有 Link.ini User 里的 ChmlFrp 用户令牌。
    ''' </summary>
    Private Sub RefreshChmlAccount(Optional ShowHint As Boolean = False)
        If LabAccountName Is Nothing Then Return
        If ChmlAccountState = ChmlAccountStates.Authorizing OrElse ChmlAccountState = ChmlAccountStates.Loading Then
            ApplyChmlAccountLabel()
            Return
        End If
        If Not ShowHint AndAlso ChmlOAuthSession IsNot Nothing AndAlso ChmlAccountState = ChmlAccountStates.Loaded Then
            ApplyChmlAccountLabel()
            Return
        End If
        Dim Saved As ChmlFrpAccount.OAuthSession = ChmlFrpAccount.LoadSavedSession()
        If Saved IsNot Nothing Then
            ChmlLookupVersion += 1
            Dim Version As Integer = ChmlLookupVersion
            ChmlOAuthSession = Saved
            ChmlAccountState = ChmlAccountStates.Loading
            ChmlUserName = ""
            ApplyChmlAccountLabel()
            If ShowHint Then Hint("正在同步 ChmlFrp 账号信息……", HintType.Blue)
            Task.Run(
            Sub()
                Dim Outcome As ChmlFrpAccount.SessionSyncResult = ChmlFrpAccount.SyncSession(Saved)
                If Version <> ChmlLookupVersion Then Return
                RunInUi(
                Sub()
                    If Version <> ChmlLookupVersion Then Return
                    HandleChmlSyncOutcome(Outcome, ShowHint)
                End Sub)
            End Sub)
            Return
        End If
        ChmlOAuthSession = Nothing
        Dim LegacyToken As String = ""
        Try
            LegacyToken = LinkConfig.Load().User.Trim()
        Catch ex As Exception
            Logger.Warn("读取联机用户字段失败")
        End Try
        If String.IsNullOrWhiteSpace(LegacyToken) Then
            ChmlLookupVersion += 1
            ChmlAccountState = ChmlAccountStates.Missing
            ChmlUserName = ""
            ApplyChmlAccountLabel()
            Return
        End If
        ' 兼容已手动配置过 ChmlFrp user 的旧用户：官方接口现在使用 Authorization: Bearer
        ChmlLookupVersion += 1
        Dim LegacyVersion As Integer = ChmlLookupVersion
        ChmlAccountState = ChmlAccountStates.Loading
        ChmlUserName = ""
        ApplyChmlAccountLabel()
        If ShowHint Then Hint("正在获取 ChmlFrp 用户名……", HintType.Blue)
        Task.Run(
        Sub()
            Dim Profile As ChmlFrpAccount.ProfileResult = ChmlFrpAccount.FetchProfile(LegacyToken)
            If LegacyVersion <> ChmlLookupVersion Then Return
            RunInUi(
            Sub()
                If LegacyVersion <> ChmlLookupVersion Then Return
                If Profile.Ok Then
                    ChmlAccountState = ChmlAccountStates.Loaded
                    ChmlUserName = Profile.Username
                    ChmlOAuthSession = New ChmlFrpAccount.OAuthSession With {
                        .Username = Profile.Username,
                        .LegacyUserToken = If(String.IsNullOrWhiteSpace(Profile.LegacyUserToken), LegacyToken, Profile.LegacyUserToken.Trim())
                    }
                    ApplyChmlAccountLabel()
                    RefreshStatusPills()
                    If ShowHint Then Hint("ChmlFrp 用户名：" & ChmlUserName, HintType.Green)
                    DetectChmlTunnel(ForceApply:=False, AutoOpenCreate:=False, Notify:=ShowHint)
                Else
                    ChmlAccountState = ChmlAccountStates.Missing
                    ChmlUserName = ""
                    ApplyChmlAccountLabel()
                    If ShowHint Then Hint("暂时无法获取 ChmlFrp 用户名，请点击右上角账号标签重试。", HintType.Red)
                End If
            End Sub)
        End Sub)
    End Sub

    Private Sub HandleChmlSyncOutcome(Outcome As ChmlFrpAccount.SessionSyncResult, ShowHint As Boolean)
        If Outcome.Ok AndAlso Outcome.Session IsNot Nothing Then
            ChmlOAuthSession = Outcome.Session
            ChmlUserName = Outcome.Session.Username
            ChmlAccountState = ChmlAccountStates.Loaded
            Dim Persisted As Boolean = True
            Try
                ChmlFrpAccount.SaveSession(Outcome.Session)
            Catch ex As Exception
                Persisted = False
                Logger.Warn("保存 ChmlFrp 登录状态失败：" & ex.GetType().Name)
            End Try
            ApplyChmlLegacyToken(Outcome.Session)
            ApplyChmlAccountLabel()
            RefreshStatusPills()
            If ShowHint Then
                Hint("ChmlFrp 用户名：" & ChmlUserName, HintType.Green)
                If Not Persisted Then Hint("本次登录有效，但本机登录状态保存失败，下次打开需要重新登录。", HintType.Red)
            End If
            DetectChmlTunnel(ForceApply:=False, AutoOpenCreate:=False, Notify:=ShowHint)
            Return
        End If
        If Outcome.Unauthorized Then
            ClearChmlTunnelPrompt()
            ChmlFrpAccount.ClearSession()
            ChmlOAuthSession = Nothing
            ChmlUserName = ""
            ChmlAccountState = ChmlAccountStates.Missing
            ChmlPendingVerificationUrl = Nothing
            ChmlPendingUserCode = Nothing
            ApplyChmlAccountLabel()
            If ShowHint Then Hint("ChmlFrp 登录已过期，请点击右上角账号标签重新登录。", HintType.Red)
            Return
        End If
        ' 网络或临时接口故障：已登录过就离线显示上次用户名，避免误报成「未添加」
        If ChmlOAuthSession IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(ChmlOAuthSession.Username) Then
            ChmlUserName = ChmlOAuthSession.Username
            ChmlAccountState = ChmlAccountStates.Loaded
            ApplyChmlAccountLabel()
            If ShowHint Then Hint("暂时无法连接 ChmlFrp，显示上次登录的用户名：" & ChmlUserName, HintType.Blue)
        Else
            ChmlAccountState = ChmlAccountStates.Missing
            ChmlUserName = ""
            ApplyChmlAccountLabel()
            If ShowHint Then Hint("暂时无法连接 ChmlFrp 获取用户名，请稍后点击右上角账号标签重试。", HintType.Red)
        End If
    End Sub

    Private Sub FailChmlOAuth(Message As String)
        ClearChmlTunnelPrompt()
        ChmlAccountState = ChmlAccountStates.Missing
        ChmlUserName = ""
        ChmlPendingVerificationUrl = Nothing
        ChmlPendingUserCode = Nothing
        ApplyChmlAccountLabel()
        If Not String.IsNullOrWhiteSpace(Message) Then Hint(Message, HintType.Red)
    End Sub

    Private Sub CompleteChmlOAuthLogin(Session As ChmlFrpAccount.OAuthSession)
        ClearChmlTunnelPrompt()
        ChmlOAuthSession = Session
        ChmlUserName = Session.Username
        ChmlAccountState = ChmlAccountStates.Loaded
        ChmlPendingVerificationUrl = Nothing
        ChmlPendingUserCode = Nothing
        Dim Persisted As Boolean = True
        Try
            ChmlFrpAccount.SaveSession(Session)
        Catch ex As Exception
            Persisted = False
            Logger.Warn("保存 ChmlFrp 登录状态失败：" & ex.GetType().Name)
        End Try
        ApplyChmlLegacyToken(Session)
        ApplyChmlAccountLabel()
        RefreshStatusPills()
        If Persisted Then
            Hint("ChmlFrp 登录成功，欢迎 " & ChmlUserName & "！", HintType.Green)
        Else
            Hint("ChmlFrp 登录成功，但本机登录状态保存失败；本次仍可使用，下次打开需要重新登录。", HintType.Red)
        End If
        DetectChmlTunnel(ForceApply:=False, AutoOpenCreate:=True, Notify:=True)
    End Sub

    '===============================
    '  登录后自动发现 ChmlFrp 隧道并填入本机 frpc 配置；没有可用 TCP 隧道时走半自动创建引导
    '===============================

    Private Sub ClearChmlTunnelPrompt()
        ChmlDetectVersion += 1
        ChmlTunnelAwaitingCreation = False
        If HintChmlTunnel IsNot Nothing Then HintChmlTunnel.Visibility = Visibility.Collapsed
    End Sub

    ''' <summary>
    ''' 用户从浏览器面板创建隧道后切回 PCL：自动重新拉取隧道列表并填入配置。
    ''' </summary>
    Private Sub FrmMain_Activated(sender As Object, e As EventArgs)
        If ChmlTunnelAwaitingCreation AndAlso ChmlAccountState = ChmlAccountStates.Loaded Then
            DetectChmlTunnel(ForceApply:=False, AutoOpenCreate:=False, Notify:=False)
        End If
    End Sub

    Private Sub HintChmlTunnel_Click(sender As Object, e As MouseButtonEventArgs) Handles HintChmlTunnel.Click
        OpenWebsite(ChmlPanelTunnelListUrl)
        Hint("已打开 ChmlFrp 面板的隧道列表。新建隧道请选择 TCP、本地地址 127.0.0.1、本地端口 25565；创建完成后切回 PCL 会自动检测并填入配置。", HintType.Blue)
    End Sub

    ''' <summary>
    ''' 优先读取上次使用的 ChmlFrp TCP 隧道，其次选择第一条已开启的可用隧道。
    ''' 没有已开启的可用 TCP 隧道时显示可点击引导，并在新登录时自动打开发布面板。
    ''' </summary>
    Private Sub DetectChmlTunnel(ForceApply As Boolean, AutoOpenCreate As Boolean, Notify As Boolean)
        If ChmlAccountState <> ChmlAccountStates.Loaded OrElse ChmlOAuthSession Is Nothing Then Return
        Dim AccessToken As String = If(String.IsNullOrWhiteSpace(ChmlOAuthSession.AccessToken), ChmlOAuthSession.LegacyUserToken, ChmlOAuthSession.AccessToken).Trim()
        If AccessToken.Length = 0 Then Return
        ChmlDetectVersion += 1
        Dim Version As Integer = ChmlDetectVersion
        Dim AccountVersion As Integer = ChmlLookupVersion
        Task.Run(
        Sub()
            Dim Result As ChmlFrpAccount.TunnelListResult = ChmlFrpAccount.FetchTunnels(AccessToken)
            If Version <> ChmlDetectVersion Then Return
            RunInUi(
            Sub()
                If Version <> ChmlDetectVersion OrElse AccountVersion <> ChmlLookupVersion Then Return
                If ChmlAccountState <> ChmlAccountStates.Loaded OrElse ChmlOAuthSession Is Nothing Then Return
                If Not Result.Ok Then
                    If Result.Unauthorized Then
                        If Notify OrElse AutoOpenCreate Then Hint("ChmlFrp 登录状态无法读取隧道列表，请点击右上角账号标签重新验证。", HintType.Red)
                    ElseIf Notify Then
                        Hint(If(String.IsNullOrWhiteSpace(Result.ErrorMessage), "读取 ChmlFrp 隧道列表失败，请稍后重试。", Result.ErrorMessage), HintType.Red)
                    End If
                    Return
                End If
                Dim Chosen As ChmlFrpAccount.TunnelInfo = Result.Tunnels?.FirstOrDefault(
                    Function(T) T IsNot Nothing AndAlso T.Id = ChmlOAuthSession.AutoTunnelId AndAlso T.IsUsable AndAlso T.IsEnabled)
                If Chosen Is Nothing Then Chosen = ChmlFrpAccount.ChooseBestTunnel(Result.Tunnels)
                If Chosen Is Nothing Then
                    HandleNoChmlTunnel(Result.Tunnels, AutoOpenCreate, Notify)
                Else
                    ApplyAutoChmlTunnel(Chosen, ForceApply, Notify)
                End If
            End Sub)
        End Sub)
    End Sub

    ''' <summary>
    ''' 半自动方案：账号下没有已开启的可联机 TCP 隧道时不代用户创建/开启资源，而是打开发布面板；
    ''' 手动新建或开启隧道后切回 PCL 会自动重新检测并填入参数，用户无需复制节点、端口或令牌。
    ''' </summary>
    Private Sub HandleNoChmlTunnel(Tunnels As List(Of ChmlFrpAccount.TunnelInfo), AutoOpenCreate As Boolean, Notify As Boolean)
        ChmlTunnelAwaitingCreation = True
        If ChmlOAuthSession IsNot Nothing AndAlso (ChmlOAuthSession.AutoTunnelId <> 0 OrElse Not String.IsNullOrWhiteSpace(ChmlOAuthSession.AutoTunnelName)) Then
            ChmlOAuthSession.AutoTunnelId = 0
            ChmlOAuthSession.AutoTunnelName = ""
            Try
                ChmlFrpAccount.SaveSession(ChmlOAuthSession)
            Catch ex As Exception
                Logger.Warn("保存 ChmlFrp 隧道选择失败：" & ex.GetType().Name)
            End Try
        End If
        If HintChmlTunnel IsNot Nothing Then
            Dim HasTcpTunnel As Boolean = Tunnels IsNot Nothing AndAlso Tunnels.Any(Function(T) T IsNot Nothing AndAlso T.IsUsable)
            If Tunnels Is Nothing OrElse Tunnels.Count = 0 Then
                HintChmlTunnel.Text = "未检测到可用隧道。点击这里打开 ChmlFrp 面板新建一条 TCP 隧道：本地地址 127.0.0.1，本地端口 25565。创建完成后切回 PCL 会自动检测并填入，不需要手动复制参数。"
            ElseIf HasTcpTunnel Then
                HintChmlTunnel.Text = "检测到 TCP 隧道，但当前没有已开启的隧道。点击这里打开 ChmlFrp 面板开启其中一条（推荐本地端口 25565 的 PCL/Minecraft 隧道）；开启后切回 PCL 会自动检测，可在联机设置里填入。"
            Else
                HintChmlTunnel.Text = "当前账号没有可用于联机的 TCP 隧道（只有其他协议或节点参数不完整）。点击这里打开 ChmlFrp 面板新建一条 TCP 隧道：本地地址 127.0.0.1，本地端口 25565。创建完成后切回 PCL 会自动检测并填入。"
            End If
            HintChmlTunnel.Visibility = Visibility.Visible
        End If
        If AutoOpenCreate Then
            OpenWebsite(ChmlPanelTunnelListUrl)
            Hint("未找到已开启的可用 TCP 隧道，已打开 ChmlFrp 面板。请新建或开启一条 TCP 隧道，然后切回 PCL 自动检测并填入配置。", HintType.Blue)
        ElseIf Notify Then
            Hint("未找到已开启的可用 TCP 隧道。点击页面顶部黄色提示可打开 ChmlFrp 面板新建或开启，完成后切回 PCL 会自动检测。", HintType.Blue)
        End If
    End Sub

    ''' <summary>
    ''' 空配置可自动填入，已有隧道参数由用户确认后再替换。
    ''' </summary>
    Private Sub ApplyAutoChmlTunnel(Tunnel As ChmlFrpAccount.TunnelInfo, ForceApply As Boolean, Notify As Boolean)
        If Tunnel Is Nothing OrElse Not Tunnel.IsUsable Then Return
        If LinkState <> LinkStates.Waiting Then Return
        Dim Config As LinkConfig
        Try
            Config = LinkConfig.Load()
        Catch ex As Exception
            Hint("读取联机配置失败，暂不能自动填入隧道参数。", HintType.Red)
            Return
        End Try
        Dim HasTunnelSettings As Boolean = Not String.IsNullOrWhiteSpace(Config.ServerAddr) OrElse Config.RemotePort <> 0 OrElse
            Not String.IsNullOrWhiteSpace(Config.Token) OrElse Not String.IsNullOrWhiteSpace(Config.User) OrElse
            Config.ServerPort <> LinkConfig.DefaultServerPort OrElse Config.Tls OrElse Config.ProxyName <> "mclink"
        If HasTunnelSettings Then
            If Not ForceApply Then
                ClearChmlTunnelPrompt()
                If Notify Then Hint("已检测到 ChmlFrp 隧道，保留本机配置。可在联机设置手动填入。", HintType.Blue)
                Return
            End If
            If MyMsgBox($"将用 ChmlFrp 隧道「{Tunnel.Name}」（{Tunnel.NodeIp}:{Tunnel.RemotePort}）替换本机的联机参数。是否继续？",
                        "填入 ChmlFrp 隧道", "替换配置", "取消", IsWarn:=True) <> 1 Then Return
            If LinkState <> LinkStates.Waiting Then Return
        End If
        Dim WasAwaiting As Boolean = ChmlTunnelAwaitingCreation
        Dim OldServer As String = If(Config.ServerAddr, "").Trim()
        Dim OldServerPort As Integer = Config.ServerPort
        Dim OldRemotePort As Integer = Config.RemotePort
        Dim OldToken As String = If(Config.Token, "").Trim()
        Dim OldUser As String = If(Config.User, "").Trim()
        Dim OldProxyName As String = If(Config.ProxyName, "").Trim()
        Dim OldMcPort As Integer = Config.McPort
        Dim OldTls As Boolean = Config.Tls

        Dim NewServer As String = Tunnel.NodeIp.Trim()
        Dim NewToken As String = Tunnel.NodeToken.Trim()
        Dim NewUser As String = If(ChmlOAuthSession IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(ChmlOAuthSession.LegacyUserToken), ChmlOAuthSession.LegacyUserToken.Trim(), OldUser)
        Dim NewProxyName As String = Tunnel.Name.Trim()
        Dim FallbackMcPort As Integer = If(OldMcPort >= 1024 AndAlso OldMcPort <= 65535, OldMcPort, 25565)
        Dim NewMcPort As Integer = If(Tunnel.LocalPort >= 1024 AndAlso Tunnel.LocalPort <= 65535, Tunnel.LocalPort, FallbackMcPort)
        Dim Changed As Boolean = Not String.Equals(OldServer, NewServer, StringComparison.OrdinalIgnoreCase) OrElse
                                 OldServerPort <> Tunnel.ServerPort OrElse OldRemotePort <> Tunnel.RemotePort OrElse
                                 Not String.Equals(OldToken, NewToken, StringComparison.Ordinal) OrElse
                                 Not String.Equals(OldUser, NewUser, StringComparison.Ordinal) OrElse
                                 Not String.Equals(OldProxyName, NewProxyName, StringComparison.Ordinal) OrElse
                                 OldMcPort <> NewMcPort OrElse OldTls

        Config.ServerAddr = NewServer
        Config.ServerPort = Tunnel.ServerPort
        Config.RemotePort = Tunnel.RemotePort
        Config.Token = NewToken
        Config.User = NewUser
        Config.ProxyName = NewProxyName
        Config.McPort = NewMcPort
        Config.Tls = False
        Try
            Config.Save()
        Catch ex As Exception
            Hint("自动填入 ChmlFrp 隧道配置失败：" & ex.Message, HintType.Red)
            Return
        End Try
        ' 设置 → 联机页若已经加载过，立即用新配置覆盖其中的 frpc 隧道字段，避免旧值回写
        If FrmSetupLink IsNot Nothing Then FrmSetupLink.Reload()
        If ChmlOAuthSession IsNot Nothing Then
            ChmlOAuthSession.AutoTunnelId = Tunnel.Id
            ChmlOAuthSession.AutoTunnelName = Tunnel.Name
            Try
                ChmlFrpAccount.SaveSession(ChmlOAuthSession)
            Catch ex As Exception
                Logger.Warn("保存 ChmlFrp 隧道选择失败：" & ex.GetType().Name)
            End Try
        End If
        ChmlTunnelAwaitingCreation = False
        If HintChmlTunnel IsNot Nothing Then HintChmlTunnel.Visibility = Visibility.Collapsed
        RefreshStatusPills()
        RefreshDraftFields()
        If Changed OrElse ForceApply OrElse WasAwaiting OrElse Notify Then
            Hint($"已自动填入 ChmlFrp 隧道「{Tunnel.Name}」：{Tunnel.NodeIp}:{Tunnel.RemotePort}，可以直接创建大厅。", HintType.Green)
        End If
    End Sub

    ''' <summary>
    ''' 点击「未添加」开始官方 OAuth 设备授权：后台申请设备码并打开浏览器，
    ''' 接着按服务端要求轮询；用户在网页登录确认后自动拿令牌、用户名并刷新标签。
    ''' </summary>
    Private Sub BeginChmlOAuthLogin()
        If ChmlAccountState = ChmlAccountStates.Authorizing Then
            If Not String.IsNullOrEmpty(ChmlPendingVerificationUrl) Then
                OpenWebsite(ChmlPendingVerificationUrl)
                Hint("请在浏览器中登录并确认 ChmlFrp 授权；完成后这里会自动显示用户名。", HintType.Blue)
            End If
            Return
        End If
        ChmlLookupVersion += 1
        Dim Version As Integer = ChmlLookupVersion
        ChmlAccountState = ChmlAccountStates.Authorizing
        ChmlUserName = ""
        ChmlPendingVerificationUrl = Nothing
        ChmlPendingUserCode = Nothing
        ApplyChmlAccountLabel()
        Hint("正在向 ChmlFrp 申请浏览器授权……", HintType.Blue)
        Task.Run(
        Sub()
            Dim Auth As ChmlFrpAccount.DeviceAuthorization = ChmlFrpAccount.CreateDeviceAuthorization()
            If Version <> ChmlLookupVersion Then Return
            If Not Auth.Ok Then
                RunInUi(
                Sub()
                    If Version <> ChmlLookupVersion Then Return
                    FailChmlOAuth(If(String.IsNullOrWhiteSpace(Auth.ErrorMessage), "申请 ChmlFrp 登录失败，请稍后重试。", Auth.ErrorMessage))
                End Sub)
                Return
            End If
            Dim Target As String = If(String.IsNullOrWhiteSpace(Auth.VerificationUriComplete), Auth.VerificationUri, Auth.VerificationUriComplete)
            RunInUi(
            Sub()
                If Version <> ChmlLookupVersion Then Return
                ChmlPendingVerificationUrl = Target
                ChmlPendingUserCode = Auth.UserCode
                ApplyChmlAccountLabel()
                OpenWebsite(Target)
                Hint("已打开 ChmlFrp 官方授权页面，请在浏览器中登录并确认授权；完成后会自动显示用户名。", HintType.Blue)
            End Sub)
            Dim IntervalSeconds As Integer = If(Auth.Interval > 0, Auth.Interval, 3)
            If IntervalSeconds < 2 Then IntervalSeconds = 2
            Dim DeadlineUtc As DateTime = DateTime.UtcNow.AddSeconds(Auth.ExpiresIn)
            Do
                If Version <> ChmlLookupVersion Then Return
                Thread.Sleep(IntervalSeconds * 1000)
                If Version <> ChmlLookupVersion Then Return
                If DateTime.UtcNow >= DeadlineUtc Then
                    RunInUi(
                    Sub()
                        If Version <> ChmlLookupVersion Then Return
                        FailChmlOAuth("ChmlFrp 授权已过期，请重新点击「未添加」开始登录。")
                    End Sub)
                    Return
                End If
                Dim Poll As ChmlFrpAccount.TokenResult = ChmlFrpAccount.PollDeviceToken(Auth.DeviceCode)
                If Version <> ChmlLookupVersion Then Return
                If Poll.Ok Then
                    Dim Profile As ChmlFrpAccount.ProfileResult = ChmlFrpAccount.FetchProfile(Poll.AccessToken)
                    If Version <> ChmlLookupVersion Then Return
                    If Not Profile.Ok Then
                        Dim ErrorText As String = If(Profile.NetworkError, "已授权，但暂时无法连接 ChmlFrp 获取用户信息，请稍后点击账号标签重试。", "已授权，但获取 ChmlFrp 用户信息失败，请稍后重试。")
                        RunInUi(
                        Sub()
                            If Version <> ChmlLookupVersion Then Return
                            ChmlOAuthSession = Nothing
                            FailChmlOAuth(ErrorText)
                        End Sub)
                        Return
                    End If
                    Dim ExpiresAt As Long = ChmlFrpAccount.NowUnixMs() + CLng(Poll.ExpiresIn) * 1000L
                    Dim NewSession As New ChmlFrpAccount.OAuthSession With {
                        .AccessToken = Poll.AccessToken,
                        .RefreshToken = Poll.RefreshToken,
                        .ExpiresAtUnixMs = ExpiresAt,
                        .Username = Profile.Username,
                        .LegacyUserToken = Profile.LegacyUserToken
                    }
                    RunInUi(
                    Sub()
                        If Version <> ChmlLookupVersion Then Return
                        CompleteChmlOAuthLogin(NewSession)
                    End Sub)
                    Return
                End If
                Select Case Poll.ErrorCode
                    Case "authorization_pending"
                        ' 用户还在浏览器里登录/确认，继续轮询
                    Case "slow_down"
                        IntervalSeconds += 5
                    Case "expired_token"
                        RunInUi(
                        Sub()
                            If Version <> ChmlLookupVersion Then Return
                            FailChmlOAuth("ChmlFrp 授权已过期，请重新点击「未添加」开始登录。")
                        End Sub)
                        Return
                    Case "access_denied"
                        RunInUi(
                        Sub()
                            If Version <> ChmlLookupVersion Then Return
                            FailChmlOAuth("你已取消 ChmlFrp 授权，需要登录时再点击「未添加」。")
                        End Sub)
                        Return
                    Case "network_error"
                        RunInUi(
                        Sub()
                            If Version <> ChmlLookupVersion Then Return
                            FailChmlOAuth("网络异常，ChmlFrp 登录未完成，请点击「未添加」重试。")
                        End Sub)
                        Return
                    Case Else
                        RunInUi(
                        Sub()
                            If Version <> ChmlLookupVersion Then Return
                            FailChmlOAuth("ChmlFrp 登录失败，请稍后点击「未添加」重试。")
                        End Sub)
                        Return
                End Select
            Loop
        End Sub)
    End Sub

#Region "初始页面 (Waiting)"

    Private Sub SwitchToWaiting(OldState As LinkStates)
        LinkLoader.Cancel()
        SyncLock LinkLoader.LockState
            LinkLoader.State = LoadState.Waiting
        End SyncLock
        StopRunner()
        StopTunnelProbe()
        InviteCode = Nothing
        PublicEndpoint = Nothing
        RunnerFailed = Nothing
        LaunchFailReason = Nothing
        _LocalMcdrHostOwned = False
        _LocalMcdrMcToken = ""
        _LocalMcdrModHash = ""
        RoomGameVersion = ""
        CurrentTunnelState = TunnelStates.Unknown
        If TxtJoinCode IsNot Nothing Then TxtJoinCode.Text = ""
        RefreshDraftFields()
        ClearPendingJoin()
        If OldState <> LinkStates.Finished Then UpdatePanelVisibility()
        PageOnContentExit()
    End Sub

    '创建（房主）：卡片内直接填写游戏端口，后面仍走原来的配置校验、防占用与 frpc 加载流程
    Private Sub BtnCreate_Click() Handles BtnCreate.Click
        If LinkState <> LinkStates.Waiting Then Return
        Dim Config As LinkConfig = LinkConfig.Load()
        '其他穿透客户端（ChmlFrpLauncher / 别的 frpc）会抢占同一隧道，先拦下来
        Dim Conflict As String = LinkProcessGuard.Check(Config.GetExeFullPath())
        If Conflict IsNot Nothing Then
            Hint(Conflict, HintType.Red)
            Return
        End If
        Dim ConfigError As String = Config.Validate()
        If ConfigError IsNot Nothing Then
            Hint("请先在 设置 → 联机 里填好节点地址、远程端口和访问密钥" & vbCrLf & ConfigError, HintType.Red)
            Return
        End If
        If McInstanceSelected Is Nothing Then
            Hint("当前没有选择 Minecraft 版本，邀请码将不带版本与 mod 信息", HintType.Blue)
        End If
        '游戏端口：默认取上次保存的值，页面输入框里可以直接改成聊天栏显示的端口
        Dim Port As Integer
        Dim PortText As String = If(TxtCreatePort Is Nothing, "", TxtCreatePort.Text.Trim())
        If Not Integer.TryParse(PortText, Port) OrElse Port < 1024 OrElse Port > 65535 Then
            Hint("请输入 1024 到 65535 之间的游戏端口（进入世界后选择「对局域网开放」时显示的端口）。", HintType.Red)
            Return
        End If
        Config.McPort = Port
        Try
            Config.Save()
        Catch ex As Exception
            Hint("保存联机配置失败：" & ex.Message, HintType.Red)
            Return
        End Try
        IsServerSide = True
        ServerPort = Config.McPort
        Logger.Info($"尝试创建房间，本地端口 {ServerPort}，节点 {Config.ServerAddr}")
        ChangeState(LinkStates.Loading)
    End Sub

    '只重新读取本机配置并刷新页面显示，不会启动或重启 frpc
    Private Sub BtnRefreshConfig_Click() Handles BtnRefreshConfig.Click
        RefreshDraftFields()
        RefreshStatusPills()
        RefreshChmlAccount()
        If LinkState <> LinkStates.Waiting Then Return
        Dim Config As LinkConfig = Nothing
        Try
            Config = LinkConfig.Load()
        Catch ex As Exception
            Logger.Warn(ex, "刷新联机页配置失败")
        End Try
        If Config IsNot Nothing AndAlso Config.Validate() Is Nothing Then
            Hint("已刷新本机联机配置：隧道设置完整，创建大厅时将由 frpc 实际连接。", HintType.Blue)
        Else
            Hint("已刷新本机联机配置；隧道还未配置完整，请展开「联机设置」并打开隧道配置补全。", HintType.Red)
        End If
    End Sub

    '加入（手动输入 / 自动加入）
    Private Shared LastCode As String = Nothing
    Public Shared Sub Join()
        Dim Code As String = MyMsgBoxInput("输入邀请码", "输入房主发给你的邀请码。",
            HintText:=If(String.IsNullOrEmpty(LastCode), "", "使用上一次的邀请码"))
        If Not String.IsNullOrEmpty(LastCode) AndAlso Code IsNot Nothing AndAlso Code = "" Then Code = LastCode
        If Code Is Nothing Then Return
        Join(Code)
    End Sub

    '卡片内的加入输入框：清除 / 粘贴 / 加入，全部复用原来的 JoinInternal 解析、校验与版本比对
    Private Sub BtnJoinClear_Click() Handles BtnJoinClear.Click
        TxtJoinCode.Text = ""
        TxtJoinCode.Focus()
    End Sub

    Private Sub BtnJoinPaste_Click() Handles BtnJoinPaste.Click
        Dim Code As String = ClipboardGetText()
        If String.IsNullOrWhiteSpace(Code) Then
            Hint("剪贴板里没有可粘贴的文本。", HintType.Blue)
            Return
        End If
        TxtJoinCode.Text = Code.Trim()
        TxtJoinCode.Focus()
    End Sub

    Private Sub BtnJoin_Click() Handles BtnJoin.Click
        JoinFromInput()
    End Sub

    Private Sub TxtJoinCode_KeyDown(sender As Object, e As KeyEventArgs) Handles TxtJoinCode.KeyDown
        If e.Key <> Key.Enter Then Return
        e.Handled = True
        JoinFromInput()
    End Sub

    Private Sub JoinFromInput()
        If LinkState <> LinkStates.Waiting Then Return
        Dim Code As String = If(TxtJoinCode Is Nothing, "", TxtJoinCode.Text)
        JoinInternal(Code)
    End Sub

    Public Shared Sub Join(Code As String)
        If LinkState <> LinkStates.Waiting Then
            Hint("你已经在联机房间中了！", HintType.Red)
        ElseIf FrmMain.PageCurrent = FormMain.PageType.Link Then
            FrmLinkMain.JoinInternal(Code)
        Else
            AutoJoinCode = Code
            FrmMain.PageChange(FormMain.PageType.Link, FormMain.PageSubType.LinkMain)
        End If
    End Sub

    ''' <summary>
    ''' 兼容旧调用：校验邀请码格式，通过返回 Nothing，失败返回原因。
    ''' </summary>
    Public Shared Function ValidateCodeFormat(Code As String) As String
        Dim Invite As LinkInvite = Nothing
        Return LinkInvite.TryParse(Code, Invite)
    End Function

    Private Shared AutoJoinCode As String = Nothing
    Private Sub JoinPendingInvite()
        If AutoJoinCode Is Nothing Then Return
        Dim Code = AutoJoinCode
        AutoJoinCode = Nothing
        If LinkState = LinkStates.Waiting Then JoinInternal(Code)
    End Sub

    ''' <summary>
    ''' 解析邀请码 → 比对版本与 mod → 进「已就绪」页（自动进服开着时由那里继续启动）。
    ''' </summary>
    Public Sub JoinInternal(Code As String)
        Dim Invite As LinkInvite = Nothing
        Dim ErrorMessage As String = LinkInvite.TryParse(Code, Invite)
        If ErrorMessage IsNot Nothing Then
            Hint(ErrorMessage, HintType.Red)
            Return
        End If
        If McInstanceSelected Is Nothing Then
            Hint("请先选择一个 Minecraft 版本，再粘贴房主发来的邀请码", HintType.Red)
            Return
        End If
        LastCode = LinkInvite.FixCode(Code)
        Dim MyMc As String = LinkInvite.ComputeMcToken(McInstanceSelected)
        Dim MyMod As String = LinkInvite.ComputeModHash(McInstanceSelected)
        Logger.Info($"加入房间：{Invite.Endpoint}，房主 {Invite.McToken}/{Invite.ModHash}，本机 {MyMc}/{MyMod}")
        Dim AutoLaunch As Boolean = Settings.Get(Of Boolean)("LinkAutoLaunch")
        Dim Mismatch As String = Nothing
        Dim VersionDiffers As Boolean = Invite.McToken <> "0000" AndAlso MyMc <> "0000" AndAlso MyMc <> Invite.McToken
        If VersionDiffers OrElse MyMod <> Invite.ModHash Then
            Mismatch = DescribeMismatch(Invite, MyMc, MyMod, VersionDiffers)
            '手动模式把差异留在页面上常显，不再打断；自动模式要拦一道
            If AutoLaunch Then
                Dim Choice As Integer = MyMsgBox(
                    $"{Mismatch}{vbCrLf}版本或 mod 不一致，进去可能被踢或直接报错。仍然继续吗？",
                    "版本不一致", "继续", "取消", IsWarn:=True)
                If Choice <> 1 Then Return
            End If
        End If
        PendingInvite = Invite
        PendingEndpoint = Invite.Endpoint
        PendingInstance = McInstanceSelected
        PendingPeerMc = Invite.McToken
        PendingPeerMod = Invite.ModHash
        PendingMyMc = MyMc
        PendingMyMod = MyMod
        PendingMismatch = Mismatch
        ChangeState(LinkStates.Ready)
    End Sub

#End Region

#Region "加载页面 (Loading | Failed)"

    Private Sub SwitchToLoading(OldState As LinkStates)
        RunnerFailed = Nothing
        CardLoad.ToolTip = Nothing
        LinkLoader.Start(IsForceRestart:=True)
        UpdateProgressBar(0)
        LabLoadTitle.Text = "正在开启房间"
        UpdateLoadingPage("正在启动 frpc……", "启动 frpc")
    End Sub

    Private Sub SwitchToFailed(OldState As LinkStates)
        LinkLoader.Cancel()
        StopRunner()
        StopTunnelProbe()
        UpdateProgressBar(1)
        '加入方启动游戏失败：没有 Loader，原因直接从 LaunchFailReason 拿
        If LaunchFailReason IsNot Nothing Then
            '把加载器摆成 Failed，PCL 的页面加载器才会把加载页切出来（否则会停在 Ready 卡片上）
            SyncLock LinkLoader.LockState
                LinkLoader.State = LoadState.Failed
            End SyncLock
            LabLoadTitle.Text = "启动失败"
            CardLoad.ToolTip = "点击返回进服页面"
            LabLoadDesc.Text = LaunchFailReason & vbCrLf & "点击卡片返回进服页面。"
            Logger.Warn("加入房间失败：" & LaunchFailReason)
            Return
        End If
        CardLoad.ToolTip = "点击重试开房"
        LabLoadTitle.Text = FailReason
        Dim Brief As String = LinkLoader.Error?.GetDisplay(False)
        Dim InnerEx As Exception = LinkLoader.Error
        Do Until InnerEx Is Nothing OrElse InnerEx.InnerException Is Nothing
            InnerEx = InnerEx.InnerException
            If InnerEx.Message.StartsWithF("$") Then Brief = InnerEx.Message
        Loop
        LabLoadDesc.Text = If(Brief?.StartsWithF("$"), Brief.TrimStart("$"c), LinkLoader.Error?.GetDisplay(True))
        Logger.Warn(LinkLoader.Error, LabLoadTitle.Text)
    End Sub

    Private Sub UpdateLoadingPage(Title As String, FailBrief As String)
        If FailReason = FailBrief & "失败" Then Return
        FailReason = FailBrief & "失败"
        Logger.Info($"开始步骤：{Title}")
        RunInUiWait(
        Sub()
            If FrmLinkMain Is Nothing OrElse Not FrmLinkMain.LabLoadDesc.IsLoaded Then Return
            FrmLinkMain.LabLoadDesc.Text = Title
        End Sub)
    End Sub
    Private FailReason As String = "准备初始化"

    Private Sub BtnLoadCancel_Click() Handles BtnLoadCancel.Click
        ChangeState(LinkStates.Waiting)
    End Sub

    Private Sub CardLoad_MouseLeftButtonUp() Handles CardLoad.MouseLeftButtonUp
        If LinkState <> LinkStates.Failed Then Return
        If LaunchFailReason IsNot Nothing Then
            ChangeState(LinkStates.Ready)
        Else
            ChangeState(LinkStates.Loading)
        End If
    End Sub

    Private Sub UpdateProgressBar(Optional Value As Double = -1)
        If Value = -1 Then Value = LinkLoader.Progress
        Dim DisplayingProgress As Double = ColumnProgressA.Width.Value
        If Math.Round(Value - DisplayingProgress, 3) = 0 Then Return
        If DisplayingProgress <= Value Then
            Dim NewProgress As Double = If(Value = 1, 1, DisplayingProgress + (Value - DisplayingProgress) ^ 2 * 0.5)
            AniStart({
                AaGridLengthWidth(ColumnProgressA, NewProgress - ColumnProgressA.Width.Value, 200),
                AaGridLengthWidth(ColumnProgressB, (1 - NewProgress) - ColumnProgressB.Width.Value, 200)
            }, "Link Progress")
        Else
            ColumnProgressA.Width = New GridLength(Value, GridUnitType.Star)
            ColumnProgressB.Width = New GridLength(1 - Value, GridUnitType.Star)
            AniStop("Link Progress")
        End If
    End Sub

    Private Sub CardLoad_SizeChanged() Handles CardLoad.SizeChanged
        RectProgressClip.Rect = New Rect(0, 0, CardLoad.ActualWidth, 12)
    End Sub

#End Region

#Region "完成后端"

    Private IsServerSide As Boolean
    Private ServerPort As Integer
    Private PublicEndpoint As String = Nothing
    Private InviteCode As String = Nothing
    Private RunnerFailed As Exception = Nothing
    Private Runner As FrpcRunner = Nothing

    Private WithEvents LinkLoader As New LoaderCombo(Of Integer)("联机", {
        New LoaderTask(Of Integer, Integer)("启动 frpc", AddressOf InitLaunch) With {.ProgressWeight = 100}
    })

    Private Sub InitLaunch(Task As LoaderTask(Of Integer, Integer))
        Dim Config As LinkConfig = LinkConfig.Load()
        If _LocalMcdrHostOwned Then Config.McPort = 25565
        Runner = New FrpcRunner(Config)
        Runner.OnReady = AddressOf RunnerReady
        Runner.OnFail = AddressOf RunnerFail
        Task.Progress = 0.2
        UpdateLoadingPage("正在连接节点……", "连接节点")
        Runner.Start()
        Task.Progress = 0.8
        '回调是同步触发的，配置/文件类错误会立刻落到 RunnerFailed。
        '地址虽然由配置直接算出，但房间必须等到 frpc 真正 start proxy success 才算开好，
        '否则会显示"房间已开启"而隧道其实是断的。
        Dim Deadline As Integer = Environment.TickCount + 12000
        Do While RunnerFailed Is Nothing AndAlso (Runner Is Nothing OrElse Not Runner.ProxyStarted)
            If Task.IsCanceled Then Throw New OperationCanceledException
            If Environment.TickCount - Deadline > 0 Then Exit Do
            Thread.Sleep(120)
        Loop
        If RunnerFailed IsNot Nothing Then Throw RunnerFailed
        If Runner Is Nothing OrElse Not Runner.ProxyStarted Then
            Throw New Exception("$frpc 没有真正建立隧道（12 秒内没等到 start proxy success），请检查节点地址、隧道状态或其他客户端是否占用")
        End If
        If String.IsNullOrEmpty(InviteCode) Then Throw New Exception("$邀请码生成失败，请检查联机配置")
        Task.Progress = 1
    End Sub

    Private Sub RunnerReady(Endpoint As String)
        PublicEndpoint = Endpoint
        If _LocalMcdrHostOwned Then
            InviteCode = LinkInvite.Build(_LocalMcdrMcToken, _LocalMcdrModHash, Endpoint)
        Else
            Dim Instance = McInstanceSelected
            RoomGameVersion = If(Instance?.Version?.VanillaName, "")
            InviteCode = LinkInvite.Build(LinkInvite.ComputeMcToken(Instance),
                                          LinkInvite.ComputeModHash(Instance), Endpoint)
        End If
        Logger.Info($"联机已就绪：{Endpoint}")
    End Sub

    Private Sub RunnerFail(Ex As Exception)
        RunnerFailed = Ex
        Logger.Warn(Ex, "联机通道失败")
        If LinkState = LinkStates.Finished Then
            RunInUi(
            Sub()
                MyMsgBox(Ex.Message.TrimStart("$"c), "联机已断开", IsWarn:=True)
                ChangeState(LinkStates.Waiting)
            End Sub)
        End If
    End Sub

    Private Sub StopRunner()
        If Runner Is Nothing Then Return
        Try
            Runner.OnReady = Nothing
            Runner.OnFail = Nothing
            Runner.Stop()
        Catch ex As Exception
            Logger.Warn(ex, "停止联机通道失败")
        Finally
            Runner = Nothing
        End Try
    End Sub

#End Region

#Region "已就绪页面 (Ready：加入方)"

    '加入方不启动隧道，所以隧道状态灯靠探测房主的公网地址：
    '  绿 = TCP 能连上（就绪）
    '  橙 = 刚连不上，正在重试（断开）
    '  红 = 连续失败，隧道确实不可用（失败，对应房主那边 frpc 掉了或房间关了）
    Private Enum TunnelStates
        Unknown
        Ready
        Disconnected
        Failed
    End Enum
    Private CurrentTunnelState As TunnelStates = TunnelStates.Unknown

    Private ProbeVersion As Integer = 0
    Private LaunchFailReason As String = Nothing

    Private PendingInvite As LinkInvite = Nothing
    Private PendingEndpoint As String = Nothing
    Private PendingInstance As McInstance = Nothing
    Private PendingPeerMc As String = Nothing
    Private PendingPeerMod As String = Nothing
    Private PendingMyMc As String = Nothing
    Private PendingMyMod As String = Nothing
    Private PendingMismatch As String = Nothing
    Private ReadyAutoLaunchPending As Boolean

    Private Sub ClearPendingJoin()
        PendingInvite = Nothing
        PendingEndpoint = Nothing
        PendingInstance = Nothing
        PendingPeerMc = Nothing
        PendingPeerMod = Nothing
        PendingMyMc = Nothing
        PendingMyMod = Nothing
        PendingMismatch = Nothing
    End Sub

    ''' <summary>
    ''' 写清双方差异，供页面红字与自动模式确认框复用。
    ''' </summary>
    Private Function DescribeMismatch(Invite As LinkInvite, MyMc As String, MyMod As String, VersionDiffers As Boolean) As String
        Dim Lines As New List(Of String) From {
            $"房主：{LinkInvite.DescribeToken(Invite.McToken)}，mod 指纹 {Invite.ModHash}",
            $"本机：{LinkInvite.DescribeToken(MyMc)}，mod 指纹 {MyMod}"}
        If VersionDiffers Then
            Lines.Add($"版本不同：房主 {LinkInvite.DescribeToken(Invite.McToken)}，你 {LinkInvite.DescribeToken(MyMc)}")
        End If
        If Invite.ModHash <> MyMod Then
            Lines.Add($"mod 指纹不同：房主 {Invite.ModHash}，你 {MyMod}（mod 列表或版本对不上）")
        End If
        Return String.Join(vbCrLf, Lines)
    End Function

    Private Sub SwitchToReady(OldState As LinkStates)
        UpdatePanelVisibility()
        LaunchFailReason = Nothing
        ReadyAutoLaunchPending = False
        If OldState = LinkStates.Failed Then
            SyncLock LinkLoader.LockState
                LinkLoader.State = LoadState.Waiting
            End SyncLock
        End If
        LabReadyIp.Text = If(PendingEndpoint, "—")
        LabReadyPeerVersion.Text = LinkInvite.DescribeToken(PendingPeerMc)
        LabReadyPeerMod.Text = If(PendingPeerMod, "—")
        LabReadyMyVersion.Text = LinkInvite.DescribeToken(PendingMyMc)
        LabReadyMyMod.Text = If(PendingMyMod, "—")
        If String.IsNullOrEmpty(PendingMismatch) Then
            LabReadyWarn.Text = ""
            LabReadyWarn.Visibility = Visibility.Collapsed
        Else
            LabReadyWarn.Text = PendingMismatch & vbCrLf & "与本机不一致：进去可能被踢或直接报错。"
            LabReadyWarn.Visibility = Visibility.Visible
        End If
        SetTunnelLamp(TunnelStates.Unknown)
        '探测已由上面的 UpdatePanelVisibility（PageEnter 分支）启动
        If OldState <> LinkStates.Failed AndAlso Settings.Get(Of Boolean)("LinkAutoLaunch") Then
            ReadyAutoLaunchPending = True
            '自动进服：先让页面把地址与状态灯画出来，再走和「启动并进服」完全相同的路径
            Dim Version As Integer = ProbeVersion
            Task.Run(
            Sub()
                Thread.Sleep(500)
                If Version <> ProbeVersion Then Return
                RunInUi(
                Sub()
                    If Version = ProbeVersion AndAlso ReadyAutoLaunchPending Then LaunchFromReady()
                End Sub)
            End Sub)
        End If
    End Sub

    Private Sub BtnReadyLaunch_Click() Handles BtnReadyLaunch.Click
        LaunchFromReady()
    End Sub

    Private Sub BtnReadyCopyIp_Click() Handles BtnReadyCopyIp.Click
        CopyReadyEndpoint()
    End Sub

    Private Sub BtnReadyBack_Click() Handles BtnReadyBack.Click
        ChangeState(LinkStates.Waiting)
    End Sub

    Private Sub CopyReadyEndpoint()
        If String.IsNullOrEmpty(PendingEndpoint) Then Return
        ClipboardSet(PendingEndpoint, False)
        Hint("已复制服务器地址！", HintType.Green)
    End Sub

    ''' <summary>
    ''' 「启动并进服」的唯一实现：自动模式与手动按钮都走这里。
    ''' </summary>
    Private Sub LaunchFromReady()
        If LinkState <> LinkStates.Ready Then Return
        ReadyAutoLaunchPending = False
        If McLaunchLoader.State = LoadState.Loading Then
            Hint("已有游戏正在启动，请稍后再试。", HintType.Blue)
            Return
        End If
        If PendingInstance Is Nothing OrElse String.IsNullOrEmpty(PendingEndpoint) Then Return
        '保险一：已经有游戏在跑，就别再拉一个
        If HasRunningGame() Then
            Dim Choice As Integer = MyMsgBox(
                "检测到游戏已启动，改为手动加入？" & vbCrLf &
                "选「手动加入」会停在本页，服务器地址已经就绪，复制后在游戏里连接即可；" &
                "选「继续启动」会再启动一个游戏窗口。",
                "游戏已在运行", "手动加入", "继续启动", IsWarn:=True)
            If Choice <> 2 Then
                Hint("已改为手动加入，先复制地址，再在游戏里「直接连接」。", HintType.Blue)
                Return
            End If
        End If
        Dim Instance As McInstance = PendingInstance
        Dim Endpoint As String = PendingEndpoint
        Dim LaunchError As Exception = Nothing
        Dim Started As Boolean = False
        Try
            Started = McLaunchStart(New McLaunchOptions With {.ServerIp = Endpoint, .Instance = Instance})
        Catch ex As Exception
            LaunchError = ex
        End Try
        '保险二：启动失败必须切 Failed 并说清原因，不许停在 Ready 假装成功
        If LaunchError IsNot Nothing Then
            LaunchFailReason = $"启动游戏失败（{Instance.Name}）：{LaunchError.Message}" & vbCrLf &
                               "常见原因是 Java 版本不匹配或这个实例没装好。修好后回来点「启动并进服」，也可以只复制地址手动连接。"
            Logger.Warn(LaunchError, "加入房间时启动游戏失败")
            ChangeState(LinkStates.Failed)
            Return
        End If
        If Not Started Then
            LaunchFailReason = $"启动游戏失败（{Instance.Name}）：启动器没有接受这次启动请求。" & vbCrLf &
                               "常见原因是 Java 版本不匹配、实例没装好，或已有游戏正在启动。修好后回来重试，也可以只复制地址手动连接。"
            Logger.Warn("加入房间时启动游戏失败：McLaunchStart 返回 False")
            ChangeState(LinkStates.Failed)
            Return
        End If
        Hint($"正在启动 {Instance.Name}，进入 {Endpoint}……")
        WatchLaunchResult(Instance.Name)
    End Sub

    ''' <summary>
    ''' McLaunchStart 只是把启动任务挂上去，Java 版本不对、实例没装好、玩家名为空这类错误
    ''' 会在它返回 True 之后才由 PCL 的启动加载器报出来。这里盯着启动加载器的状态，
    ''' 真失败就切 Failed 并显示真实原因，绝不停在 Ready 假装成功。
    ''' </summary>
    Private Sub WatchLaunchResult(InstanceName As String)
        Dim Version As Integer = ProbeVersion
        Task.Run(
        Sub()
            Dim Deadline As Integer = Environment.TickCount + 180000
            Do While Environment.TickCount - Deadline < 0
                Thread.Sleep(500)
                If Version <> ProbeVersion OrElse LinkState <> LinkStates.Ready Then Return
                Dim Now As LoadState
                Try
                    Now = McLaunchLoader.State
                Catch ex As Exception
                    Return
                End Try
                If Now = LoadState.Failed Then
                    Dim Reason As String = "未知原因"
                    Try
                        If McLaunchLoader.Error IsNot Nothing Then Reason = McLaunchLoader.Error.Message
                    Catch ex As Exception
                    End Try
                    RunInUi(
                    Sub()
                        If Version <> ProbeVersion OrElse LinkState <> LinkStates.Ready Then Return
                        LaunchFailReason = $"启动游戏失败（{InstanceName}）：{Reason}" & vbCrLf &
                                           "常见原因是 Java 版本不匹配、实例没装好，或玩家名/正版账号没设置。修好后回来重试，也可以只复制地址手动连接。"
                        ChangeState(LinkStates.Failed)
                    End Sub)
                    Return
                End If
                If Now = LoadState.Finished Then Return
            Loop
        End Sub)
    End Sub

    ''' <summary>
    ''' 本地是否已有游戏实例在跑（java/javaw 带窗口，或启动器正在启动中）。
    ''' </summary>
    Private Function HasRunningGame() As Boolean
        Try
            If McLaunchLoader.State = LoadState.Loading Then Return True
        Catch ex As Exception
            Logger.Warn(ex, "读取启动状态失败")
        End Try
        For Each Item As Process In Process.GetProcesses()
            Try
                Dim Name As String = Item.ProcessName.ToLowerInvariant()
                If (Name = "java" OrElse Name = "javaw") AndAlso Item.MainWindowHandle <> IntPtr.Zero Then Return True
            Catch ex As Exception
                '别人的进程读不到，跳过
            End Try
        Next
        Return False
    End Function

    Private Sub RestartTunnelProbe()
        StopTunnelProbe()
        Dim Version As Integer = ProbeVersion
        Dim Endpoint As String = PendingEndpoint
        If String.IsNullOrEmpty(Endpoint) Then Return
        Task.Run(Sub() ProbeLoop(Version, Endpoint))
    End Sub

    Private Sub StopTunnelProbe()
        ProbeVersion += 1
    End Sub

    Private Sub ProbeLoop(Version As Integer, Endpoint As String)
        Dim Fails As Integer = 0
        Do
            Dim Reachable As Boolean = ProbeEndpoint(Endpoint)
            If Version <> ProbeVersion Then Return
            If Reachable Then
                Fails = 0
                SetTunnelLamp(TunnelStates.Ready)
            Else
                Fails += 1
                SetTunnelLamp(If(Fails >= 2, TunnelStates.Failed, TunnelStates.Disconnected))
            End If
            Thread.Sleep(2000)
        Loop While Version = ProbeVersion
    End Sub

    Private Function ProbeEndpoint(Endpoint As String) As Boolean
        Dim SplitAt As Integer = Endpoint.LastIndexOf(":"c)
        If SplitAt <= 0 OrElse SplitAt >= Endpoint.Length - 1 Then Return False
        Dim Host As String = Endpoint.Substring(0, SplitAt)
        Dim Port As Integer
        If Not Integer.TryParse(Endpoint.Substring(SplitAt + 1), Port) Then Return False
        Dim Client As TcpClient = Nothing
        Try
            Client = New TcpClient()
            Dim Result As IAsyncResult = Client.BeginConnect(Host, Port, Nothing, Nothing)
            If Not Result.AsyncWaitHandle.WaitOne(2000) Then Return False
            Client.EndConnect(Result)
            Return Client.Connected
        Catch ex As Exception
            Return False
        Finally
            If Client IsNot Nothing Then
                Try
                    Client.Close()
                Catch ex As Exception
                End Try
            End If
        End Try
    End Function

    Private Sub SetTunnelLamp(State As TunnelStates)
        RunInUi(
        Sub()
            Try
                CurrentTunnelState = State
                If ImgReadyLamp Is Nothing Then Return
                Select Case State
                    Case TunnelStates.Ready
                        ImgReadyLamp.Fill = New MyColor("#2BB24C")
                        LabReadyTunnel.Text = "隧道已就绪，可以和房主一起玩了"
                    Case TunnelStates.Disconnected
                        ImgReadyLamp.Fill = New MyColor("#F57A00")
                        LabReadyTunnel.Text = "隧道断开，正在重试……"
                    Case TunnelStates.Failed
                        ImgReadyLamp.Fill = New MyColor("#D82929")
                        LabReadyTunnel.Text = "隧道不可用：连不上房主的地址，确认房主的房间还开着（frpc 没被关掉）"
                    Case Else
                        ImgReadyLamp.Fill = New MyColor("#9C9C9C")
                        LabReadyTunnel.Text = "正在检测隧道……"
                End Select
                RefreshStatusPills()
            Catch ex As Exception
                Logger.Warn(ex, "更新隧道状态灯失败")
            End Try
        End Sub)
    End Sub

#End Region

#Region "完成页面 (Finished)"

    Private Sub SwitchToFinished(OldState As LinkStates)
        UpdatePanelVisibility()
        LabFinishTitle.Text = "房间已开启"
        LabFinishDesc.Text = "把邀请码发给朋友，对方在联机页粘贴并加入即可。"
        LabFinishInvite.Text = If(String.IsNullOrEmpty(InviteCode), "—", InviteCode)
        BtnFinishExit.Text = "关闭房间"
        BtnFinishCopy.Visibility = Visibility.Visible
        BtnFinishPing.Visibility = Visibility.Collapsed
        BtnFinishPlayer.Visibility = Visibility.Collapsed
        BtnFinishPort.Visibility = Visibility.Collapsed
        LabFinishPort.Visibility = Visibility.Collapsed
        BtnFinishIp.Visibility = Visibility.Visible
        LabFinishIp.Visibility = Visibility.Visible
        LabFinishIp.Text = PublicEndpoint
        HintFinish.Visibility = Visibility.Collapsed
        Copy()
    End Sub


    Private Sub BtnFinishExit_Click() Handles BtnFinishExit.Click
        TryExit(False, False)
    End Sub

    Private Sub ShowRoomPostcard() Handles BtnFinishPostcard.Click
        If LinkState = LinkStates.Finished Then InvitePostcard.Show(FrmMain, InviteCode, RoomGameVersion)
    End Sub

    Public Function TryExit(Silent As Boolean, Closing As Boolean) As Boolean
        If LinkState = LinkStates.Waiting OrElse LinkState = LinkStates.Failed Then Return False
        If LinkState = LinkStates.Ready Then
            '加入方没有需要关闭的房间：离开页面只停掉地址探测，回来再续上
            StopTunnelProbe()
            Return False
        End If
        If Not Silent Then
            If MyMsgBox("你确定要关闭联机房间吗？" & vbCrLf & "关闭后朋友将无法再进入。", "退出联机", "确定", "取消", IsWarn:=True) = 2 Then Return True
        End If
        ChangeState(LinkStates.Waiting)
        Return False
    End Function

    Private Sub Copy() Handles BtnFinishCopy.Click
        If String.IsNullOrEmpty(InviteCode) Then Return
        Dim CodeText As String = $"在 PCL 启动器中输入邀请码【{InviteCode}】，即可加入联机房间！"
        ClipboardSet(CodeText, False)
        Try
            Settings.Set("LinkLastAutoJoinInviteCode", CodeText)
        Catch ex As Exception
            '注册表写不进去不影响发码，忽略
            Logger.Warn(ex, "记录上一次邀请码失败")
        End Try
        Hint("已复制邀请码！", HintType.Green)
    End Sub

    Private Sub BtnFinishIp_MouseLeftButtonUp(sender As Object, e As MouseButtonEventArgs) Handles BtnFinishIp.MouseLeftButtonUp
        CopyPublicEndpoint()
    End Sub

    Private Sub BtnFinishCopyEndpoint_Click() Handles BtnFinishCopyEndpoint.Click
        CopyPublicEndpoint()
    End Sub

    Private Sub CopyPublicEndpoint()
        If String.IsNullOrEmpty(PublicEndpoint) Then Return
        ClipboardSet(PublicEndpoint, False)
        Hint("已复制服务器地址！", HintType.Green)
    End Sub

#End Region

    '===============================
    '  CE 风格状态标签与底部自有说明的交互
    '===============================

    Private Sub CardNetStatus_MouseLeftButtonUp(sender As Object, e As MouseButtonEventArgs) Handles CardNetStatus.MouseLeftButtonUp
        e.Handled = True
        RefreshStatusPills()
        Select Case LinkState
            Case LinkStates.Waiting
                Dim Config As LinkConfig = Nothing
                Try
                    Config = LinkConfig.Load()
                Catch ex As Exception
                    Logger.Warn(ex, "读取联机配置状态失败")
                End Try
                If Config IsNot Nothing AndAlso Config.Validate() Is Nothing Then
                    Hint("本机隧道配置完整；创建大厅时由 frpc 实际连接并校验。", HintType.Blue)
                Else
                    Hint("隧道尚未配置完整，请展开「联机设置」并打开隧道配置补全。", HintType.Red)
                End If
            Case LinkStates.Loading
                Hint("frpc 正在建立隧道，请稍候。", HintType.Blue)
            Case LinkStates.Ready
                Hint("就绪页的隧道状态每 2 秒自动探测一次。", HintType.Blue)
            Case LinkStates.Finished
                Hint("frpc 隧道在线，朋友可以用邀请码加入。", HintType.Green)
            Case Else
                Hint("隧道状态异常，请检查隧道配置后重新创建大厅。", HintType.Red)
        End Select
    End Sub

    '右上角 ChmlFrp 账号标签：未登录时走官方浏览器 OAuth；等待中可重开授权页；已登录时刷新资料
    Private Sub CardAccount_MouseLeftButtonUp(sender As Object, e As MouseButtonEventArgs) Handles CardAccount.MouseLeftButtonUp
        e.Handled = True
        Select Case ChmlAccountState
            Case ChmlAccountStates.Authorizing
                BeginChmlOAuthLogin()
            Case ChmlAccountStates.Loading
                Return
            Case ChmlAccountStates.Loaded
                RefreshChmlAccount(ShowHint:=True)
            Case Else
                BeginChmlOAuthLogin()
        End Select
    End Sub

    Private Sub BtnImportChmlTunnel_Click() Handles BtnImportChmlTunnel.Click
        If ChmlAccountState <> ChmlAccountStates.Loaded Then
            Hint("请先通过右上角的账号入口登录 ChmlFrp。", HintType.Blue)
            Return
        End If
        DetectChmlTunnel(ForceApply:=True, AutoOpenCreate:=False, Notify:=True)
    End Sub

    Private Sub BtnOpenTunnelSettings_Click() Handles BtnOpenTunnelSettings.Click
        FrmMain.PageChange(FormMain.PageType.Setup, FormMain.PageSubType.SetupLink)
    End Sub

    Private Sub BtnLinkTunnelSetup_Click() Handles BtnLinkTunnelSetup.Click
        FrmMain.PageChange(FormMain.PageType.Setup, FormMain.PageSubType.SetupLink)
    End Sub

    Private Sub BtnLinkFrp_Click() Handles BtnLinkFrp.Click
        OpenWebsite("https://github.com/fatedier/frp")
    End Sub

    Private Sub BtnLinkGuide_Click() Handles BtnLinkGuide.Click
        Dim Guide As String =
            "创建大厅：" & vbCrLf &
            "1、进入单人世界，按 Esc 选择「对局域网开放」，记下聊天栏显示的端口。" & vbCrLf &
            "2、回到联机页填写游戏端口，单击「创建」。" & vbCrLf &
            "3、frpc 提示房间已开启后，复制邀请码发给朋友。" & vbCrLf & vbCrLf &
            "加入大厅：" & vbCrLf &
            "1、把朋友发来的 LINK 邀请码粘贴到「加入大厅」，单击「加入」。" & vbCrLf &
            "2、按提示选择相同版本与整合包；开启自动进服时会自动启动并连接。" & vbCrLf & vbCrLf &
            "ChmlFrp 账号与隧道：" & vbCrLf &
            "1、右上角显示「未添加」时，点击它打开 ChmlFrp 官方授权页面；也可以先直接登录 ChmlFrp 官网。" & vbCrLf &
            "2、按浏览器页面提示登录并确认授权即可。登录成功后不需要复制或粘贴任何令牌，右上角会自动显示 ChmlFrp 用户名，并在下次打开时自动恢复。" & vbCrLf &
            "3、授权成功后会自动检测账号下的隧道：按官方返回顺序选择第一条已开启的可用 TCP 隧道，覆盖写入本机 Link.ini，并同步覆盖设置页的 frpc 隧道配置；每次打开联机页都会按当前已开启隧道重新填入。" & vbCrLf &
            "4、没有已开启的可用 TCP 隧道时，会自动打开 ChmlFrp 面板。按页顶黄色提示手动新建或开启一条 TCP 隧道（本地地址 127.0.0.1、本地端口 25565）；完成后切回 PCL 会自动重新检测并填入，不需要复制节点、端口或令牌。" & vbCrLf &
            "5、游戏里「对局域网开放」的实际端口如果不是隧道配置的本地端口，在创建大厅卡片的游戏端口里改成聊天栏显示的端口即可。"
        MyMsgBox(Guide, "联机须知", "知道了")
    End Sub

End Class
