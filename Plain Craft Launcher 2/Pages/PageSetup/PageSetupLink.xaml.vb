Imports System.Threading

''' <summary>
''' 联机设置页：写 PCL\Link\Link.ini，并提供"保存并测试"（真启动一次 frpc）。
''' </summary>
Public Class PageSetupLink

    Private Config As LinkConfig = Nothing

    Private Sub PageSetupLink_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        PanBack.ScrollToHome()
        Static IsLoaded As Boolean = False
        If IsLoaded Then Return
        IsLoaded = True
        Reload()
    End Sub

    Public Sub Reload()
        Config = LinkConfig.Load()
        TextServerAddr.Text = Config.ServerAddr
        TextRemotePort.Text = If(Config.RemotePort > 0, Config.RemotePort.ToString(), "")
        TextToken.Text = Config.Token
        TextMcPort.Text = Config.McPort.ToString()
    End Sub

    Public Sub Reset()
        Config = New LinkConfig
        Config.Save()
        Reload()
        Logger.Info("已初始化联机页设置")
        Hint("已初始化联机页设置！", HintType.Green, False)
    End Sub

    ''' <summary>
    ''' 把界面上的值读回 Config。
    ''' </summary>
    Private Function ReadUi() As String
        Config.ServerAddr = TextServerAddr.Text.Trim()
        Config.RemotePort = CInt(Val(TextRemotePort.Text.Trim()))
        Config.Token = TextToken.Text.Trim()
        Config.McPort = CInt(Val(TextMcPort.Text.Trim()))
        If Config.McPort <= 0 Then Config.McPort = 25565
        Return Config.Validate()
    End Function

    Private Sub BtnSaveTest_Click() Handles BtnSaveTest.Click
        Dim ErrorMessage As String = ReadUi()
        If ErrorMessage IsNot Nothing Then
            LabTestResult.Text = "配置不完整：" & ErrorMessage
            Hint("配置不完整：" & ErrorMessage, HintType.Red)
            Return
        End If
        '房间开着的时候再测一次会抢同一条隧道（already exists），直接提示
        If FrpcRunner.ActiveCount > 0 Then
            LabTestResult.Text = "联机房间正在使用这条隧道，请先在联机页关闭房间再测试。"
            Hint("联机房间正在使用这条隧道，请先关闭房间再测试。", HintType.Red)
            Return
        End If
        '与第三方穿透客户端并存时，隧道会被抢，先拦下来
        Dim Conflict As String = LinkProcessGuard.Check(Config.GetExeFullPath())
        If Conflict IsNot Nothing Then
            LabTestResult.Text = Conflict
            Hint(Conflict, HintType.Red)
            Return
        End If
        Try
            Config.Save()
        Catch ex As Exception
            LabTestResult.Text = "保存失败：" & ex.Message
            Return
        End Try
        BtnSaveTest.IsEnabled = False
        LabTestResult.Text = "正在启动 frpc 测试连通性……"
        RunInNewThread(
        Sub()
            Dim Runner As FrpcRunner = Nothing
            Dim Result As String = ""
            Dim IsFatal As Boolean = False
            Dim Endpoint As String = ""
            Try
                Runner = New FrpcRunner(Config)
                Runner.OnReady =
                    Sub(Ep As String)
                        Endpoint = Ep
                    End Sub
                Runner.OnFail =
                    Sub(Ex As Exception)
                        If Result = "" Then Result = "测试失败：" & Ex.Message.TrimStart("$"c).Trim()
                        IsFatal = True
                    End Sub
                Runner.Start()
                '真判据：只有日志出现 start proxy success 才算通；否则等失败或超时
                Dim Deadline As Integer = Environment.TickCount + 12000
                Do While Not IsFatal AndAlso Not Runner.ProxyStarted
                    If Environment.TickCount - Deadline > 0 Then Exit Do
                    Thread.Sleep(120)
                Loop
                If Not IsFatal Then
                    If Runner.ProxyStarted Then
                        If String.IsNullOrEmpty(Endpoint) Then Endpoint = Runner.GetEndpoint()
                        Result = "测试成功，公网地址：" & Endpoint
                    Else
                        IsFatal = True
                        Result = "测试失败：12 秒内没有等到 start proxy success，隧道没有真正建立"
                    End If
                End If
            Catch ex As Exception
                Result = "测试失败：" & ex.Message
                IsFatal = True
            Finally
                If Runner IsNot Nothing Then Runner.Stop()
            End Try
            RunInUi(
            Sub()
                LabTestResult.Text = Result
                BtnSaveTest.IsEnabled = True
                Hint(Result, If(IsFatal, HintType.Red, HintType.Green), False)
            End Sub)
        End Sub, "Link Test")
    End Sub

End Class
