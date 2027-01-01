Imports System.IO

''' <summary>
''' 游戏垃圾清理的结果。只统计真正删除成功的文件，目录本身不计入。
''' </summary>
Public Class ToolboxCleanResult
    Public Property DeletedCount As Integer
    Public Property FailedCount As Integer
End Class

''' <summary>
''' 百宝箱的清理逻辑。与页面和联机实现分离，不持有 frpc 或任何网络资源。
''' </summary>
Public NotInheritable Class ToolboxCleaner

    Private Sub New()
    End Sub

    ''' <summary>
    ''' 返回当前阻止清理的原因；可以清理时返回 Nothing。
    ''' 联机检查只读取现有状态，不改变房间、进程或配置。
    ''' </summary>
    Public Shared Function GetBlockingReason() As String
        Try
            If PageLinkMain.LinkState <> PageLinkMain.LinkStates.Waiting AndAlso
               PageLinkMain.LinkState <> PageLinkMain.LinkStates.Failed Then
                Return "当前正在进行 ChmlFrp 联机。请先关闭房间或退出联机就绪页，再清理垃圾。"
            End If
        Catch ex As Exception
            Logger.Warn(ex, "清理前读取联机状态失败")
            Return "暂时无法确认联机状态，请稍后重试。"
        End Try
        Try
            If McLaunchLoader.State = LoadState.Loading Then
                Return "游戏正在启动，请等待启动完成或取消后再清理。"
            End If
        Catch ex As Exception
            Logger.Warn(ex, "清理前读取游戏启动状态失败")
        End Try
        Try
            If HasDownloadingTask() Then
                Return "还有下载任务正在运行，请等待所有下载完成或取消后再清理。"
            End If
        Catch ex As Exception
            Logger.Warn(ex, "清理前读取下载任务失败")
        End Try
        Dim Processes() As Process = Nothing
        Try
            Processes = Process.GetProcesses()
            For Each Item As Process In Processes
                Try
                    Dim Name As String = Item.ProcessName.ToLowerInvariant()
                    If (Name = "java" OrElse Name = "javaw") AndAlso Item.MainWindowHandle <> IntPtr.Zero Then
                        Return "检测到 Minecraft 游戏正在运行，请先关闭游戏再清理。"
                    End If
                Catch
                    ' 读不到其他用户的进程时跳过，与联机页的检测保持一致。
                End Try
            Next
        Catch ex As Exception
            Logger.Warn(ex, "清理前检查游戏进程失败")
        Finally
            If Processes IsNot Nothing Then
                For Each Item As Process In Processes
                    Item.Dispose()
                Next
            End If
        End Try
        Return Nothing
    End Function

    ''' <summary>
    ''' 按 CE 百宝箱的范围清理游戏日志、崩溃报告、旧原生库与 PCL 临时数据。
    ''' 不跟随目录联接，不删除存档、Mod、资源包或联机配置。
    ''' </summary>
    Public Shared Function Clear(GameFolders As IEnumerable(Of String), TempPath As String) As ToolboxCleanResult
        Dim Result As New ToolboxCleanResult()
        Dim CleanFolders As New List(Of String)
        Dim Seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

        If GameFolders IsNot Nothing Then
            For Each Root As String In GameFolders
                Dim FullRoot As String = NormalizeDirectory(Root)
                If FullRoot Is Nothing OrElse Not Directory.Exists(FullRoot) OrElse IsReparsePoint(FullRoot) Then Continue For
                If Seen.Add(FullRoot) Then CleanFolders.Add(FullRoot)
                Dim Versions As String = Path.Combine(FullRoot, "versions")
                If Not Directory.Exists(Versions) OrElse IsReparsePoint(Versions) Then Continue For
                Try
                    For Each VersionDir As String In Directory.EnumerateDirectories(Versions)
                        If IsReparsePoint(VersionDir) Then Continue For
                        Dim FullVersion As String = NormalizeDirectory(VersionDir)
                        If FullVersion IsNot Nothing AndAlso Seen.Add(FullVersion) Then CleanFolders.Add(FullVersion)
                    Next
                Catch ex As Exception
                    Logger.Warn(ex, "枚举版本目录失败，已跳过")
                    Result.FailedCount += 1
                End Try
            Next
        End If

        For Each Folder As String In CleanFolders
            CleanGameFolder(Folder, Result)
        Next

        Dim FullTemp As String = NormalizeDirectory(TempPath)
        ' 自定义位置可能混放其他数据。只清理由 PCL 默认缓存目录持有的子目录。
        Dim DefaultTemp As String = NormalizeDirectory(Path.Combine(Path.GetTempPath(), "PCL"))
        If FullTemp IsNot Nothing AndAlso String.Equals(FullTemp, DefaultTemp, StringComparison.OrdinalIgnoreCase) AndAlso
           Directory.Exists(FullTemp) AndAlso Not IsReparsePoint(FullTemp) Then
            For Each CacheFolder In {"Cache", "Help", "Download", "TaskTemp"}
                Result.DeletedCount += DeleteDirectoryTree(Path.Combine(FullTemp, CacheFolder), Result)
            Next
        End If
        Return Result
    End Function

    Private Shared Sub CleanGameFolder(Folder As String, Result As ToolboxCleanResult)
        Result.DeletedCount += DeleteDirectoryTree(Path.Combine(Folder, "logs"), Result)
        Result.DeletedCount += DeleteDirectoryTree(Path.Combine(Folder, "crash-reports"), Result)

        Try
            For Each FilePath As String In Directory.EnumerateFiles(Folder)
                Dim Name As String = Path.GetFileName(FilePath)
                If Name.StartsWith("hs_err_pid", StringComparison.Ordinal) OrElse
                   Name.EndsWith(".log", StringComparison.OrdinalIgnoreCase) OrElse
                   String.Equals(Name, "WailaErrorOutput.txt", StringComparison.Ordinal) Then
                    If DeleteOneFile(FilePath, Result) Then Result.DeletedCount += 1
                End If
            Next
        Catch ex As Exception
            Logger.Warn(ex, "枚举待清理日志失败，已跳过当前目录")
            Result.FailedCount += 1
        End Try

        Try
            For Each NativeDir As String In Directory.EnumerateDirectories(Folder)
                Dim Name As String = Path.GetFileName(NativeDir)
                If Name.EndsWith("-natives", StringComparison.Ordinal) OrElse
                   String.Equals(Name, "natives-windows-x86_64", StringComparison.Ordinal) Then
                    Result.DeletedCount += DeleteDirectoryTree(NativeDir, Result)
                End If
            Next
        Catch ex As Exception
            Logger.Warn(ex, "枚举旧原生库目录失败，已跳过当前目录")
            Result.FailedCount += 1
        End Try
    End Sub

    ''' <summary>
    ''' 删除目录内的普通文件及空目录，返回删除成功的文件数。
    ''' 遇到联接或符号链接直接跳过，绝不沿它进入外部目录。
    ''' </summary>
    Private Shared Function DeleteDirectoryTree(DirectoryPath As String, Result As ToolboxCleanResult) As Integer
        If String.IsNullOrWhiteSpace(DirectoryPath) OrElse Not Directory.Exists(DirectoryPath) Then Return 0
        Try
            If IsReparsePoint(DirectoryPath) Then Return 0
        Catch ex As Exception
            Logger.Warn(ex, "读取待清理目录属性失败，已跳过")
            Result.FailedCount += 1
            Return 0
        End Try
        Dim Count As Integer = 0
        Dim Files() As String = Nothing
        Try
            Files = Directory.GetFiles(DirectoryPath)
        Catch ex As Exception
            Logger.Warn(ex, "读取待清理文件列表失败，已跳过")
            Result.FailedCount += 1
            Return 0
        End Try
        For Each FilePath As String In Files
            If DeleteOneFile(FilePath, Result) Then Count += 1
        Next
        Dim Directories() As String = Nothing
        Try
            Directories = Directory.GetDirectories(DirectoryPath)
        Catch ex As Exception
            Logger.Warn(ex, "读取待清理子目录失败，已跳过")
            Result.FailedCount += 1
        End Try
        If Directories IsNot Nothing Then
            For Each SubDirectory As String In Directories
                Count += DeleteDirectoryTree(SubDirectory, Result)
            Next
        End If
        Try
            If Directory.Exists(DirectoryPath) AndAlso Not Directory.EnumerateFileSystemEntries(DirectoryPath).Any() Then
                Directory.Delete(DirectoryPath, False)
            End If
        Catch
            ' 有程序占用或目录非空时保留它，不把目录计入已清理文件数。
        End Try
        Return Count
    End Function

    Private Shared Function DeleteOneFile(FilePath As String, Result As ToolboxCleanResult) As Boolean
        Try
            If (File.GetAttributes(FilePath) And FileAttributes.ReparsePoint) <> 0 Then Return False
            File.Delete(FilePath)
            Return True
        Catch ex As Exception
            Result.FailedCount += 1
            Logger.Warn(ex, "删除工具垃圾文件失败，已跳过")
            Return False
        End Try
    End Function

    Private Shared Function NormalizeDirectory(PathText As String) As String
        If String.IsNullOrWhiteSpace(PathText) Then Return Nothing
        Try
            Dim Full As String = Path.GetFullPath(PathText.Trim())
            If Full.Length > 3 Then Full = Full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            Return Full
        Catch
            Return Nothing
        End Try
    End Function

    Private Shared Function IsReparsePoint(PathText As String) As Boolean
        Try
            Return (File.GetAttributes(PathText) And FileAttributes.ReparsePoint) <> 0
        Catch
            Return False
        End Try
    End Function

End Class
