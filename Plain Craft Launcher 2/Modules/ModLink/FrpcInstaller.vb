Imports System.IO
Imports System.IO.Compression
Imports System.Net
Imports System.Security.Cryptography

''' <summary>
''' frpc 首次运行自动安装。
''' 本仓库不随附任何第三方二进制：首次开房时下载 frp 官方发行包，取出 frpc.exe，校验 SHA-256 通过后才落盘。
''' 哈希不符、下载中断、压缩包结构异常都会直接丢弃临时文件并抛出带说明的异常。
''' </summary>
Public Module FrpcInstaller

    ''' <summary>锁定验证过的 frp 版本。</summary>
    Public Const ExpectedVersion As String = "0.61.1"
    ''' <summary>frp_0.61.1_windows_amd64.zip 中 frpc.exe 的 SHA-256（小写）。</summary>
    Public Const ExpectedSha256 As String = "d9a8cf8bc61bd5c8d57a2a4801316a18291f76d45dc5fd8aaf425bd91b57159d"
    ''' <summary>默认下载地址；可在 Link.ini 用 FrpcUrl 覆盖（例如换成国内镜像或内网源）。</summary>
    Public Const DefaultUrl As String = "https://github.com/fatedier/frp/releases/download/v0.61.1/frp_0.61.1_windows_amd64.zip"

    ''' <summary>
    ''' 确保 frpc.exe 就位。已存在则直接返回，不覆盖用户自己放的版本。
    ''' 只应在后台线程调用（含网络下载与哈希计算）。
    ''' </summary>
    Public Sub Ensure(Config As LinkConfig)
        Dim Target As String = Config.GetExeFullPath()
        If File.Exists(Target) Then Return

        Dim Url As String = If(String.IsNullOrWhiteSpace(Config.FrpcUrl), DefaultUrl, Config.FrpcUrl.Trim())
        Dim Folder As String = IO.Path.GetDirectoryName(Target)
        Dim ZipPath As String = IO.Path.Combine(If(String.IsNullOrEmpty(Folder), ConfigFolderFallback(), Folder), "frpc.download.zip")
        Dim TempPath As String = Target & ".tmp"

        Try
            Directory.CreateDirectory(Folder)
            Logger.Info($"未找到 frpc（{Target}），开始下载 {ExpectedVersion}：{Url}")
            Download(Url, ZipPath)

            Logger.Info("下载完成，正在取出 frpc.exe")
            ExtractFrpc(ZipPath, TempPath)

            Dim Actual As String = GetSha256(TempPath)
            If Not String.Equals(Actual, ExpectedSha256, StringComparison.OrdinalIgnoreCase) Then
                Throw New Exception($"$下载的 frpc.exe 校验失败（期望 {ExpectedSha256.Substring(0, 12)}…，实际 {Actual.Substring(0, 12)}…），已丢弃。{vbCrLf}请手动下载 frp {ExpectedVersion} 并把 frpc.exe 放到：{Target}")
            End If

            If File.Exists(Target) Then File.Delete(Target)
            File.Move(TempPath, Target)
            Logger.Info($"frpc 已就位：{Target}（SHA-256 校验通过）")
        Catch ex As Exception
            Try
                If File.Exists(TempPath) Then File.Delete(TempPath)
            Catch
            End Try
            If TypeOf ex Is Exception AndAlso ex.Message.StartsWithF("$") Then Throw
            Throw New Exception($"$自动下载 frpc 失败：{ex.Message}{vbCrLf}可手动下载 frp {ExpectedVersion} 的 windows amd64 包，把其中的 frpc.exe 放到：{Target}{vbCrLf}（如需换源，在 Link.ini 里加一行 FrpcUrl = 你的地址）")
        Finally
            Try
                If File.Exists(ZipPath) Then File.Delete(ZipPath)
            Catch
            End Try
        End Try
    End Sub

    Private Function ConfigFolderFallback() As String
        Return LinkConfig.ConfigFolder
    End Function

    Private Sub Download(Url As String, Destination As String)
        '老 .NET Framework 默认不启用 TLS 1.2，GitHub 会直接握手失败
        Try
            Net.ServicePointManager.SecurityProtocol = Net.ServicePointManager.SecurityProtocol Or
                                                      Net.SecurityProtocolType.Tls12
        Catch
        End Try
        Using Client As New WebClient()
            Client.Headers.Add("User-Agent", $"PCL2/{VersionBaseName}.{CInt(BuildType)}")
            Client.DownloadFile(Url, Destination)
        End Using
    End Sub

    ''' <summary>
    ''' 从官方 zip 里取出 frpc.exe。兼容发行包内多一层目录的结构。
    ''' </summary>
    Private Sub ExtractFrpc(ZipPath As String, Destination As String)
        Using Archive As ZipArchive = ZipFile.OpenRead(ZipPath)
            Dim Entry As ZipArchiveEntry = Nothing
            For Each Item In Archive.Entries
                If String.Equals(IO.Path.GetFileName(Item.FullName), "frpc.exe", StringComparison.OrdinalIgnoreCase) Then
                    Entry = Item
                    Exit For
                End If
            Next
            If Entry Is Nothing Then Throw New Exception("压缩包里没有找到 frpc.exe，下载源可能不对")
            Entry.ExtractToFile(Destination, True)
        End Using
    End Sub

    Private Function GetSha256(Path As String) As String
        Using Stream As FileStream = IO.File.OpenRead(Path)
            Using Sha As New SHA256Managed()
                Dim Hash As Byte() = Sha.ComputeHash(Stream)
                Dim Text As New Text.StringBuilder(Hash.Length * 2)
                For Each B As Byte In Hash
                    Text.Append(B.ToString("x2"))
                Next
                Return Text.ToString()
            End Using
        End Using
    End Function

End Module
