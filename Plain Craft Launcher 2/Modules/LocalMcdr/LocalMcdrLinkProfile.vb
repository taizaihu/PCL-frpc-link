Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions

''' <summary>
''' 以真实 MCDR 服务端工作目录计算原有 LINK 指纹格式。
''' 算法与受保护的 LinkInvite.ComputeMcToken / ComputeModHash 保持一致，但不借用启动器所选客户端实例。
''' </summary>
Public Module LocalMcdrLinkProfile

    Public Function ComputeMcToken(Instance As LocalMcdrInstance, Optional ByRef VersionName As String = Nothing) As String
        VersionName = ""
        If Instance Is Nothing OrElse String.IsNullOrWhiteSpace(Instance.WorkingDirectory) Then Return "0000"
        Try
            Dim LatestLog As String = Path.Combine(Instance.WorkingDirectory, "logs", "latest.log")
            If Not File.Exists(LatestLog) Then Return "0000"
            Using LogFile As New FileStream(LatestLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
                Using Reader As New StreamReader(LogFile, Encoding.UTF8)
                    For LineNumber As Integer = 1 To 2048
                        Dim Line As String = Reader.ReadLine()
                        If Line Is Nothing Then Exit For
                        Dim Version As Match = Regex.Match(Line, "\[Server thread/INFO\](?: \[[^\]]*\])?: Starting minecraft server version ([0-9]+(?:\.[0-9]+){1,2})\s*$")
                        If Version.Success Then
                            VersionName = Version.Groups(1).Value
                            Dim Digits As String = VersionName.Replace(".", "")
                            Return Digits.Substring(0, Math.Min(4, Digits.Length)) & If(Instance.IsFabric, "A", "")
                        End If
                    Next
                End Using
            End Using
        Catch ex As IOException
            Logger.Warn(ex, "读取 MCDR 服务端版本失败")
        Catch ex As UnauthorizedAccessException
            Logger.Warn(ex, "读取 MCDR 服务端版本失败")
        End Try
        Return "0000"
    End Function

    Public Function ComputeModHash(Instance As LocalMcdrInstance) As String
        Try
            If Instance Is Nothing Then Return "000000"
            Dim Folder As String = Path.Combine(Instance.WorkingDirectory, "mods")
            If Not Directory.Exists(Folder) Then Return "000000"
            Dim Files = Directory.GetFiles(Folder, "*.jar", SearchOption.TopDirectoryOnly)
            If Files.Length = 0 Then Return "000000"
            Array.Sort(Files, StringComparer.OrdinalIgnoreCase)
            Dim Hash As UInteger = 2166136261UI
            For Each File In Files
                Dim Bytes = Encoding.UTF8.GetBytes(IO.Path.GetFileName(File).ToLowerInvariant() & "|" & New FileInfo(File).Length & vbLf)
                For Each B In Bytes
                    Hash = (Hash Xor B) * 16777619UI
                Next
            Next
            Return ToBase36(CLng(Hash), 6)
        Catch ex As Exception
            Logger.Warn(ex, "计算 MCDR 服务端 mod 指纹失败")
            Return "000000"
        End Try
    End Function

    Private Function ToBase36(Value As Long, Length As Integer) As String
        Const Digits As String = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"
        Dim Result As New StringBuilder()
        Dim Remain As Long = Math.Abs(Value)
        Do
            Result.Insert(0, Digits(CInt(Remain Mod 36)))
            Remain \= 36
        Loop While Remain > 0
        Dim Text As String = Result.ToString()
        If Text.Length > Length Then Text = Text.Substring(Text.Length - Length)
        Return Text.PadLeft(Length, "0"c)
    End Function

    Public Function Describe(Instance As LocalMcdrInstance) As String
        If Instance Is Nothing Then Return ""
        Return Instance.Name & " · " & If(Instance.IsFabric, "Fabric", "默认加载器") & " · 版本标记 " & ComputeMcToken(Instance) & " · Mod 指纹 " & ComputeModHash(Instance)
    End Function

End Module
