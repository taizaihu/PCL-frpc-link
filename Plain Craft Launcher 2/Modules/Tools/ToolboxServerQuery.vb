Imports System.Globalization
Imports System.IO
Imports System.Net
Imports System.Net.Sockets
Imports System.Runtime.InteropServices
Imports System.Text
Imports System.Threading

''' <summary>一次 Minecraft Java 版状态查询的结果。</summary>
Public Class ToolboxServerResult
    Public Property Motd As String = ""
    Public Property OnlinePlayers As Integer
    Public Property MaxPlayers As Integer
    Public Property LatencyMs As Long
    Public Property Favicon As Byte()
    Public Property PlayerNames As New List(Of String)()
End Class

Public Class ToolboxServerQueryException
    Inherits Exception

    Public Sub New(Message As String)
        MyBase.New(Message)
    End Sub

    Public Sub New(Message As String, InnerException As Exception)
        MyBase.New(Message, InnerException)
    End Sub
End Class

''' <summary>
''' CE“瞅眼服务器”的 .NET Framework 4.8 实现。
''' 仅发送 Minecraft Java 版状态查询，不启动游戏，也不读写本地联机配置。
''' </summary>
Public NotInheritable Class ToolboxServerQuery

    Private Const DefaultPort As Integer = 25565
    Private Const ProtocolVersion As Integer = 772
    Private Const DefaultTimeoutMs As Integer = 10000
    Private Const ConnectAttemptMs As Integer = 2500
    Private Const MaxPacketBytes As Integer = 2 * 1024 * 1024
    Private Const MaxFaviconBytes As Integer = 1024 * 1024

    Private Class ParsedAddress
        Public Host As String
        Public Port As Integer
        Public HasExplicitPort As Boolean
    End Class

    Private Class SrvRecord
        Public Target As String
        Public Priority As Integer
        Public Weight As Integer
        Public Port As Integer
    End Class

    Private Class EndpointCandidate
        Public Host As String
        Public Port As Integer
    End Class

    Private Sub New()
    End Sub

    Public Shared Function QueryAsync(Address As String, Optional TimeoutMs As Integer = DefaultTimeoutMs,
                                      Optional CancellationToken As CancellationToken = Nothing) As Task(Of ToolboxServerResult)
        Return Task.Run(Function() QueryCore(Address, TimeoutMs, CancellationToken), CancellationToken)
    End Function

    Private Shared Function QueryCore(Address As String, TimeoutMs As Integer, Token As CancellationToken) As ToolboxServerResult
        If TimeoutMs <= 0 Then TimeoutMs = DefaultTimeoutMs
        Dim Parsed As ParsedAddress = ParseAddress(Address)
        Dim Candidates As List(Of EndpointCandidate) = BuildCandidates(Parsed)
        If Candidates.Count = 0 Then Throw New ToolboxServerQueryException("无法解析服务器地址。")
        Dim Watch As Stopwatch = Stopwatch.StartNew()
        Dim LastError As Exception = Nothing
        For Each Candidate As EndpointCandidate In Candidates
            Token.ThrowIfCancellationRequested()
            Dim Remaining As Integer = TimeoutMs - CInt(Math.Min(TimeoutMs, Watch.ElapsedMilliseconds))
            If Remaining <= 1 Then Exit For
            Try
                Return PingOne(Parsed.Host, Candidate.Host, Candidate.Port, Math.Min(ConnectAttemptMs, Remaining), Remaining, Token)
            Catch ex As ToolboxServerQueryException
                ' 已经连上且服务器给出了协议级回答，换一个地址重试没有意义。
                If ex.InnerException IsNot Nothing AndAlso Not (TypeOf ex.InnerException Is SocketException OrElse TypeOf ex.InnerException Is IOException OrElse TypeOf ex.InnerException Is TimeoutException) Then Throw
                LastError = ex
            Catch ex As OperationCanceledException
                Throw
            Catch ex As Exception
                LastError = ex
            End Try
        Next
        If TypeOf LastError Is ToolboxServerQueryException Then Throw LastError
        If LastError IsNot Nothing Then
            Throw New ToolboxServerQueryException("连接服务器失败：" & FriendlySocketMessage(LastError), LastError)
        End If
        Throw New ToolboxServerQueryException("连接超时，请检查地址、端口或网络。")
    End Function

    Private Shared Function ParseAddress(Address As String) As ParsedAddress
        If String.IsNullOrWhiteSpace(Address) Then Throw New ToolboxServerQueryException("请输入服务器地址。")
        Dim Text As String = Address.Trim().Replace("："c, ":"c)
        Dim SchemeIndex As Integer = Text.IndexOf("://", StringComparison.Ordinal)
        If SchemeIndex >= 0 Then Text = Text.Substring(SchemeIndex + 3)
        Text = Text.TrimEnd("/"c)
        If Text.Length = 0 Then Throw New ToolboxServerQueryException("请输入服务器地址。")

        Dim Result As New ParsedAddress With {.Port = DefaultPort}
        If Text.StartsWith("[") Then
            Dim EndBracket As Integer = Text.IndexOf("]"c)
            If EndBracket <= 1 Then Throw New ToolboxServerQueryException("IPv6 地址格式不正确。")
            Dim Inside As String = Text.Substring(1, EndBracket - 1)
            Dim Dummy As IPAddress = Nothing
            If Not IPAddress.TryParse(Inside, Dummy) OrElse Dummy.AddressFamily <> AddressFamily.InterNetworkV6 Then
                Throw New ToolboxServerQueryException("IPv6 地址格式不正确。")
            End If
            Result.Host = Inside
            Dim Tail As String = Text.Substring(EndBracket + 1)
            If Tail.Length > 0 Then
                If Not Tail.StartsWith(":") Then Throw New ToolboxServerQueryException("服务器地址格式不正确。")
                Result.Port = ParsePort(Tail.Substring(1))
                Result.HasExplicitPort = True
            End If
            Return Result
        End If

        Dim AddressValue As IPAddress = Nothing
        If IPAddress.TryParse(Text, AddressValue) Then
            Result.Host = Text
            Return Result
        End If

        Dim ColonCount As Integer = Text.Count(Function(C) C = ":"c)
        If ColonCount > 1 Then Throw New ToolboxServerQueryException("IPv6 地址带端口时请写成 [地址]:端口。")
        If ColonCount = 1 Then
            Dim SplitAt As Integer = Text.LastIndexOf(":"c)
            Result.Host = Text.Substring(0, SplitAt).Trim()
            Result.Port = ParsePort(Text.Substring(SplitAt + 1))
            Result.HasExplicitPort = True
        Else
            Result.Host = Text
        End If
        If String.IsNullOrWhiteSpace(Result.Host) OrElse Result.Host.IndexOfAny({" "c, "/"c, "\"c}) >= 0 Then
            Throw New ToolboxServerQueryException("服务器地址格式不正确。")
        End If
        Try
            Result.Host = New IdnMapping().GetAscii(Result.Host)
        Catch ex As Exception
            Throw New ToolboxServerQueryException("服务器域名格式不正确。", ex)
        End Try
        If Encoding.UTF8.GetByteCount(Result.Host) > 255 Then Throw New ToolboxServerQueryException("服务器地址过长。")
        Return Result
    End Function

    Private Shared Function ParsePort(Text As String) As Integer
        Dim Port As Integer
        If Not Integer.TryParse(Text, NumberStyles.None, CultureInfo.InvariantCulture, Port) OrElse Port < 1 OrElse Port > 65535 Then
            Throw New ToolboxServerQueryException("端口必须是 1～65535 的数字。")
        End If
        Return Port
    End Function

    Private Shared Function BuildCandidates(Parsed As ParsedAddress) As List(Of EndpointCandidate)
        Dim Result As New List(Of EndpointCandidate)()
        Dim Seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim AddCandidate =
            Sub(Host As String, Port As Integer)
                If String.IsNullOrWhiteSpace(Host) OrElse Port < 1 OrElse Port > 65535 Then Return
                If Seen.Add(Host & ":" & Port.ToString(CultureInfo.InvariantCulture)) Then
                    Result.Add(New EndpointCandidate With {.Host = Host, .Port = Port})
                End If
            End Sub

        Dim ParsedIp As IPAddress = Nothing
        If Not Parsed.HasExplicitPort AndAlso Not IPAddress.TryParse(Parsed.Host, ParsedIp) Then
            Dim Records As List(Of SrvRecord) = QuerySrvRecords("_minecraft._tcp." & Parsed.Host)
            For Each Record As SrvRecord In Records
                AddCandidate(Record.Target, Record.Port)
            Next
        End If
        ' 没有 SRV 记录、查询失败或 SRV 目标均不可达时，仍回退到原始地址。
        AddCandidate(Parsed.Host, Parsed.Port)
        Return Result
    End Function

    Private Shared Function QuerySrvRecords(Name As String) As List(Of SrvRecord)
        Dim Result As New List(Of SrvRecord)()
        Dim Head As IntPtr = IntPtr.Zero
        Try
            Dim Status As Integer = DnsQueryW(Name, CUShort(33), 0UI, IntPtr.Zero, Head, IntPtr.Zero)
            If Status <> 0 OrElse Head = IntPtr.Zero Then Return Result
            Dim DataOffset As Integer = If(IntPtr.Size = 8, 32, 20)
            Dim Current As IntPtr = Head
            Dim Guard As Integer = 0
            While Current <> IntPtr.Zero AndAlso Guard < 64
                Guard += 1
                Dim RecordType As Integer = Marshal.ReadInt16(Current, 16)
                Dim DataLength As Integer = CInt(Marshal.ReadInt16(Current, 18)) And &HFFFF
                If RecordType = 33 AndAlso DataLength >= IntPtr.Size + 6 Then
                    ' DNS_RECORD.Data.SRV 的目标名直接由 Data 起始处的指针指向，
                    ' 优先级、权重和端口紧跟在同一个记录内，不能再次解引用。
                    Dim TargetPointer As IntPtr = Marshal.ReadIntPtr(Current, DataOffset)
                    If TargetPointer <> IntPtr.Zero Then
                        Dim Target As String = Marshal.PtrToStringUni(TargetPointer)
                        Dim Priority As Integer = CInt(Marshal.ReadInt16(Current, DataOffset + IntPtr.Size)) And &HFFFF
                        Dim Weight As Integer = CInt(Marshal.ReadInt16(Current, DataOffset + IntPtr.Size + 2)) And &HFFFF
                        Dim Port As Integer = CInt(Marshal.ReadInt16(Current, DataOffset + IntPtr.Size + 4)) And &HFFFF
                        If Not String.IsNullOrWhiteSpace(Target) AndAlso Port > 0 Then
                            Result.Add(New SrvRecord With {
                                .Target = Target.TrimEnd("."c),
                                .Priority = Priority,
                                .Weight = Weight,
                                .Port = Port
                            })
                        End If
                    End If
                End If
                Current = Marshal.ReadIntPtr(Current, 0)
            End While
        Catch ex As Exception
            Logger.Warn(ex, "读取 Minecraft SRV 记录失败，将使用默认端口")
        Finally
            If Head <> IntPtr.Zero Then DnsRecordListFree(Head, 1)
        End Try
        ' 优先级小的先试；同一优先级内权重大的先试。
        Result.Sort(Function(A, B)
                        Dim ByPriority As Integer = A.Priority.CompareTo(B.Priority)
                        If ByPriority <> 0 Then Return ByPriority
                        Return B.Weight.CompareTo(A.Weight)
                    End Function)
        Return Result
    End Function

    <DllImport("dnsapi.dll", EntryPoint:="DnsQuery_W", CharSet:=CharSet.Unicode, ExactSpelling:=True)>
    Private Shared Function DnsQueryW(Name As String, RecordType As UShort, Options As UInteger,
                                      Extra As IntPtr, ByRef Results As IntPtr, Reserved As IntPtr) As Integer
    End Function

    <DllImport("dnsapi.dll", EntryPoint:="DnsRecordListFree", ExactSpelling:=True)>
    Private Shared Sub DnsRecordListFree(List As IntPtr, FreeType As Integer)
    End Sub

    Private Shared Function PingOne(HandshakeHost As String, ConnectHost As String, Port As Integer,
                                    ConnectTimeoutMs As Integer, TotalRemainingMs As Integer,
                                    Token As CancellationToken) As ToolboxServerResult
        Dim Client As New TcpClient()
        Dim CancelClose As Action =
            Sub()
                Try
                    Client.Close()
                Catch
                End Try
            End Sub
        Dim Registration As CancellationTokenRegistration = Token.Register(CancelClose)
        Dim Overall As Stopwatch = Stopwatch.StartNew()
        Try
            Dim AsyncResult As IAsyncResult = Client.BeginConnect(ConnectHost, Port, Nothing, Nothing)
            If Not AsyncResult.AsyncWaitHandle.WaitOne(ConnectTimeoutMs) Then
                Try
                    Client.Close()
                Catch
                End Try
                Throw New ToolboxServerQueryException("连接超时，请检查地址、端口或网络。", New TimeoutException("Connect timeout"))
            End If
            Try
                Client.EndConnect(AsyncResult)
            Catch ex As SocketException
                Throw New ToolboxServerQueryException("无法连接到服务器：" & ex.Message, ex)
            End Try
            Client.NoDelay = True
            Using Stream As NetworkStream = Client.GetStream()
                Dim Remaining As Integer = Math.Max(1, TotalRemainingMs - CInt(Math.Min(TotalRemainingMs, Overall.ElapsedMilliseconds)))
                Stream.ReadTimeout = Remaining
                Stream.WriteTimeout = Remaining
                Try
                    SendPacket(Stream, BuildHandshake(HandshakeHost, Port))
                    SendPacket(Stream, New Byte() {0})
                    Dim StatusWatch As Stopwatch = Stopwatch.StartNew()
                    Dim StatusPacket As Byte() = ReadPacket(Stream)
                    StatusWatch.Stop()
                    Dim PacketId As Integer
                    Dim Offset As Integer = 0
                    PacketId = ReadVarInt(StatusPacket, Offset, Offset)
                    If PacketId <> 0 Then Throw New ToolboxServerQueryException("服务器返回了错误的响应，可能不是 Minecraft Java 版服务器。")
                    Dim JsonLength As Integer = ReadVarInt(StatusPacket, Offset, Offset)
                    If JsonLength < 0 OrElse Offset + JsonLength > StatusPacket.Length Then
                        Throw New ToolboxServerQueryException("服务器返回的状态数据不完整。")
                    End If
                    Dim JsonText As String = Encoding.UTF8.GetString(StatusPacket, Offset, JsonLength)
                    Dim Info As JObject
                    Try
                        Info = JObject.Parse(JsonText)
                    Catch ex As Exception
                        Throw New ToolboxServerQueryException("服务器返回的数据格式不正确。", ex)
                    End Try
                    Dim Result As ToolboxServerResult = ParseStatus(Info)
                    Result.LatencyMs = 0
                    Try
                        Dim PingWatch As Stopwatch = Stopwatch.StartNew()
                        Dim PingPacket(9) As Byte
                        PingPacket(0) = 1
                        Dim Stamp As Long = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                        For I As Integer = 0 To 7
                            PingPacket(1 + I) = CByte((Stamp >> (56 - I * 8)) And &HFFL)
                        Next
                        SendPacket(Stream, PingPacket)
                        Dim Pong As Byte() = ReadPacket(Stream)
                        Dim PongOffset As Integer = 0
                        Dim PongId As Integer = ReadVarInt(Pong, PongOffset, PongOffset)
                        PingWatch.Stop()
                        If PongId = 1 Then Result.LatencyMs = Math.Max(0, CLng(PingWatch.ElapsedMilliseconds)) Else Result.LatencyMs = Math.Max(0, CLng(StatusWatch.ElapsedMilliseconds))
                    Catch ex As Exception
                        ' 信息已经完整取得；个别服务器不回应 ping 时退回状态往返时间。
                        If TypeOf ex Is IOException OrElse TypeOf ex Is SocketException OrElse TypeOf ex Is ObjectDisposedException Then
                            Result.LatencyMs = Math.Max(0, CLng(StatusWatch.ElapsedMilliseconds))
                        Else
                            Result.LatencyMs = Math.Max(0, CLng(StatusWatch.ElapsedMilliseconds))
                        End If
                    End Try
                    Return Result
                Catch ex As ToolboxServerQueryException
                    Throw
                Catch ex As IOException
                    Dim SocketFailure As SocketException = TryCast(ex.InnerException, SocketException)
                    If SocketFailure IsNot Nothing AndAlso SocketFailure.SocketErrorCode = SocketError.TimedOut Then
                        Throw New ToolboxServerQueryException("服务器响应超时，请稍后重试。", New TimeoutException("Response timeout", ex))
                    End If
                    Throw New ToolboxServerQueryException("服务器在返回完整数据前断开了连接。", ex)
                Catch ex As SocketException
                    Throw New ToolboxServerQueryException("读取服务器响应失败：" & ex.Message, ex)
                End Try
            End Using
        Finally
            Registration.Dispose()
            Client.Close()
        End Try
    End Function

    Private Shared Function ParseStatus(Info As JObject) As ToolboxServerResult
        Dim DescriptionToken As JToken = Info.Item("description")
        If DescriptionToken Is Nothing Then Throw New ToolboxServerQueryException("服务器没有返回 MOTD 信息。")
        Dim Result As New ToolboxServerResult With {
            .Motd = FlattenDescription(DescriptionToken)
        }
        Dim Players As JObject = TryCast(Info.Item("players"), JObject)
        If Players IsNot Nothing Then
            Try
                Result.OnlinePlayers = Math.Max(0, CInt(Players.Item("online")))
                Result.MaxPlayers = Math.Max(0, CInt(Players.Item("max")))
            Catch
            End Try
            Dim Sample As JArray = TryCast(Players.Item("sample"), JArray)
            If Sample IsNot Nothing Then
                For Each Item As JToken In Sample.Take(100)
                    Dim NameToken As JToken = Item.Item("name")
                    If NameToken IsNot Nothing Then
                        Dim Name As String = NameToken.ToString().Trim()
                        If Name.Length > 0 AndAlso Name.Length <= 64 Then Result.PlayerNames.Add(Name)
                    End If
                Next
            End If
        End If
        Dim FaviconToken As JToken = Info.Item("favicon")
        If FaviconToken IsNot Nothing Then
            Dim Favicon As String = FaviconToken.ToString().Trim()
            Dim Prefix As String = "data:image/png;base64,"
            If Favicon.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) Then
                Try
                    Dim Bytes As Byte() = Convert.FromBase64String(Favicon.Substring(Prefix.Length))
                    If Bytes.Length > 0 AndAlso Bytes.Length <= MaxFaviconBytes Then Result.Favicon = Bytes
                Catch
                    ' 图标损坏不影响服务器信息。
                End Try
            End If
        End If
        Return Result
    End Function

    Private Shared Function FlattenDescription(Token As JToken) As String
        If Token Is Nothing Then Return ""
        If Token.Type = JTokenType.String Then Return Token.ToString()
        If Token.Type = JTokenType.Array Then
            Dim Builder As New StringBuilder()
            For Each Child As JToken In CType(Token, JArray)
                Builder.Append(FlattenDescription(Child))
            Next
            Return Builder.ToString()
        End If
        If Token.Type <> JTokenType.Object Then Return ""
        Dim Obj As JObject = CType(Token, JObject)
        Dim Text As New StringBuilder()
        Text.Append(BuildStyleCodes(Obj))
        Dim TextToken As JToken = Obj.Item("text")
        If TextToken IsNot Nothing Then Text.Append(TextToken.ToString())
        Dim Extra As JArray = TryCast(Obj.Item("extra"), JArray)
        If Extra IsNot Nothing Then
            For Each Child As JToken In Extra
                Text.Append(FlattenDescription(Child))
            Next
        End If
        Return Text.ToString()
    End Function

    Private Shared Function BuildStyleCodes(Obj As JObject) As String
        Dim Builder As New StringBuilder()
        Dim ColorToken As JToken = Obj.Item("color")
        If ColorToken IsNot Nothing Then
            Dim ColorName As String = ColorToken.ToString().Trim().ToLowerInvariant()
            Dim Named As String = McColorCode(ColorName)
            If Named IsNot Nothing Then
                Builder.Append("§").Append(Named)
            ElseIf ColorName.Length = 7 AndAlso ColorName.StartsWith("#") AndAlso
                   ColorName.Substring(1).All(Function(C) Uri.IsHexDigit(C)) Then
                Builder.Append("§#").Append(ColorName.Substring(1).ToUpperInvariant())
            End If
        End If
        If JsonBool(Obj.Item("bold")) Then Builder.Append("§l")
        If JsonBool(Obj.Item("italic")) Then Builder.Append("§o")
        If JsonBool(Obj.Item("underline")) Then Builder.Append("§n")
        If JsonBool(Obj.Item("strikethrough")) Then Builder.Append("§m")
        If JsonBool(Obj.Item("obfuscated")) Then Builder.Append("§k")
        Return Builder.ToString()
    End Function

    Private Shared Function JsonBool(Token As JToken) As Boolean
        If Token Is Nothing Then Return False
        Dim Value As Boolean
        If Boolean.TryParse(Token.ToString(), Value) Then Return Value
        Return False
    End Function

    Private Shared Function McColorCode(Name As String) As String
        Select Case Name
            Case "black" : Return "0"
            Case "dark_blue" : Return "1"
            Case "dark_green" : Return "2"
            Case "dark_aqua" : Return "3"
            Case "dark_red" : Return "4"
            Case "dark_purple" : Return "5"
            Case "gold" : Return "6"
            Case "gray" : Return "7"
            Case "dark_gray" : Return "8"
            Case "blue" : Return "9"
            Case "green" : Return "a"
            Case "aqua" : Return "b"
            Case "red" : Return "c"
            Case "light_purple" : Return "d"
            Case "yellow" : Return "e"
            Case "white" : Return "f"
            Case Else : Return Nothing
        End Select
    End Function

    Private Shared Function BuildHandshake(Host As String, Port As Integer) As Byte()
        Dim Payload As New MemoryStream()
        WriteVarInt(Payload, 0)
        WriteVarInt(Payload, ProtocolVersion)
        Dim HostBytes As Byte() = Encoding.UTF8.GetBytes(Host)
        If HostBytes.Length > 255 Then Throw New ToolboxServerQueryException("服务器地址过长。")
        WriteVarInt(Payload, HostBytes.Length)
        Payload.Write(HostBytes, 0, HostBytes.Length)
        Payload.WriteByte(CByte((Port >> 8) And &HFF))
        Payload.WriteByte(CByte(Port And &HFF))
        WriteVarInt(Payload, 1)
        Return Payload.ToArray()
    End Function

    Private Shared Sub SendPacket(Stream As Stream, Payload As Byte())
        Dim Header As New MemoryStream()
        WriteVarInt(Header, Payload.Length)
        Dim HeaderBytes As Byte() = Header.ToArray()
        Stream.Write(HeaderBytes, 0, HeaderBytes.Length)
        Stream.Write(Payload, 0, Payload.Length)
        Stream.Flush()
    End Sub

    Private Shared Function ReadPacket(Stream As Stream) As Byte()
        Dim Length As Integer = ReadVarIntFromStream(Stream)
        If Length <= 0 OrElse Length > MaxPacketBytes Then Throw New ToolboxServerQueryException("服务器返回的数据长度异常。")
        Dim Buffer(Length - 1) As Byte
        Dim Offset As Integer = 0
        While Offset < Length
            Dim Count As Integer = Stream.Read(Buffer, Offset, Length - Offset)
            If Count <= 0 Then Throw New EndOfStreamException()
            Offset += Count
        End While
        Return Buffer
    End Function

    Private Shared Function ReadVarIntFromStream(Stream As Stream) As Integer
        Dim Result As Integer = 0
        Dim Shift As Integer = 0
        For Index As Integer = 0 To 4
            Dim Value As Integer = Stream.ReadByte()
            If Value < 0 Then Throw New EndOfStreamException()
            Result = Result Or ((Value And &H7F) << Shift)
            If (Value And &H80) = 0 Then Return Result
            Shift += 7
        Next
        Throw New ToolboxServerQueryException("服务器返回的 VarInt 数据不正确。")
    End Function

    Private Shared Sub WriteVarInt(Stream As Stream, Value As Integer)
        Dim Current As UInteger = CUInt(Value) And &HFFFFFFFFUI
        Do
            Dim NextByte As Byte = CByte(Current And &H7FUI)
            Current = Current >> 7
            If Current <> 0 Then NextByte = NextByte Or &H80
            Stream.WriteByte(NextByte)
        Loop While Current <> 0
    End Sub

    Private Shared Function ReadVarInt(Buffer As Byte(), Offset As Integer, ByRef NextOffset As Integer) As Integer
        Dim Result As Integer = 0
        Dim Shift As Integer = 0
        Dim Position As Integer = Offset
        For Index As Integer = 0 To 4
            If Position >= Buffer.Length Then Throw New ToolboxServerQueryException("服务器返回的数据包不完整。")
            Dim Value As Integer = Buffer(Position)
            Position += 1
            Result = Result Or ((Value And &H7F) << Shift)
            If (Value And &H80) = 0 Then
                NextOffset = Position
                Return Result
            End If
            Shift += 7
        Next
        Throw New ToolboxServerQueryException("服务器返回的 VarInt 数据不正确。")
    End Function

    Private Shared Function FriendlySocketMessage(Ex As Exception) As String
        If TypeOf Ex Is TimeoutException Then Return "连接超时"
        Dim SocketError As SocketException = TryCast(Ex, SocketException)
        If SocketError IsNot Nothing Then Return SocketError.Message
        Return Ex.Message
    End Function

End Class
