Public Module LauncherRoot
    Public ReadOnly Property ExecutableFolder As String
        Get
            Return Path.GetDirectoryName(GetType(Application).Assembly.Location)
        End Get
    End Property

    Public Function Configure(Arguments As String()) As String()
        Dim Root As String = Nothing
        Dim Remaining As New List(Of String)
        For Index As Integer = 0 To Arguments.Length - 1
            Dim Argument = Arguments(Index)
            If Argument.Equals("--pcl-root", StringComparison.OrdinalIgnoreCase) Then
                Index += 1
                If Index >= Arguments.Length Then Throw New ArgumentException("--pcl-root 缺少根目录路径。")
                Root = Arguments(Index)
            Else
                Remaining.Add(Argument)
            End If
        Next
        If Root Is Nothing Then Root = Environment.GetEnvironmentVariable("PCL_ROOT")
        If String.IsNullOrWhiteSpace(Root) Then
            Dim Marker = Path.Combine(ExecutableFolder, "PCL.Root")
            If File.Exists(Marker) Then Root = File.ReadAllText(Marker).Trim()
        End If
        If String.IsNullOrWhiteSpace(Root) Then
            Dim Candidate As New DirectoryInfo(ExecutableFolder)
            While Candidate IsNot Nothing
                If Directory.Exists(Path.Combine(Candidate.FullName, "PCL")) Then
                    Root = Candidate.FullName
                    Exit While
                End If
                Candidate = Candidate.Parent
            End While
            Root = If(Root, ExecutableFolder)
        End If
        Dim AbsoluteRoot = Path.GetFullPath(Path.Combine(ExecutableFolder, Root))
        If Not Directory.Exists(AbsoluteRoot) Then Throw New DirectoryNotFoundException("PCL 根目录不存在：" & AbsoluteRoot)
        Dim RootWithSlash = If(AbsoluteRoot.EndsWith("\", StringComparison.Ordinal), AbsoluteRoot, AbsoluteRoot & "\")
        AppDomain.CurrentDomain.SetData("APP_CONTEXT_BASE_DIRECTORY", RootWithSlash)
        Environment.SetEnvironmentVariable("PCL_ROOT", AbsoluteRoot)
        Return Remaining.ToArray()
    End Function
End Module
