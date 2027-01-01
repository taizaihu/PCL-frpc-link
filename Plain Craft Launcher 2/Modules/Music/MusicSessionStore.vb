Imports System.Security.Cryptography
Imports System.Net
Imports System.Runtime.Serialization

Public Class MusicStoredCookie
    Public Property Name As String = ""
    Public Property Value As String = ""
    Public Property Domain As String = ""
    Public Property Path As String = "/"
    Public Property ExpiresUtc As DateTime = DateTime.MinValue
    Public Property Secure As Boolean = True
    Public Property HttpOnly As Boolean = True
End Class

''' <summary>酷狗会话。整个对象经 DPAPI CurrentUser 加密后写入独立文件。</summary>
Public Class KugouSession
    Public Property Version As Integer = 1
    Public Property UserId As String = ""
    Public Property Nickname As String = ""
    Public Property AvatarUrl As String = ""
    ''' <summary>网页播放会话令牌；不要写入日志或界面。</summary>
    Public Property Token As String = ""
    Public Property RefreshedAtUtc As DateTime = DateTime.UtcNow
    Public Property Cookies As New List(Of MusicStoredCookie)
    Public Property [Concept] As Boolean = False

    Public Function HasUsableIdentity() As Boolean
        If String.IsNullOrWhiteSpace(UserId) OrElse UserId = "0" OrElse String.IsNullOrWhiteSpace(Token) Then Return False
        Return UserId.All(Function(c) c >= "0"c AndAlso c <= "9"c)
    End Function
End Class

''' <summary>安装级随机设备身份，独立于账号保存，退出登录后仍复用同一套随机值。</summary>
Public Class KugouDeviceIdentity
    Public Property Version As Integer = 1
    Public Property Guid As String = ""
    Public Property Dev As String = ""
    Public Property Mac As String = ""
    Public Property Mid As String = ""
    ''' <summary>匿名设备注册返回的 dfid；与随机设备身份一起持久化，播放取址需要复用。</summary>
    Public Property Dfid As String = ""

    Public Function IsValid() As Boolean
        Dim Parsed As System.Guid
        Return System.Guid.TryParseExact(Guid, "D", Parsed) AndAlso Guid.Length = 36 AndAlso
               Not String.IsNullOrWhiteSpace(Dev) AndAlso Not String.IsNullOrWhiteSpace(Mac) AndAlso
               Not String.IsNullOrWhiteSpace(Mid) AndAlso Mid.All(Function(c) c >= "0"c AndAlso c <= "9"c)
    End Function
End Class

Public Class MusicPlayerPreferences
    Public Property Volume As Integer = 50
    Public Property LoopMode As MusicLoopMode = MusicLoopMode.List
End Class

