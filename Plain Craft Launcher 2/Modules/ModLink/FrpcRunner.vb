Imports System.Diagnostics
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Threading

''' <summary>
''' 上游 frpc 后端（路线 A）。
''' 隧道由用户在面板预先建好，远程端口固定，因此公网地址直接由配置算出，不等日志。
''' 日志只用于三态判定：就绪 / 失败 / 进程退出；顺带解析地址做兜底。
''' </summary>
Public Class FrpcRunner
    Implements ILinkRunner

    Private ReadOnly Config As LinkConfig
    Private Core As Process
    Private Job As ProcessJob
    Private IsStopping As Boolean
    Private HasCounted As Boolean

    ''' <summary>当前有多少个 frpc 由 PCL 拉着（用于避免同时开房 + 测试互相抢隧道）。</summary>
    Public Shared ActiveCount As Integer = 0
    Private EndpointCache As String = Nothing
    Private HasReady As Boolean
    Private HasFailed As Boolean
    Private ReadOnly RecentLog As New Queue(Of String)(16)

    Public Property OnReady As Action(Of String) Implements ILinkRunner.OnReady
    Public Property OnFail As Action(Of Exception) Implements ILinkRunner.OnFail

    ''' <summary>日志里出现过的公网地址（兜底；正常情况下与配置一致）。</summary>
    Public Property LoggedEndpoint As String = Nothing
    ''' <summary>日志已出现 start proxy success，即隧道真正建立（地址本身不等这个）。</summary>
    Public Property ProxyStarted As Boolean = False

    Public Sub New(Config As LinkConfig)
        Me.Config = Config
    End Sub

    Public Function GetEndpoint() As String Implements ILinkRunner.GetEndpoint
        Return EndpointCache
    End Function

    Public Sub Start() Implements ILinkRunner.Start
        HasCounted = False
        IsStopping = False
        ProxyStarted = False
        HasReady = False
        HasFailed = False
        EndpointCache = Nothing
        Try
            Dim ConfigError As String = Config.Validate()
            If ConfigError IsNot Nothing Then Throw New Exception($"$联机配置有误：{ConfigError}")
            Dim Exe As String = Config.GetExeFullPath()
            ' 首次运行：没有 frpc.exe 就自动下载官方发行包并校验哈希（不随仓库分发第三方二进制）
            FrpcInstaller.Ensure(Config)
            If Not File.Exists(Exe) Then
                Throw New Exception($"$找不到 frpc：{Exe}{vbCrLf}请把 frpc.exe 放到该路径，或在联机设置里改成正确位置。")
            End If
            WriteFrpcConfig()
            Logger.Info($"正在启动 frpc：{Exe}，节点 {Config.ServerAddr}:{Config.ServerPort}，远程端口 {Config.RemotePort}，密钥 {Config.GetMaskedToken()}")
            Dim Info As New ProcessStartInfo With {
                .FileName = Exe,
                .Arguments = $"-c ""{LinkConfig.FrpcConfigPath}""",
                .UseShellExecute = False,
                .CreateNoWindow = True,
                .WorkingDirectory = LinkConfig.ConfigFolder,
                .RedirectStandardOutput = True,
                .RedirectStandardError = True,
                .StandardOutputEncoding = Encoding.UTF8,
                .StandardErrorEncoding = Encoding.UTF8
            }
            Core = New Process With {.StartInfo = Info, .EnableRaisingEvents = True}
            AddHandler Core.OutputDataReceived, Sub(s, e) HandleLine(e.Data)
            AddHandler Core.ErrorDataReceived, Sub(s, e) HandleLine(e.Data)
            Core.Start()
            ActiveCount += 1
            HasCounted = True
            '放进 Job Object：PCL 被强杀/崩溃时 frpc 不会变成孤儿占着隧道
            Job = ProcessJob.Attach(Core)
            Core.BeginOutputReadLine()
            Core.BeginErrorReadLine()
            ' 地址由配置直接给出，不等日志
            EndpointCache = Config.GetEndpoint()
            RaiseReady()
            ' 只负责监视退出
            RunInNewThread(
            Sub()
                Try
                    Core.WaitForExit()
                    If Not HasFailed Then
                        RaiseFail(New Exception($"$frpc 已退出（代码 {Core.ExitCode}）{vbCrLf}{GetRecentLog()}"))
                    End If
                Catch ex As Exception
                    Logger.Warn(ex, "等待 frpc 退出失败")
                End Try
            End Sub, "Link Frpc Watch")
        Catch ex As Exception
            '启动过程中出错：把可能已创建的进程/作业收干净，避免留下半启动的 frpc
            Try
                If Core IsNot Nothing Then
                    If Not Core.HasExited Then Core.Kill()
                    Core.Dispose()
                End If
            Catch
            End Try
            If Job IsNot Nothing Then
                Job.Dispose()
                Job = Nothing
            End If
            Core = Nothing
            If HasCounted Then
                ActiveCount -= 1
                HasCounted = False
            End If
            RaiseFail(ex)
        End Try
    End Sub

    Public Sub [Stop]() Implements ILinkRunner.Stop
        If IsStopping Then Return
        IsStopping = True
        HasFailed = True '避免停止时再触发一次 OnFail
        Try
            If Core IsNot Nothing Then
                If Not Core.HasExited Then
                    Dim Pid As Integer = Core.Id
                    Logger.Info($"停止 frpc，PID：{Pid}")
                    Core.Kill()
                    If Not Core.WaitForExit(3000) Then
                        '兜底：整棵进程树强杀，避免留下孤儿进程
                        Logger.Warn($"frpc {Pid} 未在 3 秒内退出，改用 taskkill /T /F")
                        Try
                            Dim Killer As Process = Process.Start(New ProcessStartInfo With {
                                .FileName = "taskkill.exe",
                                .Arguments = $"/PID {Pid} /T /F",
                                .UseShellExecute = False,
                                .CreateNoWindow = True})
                            Killer?.WaitForExit(3000)
                        Catch exx As Exception
                            Logger.Warn(exx, $"强制结束 frpc {Pid} 失败")
                        End Try
                    End If
                End If
                Core.Dispose()
                Core = Nothing
            End If
        Catch ex As Exception
            Logger.Warn(ex, "停止 frpc 失败")
        Finally
            EndpointCache = Nothing
            ProxyStarted = False
            HasReady = False
            If Job IsNot Nothing Then
                Job.Dispose()
                Job = Nothing
            End If
            If HasCounted Then
                ActiveCount -= 1
                HasCounted = False
            End If
        End Try
    End Sub

    ''' <summary>
    ''' 生成 frpc.toml。密钥只写入文件，不进日志。
    ''' </summary>
    Private Sub WriteFrpcConfig()
        Directory.CreateDirectory(LinkConfig.ConfigFolder)
        Dim Text As New StringBuilder
        Text.AppendLine($"serverAddr = ""{Config.ServerAddr.Trim()}""")
        Text.AppendLine($"serverPort = {Config.ServerPort}")
        If Not String.IsNullOrWhiteSpace(Config.User) Then Text.AppendLine($"user = ""{Config.User.Trim()}""")
        If Not String.IsNullOrWhiteSpace(Config.DnsServer) Then Text.AppendLine($"dnsServer = ""{Config.DnsServer.Trim()}""")
        Text.AppendLine("auth.method = ""token""")
        Text.AppendLine($"auth.token = ""{Config.Token.Trim()}""")
        Text.AppendLine("log.level = ""info""")
        Text.AppendLine("log.disablePrintColor = true")
        Text.AppendLine()
        ' ChmlFrp 节点要求显式给出 [transport]，缺省段会被服务端直接 RST（实测）
        Text.AppendLine("[transport]")
        Text.AppendLine("tcpMux = true")
        Text.AppendLine("protocol = ""tcp""")
        Text.AppendLine($"tls.enable = {If(Config.Tls, "true", "false").ToLowerInvariant()}")
        Text.AppendLine()
        Text.AppendLine("[[proxies]]")
        Text.AppendLine($"name = ""{If(String.IsNullOrWhiteSpace(Config.ProxyName), "mclink", Config.ProxyName.Trim())}""")
        Text.AppendLine("type = ""tcp""")
        Text.AppendLine("localIP = ""127.0.0.1""")
        Text.AppendLine($"localPort = {Config.McPort}")
        Text.AppendLine($"remotePort = {Config.RemotePort}")
        File.WriteAllText(LinkConfig.FrpcConfigPath, Text.ToString(), New UTF8Encoding(False))
    End Sub

    Private Sub HandleLine(Line As String)
        If IsStopping Then Return
        If String.IsNullOrWhiteSpace(Line) Then Return
        Line = AnsiEscape.Replace(Line, "").Trim()
        SyncLock RecentLog
            RecentLog.Enqueue(Line)
            If RecentLog.Count > 16 Then RecentLog.Dequeue()
        End SyncLock
        '密钥一旦出现在输出里必须打码后才能进日志
        Dim SafeLine As String = Line.Replace(Config.Token, Config.GetMaskedToken())
        Logger.Info($"frpc | {SafeLine}")
        '就绪：上游 frp 的固定文案
        If Line.Contains("start proxy success") Then
            ProxyStarted = True
            RaiseReady()
            Return
        End If
        If Line.Contains("login to server failed") OrElse Line.Contains("login to the server failed") OrElse
           Line.Contains("start error") OrElse Line.Contains("already exists") OrElse
           Line.Contains("connect to server error") OrElse Line.Contains("authorization failed") Then
            RaiseFail(New Exception($"$frpc 启动失败：{SafeLine}{vbCrLf}{GetRecentLog()}"))
        End If
    End Sub

    Private ReadOnly AnsiEscape As New Regex("\x1B\[[0-9;]*[A-Za-z]", RegexOptions.Compiled)

    Private Function GetRecentLog() As String
        SyncLock RecentLog
            If RecentLog.Count = 0 Then Return "（没有 frpc 输出）"
            Return "近期 frpc 输出：" & vbCrLf & String.Join(vbCrLf, RecentLog)
        End SyncLock
    End Function

    Private Sub RaiseReady()
        If HasReady OrElse HasFailed Then Return
        HasReady = True
        Try
            OnReady?.Invoke(EndpointCache)
        Catch ex As Exception
            Logger.Warn(ex, "处理联机就绪回调失败")
        End Try
    End Sub

    Private Sub RaiseFail(Ex As Exception)
        If HasFailed Then Return
        HasFailed = True
        Try
            OnFail?.Invoke(Ex)
        Catch exx As Exception
            Logger.Warn(exx, "处理联机失败回调失败")
        End Try
    End Sub

End Class
