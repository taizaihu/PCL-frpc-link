Imports System.IO
Imports System.Text.RegularExpressions

''' <summary>从根目录发现 MCDR 实例，只读 config.yml 与 server.properties 的少量标量。</summary>
Public Module LocalMcdrDiscovery

    Public Function Discover(Root As String) As List(Of LocalMcdrInstance)
        Dim Result As New List(Of LocalMcdrInstance)
        Dim FullRoot As String = LocalMcdrConfigStore.NormalizePath(Root)
        If FullRoot = "" OrElse Not Directory.Exists(FullRoot) Then Return Result
        Try
            If File.Exists(Path.Combine(FullRoot, "config.yml")) Then
                AddInstance(Result, FullRoot, FullRoot, Path.GetFileName(FullRoot))
            Else
                For Each Folder In Directory.GetDirectories(FullRoot)
                    If File.Exists(Path.Combine(Folder, "config.yml")) Then
                        AddInstance(Result, Folder, Folder, Path.GetFileName(Folder))
                    End If
                Next
            End If
        Catch ex As Exception
            Logger.Warn(ex, "扫描本地 MCDR 实例失败")
        End Try
        Result.Sort(Function(A, B) String.Compare(A.Name, B.Name, StringComparison.OrdinalIgnoreCase))
        Return Result
    End Function

    Private Sub AddInstance(Target As List(Of LocalMcdrInstance), InstanceRoot As String, Root As String, Name As String)
        Try
            Dim ConfigText As String = File.ReadAllText(Path.Combine(InstanceRoot, "config.yml"), Encoding.UTF8)
            Dim Work As String = ReadScalar(ConfigText, "working_directory")
            If String.IsNullOrWhiteSpace(Work) Then Work = "server"
            Work = Work.Trim().Trim("'"c, """"c)
            Dim WorkFull As String = Path.GetFullPath(If(Path.IsPathRooted(Work), Work, Path.Combine(InstanceRoot, Work)))
            Dim Item As New LocalMcdrInstance With {
                .Name = Name,
                .RootPath = InstanceRoot,
                .WorkingDirectory = WorkFull,
                .IsFabric = Directory.Exists(Path.Combine(WorkFull, ".fabric"))
            }
            Item.GamePropertiesPath = Path.Combine(WorkFull, "server.properties")
            Item.ServerPort = ReadPort(Item.GamePropertiesPath)
            Target.Add(Item)
        Catch ex As Exception
            Logger.Warn(ex, "解析本地 MCDR 实例失败")
        End Try
    End Sub

    Private Function ReadScalar(Text As String, Key As String) As String
        Dim M As Match = Regex.Match(Text, "(?m)^" & Regex.Escape(Key) & ":\s*(.*?)\s*$")
        If Not M.Success Then Return ""
        Dim Value As String = M.Groups(1).Value
        If Value.StartsWith("""") OrElse Value.StartsWith("'") Then
            Dim Quote As Char = Value(0)
            Dim EndAt As Integer = Value.IndexOf(Quote, 1)
            If EndAt > 0 Then Return Value.Substring(1, EndAt - 1)
        End If
        Dim Hash As Integer = Value.IndexOf(" #", StringComparison.Ordinal)
        If Hash >= 0 Then Value = Value.Substring(0, Hash)
        Return Value.Trim()
    End Function

    Private Function ReadPort(PropertiesPath As String) As Integer
        Try
            If Not File.Exists(PropertiesPath) Then Return 25565
            For Each Line In File.ReadLines(PropertiesPath)
                If Line.StartsWith("server-port=", StringComparison.OrdinalIgnoreCase) Then
                    Dim Value As Integer
                    If Integer.TryParse(Line.Substring("server-port=".Length).Trim(), Value) AndAlso Value >= 1 AndAlso Value <= 65535 Then Return Value
                End If
            Next
        Catch ex As Exception
            Logger.Warn(ex, "读取服务端端口失败")
        End Try
        Return 25565
    End Function

    Public Function FindSelected(Instances As IEnumerable(Of LocalMcdrInstance), SelectedRoot As String) As LocalMcdrInstance
        Dim Wanted As String = LocalMcdrConfigStore.NormalizePath(SelectedRoot)
        For Each Item In Instances
            If String.Equals(LocalMcdrConfigStore.NormalizePath(Item.RootPath), Wanted, StringComparison.OrdinalIgnoreCase) Then Return Item
        Next
        Return Nothing
    End Function

End Module
