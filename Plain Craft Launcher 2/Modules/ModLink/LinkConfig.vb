Imports System.IO
Imports System.Text

''' <summary>
''' PCL\Link\Link.ini 的读写。
''' 文件结构与手写 INI 一致（带 [Frpc] 段），不使用 PCL 设置系统，避免密钥进注册表与日志。
''' </summary>
Public Class LinkConfig

    Public Const SectionName As String = "Frpc"
    ''' <summary>
    ''' frps 的监听端口。OpenFrp / ChmlFrp / 自建 frps 默认均为 7000。
    ''' </summary>
    Public Const DefaultServerPort As Integer = 7000

    Public Property ExePath As String = "PCL\Link\frpc.exe"
    ''' <summary>frpc 自动下载地址（可选）。留空用内置的官方 GitHub 发行包地址。</summary>
    Public Property FrpcUrl As String = ""
    Public Property ServerAddr As String = ""
    ''' <summary>frps 监听端口。ChmlFrp 各节点不同（面板 frpc.toml 里的 serverPort）。</summary>
    Public Property ServerPort As Integer = DefaultServerPort
    Public Property RemotePort As Integer = 0
    Public Property Token As String = ""
    ''' <summary>部分服务商（如 ChmlFrp）用 user 区分用户，token 为公共固定值。</summary>
    Public Property User As String = ""
    ''' <summary>隧道名，与面板一致时更保险；缺省 mclink。</summary>
    Public Property ProxyName As String = "mclink"
    ''' <summary>可选的自定义 DNS，面板给了才填。</summary>
    Public Property DnsServer As String = ""
    ''' <summary>transport.tls.enable。ChmlFrp 面板给 false，个别节点要求 true。</summary>
    Public Property Tls As Boolean = False
    Public Property McPort As Integer = 25565

    Public Shared ReadOnly Property ConfigFolder As String = Paths.Base & "PCL\Link\"
    Public Shared ReadOnly Property FilePath As String = ConfigFolder & "Link.ini"
    Public Shared ReadOnly Property FrpcConfigPath As String = ConfigFolder & "frpc.toml"

    ''' <summary>
    ''' 拼出公网地址。未配置完整时返回 Nothing。
    ''' </summary>
    Public Function GetEndpoint() As String
        If String.IsNullOrWhiteSpace(ServerAddr) OrElse RemotePort <= 0 Then Return Nothing
        Return $"{ServerAddr.Trim()}:{RemotePort}"
    End Function

    ''' <summary>
    ''' 把 frpc.exe 的相对路径解析成绝对路径。
    ''' </summary>
    Public Function GetExeFullPath() As String
        Dim Path As String = If(String.IsNullOrWhiteSpace(ExePath), "PCL\Link\frpc.exe", ExePath.Trim())
        If IO.Path.IsPathRooted(Path) Then Return Path
        Return Paths.Base & Path
    End Function

    ''' <summary>
    ''' 校验配置，返回错误说明；通过则返回 Nothing。
    ''' </summary>
    Public Function Validate() As String
        If String.IsNullOrWhiteSpace(ServerAddr) OrElse RemotePort = 0 OrElse String.IsNullOrWhiteSpace(Token) Then
            '第一次用的人最常见的卡点：手上没有任何隧道。直接把「先做什么」说清楚。
            If String.IsNullOrWhiteSpace(ServerAddr) Then
                Return "还没有填写节点地址。" & vbCrLf &
                       "先去穿透服务面板（例如 ChmlFrp，免费档够用）注册并新建一条 TCP 隧道，" & vbCrLf &
                       "再把面板给的 节点地址 / 远程端口 / 访问密钥 填到本页，填法见页面下方「怎么填」。"
            End If
            If RemotePort = 0 Then Return "还没有填写远程端口（面板里这条隧道分配到的公网端口）。"
            Return "还没有填写访问密钥（面板给的 auth.token，ChmlFrp 还要填 user）。"
        End If
        If ServerAddr.Trim().Contains(" "c) OrElse ServerAddr.Contains(":"c) Then Return "节点地址不能包含空格或冒号"
        If RemotePort < 1 OrElse RemotePort > 65535 Then Return "远程端口必须在 1~65535 之间"
        If ServerPort < 1 OrElse ServerPort > 65535 Then Return "节点端口必须在 1~65535 之间"
        If McPort < 1 OrElse McPort > 65535 Then Return "游戏端口必须在 1~65535 之间"
        Return Nothing
    End Function

    Public Shared Function Load() As LinkConfig
        Dim Result As New LinkConfig
        If Not File.Exists(FilePath) Then Return Result
        Try
            Dim Values = ParseIni(File.ReadAllText(FilePath, Encoding.UTF8), SectionName)
            Result.ExePath = Values.GetOrDefault("ExePath", Result.ExePath)
            Result.FrpcUrl = Values.GetOrDefault("FrpcUrl", "")
            Result.ServerAddr = Values.GetOrDefault("ServerAddr", "")
            Result.ServerPort = Val(Values.GetOrDefault("ServerPort", DefaultServerPort.ToString()))
            If Result.ServerPort <= 0 Then Result.ServerPort = DefaultServerPort
            Result.RemotePort = Val(Values.GetOrDefault("RemotePort", "0"))
            Result.Token = Values.GetOrDefault("Token", "")
            Result.User = Values.GetOrDefault("User", "")
            Result.ProxyName = Values.GetOrDefault("ProxyName", "mclink")
            Result.DnsServer = Values.GetOrDefault("DnsServer", "")
            Result.Tls = String.Equals(Values.GetOrDefault("Tls", "").Trim(), "true", StringComparison.OrdinalIgnoreCase) OrElse
                         Values.GetOrDefault("Tls", "").Trim() = "1"
            Result.McPort = Val(Values.GetOrDefault("McPort", "25565"))
        Catch ex As Exception
            Logger.Warn(ex, "读取联机配置失败")
        End Try
        Return Result
    End Function

    Public Sub Save()
        Try
            Directory.CreateDirectory(ConfigFolder)
            Dim Text As New StringBuilder
            Text.AppendLine("; PCL 联机配置。包含访问密钥，请勿外传。")
            Text.AppendLine($"[{SectionName}]")
            Text.AppendLine($"ExePath    = {ExePath}")
            Text.AppendLine($"FrpcUrl    = {FrpcUrl}")
            Text.AppendLine($"ServerAddr = {ServerAddr}")
            Text.AppendLine($"ServerPort = {ServerPort}")
            Text.AppendLine($"RemotePort = {RemotePort}")
            Text.AppendLine($"Token      = {Token}")
            Text.AppendLine($"User       = {User}")
            Text.AppendLine($"ProxyName  = {ProxyName}")
            Text.AppendLine($"DnsServer  = {DnsServer}")
            Text.AppendLine($"Tls        = {If(Tls, "true", "false")}")
            Text.AppendLine($"McPort     = {McPort}")
            File.WriteAllText(FilePath, Text.ToString(), New UTF8Encoding(False))
        Catch ex As Exception
            Logger.Error(ex, "保存联机配置失败", LogBehavior.Alert)
            Throw
        End Try
    End Sub

    ''' <summary>
    ''' 极简 INI 解析：只取指定段内的 key = value。
    ''' </summary>
    Private Shared Function ParseIni(Content As String, Section As String) As Dictionary(Of String, String)
        Dim Result As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Dim InSection As Boolean = False
        For Each RawLine In Content.Split({vbCrLf, vbLf}, StringSplitOptions.None)
            Dim Line = RawLine.Trim()
            If Line.Length = 0 OrElse Line.StartsWithF(";") OrElse Line.StartsWithF("#") Then Continue For
            If Line.StartsWithF("[") AndAlso Line.EndsWithF("]") Then
                InSection = String.Equals(Line.Substring(1, Line.Length - 2).Trim(), Section, StringComparison.OrdinalIgnoreCase)
                Continue For
            End If
            If Not InSection Then Continue For
            Dim Index = Line.IndexOf("="c)
            If Index <= 0 Then Continue For
            Result(Line.Substring(0, Index).Trim()) = Line.Substring(Index + 1).Trim()
        Next
        Return Result
    End Function

    ''' <summary>
    ''' 日志中使用的打码形式。
    ''' </summary>
    Public Function GetMaskedToken() As String
        If String.IsNullOrEmpty(Token) Then Return "<空>"
        If Token.Length <= 6 Then Return New String("*"c, Token.Length)
        Return Token.Substring(0, 4) & New String("*"c, 4) & Token.Substring(Token.Length - 2)
    End Function

End Class