''' <summary>
''' 凭据、账号音乐缓存和普通偏好分区保存。凭据只使用 Windows DPAPI CurrentUser，
''' 不写进 PCL 设置、实例导出或 PCL\Musics。
''' </summary>
Public Module MusicSessionStore
    Public ReadOnly Property RootDirectory As String
        Get
            Return IO.Path.Combine(Paths.Base, "PCL\MusicPlayer")
        End Get
    End Property

    Public ReadOnly Property SessionPath As String
        Get
            Return IO.Path.Combine(RootDirectory, "kugou.session")
        End Get
    End Property

    Private ReadOnly Property DevicePath As String
        Get
            Return IO.Path.Combine(RootDirectory, "kugou.device")
        End Get
    End Property

    Private ReadOnly Property PreferencesPath As String
        Get
            Return IO.Path.Combine(RootDirectory, "preferences.json")
        End Get
    End Property

    Public ReadOnly Property LibraryCachePath As String
        Get
            Return IO.Path.Combine(RootDirectory, "Cache", "kugou-library.bin")
        End Get
    End Property

    Public ReadOnly Property AudioCacheDirectory As String
        Get
            Return IO.Path.Combine(RootDirectory, "Cache", "Audio")
        End Get
    End Property

    Public Function LoadSession() As KugouSession
        Try
            Dim Saved As KugouSession = LoadProtected(Of KugouSession)(SessionPath)
            If Saved Is Nothing OrElse Not Saved.HasUsableIdentity() Then Return Nothing
            Saved.Nickname = CleanDisplayText(Saved.Nickname)
            If Saved.Cookies Is Nothing Then Saved.Cookies = New List(Of MusicStoredCookie)
            Return Saved
        Catch
            Return Nothing
        End Try
    End Function

    Public Sub SaveSession(Session As KugouSession)
        If Session Is Nothing OrElse Not Session.HasUsableIdentity() Then Throw New ArgumentException("会话不完整")
        SaveProtected(SessionPath, Session)
    End Sub

    Public Sub ClearSession()
        SafeDelete(SessionPath)
        SafeDelete(SessionPath & ".tmp")
        SafeDelete(LibraryCachePath)
        SafeDelete(LibraryCachePath & ".tmp")
    End Sub

    ''' <summary>首次运行生成随机身份，此后一直读取同一个加密文件；不采集真实硬件标识。</summary>
    Public Function LoadOrCreateDevice() As KugouDeviceIdentity
        Try
            Dim Existing As KugouDeviceIdentity = LoadProtected(Of KugouDeviceIdentity)(DevicePath)
            If Existing IsNot Nothing AndAlso Existing.IsValid() Then
                Dim ExpectedMid As String = CalculateMidFromGuid(Existing.Guid)
                If Existing.Mid <> ExpectedMid Then
                    Existing.Mid = ExpectedMid
                    SaveProtected(DevicePath, Existing)
                End If
                Return Existing
            End If
            If Existing IsNot Nothing AndAlso Existing.Guid IsNot Nothing AndAlso Existing.Guid.Length = 32 AndAlso
               Existing.Guid.All(Function(c) Uri.IsHexDigit(c)) AndAlso Not String.IsNullOrWhiteSpace(Existing.Dev) AndAlso Not String.IsNullOrWhiteSpace(Existing.Mac) Then
                ' 从旧版无连字符随机身份无损迁移为 UUID v4 文本，并重算同一算法下的 mid；跨启动仍固化使用这一份。
                Existing.Guid = CanonicalUuidFromHex(Existing.Guid)
                Existing.Mid = CalculateMidFromGuid(Existing.Guid)
                SaveProtected(DevicePath, Existing)
                Return Existing
            End If
        Catch
        End Try
        Dim Rng As RandomNumberGenerator = RandomNumberGenerator.Create()
        Try
            Dim Bytes(15) As Byte
            Rng.GetBytes(Bytes)
            Dim GuidText As String = CanonicalUuidFromHex(BitConverter.ToString(Bytes).Replace("-", ""))
            Dim DevBytes(4) As Byte
            Rng.GetBytes(DevBytes)
            Dim MacBytes(5) As Byte
            Rng.GetBytes(MacBytes)
            Dim MacText As String = String.Join(":", MacBytes.Select(Function(B) B.ToString("X2")))
            Dim MidText As String = CalculateMidFromGuid(GuidText)
            Dim Created As New KugouDeviceIdentity With {.Guid = GuidText, .Dev = BitConverter.ToString(DevBytes).Replace("-", ""), .Mac = MacText, .Mid = MidText}
            SaveProtected(DevicePath, Created)
            Return Created
        Finally
            Rng.Dispose()
        End Try
    End Function

    Public Sub SaveDevice(Device As KugouDeviceIdentity)
        If Device Is Nothing OrElse Not Device.IsValid() Then Throw New ArgumentException("设备身份不完整")
        SaveProtected(DevicePath, Device)
    End Sub

    Public Function LoadPreferences() As MusicPlayerPreferences
        Try
            If File.Exists(PreferencesPath) Then
                Dim Saved As MusicPlayerPreferences = JsonConvert.DeserializeObject(Of MusicPlayerPreferences)(File.ReadAllText(PreferencesPath, Encoding.UTF8))
                If Saved IsNot Nothing Then
                    Saved.Volume = Math.Max(0, Math.Min(100, Saved.Volume))
                    Return Saved
                End If
            End If
        Catch
        End Try
        Return New MusicPlayerPreferences
    End Function

    Public Sub SavePreferences(Prefs As MusicPlayerPreferences)
        Try
            IO.Directory.CreateDirectory(RootDirectory)
            Dim Tmp As String = PreferencesPath & ".tmp"
            File.WriteAllText(Tmp, JsonConvert.SerializeObject(Prefs), Encoding.UTF8)
            AtomicMove(Tmp, PreferencesPath)
        Catch
        End Try
    End Sub

    Public Function LoadLibrary() As MusicLibrarySnapshot
        Try
            Return LoadProtected(Of MusicLibrarySnapshot)(LibraryCachePath)
        Catch
            Return Nothing
        End Try
    End Function

    Public Sub SaveLibrary(Snapshot As MusicLibrarySnapshot)
        If Snapshot Is Nothing Then Return
        SaveProtected(LibraryCachePath, Snapshot)
    End Sub

    Public Function CreateCookieContainer(Session As KugouSession) As CookieContainer
        Dim Jar As New CookieContainer()
        If Session Is Nothing OrElse Session.Cookies Is Nothing Then Return Jar
        For Each Entry As MusicStoredCookie In Session.Cookies
            Try
                If String.IsNullOrWhiteSpace(Entry.Name) OrElse String.IsNullOrWhiteSpace(Entry.Domain) Then Continue For
                If Not Entry.Domain.TrimStart("."c).EndsWith("kugou.com", StringComparison.OrdinalIgnoreCase) Then Continue For
                If Entry.ExpiresUtc <> DateTime.MinValue AndAlso Entry.ExpiresUtc <= DateTime.UtcNow Then Continue For
                Dim JarCookie As New Net.Cookie(Entry.Name, Entry.Value, If(String.IsNullOrWhiteSpace(Entry.Path), "/", Entry.Path), Entry.Domain) With {
                    .Secure = True, .HttpOnly = Entry.HttpOnly
                }
                If Entry.ExpiresUtc <> DateTime.MinValue Then JarCookie.Expires = Entry.ExpiresUtc.ToLocalTime()
                Jar.Add(JarCookie)
            Catch
            End Try
        Next
        Return Jar
    End Function

    ''' <summary>把响应的 Set-Cookie 合并进待加密会话；值只留在内存中，不写日志。</summary>
    Public Sub CaptureCookies(Session As KugouSession, Response As KugouHttpResponse)
        If Session Is Nothing OrElse Response Is Nothing OrElse Response.SetCookies Is Nothing Then Return
        If Session.Cookies Is Nothing Then Session.Cookies = New List(Of MusicStoredCookie)
        For Each HeaderText As String In Response.SetCookies
            Try
                Dim First As String = HeaderText.Split(";"c)(0)
                Dim Separator As Integer = First.IndexOf("="c)
                If Separator <= 0 Then Continue For
                Dim Name As String = First.Substring(0, Separator).Trim()
                Dim Value As String = First.Substring(Separator + 1).Trim()
                If Name.Length = 0 Then Continue For
                Dim Expires As DateTime = DateTime.MinValue
                For Each Part As String In HeaderText.Split(";"c)
                    Dim Trimmed As String = Part.Trim()
                    If Trimmed.StartsWith("Expires=", StringComparison.OrdinalIgnoreCase) Then
                        Dim Parsed As DateTime
                        If DateTime.TryParse(Trimmed.Substring(8), Globalization.CultureInfo.InvariantCulture, Globalization.DateTimeStyles.AssumeUniversal Or Globalization.DateTimeStyles.AdjustToUniversal, Parsed) Then Expires = Parsed.ToUniversalTime()
                    ElseIf Trimmed.StartsWith("Max-Age=0", StringComparison.OrdinalIgnoreCase) Then
                        Session.Cookies.RemoveAll(Function(C) String.Equals(C.Name, Name, StringComparison.Ordinal))
                        Continue For
                    End If
                Next
                If Expires <> DateTime.MinValue AndAlso Expires <= DateTime.UtcNow Then
                    Session.Cookies.RemoveAll(Function(C) String.Equals(C.Name, Name, StringComparison.Ordinal))
                    Continue For
                End If
                Dim Existing As MusicStoredCookie = Session.Cookies.FirstOrDefault(Function(C) String.Equals(C.Name, Name, StringComparison.Ordinal))
                If Existing IsNot Nothing Then
                    Existing.Value = Value
                    Existing.ExpiresUtc = Expires
                Else
                    Session.Cookies.Add(New MusicStoredCookie With {.Name = Name, .Value = Value, .Domain = ".kugou.com", .Path = "/", .ExpiresUtc = Expires, .Secure = True, .HttpOnly = True})
                End If
            Catch
            End Try
        Next
    End Sub

    Public Function ReadJarCookie(Jar As CookieContainer, Uri As Uri, Name As String) As String
        Try
            For Each Item As Net.Cookie In Jar.GetCookies(Uri)
                If String.Equals(Item.Name, Name, StringComparison.Ordinal) AndAlso Not Item.Expired Then Return Item.Value
            Next
        Catch
        End Try
        Return ""
    End Function

    Public Sub SetJarCookie(Jar As CookieContainer, HostUri As Uri, Name As String, Value As String, Optional Domain As String = ".kugou.com")
        If Jar Is Nothing OrElse String.IsNullOrWhiteSpace(Name) Then Return
        Try
            Dim Item As New Net.Cookie(Name, If(Value, ""), "/", Domain) With {.Secure = True, .HttpOnly = True}
            Jar.Add(HostUri, Item)
        Catch
        End Try
    End Sub

    Private Function CryptoMd5Bytes(Data As Byte()) As Byte()
        Using Hasher = System.Security.Cryptography.MD5.Create()
            Return Hasher.ComputeHash(Data)
        End Using
    End Function

    Private Function CanonicalUuidFromHex(Raw As String) As String
        Dim Chars As Char() = Raw.ToLowerInvariant().ToCharArray()
        Chars(12) = "4"c
        Const VariantChars As String = "89ab"
        Dim VariantChar As Char = VariantChars(Convert.ToInt32(Chars(16).ToString(), 16) Mod 4)
        Chars(16) = VariantChar
        Dim Hex As String = New String(Chars)
        Return Hex.Substring(0, 8) & "-" & Hex.Substring(8, 4) & "-" & Hex.Substring(12, 4) & "-" & Hex.Substring(16, 4) & "-" & Hex.Substring(20, 12)
    End Function

    Private Function CalculateMidFromGuid(GuidText As String) As String
        Dim Digest As Byte() = CryptoMd5Bytes(Encoding.ASCII.GetBytes(GuidText))
        Dim LittleEndian(Digest.Length) As Byte
        For Index = 0 To Digest.Length - 1
            LittleEndian(Index) = Digest(Digest.Length - 1 - Index)
        Next
        ' 最长一项为 0，保证无符号正值；与 JS BigInt(md5hex).toString() 一致。
        Return New System.Numerics.BigInteger(LittleEndian).ToString(System.Globalization.CultureInfo.InvariantCulture)
    End Function

    Private Sub SaveProtected(Of T)(Path As String, Value As T)
        Dim Tmp As String = Path & ".tmp"
        Try
            IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(Path))
            Dim Plain As Byte() = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(Value))
            Dim Sealed As Byte() = ProtectedData.Protect(Plain, Nothing, DataProtectionScope.CurrentUser)
            File.WriteAllBytes(Tmp, Sealed)
            AtomicMove(Tmp, Path)
        Catch
            SafeDelete(Tmp)
            Throw
        End Try
    End Sub

    Private Function LoadProtected(Of T)(Path As String) As T
        If Not File.Exists(Path) Then Return Nothing
        Dim Sealed As Byte() = File.ReadAllBytes(Path)
        Dim Plain As Byte() = ProtectedData.Unprotect(Sealed, Nothing, DataProtectionScope.CurrentUser)
        Return JsonConvert.DeserializeObject(Of T)(Encoding.UTF8.GetString(Plain))
    End Function

    Private Sub AtomicMove(Tmp As String, Target As String)
        If File.Exists(Target) Then
            File.Replace(Tmp, Target, Nothing)
        Else
            File.Move(Tmp, Target)
        End If
    End Sub

    Private Sub SafeDelete(Path As String)
        Try
            If File.Exists(Path) Then File.Delete(Path)
        Catch
        End Try
    End Sub

    Public Function CleanDisplayText(Value As String) As String
        If String.IsNullOrEmpty(Value) Then Return ""
        Dim Decoded As String = WebUtility.HtmlDecode(Value)
        Return Decoded.Replace(ChrW(0), "").Trim()
    End Function
End Module
