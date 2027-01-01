Imports System.Linq
Imports System.Windows.Media

''' <summary>本地 MCDR 控制面板。只负责 PCL 界面；原生 MCDR 控制台始终在独立黑色终端中。</summary>
Public Class LocalMcdrPanelView
    Public Event CloseRequested As Action
    Public Event RoomCreateRequested As Action
    Public Event RoomCloseRequested As Action
    Public Event RoomPostcardRequested As Action

    Private ReadOnly Service As LocalMcdrService = LocalMcdrService.Shared
    Private _Active As Boolean = False
    Private _Updating As Boolean = False
    Private _Room As LocalMcdrRoomSnapshot = Nothing

    Public Sub New()
        InitializeComponent()
        AddHandler Service.Changed, AddressOf Service_Changed
    End Sub

    Public Sub ActivateView()
        _Active = True
        Service.EnsureStarted()
        LoadPreferences()
        RefreshUi()
        RefreshRoomUi()
    End Sub

    Public Sub DeactivateView()
        _Active = False
        HintMain.Visibility = Visibility.Collapsed
    End Sub

    Public Sub SetRoomSnapshot(Value As LocalMcdrRoomSnapshot)
        _Room = Value
        RefreshRoomUi()
    End Sub

    Public Sub ShowMessage(Text As String, Optional IsError As Boolean = False)
        If Dispatcher.CheckAccess Then
            HintMain.Theme = If(IsError, MyHint.Themes.Red, MyHint.Themes.Blue)
            HintMain.Text = Text
            HintMain.Visibility = If(String.IsNullOrEmpty(Text), Visibility.Collapsed, Visibility.Visible)
        Else
            Dispatcher.BeginInvoke(Sub() ShowMessage(Text, IsError))
        End If
    End Sub

    Private Sub Service_Changed(sender As Object, e As EventArgs)
        Dispatcher.BeginInvoke(Sub()
                                   If _Active Then RefreshUi()
                               End Sub)
    End Sub

    Private Sub LoadPreferences()
        If Not Dispatcher.CheckAccess Then Return
        _Updating = True
        Try
            Dim Config = Service.GetConfig()
            Dim Instances = Service.GetInstances()
            TxtRoot.Text = Config.Root
            TxtLaunch.Text = Config.LaunchCommand
            CmbInstances.ItemsSource = Instances.Select(Function(Item) Item.DisplayName).ToList()
            Dim Selected As Integer = -1
            For Index As Integer = 0 To Instances.Count - 1
                If String.Equals(Instances(Index).RootPath, Config.SelectedInstance, StringComparison.OrdinalIgnoreCase) Then
                    Selected = Index
                    Exit For
                End If
            Next
            CmbInstances.SelectedIndex = Selected
        Finally
            _Updating = False
        End Try
    End Sub

    Private Function SelectedInstance() As LocalMcdrInstance
        Dim Instances = Service.GetInstances()
        If CmbInstances.SelectedIndex < 0 OrElse CmbInstances.SelectedIndex >= Instances.Count Then Return Nothing
        Return Instances(CmbInstances.SelectedIndex)
    End Function

    Private Function ApplyPreferences() As String
        Dim Item = SelectedInstance()
        Return Service.SavePreferences(TxtRoot.Text, If(Item Is Nothing, "", Item.RootPath), TxtLaunch.Text)
    End Function

    Private Sub RefreshUi()
        If Not Dispatcher.CheckAccess Then Return
        Dim Snap = Service.GetSnapshot()
        Dim Selected = SelectedInstance()
        Dim Locked As Boolean = Snap.ProcessAlive OrElse Snap.State <> LocalMcdrState.Stopped
        TxtRoot.IsEnabled = Not Locked
        TxtLaunch.IsEnabled = Not Locked
        BtnBrowse.IsEnabled = Not Locked
        BtnSave.IsEnabled = Not Locked
        CmbInstances.IsEnabled = Not Locked

        LabState.Text = LocalMcdrService.StateText(Snap.State)
        Select Case Snap.State
            Case LocalMcdrState.Running
                DotState.Fill = New SolidColorBrush(Color.FromRgb(&H2E, &H9D, &H52))
            Case LocalMcdrState.Starting
                DotState.Fill = New SolidColorBrush(Color.FromRgb(&HDF, &H9B, &H2D))
            Case LocalMcdrState.Stopping
                DotState.Fill = New SolidColorBrush(Color.FromRgb(&HD9, &H53, &H4F))
            Case Else
                DotState.Fill = New SolidColorBrush(Color.FromRgb(&H9C, &H9C, &H9C))
        End Select
        BtnStart.IsEnabled = Snap.State = LocalMcdrState.Stopped AndAlso Selected IsNot Nothing
        BtnStop.IsEnabled = Snap.State = LocalMcdrState.Running OrElse Snap.State = LocalMcdrState.Starting
        BtnStop.Visibility = If(Snap.State = LocalMcdrState.Stopping OrElse Snap.State = LocalMcdrState.Stopped, Visibility.Collapsed, Visibility.Visible)
        BtnForce.Visibility = If(Snap.StopTimedOut, Visibility.Visible, Visibility.Collapsed)

        If Locked AndAlso Not String.IsNullOrEmpty(Snap.InstanceName) Then
            LabProcessDetail.Text = Snap.InstanceName & " · 进程 " & If(Snap.ProcessAlive, "存活", "已退出") & If(Snap.ManagedByPcl, " · 由 PCL 拉起", " · 外部启动") & " · 原生控制台独立运行"
        ElseIf Snap.State = LocalMcdrState.Starting Then
            LabProcessDetail.Text = "已拉起 MCDR 终端，正在等待服务端加载完成……"
        ElseIf Snap.State = LocalMcdrState.Stopping Then
            LabProcessDetail.Text = "正在保存世界并停止服务端与 MCDR 终端……"
        ElseIf Snap.State = LocalMcdrState.Running Then
            LabProcessDetail.Text = "Minecraft 服务端已就绪，请在独立黑色 MCDR 终端中直接输入原生命令。"
        Else
            LabProcessDetail.Text = "启动时将在独立黑色终端中运行原生 MCDR，可继续直接输入命令。"
        End If
        If Not String.IsNullOrEmpty(Snap.LastError) Then LabProcessDetail.Text = Snap.LastError

        If Selected IsNot Nothing Then
            LabInstanceInfo.Text = "端口 " & Selected.ServerPort & " · " & If(Selected.IsFabric, "Fabric", "默认加载器") & " · Mod 指纹 " & LocalMcdrLinkProfile.ComputeModHash(Selected)
        Else
            LabInstanceInfo.Text = If(Locked, "当前运行实例与正在编辑的根目录不同。", "未发现可用实例，请检查根目录。")
        End If

        Dim Fresh As Boolean = Snap.State = LocalMcdrState.Running AndAlso Snap.SampledAtLocal.HasValue AndAlso DateTime.Now - Snap.SampledAtLocal.Value <= TimeSpan.FromSeconds(3)
        Dim PlayersFresh As Boolean = Snap.State = LocalMcdrState.Running AndAlso Snap.PlayersObservedAtLocal.HasValue AndAlso DateTime.Now - Snap.PlayersObservedAtLocal.Value <= TimeSpan.FromSeconds(3)
        LabMspt.Text = If(Fresh AndAlso Snap.Mspt.HasValue, Snap.Mspt.Value.ToString("0.0"), "—")
        LabTps.Text = If(Fresh AndAlso Snap.Tps.HasValue, Snap.Tps.Value.ToString("0.0"), "—")
        LabPlayers.Text = If(PlayersFresh AndAlso Snap.Players.HasValue, Snap.Players.Value.ToString(), "—")
        If Snap.State = LocalMcdrState.Running AndAlso Fresh Then
            LabUpdated.Text = "最近采样 " & Snap.SampledAtLocal.Value.ToString("HH:mm:ss") & " · 桥接 v" & If(String.IsNullOrEmpty(Snap.BridgeVersion), "?", Snap.BridgeVersion) & " · 每秒刷新，过期样本自动隐藏。"
        ElseIf Snap.State = LocalMcdrState.Running AndAlso PlayersFresh Then
            LabUpdated.Text = "在线人数已更新；MSPT/TPS 等待可用的 tick 采样，过期数据自动隐藏。"
        ElseIf Snap.State = LocalMcdrState.Running Then
            LabUpdated.Text = "服务端正在运行，正在等待可用的 tick 与玩家采样……"
        Else
            LabUpdated.Text = "仅在服务端就绪后显示实时样本；停止、启动或停止中显示为 —。"
        End If
    End Sub

    Private Sub RefreshRoomUi()
        If Not Dispatcher.CheckAccess Then
            Dispatcher.BeginInvoke(Sub() RefreshRoomUi())
            Return
        End If
        If _Room Is Nothing Then Return
        LabRoomTitle.Text = _Room.Headline
        LabRoomDetail.Text = _Room.Detail
        PanInvite.Visibility = If(String.IsNullOrEmpty(_Room.InviteCode), Visibility.Collapsed, Visibility.Visible)
        LabInvite.Text = _Room.InviteCode
        BtnCreateRoom.IsEnabled = _Room.CanCreate
        BtnCreateRoom.Visibility = If(_Room.InviteCode <> "" OrElse _Room.IsLoading OrElse _Room.CanClose, Visibility.Collapsed, Visibility.Visible)
        BtnCopyInvite.Visibility = If(_Room.InviteCode <> "", Visibility.Visible, Visibility.Collapsed)
        BtnPostcard.Visibility = BtnCopyInvite.Visibility
        BtnCloseRoom.Visibility = If(_Room.CanClose, Visibility.Visible, Visibility.Collapsed)
    End Sub

    Private Sub BtnBack_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnBack.Click
        RaiseEvent CloseRequested()
    End Sub

    Private Sub BtnBrowse_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnBrowse.Click
        Dim Result = Dialogs.SelectFolder("选择 MCDR 根目录或单个实例目录", False).FirstOrDefault()
        If Not String.IsNullOrEmpty(Result) Then
            TxtRoot.Text = Result
            SaveAndReload()
        End If
    End Sub

    Private Sub BtnSave_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnSave.Click
        SaveAndReload()
    End Sub

    Private Sub SaveAndReload()
        Dim ErrorText As String = ApplyPreferences()
        LoadPreferences()
        RefreshUi()
        ShowMessage(If(ErrorText Is Nothing, "已保存 MCDR 配置。", ErrorText), ErrorText IsNot Nothing)
    End Sub

    Private Sub CmbInstances_SelectionChanged(sender As Object, e As SelectionChangedEventArgs) Handles CmbInstances.SelectionChanged
        If _Updating OrElse Not _Active Then Return
        RefreshUi()
    End Sub

    Private Sub BtnStart_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnStart.Click
        Dim PrefError As String = ApplyPreferences()
        If PrefError IsNot Nothing Then
            ShowMessage(PrefError, True)
            Return
        End If
        LoadPreferences()
        Dim ErrorText As String = Service.RequestStart()
        RefreshUi()
        If ErrorText IsNot Nothing Then ShowMessage(ErrorText, True) Else ShowMessage("正在启动 MCDR，请留意弹出的独立黑色终端。", False)
    End Sub

    Private Sub BtnStop_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnStop.Click
        Dim ErrorText As String = Service.RequestStop()
        RefreshUi()
        If ErrorText IsNot Nothing Then ShowMessage(ErrorText, True) Else ShowMessage("已请求 MCDR 正常停止，等待世界保存与终端退出…", False)
    End Sub

    Private Sub BtnForce_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnForce.Click
        If MyMsgBox("正常停止已超时。强制结束可能丢失尚未保存的世界进度。" & vbCrLf & "确定结束这个已由 PCL 核验的 MCDR 进程树吗？", "强制结束 MCDR", "确定", "取消", IsWarn:=True) = 2 Then Return
        Dim ErrorText As String = Service.ForceStop()
        RefreshUi()
        If ErrorText IsNot Nothing Then ShowMessage(ErrorText, True)
    End Sub

    Private Sub BtnCreateRoom_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnCreateRoom.Click
        RaiseEvent RoomCreateRequested()
    End Sub

    Private Sub BtnCloseRoom_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnCloseRoom.Click
        RaiseEvent RoomCloseRequested()
    End Sub

    Private Sub BtnPostcard_Click() Handles BtnPostcard.Click
        RaiseEvent RoomPostcardRequested()
    End Sub

    Private Sub BtnCopyInvite_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnCopyInvite.Click
        If _Room Is Nothing OrElse String.IsNullOrEmpty(_Room.InviteCode) Then Return
        Dim CodeText As String = "在 PCL 启动器中输入邀请码【" & _Room.InviteCode & "】，即可加入联机房间！"
        ClipboardSet(CodeText, False)
        EarlierInviteRemembered(CodeText)
        ShowMessage("已复制 LINK 邀请码。", False)
    End Sub

    Private Sub EarlierInviteRemembered(CodeText As String)
        Try
            Settings.Set("LinkLastAutoJoinInviteCode", CodeText)
        Catch ex As Exception
            Logger.Warn(ex, "记录上一次邀请码失败")
        End Try
    End Sub

End Class
