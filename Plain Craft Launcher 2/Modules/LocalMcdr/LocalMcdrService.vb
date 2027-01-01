Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Net.Sockets
Imports System.Reflection
Imports System.Text
Imports System.Threading
Imports Newtonsoft.Json.Linq

''' <summary>
''' 应用级本地 MCDR 控制器。原生 MCDR 终端保持独立；这里只负责拉起、观察、配置与通过桥接插件请求优雅停止。
''' 所有字段变更都在 SyncLock 内，界面通过 Changed 事件回到 UI 线程读取快照。
''' </summary>
Public Class LocalMcdrService

    Private Const PluginFileName As String = "pcl_mcdr_bridge.py"
    Private Const BridgeResourceName As String = "PCL.LocalMcdrBridge.py"
    Private Const StartupTimeoutMs As Integer = 90000
    Private Const StopTimeoutMs As Integer = 45000

    Private Shared ReadOnly _Shared As New LocalMcdrService()
    Public Shared ReadOnly Property [Shared] As LocalMcdrService
        Get
            Return _Shared
        End Get
    End Property

    Public Event Changed As EventHandler(Of LocalMcdrChangedEventArgs)

    Private ReadOnly _Sync As New Object()
    Private _Config As LocalMcdrConfig = Nothing
    Private _Instances As New List(Of LocalMcdrInstance)
    Private _Snapshot As New LocalMcdrSnapshot()
    Private _Timer As Timer = Nothing
    Private _Started As Boolean = False
    Private _Polling As Integer = 0
    Private _StopRequested As Boolean = False
    Private _StartingTick As Integer = 0
    Private _StopTick As Integer = 0
    Private _ActiveRoot As String = ""
    Private _StopTimedOut As Boolean = False
    Private _Session As JObject = Nothing
    Private _LaunchPid As Integer = 0

    Private Sub New()
    End Sub

    Public Sub EnsureStarted()
        SyncLock _Sync
            If _Started Then Return
            _Started = True
            _Config = LocalMcdrConfigStore.LoadConfig()
            _Instances = LocalMcdrDiscovery.Discover(_Config.Root)
            If LocalMcdrDiscovery.FindSelected(_Instances, _Config.SelectedInstance) Is Nothing AndAlso _Instances.Count > 0 Then
                _Config.SelectedInstance = _Instances(0).RootPath
            End If
            _Timer = New Timer(AddressOf OnTimer, Nothing, 0, 1000)
        End SyncLock
    End Sub

    Public Function GetConfig() As LocalMcdrConfig
        EnsureStarted()
        SyncLock _Sync
            Return New LocalMcdrConfig With {.Root = _Config.Root, .SelectedInstance = _Config.SelectedInstance, .LaunchCommand = _Config.LaunchCommand}
        End SyncLock
    End Function

    Public Function GetInstances() As List(Of LocalMcdrInstance)
        EnsureStarted()
        SyncLock _Sync
            Return New List(Of LocalMcdrInstance)(_Instances)
        End SyncLock
    End Function

    Public Function GetSelectedInstance() As LocalMcdrInstance
        EnsureStarted()
        SyncLock _Sync
            Return LocalMcdrDiscovery.FindSelected(_Instances, _Config.SelectedInstance)
        End SyncLock
    End Function

    Public Function GetSnapshot() As LocalMcdrSnapshot
        EnsureStarted()
        SyncLock _Sync
            Return CopySnapshot(_Snapshot)
        End SyncLock
    End Function

    ''' <summary>创建本地房间前的即时 TCP 核验，不复用可能来自其他进程的监听状态。</summary>
    Public Function IsGamePortReachable(Port As Integer) As Boolean
        Return IsPortListening(Port)
    End Function

    ''' <summary>保存根目录、所选实例与可选启动命令。根目录允许暂时无效，扫描结果会如实显示。</summary>
    Public Function SavePreferences(Root As String, SelectedInstanceRoot As String, LaunchCommand As String) As String
        EnsureStarted()
        Dim NewRoot As String = LocalMcdrConfigStore.NormalizePath(Root)
        If NewRoot = "" Then Return "请输入有效的根目录路径。"
        SyncLock _Sync
            If _Snapshot.ProcessAlive OrElse _Snapshot.State <> LocalMcdrState.Stopped Then
                Return "当前有 MCDR 实例正在运行，请先停止后再更改根目录或实例。"
            End If
            _Config.Root = NewRoot
            _Config.LaunchCommand = If(LaunchCommand, "").Trim()
            _Instances = LocalMcdrDiscovery.Discover(NewRoot)
            Dim Chosen As LocalMcdrInstance = LocalMcdrDiscovery.FindSelected(_Instances, SelectedInstanceRoot)
            If Chosen Is Nothing AndAlso _Instances.Count > 0 Then Chosen = _Instances(0)
            _Config.SelectedInstance = If(Chosen Is Nothing, "", Chosen.RootPath)
            Try
                LocalMcdrConfigStore.SaveConfig(_Config)
            Catch ex As Exception
                Logger.Warn(ex, "保存本地 MCDR 配置失败")
                Return "保存配置失败：" & ex.Message
            End Try
            If Not Directory.Exists(NewRoot) Then Return "根目录不存在，已保存设置，请检查路径。"
            If _Instances.Count = 0 Then Return "根目录中未发现含 config.yml 的 MCDR 实例。"
        End SyncLock
        RaiseChanged()
        Return Nothing
    End Function

    ''' <summary>返回 Nothing 表示启动已提交；否则为可直接展示的原因。</summary>
    Public Function RequestStart() As String
        EnsureStarted()
        Dim Selected As LocalMcdrInstance = GetSelectedInstance()
        SyncLock _Sync
            If _Snapshot.State = LocalMcdrState.Starting OrElse _Snapshot.State = LocalMcdrState.Running OrElse _Snapshot.State = LocalMcdrState.Stopping Then
                Return "当前已有 MCDR 实例处于 " & StateText(_Snapshot.State) & " 状态。"
            End If
            If Selected Is Nothing Then Return "请先选择有效的 MCDR 实例。"
            If Not Directory.Exists(Selected.RootPath) OrElse Not File.Exists(Path.Combine(Selected.WorkingDirectory, "server.properties")) Then
                Return "所选实例缺少 config.yml、工作目录或 server.properties。"
            End If
            ' MCDR 仍在、只是内部游戏服务端已停止：请求桥接插件在原终端内重新启动。
            If _Snapshot.ProcessAlive AndAlso _Snapshot.State = LocalMcdrState.Stopped AndAlso _Session IsNot Nothing Then
                Try
                    LocalMcdrBridgeClient.Request(_Session, "POST", "/start")
                    _StopRequested = False
                    _StartingTick = Environment.TickCount
                    _StopTimedOut = False
                    _Snapshot.State = LocalMcdrState.Starting
                    _Snapshot.LastError = ""
                    RaiseChanged()
                    Return Nothing
                Catch ex As Exception
                    Return "请求已运行的 MCDR 启动游戏服务端失败：" & ex.Message
                End Try
            End If
            If IsPortListening(Selected.ServerPort) Then Return "本地端口 " & Selected.ServerPort & " 已被占用，请先停止占用它的服务端或选择其他实例。"
            Try
                DeployBridgePlugin(Selected)
            Catch ex As Exception
                Logger.Warn(ex, "部署 MCDR 桥接插件失败")
                Return "部署状态桥接插件失败：" & ex.Message
            End Try
            Dim Exe As String = "", Args As String = ""
            Dim ResolveError As String = ResolveLauncher(Selected, Exe, Args)
            If ResolveError IsNot Nothing Then Return ResolveError
            Try
                Dim Info As New ProcessStartInfo With {
                    .FileName = Exe,
                    .Arguments = Args,
                    .WorkingDirectory = Selected.RootPath,
                    .UseShellExecute = True,
                    .WindowStyle = ProcessWindowStyle.Normal
                }
                Dim Started As Process = Process.Start(Info)
                _LaunchPid = If(Started Is Nothing, 0, Started.Id)
            Catch ex As Exception
                Logger.Warn(ex, "启动 MCDR 终端失败")
                Return "启动 MCDR 终端失败：" & ex.Message
            End Try
            _Session = Nothing
            _ActiveRoot = Selected.RootPath
            _StopRequested = False
            _StopTimedOut = False
            _StartingTick = Environment.TickCount
            _Snapshot = New LocalMcdrSnapshot With {
                .State = LocalMcdrState.Starting,
                .InstanceRoot = Selected.RootPath,
                .InstanceName = Selected.Name,
                .ProcessAlive = True,
                .ManagedByPcl = True
            }
        End SyncLock
        RaiseChanged()
        Return Nothing
    End Function

    Public Function RequestStop() As String
        EnsureStarted()
        Dim Session As JObject
        SyncLock _Sync
            If _Snapshot.State = LocalMcdrState.Stopped OrElse _Snapshot.State = LocalMcdrState.Stopping Then Return Nothing
            Session = _Session
        End SyncLock
        If Session Is Nothing Then Return "状态桥接组件尚未连接，等待其就绪后再停止；也可在 MCDR 终端输入 stop。"
        Try
            LocalMcdrBridgeClient.Request(Session, "POST", "/stop", 1500)
        Catch ex As Exception
            Return "请求正常停止失败：" & ex.Message
        End Try
        SyncLock _Sync
            _StopRequested = True
            _StopTimedOut = False
            _StopTick = Environment.TickCount
            _Snapshot.State = LocalMcdrState.Stopping
            _Snapshot.LastError = ""
            _Snapshot.StopTimedOut = False
        End SyncLock
        RaiseChanged()
        Return Nothing
    End Function

    Public Function ForceStop() As String
        EnsureStarted()
        Dim Pid As Integer = 0
        SyncLock _Sync
            If Not _StopTimedOut OrElse _Session Is Nothing Then Return "仅可在正常停止超时后使用强制结束。"
            Pid = _Session.Value(Of Integer)("pid")
        End SyncLock
        Try
            Dim Info As New ProcessStartInfo("taskkill.exe", "/PID " & Pid & " /T /F") With {
                .UseShellExecute = False,
                .CreateNoWindow = True
            }
            Dim Killer = Process.Start(Info)
            If Killer IsNot Nothing Then Killer.WaitForExit(3000)
            Return Nothing
        Catch ex As Exception
            Return "强制结束失败：" & ex.Message
        End Try
    End Function

    Private Sub OnTimer(State As Object)
        If Interlocked.Exchange(_Polling, 1) = 1 Then Return
        Try
            PollOnce()
        Catch ex As Exception
            Logger.Warn(ex, "轮询本地 MCDR 状态失败")
        Finally
            Interlocked.Exchange(_Polling, 0)
        End Try
    End Sub

    Private Sub PollOnce()
        Dim Session As JObject = Nothing
        Dim SessionInstance As LocalMcdrInstance = Nothing
        Dim NewSnapshot As LocalMcdrSnapshot = Nothing
        Dim ShouldRaise As Boolean = False
        SyncLock _Sync
            If Not _Started Then Return
            Dim Candidates As New List(Of LocalMcdrInstance)
            If _Snapshot.ProcessAlive Then
                Dim Active = LocalMcdrDiscovery.FindSelected(_Instances, _ActiveRoot)
                If Active IsNot Nothing Then Candidates.Add(Active)
            End If
            Dim Chosen = LocalMcdrDiscovery.FindSelected(_Instances, _Config.SelectedInstance)
            If Chosen IsNot Nothing AndAlso Not Candidates.Contains(Chosen) Then Candidates.Add(Chosen)
            For Each Item In _Instances
                If Not Candidates.Contains(Item) Then Candidates.Add(Item)
            Next
            For Each Candidate In Candidates
                Dim Found = ReadSession(Candidate)
                If Found IsNot Nothing Then
                    Session = Found
                    SessionInstance = Candidate
                    Exit For
                End If
            Next
            If Session Is Nothing Then
                Dim LaunchAlive As Boolean = _LaunchPid = 0 OrElse IsProcessAlive(_LaunchPid)
                If _Snapshot.ProcessAlive AndAlso _StopRequested Then
                    _StopRequested = False
                    _StopTimedOut = False
                    _Session = Nothing
                    _ActiveRoot = ""
                    _LaunchPid = 0
                    _Snapshot = New LocalMcdrSnapshot With {.State = LocalMcdrState.Stopped, .LastError = ""}
                    ShouldRaise = True
                ElseIf _Snapshot.ProcessAlive AndAlso LaunchAlive AndAlso _StartingTick <> 0 AndAlso Environment.TickCount - _StartingTick < StartupTimeoutMs Then
                    ' 刚拉起，插件尚未写出会话；保持启动中。
                ElseIf _Snapshot.ProcessAlive Then
                    Dim Reason As String = If(LaunchAlive, "MCDR 终端已拉起，但状态桥接在 90 秒内没有连接。请查看黑色终端输出。", "MCDR 启动进程已提前退出，未能连接状态桥接。请查看终端输出或启动命令。")
                    _Snapshot = New LocalMcdrSnapshot With {.State = LocalMcdrState.Stopped, .LastError = Reason}
                    _StartingTick = 0
                    _ActiveRoot = ""
                    _LaunchPid = 0
                    ShouldRaise = True
                ElseIf _Snapshot.State <> LocalMcdrState.Stopped OrElse _Snapshot.LastError <> "" OrElse _Snapshot.ProcessAlive Then
                    _Snapshot = New LocalMcdrSnapshot With {.State = LocalMcdrState.Stopped}
                    _LaunchPid = 0
                    ShouldRaise = True
                End If
                If ShouldRaise Then RaiseChanged()
                Return
            End If
            Dim Pid As Integer = Session.Value(Of Integer)("pid")
            If Not IsProcessAlive(Pid) Then
                _Session = Nothing
                _StopRequested = False
                _StopTimedOut = False
                _StartingTick = 0
                _ActiveRoot = ""
                _LaunchPid = 0
                _Snapshot = New LocalMcdrSnapshot With {.State = LocalMcdrState.Stopped}
                RaiseChanged()
                Return
            End If
            Dim Base As New LocalMcdrSnapshot With {
                .InstanceRoot = SessionInstance.RootPath,
                .InstanceName = SessionInstance.Name,
                .ProcessAlive = True,
                .ManagedByPcl = (_ActiveRoot = SessionInstance.RootPath),
                .BridgeVersion = If(Session.Value(Of String)("version"), "")
            }
            Dim Reply As JObject = Nothing
            Try
                Reply = LocalMcdrBridgeClient.Request(Session, "GET", "/status")
            Catch ex As Exception
                Base.State = If(_StopRequested, LocalMcdrState.Stopping, LocalMcdrState.Starting)
                If Environment.TickCount - _StartingTick > StartupTimeoutMs Then Base.LastError = "桥接插件已出现，但暂时没有回应状态请求。"
            End Try
            If Reply IsNot Nothing Then
                Dim Phase As String = If(Reply.Value(Of String)("state"), "")
                Select Case Phase
                    Case "running"
                        Base.State = LocalMcdrState.Running
                    Case "stopping"
                        Base.State = LocalMcdrState.Stopping
                        _StopRequested = True
                    Case "starting"
                        Base.State = LocalMcdrState.Starting
                    Case Else
                        Base.State = LocalMcdrState.Stopped
                End Select
                If _StopRequested AndAlso Phase <> "stopped" Then Base.State = LocalMcdrState.Stopping
                If Phase = "running" Then
                    Base.Mspt = ReadNullableDouble(Reply("mspt"))
                    Base.Tps = ReadNullableDouble(Reply("tps"))
                    Base.Players = ReadNullableInteger(Reply("players"))
                    If Base.Players.HasValue Then Base.PlayersObservedAtLocal = DateTime.Now
                    Dim Stamp As Long = 0
                    If Reply("sampled_at_ms") IsNot Nothing AndAlso Long.TryParse(Reply("sampled_at_ms").ToString(), Stamp) AndAlso Stamp > 0 Then
                        Try
                            Base.SampledAtLocal = DateTimeOffset.FromUnixTimeMilliseconds(Stamp).LocalDateTime
                        Catch
                        End Try
                    End If
                End If
            End If
            If _StopRequested Then
                If Environment.TickCount - _StopTick > StopTimeoutMs Then _StopTimedOut = True
                Base.State = LocalMcdrState.Stopping
                Base.StopTimedOut = _StopTimedOut
            Else
                _StopTimedOut = False
            End If
            _Session = Session
            _ActiveRoot = SessionInstance.RootPath
            If Base.State = LocalMcdrState.Running OrElse Base.State = LocalMcdrState.Starting Then _StartingTick = 0
            ShouldRaise = Not SameSnapshot(_Snapshot, Base)
            _Snapshot = Base
        End SyncLock
        If ShouldRaise Then RaiseChanged()
    End Sub

    Private Function ReadSession(Instance As LocalMcdrInstance) As JObject
        Try
            Dim SessionPath As String = Path.Combine(Instance.RootPath, ".pcl_mcdr\session.json")
            If Not IO.File.Exists(SessionPath) Then Return Nothing
            Dim Data = JObject.Parse(IO.File.ReadAllText(SessionPath, Encoding.UTF8))
            Dim Version As Integer = Data.Value(Of Integer)("protocol")
            If Version <> 1 Then Return Nothing
            If Not String.Equals(LocalMcdrConfigStore.NormalizePath(Data.Value(Of String)("root")), LocalMcdrConfigStore.NormalizePath(Instance.RootPath), StringComparison.OrdinalIgnoreCase) Then Return Nothing
            If Not IsProcessAlive(Data.Value(Of Integer)("pid")) Then Return Nothing
            Return Data
        Catch
            Return Nothing
        End Try
    End Function

    Private Sub DeployBridgePlugin(Instance As LocalMcdrInstance)
        Dim Folder As String = Path.Combine(Instance.RootPath, "plugins")
        Directory.CreateDirectory(Folder)
        Dim Target As String = Path.Combine(Folder, PluginFileName)
        Dim Assembly = System.Reflection.Assembly.GetExecutingAssembly()
        Using Stream = Assembly.GetManifestResourceStream(BridgeResourceName)
            If Stream Is Nothing Then Throw New InvalidOperationException("PCL 内嵌的 MCDR 状态桥接资源缺失")
            Using Reader As New StreamReader(Stream, Encoding.UTF8)
                Dim Source As String = Reader.ReadToEnd()
                If Source.IndexOf("# PCL-MCDR-BRIDGE", StringComparison.Ordinal) <> 0 Then Throw New InvalidOperationException("MCDR 状态桥接资源校验失败")
                If IO.File.Exists(Target) Then
                    Dim Existing As String = IO.File.ReadAllText(Target, Encoding.UTF8)
                    If String.Equals(Existing, Source, StringComparison.Ordinal) Then Return
                    If Existing.IndexOf("# PCL-MCDR-BRIDGE", StringComparison.Ordinal) <> 0 Then Throw New InvalidOperationException("plugins 目录中已有同名但非 PCL 管理的文件")
                End If
                IO.File.WriteAllText(Target, Source, New UTF8Encoding(False))
            End Using
        End Using
    End Sub

    Private Function ResolveLauncher(Instance As LocalMcdrInstance, ByRef Exe As String, ByRef Args As String) As String
        Dim Command As String = If(_Config.LaunchCommand, "").Trim()
        If Command <> "" Then
            If Command.StartsWith("""") Then
                Dim EndAt As Integer = Command.IndexOf(""""c, 1)
                If EndAt <= 1 Then Return "启动命令格式有误。"
                Exe = Command.Substring(1, EndAt - 1)
                Args = Command.Substring(EndAt + 1).Trim()
            Else
                Dim Split As Integer = Command.IndexOf(" "c)
                Exe = If(Split < 0, Command, Command.Substring(0, Split))
                Args = If(Split < 0, "", Command.Substring(Split + 1).Trim())
            End If
            If Not Path.IsPathRooted(Exe) Then
                Dim Found As String = FindOnPath(Exe)
                If Found = "" Then Return "找不到启动程序 " & Exe & "，请检查启动命令或 PATH。"
                Exe = Found
            ElseIf Not File.Exists(Exe) Then
                Return "启动程序不存在：" & Exe
            End If
            If Args = "" Then Args = "start"
            Return Nothing
        End If
        Dim OnPath As String = FindOnPath("mcdreforged.exe")
        If OnPath <> "" Then
            Exe = OnPath
            Args = "start"
            Return Nothing
        End If
        Dim LocalScripts As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs\Python")
        If Directory.Exists(LocalScripts) Then
            For Each Item In Directory.GetFiles(LocalScripts, "mcdreforged.exe", SearchOption.AllDirectories)
                Exe = Item
                Args = "start"
                Return Nothing
            Next
        End If
        Return "未找到 mcdreforged.exe。请确认已安装 MCDR 并在面板的启动命令中填写其完整路径。"
    End Function

    Private Function FindOnPath(Name As String) As String
        Dim PathValue As String = Environment.GetEnvironmentVariable("PATH")
        If String.IsNullOrEmpty(PathValue) Then Return ""
        For Each Folder In PathValue.Split(";"c)
            Try
                Dim Candidate As String = Path.Combine(Folder.Trim().Trim(""""c), Name)
                If File.Exists(Candidate) Then Return Candidate
            Catch
            End Try
        Next
        Return ""
    End Function

    Private Function IsPortListening(Port As Integer) As Boolean
        Try
            Using Client As New TcpClient()
                Dim Work = Client.ConnectAsync("127.0.0.1", Port)
                If Not Work.Wait(180) Then Return False
                Return Client.Connected
            End Using
        Catch
            Return False
        End Try
    End Function

    Private Function IsProcessAlive(Pid As Integer) As Boolean
        If Pid <= 0 Then Return False
        Try
            Using Item As Process = Process.GetProcessById(Pid)
                Return Not Item.HasExited
            End Using
        Catch
            Return False
        End Try
    End Function

    Private Function ReadNullableDouble(Value As JToken) As Double?
        If Value Is Nothing OrElse Value.Type = JTokenType.Null OrElse Value.Type = JTokenType.Undefined Then Return Nothing
        Try
            Return Value.Value(Of Double)()
        Catch
            Return Nothing
        End Try
    End Function

    Private Function ReadNullableInteger(Value As JToken) As Integer?
        If Value Is Nothing OrElse Value.Type = JTokenType.Null OrElse Value.Type = JTokenType.Undefined Then Return Nothing
        Try
            Return Value.Value(Of Integer)()
        Catch
            Return Nothing
        End Try
    End Function

    Private Function SameSnapshot(A As LocalMcdrSnapshot, B As LocalMcdrSnapshot) As Boolean
        Return A.State = B.State AndAlso A.InstanceRoot = B.InstanceRoot AndAlso A.ProcessAlive = B.ProcessAlive AndAlso A.ManagedByPcl = B.ManagedByPcl AndAlso A.Mspt = B.Mspt AndAlso A.Tps = B.Tps AndAlso A.Players = B.Players AndAlso A.SampledAtLocal = B.SampledAtLocal AndAlso A.PlayersObservedAtLocal = B.PlayersObservedAtLocal AndAlso A.LastError = B.LastError AndAlso A.StopTimedOut = B.StopTimedOut
    End Function

    Private Function CopySnapshot(A As LocalMcdrSnapshot) As LocalMcdrSnapshot
        Return New LocalMcdrSnapshot With {
            .State = A.State, .InstanceRoot = A.InstanceRoot, .InstanceName = A.InstanceName, .ProcessAlive = A.ProcessAlive,
            .ManagedByPcl = A.ManagedByPcl, .Mspt = A.Mspt, .Tps = A.Tps, .Players = A.Players,
            .SampledAtLocal = A.SampledAtLocal, .PlayersObservedAtLocal = A.PlayersObservedAtLocal, .LastError = A.LastError, .BridgeVersion = A.BridgeVersion, .StopTimedOut = A.StopTimedOut
        }
    End Function

    Private Sub RaiseChanged()
        Try
            RaiseEvent Changed(Me, New LocalMcdrChangedEventArgs())
        Catch ex As Exception
            Logger.Warn(ex, "通知本地 MCDR 界面失败")
        End Try
    End Sub

    Public Shared Function StateText(State As LocalMcdrState) As String
        Select Case State
            Case LocalMcdrState.Starting : Return "启动中"
            Case LocalMcdrState.Running : Return "运行中"
            Case LocalMcdrState.Stopping : Return "停止中"
            Case Else : Return "已停止"
        End Select
    End Function

End Class
