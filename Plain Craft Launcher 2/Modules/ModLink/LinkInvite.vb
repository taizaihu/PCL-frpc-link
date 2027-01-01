Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions

''' <summary>
''' LINK 邀请码的编解码。
''' 格式：LINK:&lt;MCVER&gt;:&lt;MODH&gt;:&lt;HOST&gt;,&lt;PORT&gt;:&lt;CRC&gt;
''' 例：LINK:1201F:7K3Q9X:frp-ten.com,31530:8T2M
''' 解析兼容旧版 PCL3 前缀（改名前发出的邀请码）；生成一律使用 LINK。
''' </summary>
Public Class LinkInvite

    Public Const Prefix As String = "LINK"
    ''' <summary>改名前的旧前缀，仅解析兼容，不再生成。</summary>
    Public Const LegacyPrefix As String = "PCL3"

    ''' <summary>MC 版本 + 加载器标记，如 1201F（1.20.1 + Forge）。</summary>
    Public Property McToken As String = "0000"
    ''' <summary>mod 列表指纹，6 位 base36。</summary>
    Public Property ModHash As String = "000000"
    Public Property Host As String = ""
    Public Property Port As Integer

    Public ReadOnly Property Endpoint As String
        Get
            Return $"{Host}:{Port}"
        End Get
    End Property

    ''' <summary>
    ''' 一条正则解析，不依赖定长切片。
    ''' </summary>
    Public Shared ReadOnly Pattern As New Regex(
        "^(?:LINK|PCL3):(?<mc>[0-9A-Z]{4,6}):(?<modh>[0-9A-Z]{6}):(?<host>[A-Za-z0-9][A-Za-z0-9.\-]{2,252}),(?<port>\d{1,5}):(?<crc>[0-9A-Z]{4})$",
        RegexOptions.IgnoreCase)

    ''' <summary>
    ''' 输入纠正：从聊天消息里抽码、去空白。
    ''' 注意：绝不能对整串做大写 / O→0 / I→1，那会把 host 改坏（frp.one → FRP.0NE），
    ''' 导致 CRC 复现不出来。CRC 段的字符纠错放到 TryParse 里单独做。
    ''' </summary>
    Public Shared Function FixCode(Code As String) As String
        If Code Is Nothing Then Return ""
        Code = Code.Between("【", "】").Between("[", "]")
        '没带括号时，从 LINK:（或旧版 PCL3:）开始截，取先出现的一个
        Dim Index As Integer = Code.IndexOf(Prefix & ":", StringComparison.OrdinalIgnoreCase)
        Dim LegacyIndex As Integer = Code.IndexOf(LegacyPrefix & ":", StringComparison.OrdinalIgnoreCase)
        If LegacyIndex >= 0 AndAlso (Index < 0 OrElse LegacyIndex < Index) Then Index = LegacyIndex
        If Index > 0 Then Code = Code.Substring(Index)
        '只保留邀请码可能出现的字符，遇到中文/全角标点即截断
        Dim Tail As Match = Regex.Match(Code, "^[0-9A-Za-z.,:\-]+")
        If Tail.Success Then Code = Tail.Value
        Code = Regex.Replace(Code, "\s", "")
        Return Code.Trim()
    End Function

    ''' <summary>
    ''' 解析邀请码。成功返回 Nothing，失败返回可直接展示的中文原因。
    ''' </summary>
    Public Shared Function TryParse(Code As String, ByRef Result As LinkInvite) As String
        Result = Nothing
        If Code Is Nothing OrElse Code.Trim().Length = 0 Then Return "邀请码为空！"
        Dim Fixed As String = FixCode(Code)
        If Not Fixed.StartsWithF(Prefix & ":", True) AndAlso Not Fixed.StartsWithF(LegacyPrefix & ":", True) Then
            '只有确实像旧格式（PCL2:… 的老码）才提示旧版，别把漏字符误判成旧版；旧 PCL3 前缀按兼容解析，不算旧版
            If Fixed.StartsWith("PCL2:", StringComparison.OrdinalIgnoreCase) Then
                Return "这是旧版邀请码，双方都需要更新到本版本"
            End If
            Return "邀请码格式不对，请让房主重新复制一次"
        End If
        Dim Match = Pattern.Match(Fixed)
        If Not Match.Success Then Return "邀请码格式不对，请让房主重新复制一次"
        Dim Invite As New LinkInvite With {
            .McToken = Match.Groups("mc").Value.ToUpperInvariant(),
            .ModHash = Match.Groups("modh").Value.ToUpperInvariant(),
            .Host = Match.Groups("host").Value.ToLowerInvariant(),
            .Port = CInt(Val(Match.Groups("port").Value))
        }
        If Invite.Port < 1 OrElse Invite.Port > 65535 Then Return "邀请码里的端口不合法"
        'CRC 校验（只对 CRC 段做 O→0 / I→1 的字符纠错，不碰 host）
        Dim GivenCrc As String = Match.Groups("crc").Value.ToUpperInvariant().Replace("O", "0").Replace("I", "1")
        Dim Expected As String = GetCrc(Invite.McToken, Invite.ModHash, Invite.Host, Invite.Port)
        If Not String.Equals(Expected, GivenCrc, StringComparison.OrdinalIgnoreCase) Then
            Return "邀请码校验失败，可能复制时漏了字符，请让房主重新复制"
        End If
        Result = Invite
        Return Nothing
    End Function

    Public Shared Function Build(McToken As String, ModHash As String, Endpoint As String) As String
        Dim Index As Integer = Endpoint.LastIndexOf(":"c)
        If Index <= 0 Then Throw New Exception("公网地址格式不对：" & Endpoint)
        Dim Host As String = Endpoint.Substring(0, Index).Trim()
        Dim Port As Integer = CInt(Val(Endpoint.Substring(Index + 1)))
        Return $"{Prefix}:{McToken}:{ModHash}:{Host},{Port}:{GetCrc(McToken, ModHash, Host, Port)}"
    End Function

    ''' <summary>
    ''' MC 版本标记：版本数字连写 + 加载器首字母。
    ''' </summary>
    Public Shared Function ComputeMcToken(Instance As McInstance) As String
        If Instance Is Nothing OrElse Instance.Version Is Nothing Then Return "0000"
        Dim Digits As New StringBuilder
        For Each C In Instance.Version.VanillaName
            If Char.IsDigit(C) Then Digits.Append(C)
        Next
        If Digits.Length = 0 Then Return "0000"
        Dim Loader As String = ""
        Try
            If Instance.Version.ModLoaders.HasFlagF(ModLoaders.NeoForge) Then
                Loader = "N"
            ElseIf Instance.Version.ModLoaders.HasFlagF(ModLoaders.Forge) Then
                Loader = "F"
            ElseIf Instance.Version.ModLoaders.HasFlagF(ModLoaders.Fabric) Then
                Loader = "A"
            ElseIf Instance.Version.ModLoaders.HasFlagF(ModLoaders.LiteLoader) Then
                Loader = "L"
            End If
            If Instance.Version.HasOptiFine Then Loader &= "V"
        Catch
        End Try
        Return Digits.ToString().Substring(0, Math.Min(4, Digits.Length)) & Loader
    End Function

    ''' <summary>
    ''' mod 列表指纹：文件名 + 大小的 FNV-1a，base36 取 6 位。
    ''' </summary>
    Public Shared Function ComputeModHash(Instance As McInstance) As String
        Try
            If Instance Is Nothing Then Return "000000"
            Dim Folder As String = Instance.PathIndie & "mods\"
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
            Logger.Warn(ex, "计算 mod 指纹失败")
            Return "000000"
        End Try
    End Function

    ''' <summary>
    ''' 把版本标记翻译成人话，用于版本不符的提示。
    ''' </summary>
    Public Shared Function DescribeToken(Token As String) As String
        If String.IsNullOrEmpty(Token) OrElse Token = "0000" Then Return "未知"
        Dim Digits As New StringBuilder, Loaders As String = ""
        For Each C In Token
            If Char.IsDigit(C) Then Digits.Append(C) Else Loaders &= C
        Next
        Dim Version As String = Digits.ToString()
        If Version.Length >= 4 Then
            Version = Version.Substring(0, Version.Length - 2) & "." & Version.Substring(Version.Length - 2, 1) & "." & Version.Substring(Version.Length - 1)
        ElseIf Version.Length = 3 Then
            Version = Version.Substring(0, 1) & "." & Version.Substring(1, 2)
        End If
        Dim Names As New List(Of String)
        For Each C In Loaders
            Select Case C
                Case "F"c : Names.Add("Forge")
                Case "N"c : Names.Add("NeoForge")
                Case "A"c : Names.Add("Fabric")
                Case "L"c : Names.Add("LiteLoader")
                Case "V"c : Names.Add("OptiFine")
            End Select
        Next
        Return If(Names.Count = 0, Version & "（原版）", Version & "（" & String.Join(" + ", Names) & "）")
    End Function

    ''' <summary>
    ''' CRC 的输入做统一规范化：mc/mod 转大写，host 转小写。
    ''' 生成与解析两侧都用本函数，避免大小写不同导致对不上。
    ''' </summary>
    Private Shared Function GetCrc(McToken As String, ModHash As String, Host As String, Port As Integer) As String
        Dim Canonical As String = $"{McToken.ToUpperInvariant()}:{ModHash.ToUpperInvariant()}:{Host.ToLowerInvariant()},{Port}"
        Return ToBase36(Crc16(Canonical), 4)
    End Function

    ''' <summary>CRC-16/ARC。</summary>
    Private Shared Function Crc16(Text As String) As Integer
        Dim Crc As Integer = &HFFFF
        For Each B In Encoding.UTF8.GetBytes(Text)
            Crc = Crc Xor B
            For i = 0 To 7
                If (Crc And 1) <> 0 Then
                    Crc = (Crc >> 1) Xor &HA001
                Else
                    Crc >>= 1
                End If
            Next
        Next
        Return Crc And &HFFFF
    End Function

    Private Shared Function ToBase36(Value As Long, Length As Integer) As String
        Const Digits As String = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"
        Dim Result As New StringBuilder
        Dim Remain As Long = Math.Abs(Value)
        Do
            Result.Insert(0, Digits(CInt(Remain Mod 36)))
            Remain \= 36
        Loop While Remain > 0
        Dim Text As String = Result.ToString()
        If Text.Length > Length Then Text = Text.Substring(Text.Length - Length)
        Return Text.PadLeft(Length, "0"c)
    End Function

End Class
