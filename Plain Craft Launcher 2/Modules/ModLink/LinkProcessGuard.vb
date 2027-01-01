Imports System.Diagnostics

''' <summary>
''' 开房前检查本机是否已有其他穿透客户端/frpc 在跑。
''' 同一个 frps 隧道不允许两个客户端同时占用，后到的会报 already exists，
''' 与 ChmlFrpLauncher 并存时尤其容易踩。
''' </summary>
Public Class LinkProcessGuard

    ''' <summary>
    ''' 进程名里出现这些片段就视为第三方穿透客户端（不区分大小写）。
    ''' 注意不要包含 frps：自建服务端不算冲突，只有客户端会抢隧道。
    ''' </summary>
    Private Shared ReadOnly ConflictKeywords As String() = {
        "chmlfrp", "sakurafrp", "natapp", "frpc"
    }

    ''' <summary>
    ''' 检查冲突。没有冲突返回 Nothing，有冲突返回可直接展示的中文提示。
    ''' </summary>
    ''' <param name="OwnFrpcPath">PCL 自己使用的 frpc.exe 路径，该进程不算冲突。</param>
    Public Shared Function Check(OwnFrpcPath As String) As String
        Dim Found As New List(Of String)
        Dim OwnPath As String = Nothing
        If Not String.IsNullOrWhiteSpace(OwnFrpcPath) Then
            Try
                OwnPath = IO.Path.GetFullPath(OwnFrpcPath)
            Catch
                OwnPath = Nothing
            End Try
        End If
        Try
            For Each Item As Process In Process.GetProcesses()
                Dim Name As String = ""
                Try
                    Name = Item.ProcessName
                Catch
                    Continue For
                End Try
                Dim Matched As Boolean = False
                For Each Keyword In ConflictKeywords
                    If Name.IndexOf(Keyword, StringComparison.OrdinalIgnoreCase) >= 0 Then
                        Matched = True
                        Exit For
                    End If
                Next
                If Not Matched Then Continue For
                '排除 PCL 自己拉起的那一个 frpc
                Dim ItemPath As String = Nothing
                Try
                    ItemPath = Item.MainModule?.FileName
                Catch
                    ItemPath = Nothing
                End Try
                If ItemPath IsNot Nothing AndAlso OwnPath IsNot Nothing Then
                    Try
                        If String.Equals(IO.Path.GetFullPath(ItemPath), OwnPath, StringComparison.OrdinalIgnoreCase) Then Continue For
                    Catch
                    End Try
                End If
                Dim Pid As Integer = -1
                Try
                    Pid = Item.Id
                Catch
                End Try
                Found.Add(If(ItemPath Is Nothing, $"{Name}（PID {Pid}）", $"{Name}（PID {Pid}，{ItemPath}）"))
            Next
        Catch ex As Exception
            Logger.Warn(ex, "检查穿透客户端进程失败")
        End Try
        If Found.Count = 0 Then Return Nothing
        Return "检测到其他穿透客户端正在运行，请先退出，否则无法开房！" & vbCrLf & String.Join(vbCrLf, Found)
    End Function

End Class
