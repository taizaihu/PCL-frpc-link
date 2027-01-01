Imports System.IO
Imports System.Text
Imports Newtonsoft.Json

''' <summary>只保存非敏感偏好。桥接会话令牌由 MCDR 插件保存在所属实例目录中，不写入 PCL 配置或日志。</summary>
Public Module LocalMcdrConfigStore

    Public Function DataDirectory() As String
        Return IO.Path.Combine(Paths.Base, "PCL\LocalMcdr")
    End Function

    Public Function ConfigPath() As String
        Return IO.Path.Combine(DataDirectory(), "settings.json")
    End Function

    Public Function NormalizePath(Value As String) As String
        If String.IsNullOrWhiteSpace(Value) Then Return ""
        Try
            Return IO.Path.GetFullPath(Value.Trim()).TrimEnd("\"c)
        Catch
            Return ""
        End Try
    End Function

    Public Function LoadConfig() As LocalMcdrConfig
        Dim Result As New LocalMcdrConfig()
        Try
            If IO.File.Exists(ConfigPath()) Then
                Dim Parsed = JsonConvert.DeserializeObject(Of LocalMcdrConfig)(IO.File.ReadAllText(ConfigPath(), Encoding.UTF8))
                If Parsed IsNot Nothing Then Result = Parsed
            End If
        Catch ex As Exception
            Logger.Warn(ex, "读取本地 MCDR 配置失败，使用默认值")
        End Try
        If String.IsNullOrWhiteSpace(Result.Root) Then Result.Root = "D:\severs"
        Return Result
    End Function

    Public Sub SaveConfig(Config As LocalMcdrConfig)
        IO.Directory.CreateDirectory(DataDirectory())
        Dim Target As String = ConfigPath()
        Dim Temp As String = Target & ".tmp-" & ProcessId()
        IO.File.WriteAllText(Temp, JsonConvert.SerializeObject(Config, Formatting.Indented), New UTF8Encoding(False))
        If IO.File.Exists(Target) Then IO.File.Replace(Temp, Target, Nothing) Else IO.File.Move(Temp, Target)
    End Sub

    Private Function ProcessId() As String
        Return System.Diagnostics.Process.GetCurrentProcess().Id.ToString()
    End Function

End Module

